namespace Ryzhuk.PrivilegedBroker.Recovery;

/// <summary>
/// Durable recovery state of the Broker: consecutive failed starts and the last config text that ran a successful start.
/// Any throw or impossible value (negative count) is read by <see cref="RecoveryController"/> as "unknown" and starts safe mode.
/// </summary>
public interface IBrokerStateStore
{
    int ReadFailedStarts();

    void WriteFailedStarts(int count);

    /// <summary>Last config text that ran a successful Normal start, or null; it is re-validated on every read.</summary>
    string? ReadLastGoodConfig();

    void WriteLastGoodConfig(string configText);
}

public enum BrokerMode
{
    Normal,
    Safe,
}

/// <summary>Outcome of <see cref="RecoveryController.Decide"/>; <see cref="Config"/> is null when no valid config is known.</summary>
public sealed record RecoveryDecision(BrokerMode Mode, PinnedClientConfig? Config, string Reason)
{
    /// <summary>Without a validated config there is no instance the key may go to (fail closed).</summary>
    public bool CanHandOverKey => Config is not null;

    internal string? ConfigText { get; init; }

    /// <summary>Counter read before this start was counted; null when the state store was unreadable.</summary>
    internal int? FailedStartsBefore { get; init; }
}

/// <summary>
/// Chooses the start mode of the Broker (plan 2026-10-27 B6). An invalid pinned config, <see cref="MaxFailedStarts"/>
/// consecutive failed starts, an unreadable state store or a failing audit start <see cref="BrokerMode.Safe"/> with the
/// last good config, where only <c>restore_point.*</c> and <c>repair.*</c> operations are accepted. The start is counted
/// as failed before it runs. <see cref="MarkStartSucceeded"/> after a Normal start resets the counter and promotes the
/// config to last good; after a Safe start it only takes back this start's count, so a crash loop stays in safe mode
/// until a <c>repair.*</c> step clears it. One <see cref="Decide"/> per process start.
/// </summary>
public sealed class RecoveryController(IBrokerStateStore store, IAuditSink audit)
{
    public const int MaxFailedStarts = 3;

    /// <summary>Upper bound of an operation name; longer names are rejected in every mode.</summary>
    public const int MaxOperationNameLength = 128;

    /// <summary>
    /// Operations accepted in safe mode: an entry ending in <c>.*</c> matches a suffix of dot-separated segments, each
    /// non-empty and starting with a letter; any other entry matches exactly.
    /// </summary>
    private static readonly string[] SafeOperations = ["restore_point.*", "repair.*"];

    private readonly Lock _gate = new();
    private RecoveryDecision? _decision;

    /// <summary>Mode of the last decision; Safe until <see cref="Decide"/> has run.</summary>
    public BrokerMode Mode
    {
        get
        {
            lock (_gate)
            {
                return _decision?.Mode ?? BrokerMode.Safe;
            }
        }
    }

    public RecoveryDecision Decide(string? pinnedConfigText)
    {
        var decision = DecideCore(pinnedConfigText);
        lock (_gate)
        {
            _decision = decision;
        }

        return decision;
    }

    /// <summary>
    /// True for a well-formed operation name (lowercase ASCII letters, digits, '_' and '.') that the current mode accepts:
    /// any in Normal, only <c>restore_point.*</c> and <c>repair.*</c> in Safe (and before <see cref="Decide"/>).
    /// </summary>
    public bool IsOperationAllowed(string? name)
    {
        if (!IsWellFormedOperationName(name))
        {
            return false;
        }

        if (Mode == BrokerMode.Normal)
        {
            return true;
        }

        foreach (var entry in SafeOperations)
        {
            if (entry.EndsWith(".*", StringComparison.Ordinal)
                ? name.StartsWith(entry[..^1], StringComparison.Ordinal) && IsSegmentList(name[(entry.Length - 1)..])
                : string.Equals(name, entry, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Records a successful start; false (and an audit record) when there was no decision or the state write failed.</summary>
    public bool MarkStartSucceeded()
    {
        RecoveryDecision? decision;
        lock (_gate)
        {
            decision = _decision;
        }

        if (decision is null)
        {
            return false;
        }

        try
        {
            if (decision.Mode == BrokerMode.Normal && decision.ConfigText is not null)
            {
                store.WriteLastGoodConfig(decision.ConfigText);
                store.WriteFailedStarts(0);
            }
            else if (decision.Mode == BrokerMode.Safe && decision.FailedStartsBefore is { } before)
            {
                store.WriteFailedStarts(before);
            }
        }
#pragma warning disable CA1031 // the store is an external boundary: any failure is reported, never escalated to a crash loop.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            TryAudit("broker.recovery.start", "state_write_failed", ex.GetType().Name);
            return false;
        }

        return TryAudit("broker.recovery.start", "succeeded", decision.Mode.ToString());
    }

    private RecoveryDecision DecideCore(string? pinnedConfigText)
    {
        int failedStarts;
        PinnedClientConfig? lastGood;
        string? lastGoodText;
        try
        {
            failedStarts = store.ReadFailedStarts();
            if (failedStarts < 0)
            {
                return Unreadable("negative_count");
            }

            store.WriteFailedStarts(failedStarts == int.MaxValue ? failedStarts : failedStarts + 1);
            lastGoodText = store.ReadLastGoodConfig();
        }
#pragma warning disable CA1031 // fail closed: any failure to read or update the recovery state starts safe mode.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return Unreadable(ex.GetType().Name);
        }

        lastGood = PinnedClientConfig.Parse(lastGoodText);
        if (lastGoodText is not null && lastGood is null)
        {
            TryAudit("broker.recovery.last_good", "corrupt", "ignored");
            lastGoodText = null;
        }

        var current = PinnedClientConfig.Parse(pinnedConfigText);
        if (current is null)
        {
            return Safe("invalid_config", lastGood, lastGoodText, failedStarts);
        }

        if (failedStarts >= MaxFailedStarts)
        {
            return Safe("repeated_failed_starts", lastGood, lastGoodText, failedStarts);
        }

        var normal = new RecoveryDecision(BrokerMode.Normal, current, "ok") { ConfigText = pinnedConfigText, FailedStartsBefore = failedStarts };
        return TryAudit("broker.recovery.mode", "normal", normal.Reason)
            ? normal
            : new RecoveryDecision(BrokerMode.Safe, null, "audit_failed") { FailedStartsBefore = failedStarts };
    }

    private RecoveryDecision Unreadable(string detail)
    {
        TryAudit("broker.recovery.state", "unreadable", detail);
        return new RecoveryDecision(BrokerMode.Safe, null, "state_unreadable");
    }

    private RecoveryDecision Safe(string reason, PinnedClientConfig? lastGood, string? lastGoodText, int failedStartsBefore)
    {
        TryAudit("broker.recovery.mode", "safe", reason + (lastGood is null ? ";no_last_good" : ";last_good"));
        return new RecoveryDecision(BrokerMode.Safe, lastGood, reason) { ConfigText = lastGoodText, FailedStartsBefore = failedStartsBefore };
    }

    private static bool IsSegmentList(string suffix) =>
        suffix.Split('.').All(segment => segment.Length > 0 && char.IsAsciiLetterLower(segment[0]));

    private bool TryAudit(string action, string outcome, string detail)
    {
        try
        {
            audit.Write(action, outcome, detail);
            return true;
        }
#pragma warning disable CA1031 // a failing audit must not crash the decision; the caller degrades to safe mode where it matters.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private static bool IsWellFormedOperationName([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Length <= MaxOperationNameLength
        && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.');
}
