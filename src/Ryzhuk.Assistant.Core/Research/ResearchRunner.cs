using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Runs research requests one at a time (TASK-045b slice 1): <c>plan</c> (the owner's URLs or a search provider's answer),
/// <c>fetch</c> (every page through <see cref="IWebFetcher"/>, sequentially), <c>extract</c> (text from the quarantined bodies),
/// <c>report</c>, then a terminal state. No model reads a page here; the report is built deterministically.
/// <list type="bullet">
/// <item>Fail closed: <see cref="Start"/> refuses unless <c>research.web</c> is allowed right now, the fetcher re-checks per fetch,
/// and the emergency stop is checked at every phase boundary and between pages.</item>
/// <item>Telemetry is metadata only: events and audit entries carry run and source ids, domains, reason codes and counts, never the
/// question, a URL path or query, or page text.</item>
/// <item>A terminal state is final; a queued run can be cancelled without waiting for the run in front of it.</item>
/// </list>
/// </summary>
public sealed class ResearchRunner
{
    /// <summary>Provider name recorded when the owner listed the pages.</summary>
    public const string OwnerUrlsProvider = "owner_urls";

    private const string AuditStarted = "research.run.started";
    private const string AuditFinished = "research.run.finished";
    private const int MaxTitleChars = 300;

    private readonly ResearchStore _store;
    private readonly IWebFetcher _fetcher;
    private readonly IContentExtractor _extractor;
    private readonly ISearchProvider _provider;
    private readonly AssistantEventBus _events;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly ResearchOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<ResearchRunner> _logger;
    private readonly Channel<QueueItem> _queue = Channel.CreateUnbounded<QueueItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _gate = new();
    private readonly Dictionary<string, ActiveRun> _active = [];

    // AUDITFIX2: the full address (query and fragment included) lives here, in memory, for the fetch only; the store keeps scheme, host and path.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<Uri>> _fetchUrls = new(StringComparer.Ordinal);
    private bool _recovered;

