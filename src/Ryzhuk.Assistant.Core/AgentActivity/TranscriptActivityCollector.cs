using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>
/// Bounded, incremental reader of Claude Code transcripts (TASK-006). It scans the configured projects root for matching project folders,
/// parses new transcript bytes with <see cref="TranscriptLineParser"/> and merges them into an <see cref="IAgentActivityStore"/>.
/// Everything under the root is untrusted: file and folder names are validated, links are never followed, sizes and time are capped,
/// files are opened for shared read only, and no message text, command or file content is ever kept.
/// </summary>
public sealed class TranscriptActivityCollector
{
    private const string TranscriptSource = "transcript";
    private const string InvalidRootMessage = "radice transcript non valida o assente";
    private const string SubagentsFolder = "subagents";
    private const string TranscriptExtension = ".jsonl";
    private const string AgentFilePrefix = "agent-";
    private const string MetaExtension = ".meta.json";
    private const int MaxMetaBytes = 64 * 1024;
    private const int ChunkBytes = 64 * 1024;
    private const int MaxLabelChars = 120;

    // Discovery consults the clock and the cancellation token at least this often, so a folder with millions of entries cannot outlive the deadline.
    private const int DiscoveryCheckInterval = 256;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    // SQLite primary result codes of failures that a later attempt can overcome.
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteIoError = 10;
    private const int SqliteFull = 13;
    private const int SqliteCantOpen = 14;
    private const int SqliteNoMem = 7;
    private const int SqliteReadOnly = 8;
    private const int SqliteInterrupt = 9;
    private const int SqliteProtocol = 15;

    // Circuit breaker: this many files per scan may be written off as unreadable; one more means the cause is systemic (store, disk, parser).
    private const int MaxPoisonFilesPerScan = 3;

    // Saves a file's scan state without any observation (a poison file, or a sidecar whose content was folded into its transcript's run).
    private static readonly TranscriptBatch NoObservations = new([], [], [], null, null, []);

    private readonly AgentActivityOptions _options;
    private readonly IAgentActivityStore _store;
    private readonly SecretRedactor _redactor;
    private readonly TimeProvider _time;

