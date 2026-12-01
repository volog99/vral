using System.Diagnostics;
using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Outcome of one required check (TASK-009). The wire value of a result's <c>status</c>.</summary>
public static class CodingTaskCheckStatuses
{
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string TimedOut = "timed_out";

    /// <summary>The allowlist no longer offers a sandboxed literal entry for the id (or the clone is not acceptable): nothing ran.</summary>
    public const string Denied = "denied";

    /// <summary>The container runtime is not available: nothing ran, and nothing is ever run on the host instead.</summary>
    public const string Unavailable = "unavailable";

    public const string Cancelled = "cancelled";
}

/// <summary>Failure codes of a check result's <see cref="StructuredFailure"/> (TASK-009).</summary>
public static class CodingTaskCheckFailureCodes
{
    public const string Failed = "check_failed";
    public const string Timeout = "check_timeout";
    public const string Denied = "check_denied";
    public const string Unavailable = "check_unavailable";
}

/// <summary>
/// The stored result of one required check. <c>OutputTail</c> is redacted and at most
/// <see cref="CodingTaskCheckRunner.MaxOutputChars"/> characters, or <see cref="CodingTaskCheckRunner.OutputWithheld"/> when the
/// redaction could not be completed. <c>Failure</c> is set for every status except <c>passed</c> and <c>cancelled</c>.
/// Serialized with <see cref="RyzhukJson.Options"/> (snake_case: <c>check_id</c>, <c>exit_code</c>, <c>duration_ms</c>, ...).
/// </summary>
public sealed record CodingTaskCheckResult(
    string CheckId,
    string Status,
    int? ExitCode,
    long DurationMs,
    string OutputTail,
    StructuredFailure? Failure);

/// <summary>
/// What the check phase produced. <c>SecurityIncident</c> is a hard stop: the run must discard the patch. <c>HardStopFinding</c> is
/// the tripwire finding to record with it (for example <c>path_escape</c>); null means the broker's own incident.
/// </summary>
public sealed record CodingTaskCheckOutcome(IReadOnlyList<CodingTaskCheckResult> Results, bool SecurityIncident, string? HardStopFinding = null);

/// <summary>The owner-review finding a required check that did not pass leaves on the task (promotion is then blocked).</summary>
public static class CodingTaskCheckFindings
{
    private const string Prefix = "check_not_passed:";

    public static string NotPassed(string checkId) => Prefix + checkId;

    public static bool IsFinding(string finding) => finding.StartsWith(Prefix, StringComparison.Ordinal);
}

/// <summary>
/// Runs a task's required checks (TASK-009) against its finished clone. After the agent ran, the clone holds UNTRUSTED code
/// (build scripts, MSBuild targets, tests): nothing in it may ever execute on the host. A check therefore resolves, at run time,
/// to an allowlist entry that is container-sandboxed, literal and network-free (<see cref="RequiredCheckResolver"/>), and goes
/// through the Command Broker like every other command; when the container runtime is unavailable the check is
/// <c>unavailable</c>, never run on the host. The clone is registered as a trusted sandbox root only for the duration of the
/// phase, and only after it is verified to be a real, non-linked directory under the coding-task root.
/// </summary>
public sealed class CodingTaskCheckRunner
{
    public const int DefaultTimeoutSeconds = 600;
    public const int MaxTimeoutSeconds = 3600;
    public const int MaxOutputChars = 4000;
    public const string OutputWithheld = "[output withheld]";

    /// <summary>Entry limit of the <c>.git</c> scan: generous (a clone's objects are many small files), but a bound all the same.</summary>
    public const int DefaultMaxGitScanEntries = 200_000;

    private static readonly TimeSpan DefaultMaxGitScanTime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(30);

    private readonly ICommandBroker _broker;
    private readonly CommandAllowlistProvider _allowlist;
    private readonly CodingTaskPaths _paths;
    private readonly SecretRedactor _redactor;
    private readonly int _maxGitScanEntries;
    private readonly TimeSpan _maxGitScanTime;

    public CodingTaskCheckRunner(
        ICommandBroker broker,
        CommandAllowlistProvider allowlist,
        CodingTaskPaths paths,
        SecretRedactor redactor,
        int maxGitScanEntries = DefaultMaxGitScanEntries,
        TimeSpan? maxGitScanTime = null)
    {
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(allowlist);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxGitScanEntries, 0);