    public ResearchRunner(
        ResearchStore store,
        IWebFetcher fetcher,
        IContentExtractor extractor,
        ISearchProvider provider,
        AssistantEventBus events,
        AuditLedger audit,
        CapabilityEmergencyStop emergencyStop,
        ResearchOptions options,
        TimeProvider? time = null,
        ILogger<ResearchRunner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fetcher);
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(emergencyStop);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _store = store;
        _fetcher = fetcher;
        _extractor = extractor;
        _provider = provider;
        _events = events;
        _audit = audit;
        _emergencyStop = emergencyStop;
        _options = options;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ResearchRunner>.Instance;
    }

    private sealed record QueueItem(string RunId, string Actor);

    private sealed class ActiveRun(string actor, CancellationTokenSource cancellation)
    {
        public string Actor { get; } = actor;

        public CancellationTokenSource Cancellation { get; } = cancellation;

        /// <summary>Set by the worker under the gate when it takes the run; a run that has not started can be cancelled on the spot.</summary>
        public bool Started { get; set; }
    }

    /// <summary>The run was made final by someone else (a restart recovery, an operator): the worker stops touching it.</summary>
    private sealed class RunSupersededException() : Exception("The run is already final.");

    /// <summary>A run ends as <c>failed</c> with a stable error code.</summary>
    private sealed class RunFailedException(string code) : Exception(code)
    {
        public string Code { get; } = code;
    }

    public ResearchRun? Get(string id) => _store.Get(id);

    public IReadOnlyList<ResearchSource> ListSources(string id) => _store.ListSources(id);

    /// <summary>The report of a completed run, or null when the run is unknown or did not complete.</summary>
    public ResearchReport? GetReport(string id)
    {
        var json = _store.GetReportJson(id);
        return json is null ? null : JsonSerializer.Deserialize<ResearchReport>(json, RyzhukJson.Options);
    }

    /// <summary>
    /// Marks the runs a previous process left unfinished as failed/<c>interrupted</c>. Happens once per process, and always before the
    /// first run is accepted (<see cref="Start"/> calls it too), so recovery can never fail a run this process already took on.
    /// </summary>
    public int RecoverInterruptedRuns()
    {
        lock (_gate)
        {
            if (_recovered)
                return 0;

            var count = _store.MarkInterruptedOnStartup(Now());
            _recovered = true;
            return count;
        }
    }

    /// <summary>
    /// Validates and stores a request and queues it. Throws <see cref="ResearchRequestException"/> (a stable code, no run created) when
    /// the question or a URL is invalid, no page source exists, the capability is off or the queue is full.
    /// </summary>
    public ResearchRun Start(ResearchRequest request, string actor)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        var question = ValidateQuestion(request.Question);
        var urls = ValidateUrls(request.Urls ?? []);
        if (urls.Count == 0 && !_provider.IsConfigured)
        {
            throw new ResearchRequestException(
                ResearchRequestErrors.SearchProviderNotConfigured,
                "Fornitore di ricerca non configurato: indica gli URL da leggere.");
        }

        // The same decision the fetcher takes per fetch (policy, approval of this actor, emergency stop); a refusal here creates nothing.
        if (_emergencyStop.IsActive || !_fetcher.IsResearchAllowed(actor))
            throw new ResearchRequestException(ResearchRequestErrors.CapabilityDisabled, "Web research is not enabled.");

        var now = Now();
        var run = new ResearchRun
        {
            Id = "res_" + Guid.NewGuid().ToString("N"),
            Question = question,
            Status = ResearchStatus.Queued,
            Phase = ResearchPhase.Plan,
            Provider = urls.Count > 0 ? OwnerUrlsProvider : _provider.Name,
            CreatedAt = now,
            UpdatedAt = now,
        };

        ActiveRun active;
        lock (_gate)
        {
            if (_active.Count >= _options.MaxActiveRuns)
                throw new ResearchRequestException(ResearchRequestErrors.QueueFull, "Too many research runs are queued.");

            RecoverInterruptedRuns();
            _store.Create(run);
            try
            {
                AddSources(run.Id, urls);
                _audit.Write(actor, AuditStarted, "started", capability: CapabilityIds.ResearchWeb, detail: $"sources={urls.Count} provider={run.Provider}");
            }
            catch
            {
                // Fail closed: a run whose start could not be recorded must never execute.
                _store.UpdateState(run.Id, ResearchStatus.Failed, ResearchPhase.Plan, ResearchErrors.InternalError, Now());
                throw;
            }

            active = new ActiveRun(actor, new CancellationTokenSource());
            _active[run.Id] = active;
        }

        _queue.Writer.TryWrite(new QueueItem(run.Id, actor));
        return run;
    }

    /// <summary>
    /// Cancels a queued or running run. Returns false for an unknown or already finished run and when a cancel is already under way.
    /// A queued run finishes immediately; a running one stops at the next cancellation point (a blocked fetch is interrupted).
    /// </summary>
    public bool RequestCancel(string id)
    {
        ActiveRun? active;
        var notStarted = false;
        lock (_gate)
        {
            if (!_active.TryGetValue(id, out active))
                return false;
            if (!active.Started)
            {
                _active.Remove(id);
                notStarted = true;
            }
        }

        if (notStarted)
        {
            Finish(id, active.Actor, ResearchStatus.Cancelled, null);
            active.Cancellation.Dispose();
            return true;
        }

        try
        {
            if (active.Cancellation.IsCancellationRequested)
                return false;
            active.Cancellation.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false; // the run finished between the lookup and the cancel
        }
    }

    /// <summary>Takes queued runs one at a time until <paramref name="stoppingToken"/> is cancelled.</summary>
    public async Task RunQueueAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                var active = TryTake(item.RunId);
                if (active is null)
                    continue; // cancelled while queued

                try
                {
                    await ProcessAsync(item, active, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Defence in depth: ProcessAsync settles its own failures; never let one run stop the queue.
                }
                finally
                {
                    lock (_gate)
                    {
                        _active.Remove(item.RunId);
                    }

                    active.Cancellation.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown: an unfinished run stays as it is and is marked interrupted by the next start.
        }
    }

    private ActiveRun? TryTake(string runId)
    {
        lock (_gate)
        {
            if (!_active.TryGetValue(runId, out var active) || active.Started)
                return null;
            active.Started = true;
            return active;
        }
    }

    private async Task ProcessAsync(QueueItem item, ActiveRun active, CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(active.Cancellation.Token, stoppingToken);
        try
        {
            await RunPhasesAsync(item, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown, not a decision about this run: see RunQueueAsync.
            throw;
        }
        catch (OperationCanceledException) when (active.Cancellation.IsCancellationRequested)
        {
            Finish(item.RunId, item.Actor, ResearchStatus.Cancelled, null);
        }
        catch (RunSupersededException)
        {
            // Already final and announced by whoever ended it: no further fetch, event or state change from this worker.
        }
        catch (RunFailedException ex)
        {
            Finish(item.RunId, item.Actor, ResearchStatus.Failed, ex.Code);
        }
        catch (Exception)
        {
            // No exception text is kept: it could carry a path or URL.
            Finish(item.RunId, item.Actor, ResearchStatus.Failed, ResearchErrors.InternalError);
        }
        finally
        {
            _fetchUrls.TryRemove(item.RunId, out _);
        }
    }

    private async Task RunPhasesAsync(QueueItem item, CancellationToken ct)
    {
        var runId = item.RunId;
        var run = _store.Get(runId) ?? throw new RunFailedException(ResearchErrors.InternalError);

        EnterPhase(runId, ResearchPhase.Plan, ct);
        var sources = _store.ListSources(runId);
        if (sources.Count == 0)
            sources = await PlanWithProviderAsync(run, item.Actor, ct).ConfigureAwait(false);

        EnterPhase(runId, ResearchPhase.Fetch, ct);
        var quarantinePaths = new Dictionary<string, string>();
        foreach (var source in sources)
        {
            CheckBoundary(ct);
            EnsureNotFinal(runId);
            await FetchOneAsync(source, item.Actor, quarantinePaths, ct).ConfigureAwait(false);
        }

        EnterPhase(runId, ResearchPhase.Extract, ct);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in _store.ListSources(runId).Where(s => s.Status == ResearchSourceStatus.Fetched))
        {
            CheckBoundary(ct);
            EnsureNotFinal(runId);
            ExtractOne(source, quarantinePaths[source.Id], seen);
        }

        EnterPhase(runId, ResearchPhase.Report, ct);
        var finalSources = _store.ListSources(runId);
        var report = new ResearchReport
        {
            RunId = runId,
            Question = run.Question,
            Sources = finalSources.Select(ToReportSource).ToArray(),
            Counts = ResearchCounts.Of(finalSources),
            GeneratedAt = Now(),
        };
        _store.SetReport(runId, JsonSerializer.Serialize(report, RyzhukJson.Options));

        CheckBoundary(ct);
        var completedAt = Now();
        if (_store.UpdateState(runId, ResearchStatus.Completed, ResearchPhase.Done, null, completedAt))
        {
            RecordOpportunity(runId, completedAt);
            Publish("research.phase_changed", runId, new PhaseChangedData(runId, ResearchPhase.Done, ResearchStatus.Completed));
            PublishFinished(runId, item.Actor, ResearchStatus.Completed, null);
        }
    }

    /// <summary>
    /// A completed run waits for the owner's evaluation (the morning summary lists it). Best effort: the run is already final, so a failure here is logged by exception type only and never changes the run or escapes.
    /// </summary>
    private void RecordOpportunity(string runId, string completedAt)
    {
        try
        {
            _store.RecordOpportunity(ResearchOpportunity.From(runId, completedAt, _store.ListSources(runId)));
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Research opportunity not recorded ({ExceptionType})", ex.GetType().Name);
        }
    }

    private async Task<IReadOnlyList<ResearchSource>> PlanWithProviderAsync(ResearchRun run, string actor, CancellationToken ct)
    {
        // The approval was checked at Start; a run queued before the owner switched research.web off must not send the question out.
        if (_emergencyStop.IsActive)
            throw new RunFailedException(ResearchErrors.EmergencyStop);
        if (!_fetcher.IsResearchAllowed(actor))
            throw new RunFailedException(ResearchErrors.CapabilityDisabled);

        IReadOnlyList<Uri> found;
        try
        {
            found = await _provider.SearchAsync(run.Question, _options.MaxSources, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            AuditSearch(actor, run.Question, null, "cancelled");
            throw;
        }
        catch (SearchProviderUnavailableException)
        {
            AuditSearch(actor, run.Question, null, ResearchErrors.SearchProviderUnavailable);
            throw new RunFailedException(ResearchErrors.SearchProviderUnavailable);
        }
        catch (Exception)
        {
            AuditSearch(actor, run.Question, null, ResearchErrors.SearchFailed);
            throw new RunFailedException(ResearchErrors.SearchFailed);
        }

        AuditSearch(actor, run.Question, found.Count, null);

        // A provider answer is untrusted like any URL: anything that would be refused for the owner is skipped.
        var urls = new List<Uri>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in found)
        {
            if (urls.Count >= _options.MaxSources)
                break;
            if (TryNormalizeUrl(candidate.IsAbsoluteUri ? candidate.AbsoluteUri : string.Empty, out var uri) && keys.Add(DedupeKey(uri)))
                urls.Add(uri);
        }

        if (urls.Count == 0)
            throw new RunFailedException(ResearchErrors.NoSources);

        AddSources(run.Id, urls);
        return _store.ListSources(run.Id);
    }

    // One entry per outbound query: provider, length and counts only. The question and the returned addresses never reach the ledger.
    private void AuditSearch(string actor, string question, int? results, string? error)
    {
        var detail = $"provider={_provider.Name} queryChars={question.Length} results={results?.ToString(CultureInfo.InvariantCulture) ?? "0"}"
            + (error is null ? string.Empty : $" error={error}");
        _audit.Write(actor, "research.search", error is null ? "queried" : "failed", error ?? string.Empty, CapabilityIds.ResearchWeb, detail: detail);
    }

    private async Task FetchOneAsync(ResearchSource source, string actor, Dictionary<string, string> quarantinePaths, CancellationToken ct)
    {
        try
        {
            var result = await _fetcher.FetchAsync(FetchUri(source), actor, ct).ConfigureAwait(false);
            quarantinePaths[source.Id] = result.QuarantinePath;
            _store.UpdateSource(source with
            {
                FinalUrl = result.FinalUri.GetLeftPart(UriPartial.Path),
                ContentType = result.ContentType,
                Bytes = result.Bytes,
                Sha256 = result.Sha256,
                Status = ResearchSourceStatus.Fetched,
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (WebFetchRefusedException ex)
        {
            Reject(source, ex.Reason); // the code only: the message is for the fetcher's own audit
        }
        catch (Exception)
        {
            Reject(source, WebFetchReasons.InternalError);
        }
    }

    private void ExtractOne(ResearchSource source, string quarantinePath, HashSet<string> seen)
    {
        if (!seen.Add(source.Sha256!))
        {
            Reject(source, ResearchRejectReasons.Duplicate);
            return;
        }

        try
        {
            var (body, cut) = ReadCapped(quarantinePath);
            using var stream = new MemoryStream(body, writable: false);
            var extracted = _extractor.Extract(stream, source.ContentType ?? string.Empty, _options.MaxExtractChars);
            if (extracted is null)
            {
                Reject(source, ResearchRejectReasons.UnsupportedType);
                return;
            }

            if (extracted.Text.Length == 0)
            {
                Reject(source, ResearchRejectReasons.EmptyText);
                return;
            }

            _store.UpdateSource(source with
            {
                Status = ResearchSourceStatus.Extracted,
                Title = extracted.Title is { Length: > MaxTitleChars } title ? title[..MaxTitleChars] : extracted.Title,
                Excerpt = extracted.Text.Length > _options.ExcerptChars ? extracted.Text[.._options.ExcerptChars] : extracted.Text,
                TextChars = extracted.Text.Length,
                Truncated = extracted.Truncated || cut,
            });
        }
        catch (Exception)
        {
            Reject(source, WebFetchReasons.InternalError);
        }
    }

    /// <summary>Reads at most four bytes per kept character from the quarantined body; the rest of a large file is never loaded.</summary>
    private (byte[] Body, bool Cut) ReadCapped(string path)
    {
        var cap = (long)_options.MaxExtractChars * 4;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        var length = (int)Math.Min(file.Length, cap);
        var buffer = new byte[length];
        file.ReadExactly(buffer);
        return (buffer, file.Length > cap);
    }

    private void Reject(ResearchSource source, string reason)
    {
        var rejected = source with { Status = ResearchSourceStatus.Rejected, RejectReason = reason };
        _store.UpdateSource(rejected);
        Publish("research.source_rejected", source.RunId, new SourceRejectedData(source.RunId, source.Id, source.Domain, reason));
    }

    /// <summary>Ends a run that did not complete: the pages it never finished are rejected, then the state is made final, announced and audited.</summary>
    private void Finish(string runId, string actor, string status, string? error)
    {
        _fetchUrls.TryRemove(runId, out _);
        var run = _store.Get(runId);
        if (run is null || ResearchStatus.IsTerminal(run.Status))
            return;

        var reason = status == ResearchStatus.Cancelled ? ResearchRejectReasons.Cancelled
            : error == ResearchErrors.EmergencyStop ? WebFetchReasons.CapabilityDisabled
            : WebFetchReasons.InternalError;
        foreach (var source in _store.ListSources(runId).Where(s => s.Status is ResearchSourceStatus.Pending or ResearchSourceStatus.Fetched))
            Reject(source, reason);

        if (_store.UpdateState(runId, status, run.Phase, error, Now()))
            PublishFinished(runId, actor, status, error);
    }

    private void PublishFinished(string runId, string actor, string status, string? error)
    {
        var counts = ResearchCounts.Of(_store.ListSources(runId));
        try
        {
            // Written after the state is final: if the ledger fails the run stays consistent and the queue goes on.
            _audit.Write(actor, AuditFinished, status, error ?? string.Empty, CapabilityIds.ResearchWeb,
                detail: $"status={status} requested={counts.Requested} fetched={counts.Fetched} extracted={counts.Extracted} rejected={counts.Rejected}");
        }
        finally
        {
            // The completion event is the signal that everything about the run is on record (state, sources, audit): a reader that
            // wakes on it must find the finished record already written. It is published even when the ledger write throws.
            Publish("research.completed", runId, new CompletedData(runId, status, counts));
        }
    }

    private void EnterPhase(string runId, string phase, CancellationToken ct)
    {
        CheckBoundary(ct);
        // False means the run is already final: a terminal state is never reopened, so stop here without announcing another phase.
        if (!_store.UpdateState(runId, ResearchStatus.Running, phase, null, Now()))
            throw new RunSupersededException();

        Publish("research.phase_changed", runId, new PhaseChangedData(runId, phase, ResearchStatus.Running));
    }

    private void EnsureNotFinal(string runId)
    {
        if (_store.Get(runId) is not { } run || ResearchStatus.IsTerminal(run.Status))
            throw new RunSupersededException();
    }

    private void CheckBoundary(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_emergencyStop.IsActive)
            throw new RunFailedException(ResearchErrors.EmergencyStop);
    }

    private void Publish(string type, string runId, object data)
    {
        var envelope = _events.BuildEnvelope(
            type: type,
            subject: runId,
            data: data,
            actorType: ActorType.Ai,
            actorId: $"assistant:research:{runId}",
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: runId);
        _events.Publish(envelope);
    }

    private string ValidateQuestion(string? question)
    {
        var trimmed = question?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > _options.MaxQuestionChars)
            throw new ResearchRequestException(ResearchRequestErrors.InvalidQuestion, "The question is missing or too long.");
        return trimmed;
    }

    private List<Uri> ValidateUrls(IReadOnlyList<string> urls)
    {
        var accepted = new List<Uri>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in urls)
        {
            // The message never repeats the URL: it may carry credentials or a token.
            if (!TryNormalizeUrl(text, out var uri))
                throw new ResearchRequestException(ResearchRequestErrors.InvalidUrl, "A URL is not an absolute http(s) address without credentials.");
            if (keys.Add(DedupeKey(uri)))
                accepted.Add(uri);
        }

        if (accepted.Count > _options.MaxSources)
            throw new ResearchRequestException(ResearchRequestErrors.TooManySources, "Too many URLs.");
        return accepted;
    }

    private bool TryNormalizeUrl(string? text, out Uri uri)
    {
        uri = null!;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > _options.MaxUrlChars)
            return false;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
            return false;
        if (parsed.Scheme is not ("http" or "https") || parsed.UserInfo.Length > 0 || string.IsNullOrEmpty(parsed.Host))
            return false;
        uri = parsed;
        return true;
    }

    /// <summary>Same page: scheme, host (case-insensitive) and port, exact path and query.</summary>
    private static string DedupeKey(Uri uri) => $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}:{uri.Port}{uri.PathAndQuery}";

    /// <summary>The address to fetch: the full one kept in memory when this process planned the run, else the stored one.</summary>
    private Uri FetchUri(ResearchSource source) =>
        _fetchUrls.TryGetValue(source.RunId, out var urls) && source.Ordinal >= 0 && source.Ordinal < urls.Count
            ? urls[source.Ordinal]
            : new Uri(source.Url);

    private void AddSources(string runId, IReadOnlyList<Uri> urls)
    {
        _fetchUrls[runId] = urls;
        for (var ordinal = 0; ordinal < urls.Count; ordinal++)
        {
            _store.AddSource(new ResearchSource
            {
                Id = "src_" + Guid.NewGuid().ToString("N"),
                RunId = runId,
                Ordinal = ordinal,
                Url = urls[ordinal].OriginalString.Trim(),
                Domain = urls[ordinal].DnsSafeHost.ToLowerInvariant(),
                Status = ResearchSourceStatus.Pending,
            });
        }
    }

    private static ResearchReportSource ToReportSource(ResearchSource source) => new()
    {
        Url = WithoutQuery(source.Url),
        FinalUrl = source.FinalUrl is null ? null : WithoutQuery(source.FinalUrl),
        Sha256 = source.Sha256,
        Status = source.Status,
        RejectReason = source.RejectReason,
        Title = source.Title,
        Excerpt = source.Excerpt,
        TextChars = source.TextChars,
    };

    /// <summary>Scheme, host and path only: a query or fragment may carry a token and has no place in a report.</summary>
    private static string WithoutQuery(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : string.Empty;

    private string Now() => _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private sealed record PhaseChangedData(
        [property: JsonPropertyName("run_id")] string RunId,
        [property: JsonPropertyName("phase")] string Phase,
        [property: JsonPropertyName("status")] string Status);

    private sealed record SourceRejectedData(
        [property: JsonPropertyName("run_id")] string RunId,
        [property: JsonPropertyName("source_id")] string SourceId,
        [property: JsonPropertyName("domain")] string Domain,
        [property: JsonPropertyName("reason")] string Reason);

    private sealed record CompletedData(
        [property: JsonPropertyName("run_id")] string RunId,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("counts")] ResearchCounts Counts);
}

/// <summary>Hosts <see cref="ResearchRunner"/>: marks what a restart left unfinished, then runs queued research one run at a time.</summary>
public sealed class ResearchWorker(ResearchRunner runner) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        runner.RecoverInterruptedRuns();
        return runner.RunQueueAsync(stoppingToken);
    }
}