    public TranscriptActivityCollector(AgentActivityOptions options, IAgentActivityStore store, SecretRedactor redactor, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(redactor);
        _options = options;
        _store = store;
        _redactor = redactor;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Runs one scan on a worker thread and persists its status. Expected problems (links, oversized files, bad names, a failing file)
    /// are counted and the scan goes on; a store failure outside a single file propagates.
    /// </summary>
    public Task<ScanStatus> ScanAsync(CancellationToken ct) => Task.Run(() => Scan(ct), CancellationToken.None);

    private ScanStatus Scan(CancellationToken ct)
    {
        var startedAt = _time.GetUtcNow();
        if (!TryResolveRoot(out var root))
        {
            var failed = new ScanStatus(ScanState.Failed, startedAt, _time.GetUtcNow(), 0, 0, 0, InvalidRootMessage);
            _store.SaveScanStatus(failed);
            return failed;
        }

        var prices = AgentPriceList.Load(_options.PriceListPath, out _);
        var run = new ScanRun(root, startedAt, startedAt + _options.ScanTimeout, ct);

        var limit = Math.Max(0, _options.MaxFiles);
        var found = Discover(run, limit);
        var truncated = found.Truncated;
        foreach (var candidate in found.NewestFirst())
        {
            if (ShouldStop(run))
            {
                break;
            }

            ProcessFile(candidate, prices, run);
        }

        _store.LinkParentRuns();
        _store.ApplyRetention(startedAt.AddDays(-_options.RetentionDays));
        _store.RecalculateCosts(prices);
        _store.CompleteStaleRuns(startedAt - _options.RunningThreshold);
        _store.RecordIssues(run.Issues(), startedAt);

        var status = new ScanStatus(
            run.Stop is null && !truncated ? ScanState.Completed : ScanState.Partial,
            startedAt,
            _time.GetUtcNow(),
            run.FilesScanned,
            run.FilesSkipped,
            run.LinesUnparsed,
            run.Stop switch
            {
                StopReason.Cancelled => "scansione interrotta",
                StopReason.TooManyFailures => "troppi errori: scansione interrotta",
                StopReason.Timeout => "scansione parziale: tempo massimo raggiunto",
                _ => truncated ? $"scansione parziale: letti solo i {limit} file piu' recenti" : null,
            });
        _store.SaveScanStatus(status);
        return status;
    }

    private bool TryResolveRoot(out string root)
    {
        root = string.Empty;
        var configured = _options.ProjectsRoot;
        if (string.IsNullOrWhiteSpace(configured) || !Path.IsPathFullyQualified(configured) || LocalPathGuard.TryGetLocalFullPath(configured) is not { } full)
        {
            return false;
        }

        // The root itself is never a link either: a swapped-in junction would redirect the whole scan.
        if (!Directory.Exists(full) || LocalPathGuard.IsReparsePoint(full))
        {
            return false;
        }

        root = full;
        return true;
    }

    private bool ShouldStop(ScanRun run)
    {
        if (run.Stop is not null)
        {
            return true;
        }

        if (run.Cancellation.IsCancellationRequested)
        {
            run.Stop = StopReason.Cancelled;
        }
        else if (_time.GetUtcNow() >= run.Deadline)
        {
            run.Stop = StopReason.Timeout;
        }

        return run.Stop is not null;
    }

    // ---------------------------------------------------------------- discovery

    /// <summary>
    /// Walks the matching project folders and keeps only the <paramref name="limit"/> most recently written transcripts, so memory stays
    /// proportional to the limit however many files the folders hold. Links are not judged here; <see cref="ProcessFile"/> checks each selected file.
    /// </summary>
    private CandidateSet Discover(ScanRun run, int limit)
    {
        var candidates = new CandidateSet(limit);
        var filter = string.IsNullOrWhiteSpace(_options.ProjectFilter) ? AgentActivityOptions.DefaultProjectFilter : _options.ProjectFilter;
        try
        {
            foreach (var projectPath in Directory.EnumerateDirectories(run.Root))
            {
                // Before the name filter: a huge root of unrelated folders must hit the deadline too.
                if (ShouldStopDiscovering(run))
                {
                    break;
                }

                var name = Path.GetFileName(projectPath);
                if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (ShouldStop(run))
                {
                    break;
                }

                if (LocalPathGuard.IsReparsePoint(projectPath))
                {
                    run.Skip(IngestIssueKind.LinkSkipped);
                    continue;
                }

                DiscoverProject(run, projectPath, ProjectLabel(name), candidates);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(IngestIssueKind.SkippedFile);
        }

        return candidates;
    }

    /// <summary>True once the scan must stop; the clock is read only every <see cref="DiscoveryCheckInterval"/> entries.</summary>
    private bool ShouldStopDiscovering(ScanRun run) =>
        run.Stop is not null || (++run.EntriesSeen % DiscoveryCheckInterval == 0 && ShouldStop(run));

    private void DiscoverProject(ScanRun run, string projectPath, string label, CandidateSet candidates)
    {
        try
        {
            foreach (var file in new DirectoryInfo(projectPath).EnumerateFiles())
            {
                if (ShouldStopDiscovering(run))
                {
                    return;
                }

                if (!file.Name.EndsWith(TranscriptExtension, StringComparison.Ordinal))
                {
                    continue;
                }

                var sessionId = file.Name[..^TranscriptExtension.Length];
                if (!TranscriptIdPolicy.IsSafeId(sessionId))
                {
                    run.Skip(IngestIssueKind.SkippedFile);
                    continue;
                }

                AddCandidate(run, file, new Identity(sessionId, "main:" + sessionId, label, MetaPath: null), candidates);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(IngestIssueKind.SkippedFile);
        }

        try
        {
            foreach (var sessionPath in Directory.EnumerateDirectories(projectPath))
            {
                if (ShouldStop(run))
                {
                    return;
                }

                DiscoverSession(run, sessionPath, label, candidates);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(IngestIssueKind.SkippedFile);
        }
    }

    private void DiscoverSession(ScanRun run, string sessionPath, string label, CandidateSet candidates)
    {
        // A session that cannot be listed is counted and left out; the other sessions of the project are still scanned.
        try
        {
            if (LocalPathGuard.IsReparsePoint(sessionPath))
            {
                run.Skip(IngestIssueKind.LinkSkipped);
                return;
            }

            var subagentsPath = Path.Combine(sessionPath, SubagentsFolder);
            if (!Directory.Exists(subagentsPath))
            {
                return;
            }

            if (LocalPathGuard.IsReparsePoint(subagentsPath))
            {
                run.Skip(IngestIssueKind.LinkSkipped);
                return;
            }

            var sessionId = Path.GetFileName(sessionPath);
            if (!TranscriptIdPolicy.IsSafeId(sessionId))
            {
                run.Skip(IngestIssueKind.SkippedFile);
                return;
            }

            foreach (var file in new DirectoryInfo(subagentsPath).EnumerateFiles())
            {
                if (ShouldStopDiscovering(run))
                {
                    return;
                }

                if (!file.Name.StartsWith(AgentFilePrefix, StringComparison.Ordinal) || !file.Name.EndsWith(TranscriptExtension, StringComparison.Ordinal))
                {
                    continue;
                }

                var agentId = file.Name[AgentFilePrefix.Length..^TranscriptExtension.Length];
                if (!TranscriptIdPolicy.IsSafeId(agentId))
                {
                    run.Skip(IngestIssueKind.SkippedFile);
                    continue;
                }

                // Agent ids are only unique within a session, so the run id carries the session.
                var metaPath = Path.Combine(subagentsPath, AgentFilePrefix + agentId + MetaExtension);
                AddCandidate(run, file, new Identity(sessionId, sessionId + "/" + agentId, label, metaPath), candidates);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(IngestIssueKind.SkippedFile);
        }
    }

    private static void AddCandidate(ScanRun run, FileInfo file, Identity identity, CandidateSet candidates)
    {
        if (LocalPathGuard.RelativeUnderRoot(run.Root, file.FullName) is not { } relative)
        {
            run.Skip(IngestIssueKind.LinkSkipped);
            return;
        }

        candidates.Add(new Candidate(file.FullName, relative, identity, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));
    }

    private string ProjectLabel(string folderName) =>
        UntrustedText.Bound(UntrustedText.StripInvisible(_redactor.Redact(folderName)), MaxLabelChars);

    // ---------------------------------------------------------------- one file

    private void ProcessFile(Candidate candidate, AgentPriceList prices, ScanRun run)
    {
        // Checked again right before reading: the root or a folder may have been swapped for a link since discovery.
        if (IsLinked(run, candidate.FullPath))
        {
            run.Skip(IngestIssueKind.LinkSkipped);
            return;
        }

        long length;
        DateTimeOffset lastWrite;
        try
        {
            var info = new FileInfo(candidate.FullPath);
            if (!info.Exists)
            {
                run.Skip(null);
                return;
            }

            length = info.Length;
            lastWrite = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Skip(IngestIssueKind.SkippedFile);
            return;
        }

        if (length > _options.MaxFileBytes)
        {
            run.Skip(IngestIssueKind.FileTooLarge);
            return;
        }

        // The sidecar is tracked like a file of its own: when it changes, the transcript is read again from the start (idempotent).
        var meta = candidate.Identity.MetaPath is { } metaPath ? ProbeMeta(run, metaPath) : null;
        var metaChanged = meta?.State is { } current && HasChanged(_store.GetFileState(current.RelativePath), current);
        MetaRead? metaRead = null;
        if (metaChanged)
        {
            // A sidecar that cannot be read yet restarts nothing (it would be a full reread on every scan); it is only tried again.
            metaRead = ReadMeta(run, meta!);
            metaChanged = metaRead.Settled;
        }

        var state = _store.GetFileState(candidate.RelativePath);
        if (!metaChanged && state is not null && state.Length == length && state.LastWriteUtc == lastWrite)
        {
            run.FilesScanned++;
            return;
        }

        // Grown: resume where the last scan stopped. Shorter, rewritten (same length, new time), inconsistent or a new sidecar: start over.
        var start = !metaChanged && state is not null && length > state.Length && state.Offset <= length ? state.Offset : 0;
        metaRead ??= meta is null ? MetaRead.None : ReadMeta(run, meta);
        var context = new TranscriptFileContext(candidate.Identity.SessionId, candidate.Identity.RunId, candidate.Identity.ProjectLabel, metaRead.Meta);
        var reader = new BoundedLineReader(candidate.FullPath, start, length, _options.MaxLineBytes);

        // Saved only once the transcript is dealt with, and only when the sidecar's content was really taken into account.
        var metaState = metaRead.Settled ? meta?.State : null;

        TranscriptBatch batch;
        try
        {
            batch = TranscriptLineParser.ParseLines(context, reader.ReadLines(), _redactor);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            FailFile(run, ex, new ScannedFileState(candidate.RelativePath, length, lastWrite, length), metaState, prices);
            return;
        }

        batch = ClampTimes(ResolveOutcome(batch, lastWrite, run.StartedAt), run.StartedAt);
        try
        {
            _store.ApplyBatch(batch, new ScannedFileState(candidate.RelativePath, length, lastWrite, reader.NextOffset), prices);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The batch was not stored, so its parser issues (and the sidecar's) are dropped with it; the failure itself is counted once.
            FailFile(run, ex, new ScannedFileState(candidate.RelativePath, length, lastWrite, length), metaState, prices);
            return;
        }

        run.FilesScanned++;
        foreach (var issue in batch.Issues)
        {
            run.AddIssue(issue.Source, issue.ClientVersion, issue.Kind, issue.Count);
            if (issue.Kind == IngestIssueKind.UnparsedLine)
            {
                run.LinesUnparsed += issue.Count;
            }
        }

        if (reader.TooLongLines > 0)
        {
            run.AddIssue(TranscriptSource, null, IngestIssueKind.LineTooLong, reader.TooLongLines);
            run.LinesUnparsed += reader.TooLongLines;
        }

        // Sidecar problems are counted like the batch's: only once the transcript they belong to is stored.
        if (meta is { Linked: true })
        {
            run.AddIssue(TranscriptSource, null, IngestIssueKind.LinkSkipped, 1);
        }

        if (metaRead.Issue is { } metaIssue)
        {
            run.AddIssue(TranscriptSource, null, metaIssue, 1);
        }

        SaveStateBestEffort(metaState, prices);
    }

    /// <summary>
    /// A file that could not be read or stored is skipped and counted, whatever the exception. A transient failure (I/O, store busy) leaves its
    /// state alone so the next scan retries; any other failure marks the bytes as consumed so later scans move past a file that will always fail.
    /// </summary>
    private void FailFile(ScanRun run, Exception ex, ScannedFileState consumed, ScannedFileState? metaState, AgentPriceList prices)
    {
        run.Skip(IngestIssueKind.SkippedFile);
        if (IsTransient(ex))
        {
            return;
        }

        if (++run.PoisonFailures > MaxPoisonFilesPerScan)
        {
            // Too many "unreadable" files in one scan: the problem is not the files. Leave this one retryable and give up for now.
            run.Stop = StopReason.TooManyFailures;
            return;
        }

        SaveStateBestEffort(consumed, prices);
        SaveStateBestEffort(metaState, prices);
    }

    private static bool IsTransient(Exception ex) =>
        ex is IOException or UnauthorizedAccessException
        || ex is SqliteException
        {
            SqliteErrorCode: SqliteBusy or SqliteLocked or SqliteIoError or SqliteFull or SqliteCantOpen
                or SqliteNoMem or SqliteReadOnly or SqliteInterrupt or SqliteProtocol,
        };

    /// <summary>Records scan state alone; a failure here only means the work is repeated by the next scan.</summary>
    private void SaveStateBestEffort(ScannedFileState? state, AgentPriceList prices)
    {
        if (state is null)
        {
            return;
        }

        try
        {
            _store.ApplyBatch(NoObservations, state, prices);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Idempotent work: nothing to undo.
        }
    }

    /// <summary>The root, the file or any folder between them is a link (or cannot be inspected).</summary>
    private static bool IsLinked(ScanRun run, string fullPath) =>
        LocalPathGuard.IsReparsePoint(run.Root)
        || LocalPathGuard.IsReparsePoint(fullPath)
        || LocalPathGuard.HasLinkedAncestor(run.Root, fullPath);

    private static bool HasChanged(ScannedFileState? stored, ScannedFileState current) =>
        stored is null || stored.Length != current.Length || stored.LastWriteUtc != current.LastWriteUtc;

    /// <summary>
    /// Observed times never run ahead of the scan: a transcript dated in the future would otherwise keep its run looking active forever,
    /// because "running" is decided from the last time seen.
    /// </summary>
    private static TranscriptBatch ClampTimes(TranscriptBatch batch, DateTimeOffset limit)
    {
        static DateTimeOffset Clamp(DateTimeOffset value, DateTimeOffset max) => value > max ? max : value;
        static DateTimeOffset? ClampOptional(DateTimeOffset? value, DateTimeOffset max) => value is { } v && v > max ? max : value;

        return batch with
        {
            ApiCalls = batch.ApiCalls.Select(call => call with { At = Clamp(call.At, limit) }).ToList(),
            Actions = batch.Actions.Select(action => action with { At = Clamp(action.At, limit) }).ToList(),
            Session = batch.Session is { } session
                ? session with { FirstAt = ClampOptional(session.FirstAt, limit), LastAt = ClampOptional(session.LastAt, limit) }
                : null,
            Run = batch.Run is { } run
                ? run with { FirstAt = ClampOptional(run.FirstAt, limit), LastAt = ClampOptional(run.LastAt, limit) }
                : null,
        };
    }

    /// <summary>A run whose outcome the transcript does not state is running while its file is fresh, completed once it has gone quiet.</summary>
    private TranscriptBatch ResolveOutcome(TranscriptBatch batch, DateTimeOffset lastWrite, DateTimeOffset now)
    {
        if (batch.Run is not { Outcome: RunOutcome.Unknown } observed)
        {
            return batch;
        }

        var outcome = lastWrite > now - _options.RunningThreshold ? RunOutcome.Running : RunOutcome.Completed;
        return batch with { Run = observed with { Outcome = outcome } };
    }

    /// <summary>
    /// Looks at the <c>agent-*.meta.json</c> sidecar without reading it. Null when it is absent or cannot be inspected; a link is reported
    /// (<see cref="MetaProbe.Linked"/>) and never followed.
    /// </summary>
    private static MetaProbe? ProbeMeta(ScanRun run, string metaPath)
    {
        try
        {
            var info = new FileInfo(metaPath);
            if (!info.Exists)
            {
                return null;
            }

            if (IsLinked(run, metaPath))
            {
                return new MetaProbe(metaPath, null, Linked: true);
            }

            return LocalPathGuard.RelativeUnderRoot(run.Root, metaPath) is { } relative
                ? new MetaProbe(metaPath, new ScannedFileState(relative, info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), 0), Linked: false)
                : new MetaProbe(metaPath, null, Linked: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads the sidecar (at most 64 KiB, never through a link). The meta is null when it is oversized or not a JSON object.</summary>
    private static MetaRead ReadMeta(ScanRun run, MetaProbe probe)
    {
        if (probe.State is null)
        {
            return MetaRead.None;
        }

        if (probe.State.Length > MaxMetaBytes)
        {
            return new MetaRead(null, IngestIssueKind.FileTooLarge, Settled: true);
        }

        try
        {
            // Defence in depth, right before opening: the root or a folder may have been swapped for a link since the probe.
            if (IsLinked(run, probe.FullPath))
            {
                return new MetaRead(null, IngestIssueKind.LinkSkipped, Settled: false);
            }

            using var stream = new FileStream(probe.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            var buffer = new byte[MaxMetaBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            return total > MaxMetaBytes
                ? new MetaRead(null, IngestIssueKind.FileTooLarge, Settled: true)
                : new MetaRead(TranscriptLineParser.ParseMeta(Utf8.GetString(buffer, 0, total)), null, Settled: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not read, so not remembered: the next scan looks again.
            return MetaRead.None;
        }
    }

    // ---------------------------------------------------------------- support types

    private enum StopReason
    {
        Cancelled,
        Timeout,
        TooManyFailures,
    }

    private sealed record Identity(string SessionId, string RunId, string ProjectLabel, string? MetaPath);

    private sealed record Candidate(string FullPath, string RelativePath, Identity Identity, DateTimeOffset LastWriteUtc);

    /// <summary>A sidecar seen on disk: its scan state (null when it is behind a link) and whether it was refused as a link.</summary>
    private sealed record MetaProbe(string FullPath, ScannedFileState? State, bool Linked);

    /// <summary>Result of reading a sidecar. <see cref="Settled"/> is false when its content was not taken into account, so it must be looked at again.</summary>
    private sealed record MetaRead(SubagentMeta? Meta, IngestIssueKind? Issue, bool Settled)
    {
        public static MetaRead None { get; } = new(null, null, Settled: false);
    }

    /// <summary>
    /// The newest <c>capacity</c> candidates seen so far, kept in a min-heap on the write time: memory is O(capacity) and the oldest kept file is
    /// the one displaced by a newer arrival. Ties keep the file found first.
    /// </summary>
    private sealed class CandidateSet
    {
        private readonly int _capacity;
        private readonly PriorityQueue<Candidate, DateTimeOffset> _newest = new();

        public CandidateSet(int capacity) => _capacity = capacity;

        /// <summary>True once any candidate had to be left out.</summary>
        public bool Truncated { get; private set; }

        public void Add(Candidate candidate)
        {
            if (_newest.Count < _capacity)
            {
                _newest.Enqueue(candidate, candidate.LastWriteUtc);
                return;
            }

            Truncated = true;
            if (_newest.TryPeek(out _, out var oldestKept) && candidate.LastWriteUtc > oldestKept)
            {
                _newest.DequeueEnqueue(candidate, candidate.LastWriteUtc);
            }
        }

        public List<Candidate> NewestFirst() =>
            _newest.UnorderedItems
                .Select(item => item.Element)
                .OrderByDescending(c => c.LastWriteUtc)
                .ThenBy(c => c.RelativePath, StringComparer.Ordinal)
                .ToList();
    }

    /// <summary>Mutable state and counters of one scan.</summary>
    private sealed class ScanRun
    {
        private readonly Dictionary<(string Source, string? Version, IngestIssueKind Kind), int> _issues = [];

        public ScanRun(string root, DateTimeOffset startedAt, DateTimeOffset deadline, CancellationToken cancellation)
        {
            Root = root;
            StartedAt = startedAt;
            Deadline = deadline;
            Cancellation = cancellation;
        }

        public string Root { get; }

        public DateTimeOffset StartedAt { get; }

        public DateTimeOffset Deadline { get; }

        public CancellationToken Cancellation { get; }

        public StopReason? Stop { get; set; }

        /// <summary>Directory entries looked at during discovery (drives the periodic deadline check).</summary>
        public int EntriesSeen { get; set; }

        /// <summary>Files written off as unreadable so far (non-transient failures), for the circuit breaker.</summary>
        public int PoisonFailures { get; set; }

        public int FilesScanned { get; set; }

        public int FilesSkipped { get; private set; }

        public int LinesUnparsed { get; set; }

        /// <summary>Counts one skipped file or folder, with an issue of <paramref name="kind"/> when it has one.</summary>
        public void Skip(IngestIssueKind? kind)
        {
            FilesSkipped++;
            if (kind is { } k)
            {
                AddIssue(TranscriptSource, null, k, 1);
            }
        }

        public void AddIssue(string source, string? version, IngestIssueKind kind, int count)
        {
            var key = (source, version, kind);
            _issues[key] = _issues.GetValueOrDefault(key) + count;
        }

        public IReadOnlyList<IngestIssue> Issues() =>
            _issues
                .OrderBy(pair => pair.Key.Kind)
                .ThenBy(pair => pair.Key.Version, StringComparer.Ordinal)
                .Select(pair => new IngestIssue(pair.Key.Source, pair.Key.Version, pair.Key.Kind, pair.Value))
                .ToList();
    }

    /// <summary>
    /// Streams the complete lines of <c>[start, end)</c>. A line longer than the byte limit is dropped up to its newline and counted;
    /// bytes after the last newline are not consumed, so a line still being written is read whole by the next scan.
    /// </summary>
    private sealed class BoundedLineReader
    {
        private readonly string _path;
        private readonly long _start;
        private readonly long _end;
        private readonly int _maxLineBytes;
        private readonly MemoryStream _line = new();
        private bool _discarding;

        public BoundedLineReader(string path, long start, long end, int maxLineBytes)
        {
            _path = path;
            _start = start;
            _end = end;
            _maxLineBytes = maxLineBytes;
            NextOffset = start;
        }

        /// <summary>First byte after the last newline consumed (valid once <see cref="ReadLines"/> has been enumerated).</summary>
        public long NextOffset { get; private set; }

        public int TooLongLines { get; private set; }

        public IEnumerable<string> ReadLines()
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);
            stream.Seek(_start, SeekOrigin.Begin);
            var chunk = new byte[ChunkBytes];
            var lines = new List<string>();
            var position = _start;
            while (position < _end)
            {
                var read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, _end - position));
                if (read == 0)
                {
                    yield break;
                }

                lines.Clear();
                Consume(chunk, read, position, lines);
                position += read;
                foreach (var line in lines)
                {
                    yield return line;
                }
            }
        }

        private void Consume(byte[] chunk, int count, long chunkStart, List<string> lines)
        {
            var offset = 0;
            while (offset < count)
            {
                var span = chunk.AsSpan(offset, count - offset);
                var newline = span.IndexOf((byte)'\n');
                var segment = newline < 0 ? span.Length : newline;
                if (!_discarding)
                {
                    if (_line.Length + segment > _maxLineBytes)
                    {
                        _discarding = true;
                        _line.SetLength(0);
                    }
                    else
                    {
                        _line.Write(span[..segment]);
                    }
                }

                if (newline < 0)
                {
                    return;
                }

                offset += newline + 1;
                NextOffset = chunkStart + offset;
                if (_discarding)
                {
                    TooLongLines++;
                    _discarding = false;
                }
                else if (_line.Length > 0)
                {
                    lines.Add(Utf8.GetString(_line.GetBuffer(), 0, (int)_line.Length));
                }

                _line.SetLength(0);
            }
        }
    }
}