        _broker = broker;
        _allowlist = allowlist;
        _paths = paths;
        _redactor = redactor;
        _maxGitScanEntries = maxGitScanEntries;
        _maxGitScanTime = maxGitScanTime ?? DefaultMaxGitScanTime;
    }

    /// <summary>
    /// Runs every required check of <paramref name="task"/> one after the other, in the order approved. A result is returned for
    /// each id: once <paramref name="stopRequested"/> turns true (or <paramref name="ct"/> is cancelled, which also kills the
    /// running container's process tree) the current and the remaining checks are <c>cancelled</c>; after a broker security
    /// incident the remaining checks are <c>denied</c> and nothing else runs.
    /// </summary>
    public async Task<CodingTaskCheckOutcome> RunAsync(CodingTaskRecord task, string clonePath, Func<bool> stopRequested, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(stopRequested);

        var ids = task.RequiredChecks ?? [];
        var results = new List<CodingTaskCheckResult>(ids.Count);
        if (ids.Count == 0)
        {
            return new CodingTaskCheckOutcome(results, SecurityIncident: false);
        }

        if (!TryAcceptClone(clonePath, out var cloneRoot))
        {
            return new CodingTaskCheckOutcome([.. ids.Select(id => Skipped(id, CodingTaskCheckStatuses.Denied))], SecurityIncident: false);
        }

        // The sandbox mounts .git read-only and the tree scan never enters it: a link or hard link anywhere in it could expose files
        // outside the clone to the container. Any hit (or a .git that cannot be read to the end) is a hard stop before the clone is trusted.
        var gitScan = CloneTreeScanner.ScanGitDirectory(Path.Combine(cloneRoot, ".git"), _maxGitScanEntries, _maxGitScanTime);
        if (gitScan.ErrorCode is not null)
        {
            return new CodingTaskCheckOutcome(
                [.. ids.Select(id => Skipped(id, CodingTaskCheckStatuses.Denied))],
                SecurityIncident: true,
                HardStopFinding: CloneTreeScanErrors.PathEscape);
        }

        _allowlist.RegisterTrustedClone(cloneRoot);
        var incident = false;
        try
        {
            foreach (var id in ids)
            {
                if (incident)
                {
                    results.Add(Skipped(id, CodingTaskCheckStatuses.Denied));
                }
                else if (ct.IsCancellationRequested || stopRequested())
                {
                    results.Add(Skipped(id, CodingTaskCheckStatuses.Cancelled));
                }
                else
                {
                    var (result, securityIncident) = await RunOneAsync(task.RepositoryId, id, cloneRoot, ct).ConfigureAwait(false);
                    results.Add(result);
                    incident = securityIncident;
                }
            }
        }
        finally
        {
            _allowlist.UnregisterTrustedClone(cloneRoot);
            using var releaseCts = new CancellationTokenSource(ReleaseTimeout);
            try
            {
                await _broker.ReleaseAsync(cloneRoot, releaseCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Best effort and never fatal: the results are already gathered, and the sandbox's own cleanup owns whatever is
                // left. Only the exception type is traced (its message could carry paths or output).
                Trace.TraceWarning("Required-check sandbox release failed: {0}", ex.GetType().Name);
            }
        }

        return new CodingTaskCheckOutcome(results, incident);
    }

    private async Task<(CodingTaskCheckResult Result, bool SecurityIncident)> RunOneAsync(string repositoryId, string id, string cloneRoot, CancellationToken ct)
    {
        // The allowlist is read again here: it may have changed since the owner approved the task.
        if (!_allowlist.TryGetRepository(repositoryId, out var repository)
            || RequiredCheckResolver.Resolve(repository, id, out var entry) != RequiredCheckResolution.Resolved
            || entry is null)
        {
            return (Skipped(id, CodingTaskCheckStatuses.Denied), false);
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(entry.TimeoutSeconds ?? DefaultTimeoutSeconds, 1, MaxTimeoutSeconds));
        CommandExecutionResult result;
        try
        {
            result = await _broker.ExecuteAsync(
                new CommandExecutionRequest
                {
                    RepositoryId = repositoryId,
                    WorktreePath = cloneRoot,
                    Program = entry.Program,
                    Arguments = entry.Args,
                    Timeout = timeout,
                    // The broker runs exactly the entry resolved here, not whichever entry first matches the command line.
                    EntryId = entry.Id,
                },
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (Skipped(id, CodingTaskCheckStatuses.Cancelled), false);
        }

        var duration = (long)result.Duration.TotalMilliseconds;
        var output = Output(result);
        if (!result.Allowed)
        {
            return (Build(id, CodingTaskCheckStatuses.Denied, null, duration, output), result.SecurityIncident);
        }

        if (!result.Started)
        {
            return (Build(id, CodingTaskCheckStatuses.Unavailable, null, duration, output), false);
        }

        if (result.Cancelled)
        {
            return (Build(id, CodingTaskCheckStatuses.Cancelled, null, duration, output), false);
        }

        if (result.TimedOut)
        {
            return (Build(id, CodingTaskCheckStatuses.TimedOut, null, duration, output), false);
        }

        return (Build(id, result.ExitCode == 0 ? CodingTaskCheckStatuses.Passed : CodingTaskCheckStatuses.Failed, result.ExitCode, duration, output), false);
    }

    /// <summary>Redacts again (whatever the broker did) and bounds the tail; withholds it when redaction did not finish.</summary>
    private string Output(CommandExecutionResult result)
    {
        if (!result.RedactionComplete)
        {
            return OutputWithheld;
        }

        var redaction = _redactor.RedactChunked(result.OutputTail ?? "");
        if (!redaction.Complete)
        {
            return OutputWithheld;
        }

        var text = redaction.Text;
        return text.Length <= MaxOutputChars ? text : text[^MaxOutputChars..];
    }

    private static CodingTaskCheckResult Skipped(string id, string status) => Build(id, status, null, 0, "");

    private static CodingTaskCheckResult Build(string id, string status, int? exitCode, long durationMs, string output) =>
        new(id, status, exitCode, durationMs, output, FailureFor(id, status, exitCode));

    private static StructuredFailure? FailureFor(string id, string status, int? exitCode)
    {
        var (code, message, retryable) = status switch
        {
            CodingTaskCheckStatuses.Failed => (CodingTaskCheckFailureCodes.Failed, "The required check exited with a non-zero code.", false),
            CodingTaskCheckStatuses.TimedOut => (CodingTaskCheckFailureCodes.Timeout, "The required check exceeded its timeout and was stopped.", false),
            CodingTaskCheckStatuses.Denied => (CodingTaskCheckFailureCodes.Denied, "The required check was not allowed to run: no sandboxed allowlist entry is available for it.", false),
            CodingTaskCheckStatuses.Unavailable => (CodingTaskCheckFailureCodes.Unavailable, "The container runtime was not available; the check did not run.", true),
            _ => ((string?)null, (string?)null, false),
        };
        if (code is null || message is null)
        {
            return null;
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal) { ["check_id"] = id };
        if (exitCode is { } exit)
        {
            details["exit_code"] = exit.ToString(CultureInfo.InvariantCulture);
        }

        return new StructuredFailure { Code = code, Message = message, Retryable = retryable, Details = details };
    }

    /// <summary>
    /// True when <paramref name="clonePath"/> is a real directory strictly under the coding-task root (no link on the way), with a
    /// real <c>.git</c> directory of its own; <paramref name="cloneRoot"/> is then its resolved path.
    /// </summary>
    private bool TryAcceptClone(string clonePath, out string cloneRoot)
    {
        cloneRoot = "";
        if (string.IsNullOrWhiteSpace(clonePath) || !_paths.IsRootLinkFree())
        {
            return false;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(clonePath));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_paths.Root));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, comparison)
            || !Directory.Exists(full)
            || LocalPathGuard.IsReparsePoint(full)
            || !PathScope.TryResolveRealPath(full, out var real)
            || !string.Equals(Path.TrimEndingDirectorySeparator(real), full, comparison))
        {
            return false;
        }

        // A clone whose .git is a gitdir file (or missing) is refused up front. A .git that is itself a link is not refused here:
        // the .git scan reports it as path_escape, a hard stop.
        if (!Directory.Exists(Path.Combine(full, ".git")))
        {
            return false;
        }

        cloneRoot = full;
        return true;
    }
}
