using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>One change of the autonomy mode, as listed by <see cref="AutonomyHistoryService"/>. Structured fields only.</summary>
public sealed record AutonomyChange(string At, string Actor, AutonomyMode FromMode, AutonomyMode ToMode, int FromLevel, int ToLevel, string Outcome);

/// <summary>
/// One change of the level 4 limits or one limit hit, as listed by <see cref="AutonomyHistoryService.RecentLimits"/> (044b2). Closed set:
/// <see cref="Kind"/> is <c>limits_change</c> or <c>limit_hit</c>, <see cref="Scope"/> is <c>caps</c> or <c>mission</c>,
/// <see cref="MissionId"/> is a mission id (mission scope only), <see cref="LimitKind"/> the limit that was hit (limit_hit only).
/// </summary>
public sealed record AutonomyLimitEvent(string At, string Kind, string Scope, string? MissionId, string? LimitKind);

/// <summary>The four limits of one mission as the audit records them (SECFIX-USE1); null steps/cycles/deadline mean "not set".</summary>
public sealed record MissionLimitsSnapshot(decimal BudgetEur, string? DeadlineUtc, int? MaxSteps, int? MaxReviewCycles);

/// <summary>
/// TASK-044a: the most recent autonomy-mode changes, read from the audit ledger (read only). The write side is
/// <see cref="Record"/>, called by the places that commit a mode change (<c>AssistantService</c>: the applied config patch, including
/// the approval replay, the denied/pending patch decision, and the resume out of emergency_stop): it writes
/// <see cref="ModeChangeAction"/> with a fixed machine format built from enum labels only, never client text. The reader accepts a
/// line only if the action, the actor, the outcome and both modes are in the closed sets below; anything else is skipped, so
/// neither a reason, a detail blob nor any other free text of the ledger can reach the history.
/// </summary>
public sealed partial class AutonomyHistoryService
{
    public const string ModeChangeAction = "autonomy.mode_change";

    /// <summary>The change was committed (directly, or by the owner's approval).</summary>
    public const string OutcomeApplied = "applied";

    /// <summary>The policy asked for approval: nothing changed yet.</summary>
    public const string OutcomePending = "pending_approval";

    /// <summary>The policy refused the change: nothing changed.</summary>
    public const string OutcomeDenied = "denied";

    /// <summary>The audit action of an owner change of the level 4 limits (global caps or one mission), written by <see cref="RecordCapsChange"/> / <see cref="RecordMissionLimitsChange"/> (044b2).</summary>
    public const string LimitsChangeAction = "autonomy.limits_change";

    public const string KindLimitsChange = "limits_change";
    public const string KindLimitHit = "limit_hit";
    public const string ScopeCaps = "caps";
    public const string ScopeMission = "mission";

    public const int MaxLimit = 100;

    private const string MissionIdPrefix = "mission-";
    private const int MissionIdLength = 20; // "mission-" + 12 hex digits

    // The label set of the engine's limit hit: the four MissionLimitKind labels plus the "caps unavailable" pause (MissionLimitEnforcer).
    private static readonly HashSet<string> LimitKinds = new(StringComparer.Ordinal)
    {
        MissionLimitsEvaluator.KindLabel(MissionLimitKind.Budget),
        MissionLimitsEvaluator.KindLabel(MissionLimitKind.Deadline),
        MissionLimitsEvaluator.KindLabel(MissionLimitKind.Steps),
        MissionLimitsEvaluator.KindLabel(MissionLimitKind.ReviewCycles),
        MissionLimitCodes.Level4LimitsUnavailable,
    };

    private static readonly HashSet<string> Outcomes = new(StringComparer.Ordinal) { OutcomeApplied, OutcomePending, OutcomeDenied };

    // The fixed actor labels of AssistantService.ActorLabel: an unknown actor text is never echoed.
    private static readonly HashSet<string> Actors = new(StringComparer.Ordinal) { "owner", "ryzhuk-assistant", "untrusted_content", "unknown" };

    private readonly AuditLedger _audit;

    public AutonomyHistoryService(AuditLedger audit) => _audit = audit;

    /// <summary>Appends one mode-change record. <paramref name="outcome"/> must be one of the <c>Outcome*</c> constants.</summary>
    public static void Record(AuditLedger audit, string actor, AutonomyMode from, AutonomyMode to, string outcome)
    {
        if (!Outcomes.Contains(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "unknown autonomy change outcome");
        }

        audit.Write(
            actor,
            ModeChangeAction,
            outcome,
            reason: "autonomy mode change",
            autonomyMode: RyzhukJson.EnumLabel(from),
            detail: $"from={RyzhukJson.EnumLabel(from)} to={RyzhukJson.EnumLabel(to)}");
    }

    /// <summary>Appends the record of an owner change of the global caps: <c>kind=caps old=ok|unavailable new=ok</c>, no number and no client text.</summary>
    public static void RecordCapsChange(AuditLedger audit, bool previousAvailable) =>
        audit.Write(
            actor: "owner",
            action: LimitsChangeAction,
            outcome: "allow",
            reason: "level 4 caps change",
            detail: $"kind=caps old={(previousAvailable ? "ok" : "unavailable")} new=ok");

    /// <summary>
    /// Appends the record of an owner change of the global caps with the real values (SECFIX-USE1):
    /// <c>kind=caps old=none|&lt;values&gt; new=&lt;values&gt;</c>, <c>budget:&lt;eur&gt;,hours:&lt;n&gt;,steps:&lt;n&gt;,cycles:&lt;n&gt;</c>.
    /// Only numbers the server holds are written, never client text; <paramref name="previous"/> null (no caps yet) is <c>none</c>.
    /// </summary>
    public static void RecordCapsChange(AuditLedger audit, GlobalMissionCaps? previous, GlobalMissionCaps current)
    {
        ArgumentNullException.ThrowIfNull(current);
        audit.Write(
            actor: "owner",
            action: LimitsChangeAction,
            outcome: "allow",
            reason: "level 4 caps change",
            detail: $"kind=caps old={(previous is null ? NoValue : FormatCaps(previous))} new={FormatCaps(current)}");
    }

    /// <summary>
    /// Appends the record of an owner change of one mission's limits with the real values (SECFIX-USE1):
    /// <c>kind=mission id=&lt;id&gt; old=&lt;values&gt; new=&lt;values&gt;</c>, <c>budget:&lt;eur&gt;,deadline:&lt;O|none&gt;,steps:&lt;n|none&gt;,cycles:&lt;n|none&gt;</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The id is not a mission id as the engine generates them.</exception>
    public static void RecordMissionLimitsChange(AuditLedger audit, string missionId, MissionLimitsSnapshot previous, MissionLimitsSnapshot current)
    {
        if (!IsMissionId(missionId))
        {
            throw new ArgumentException("not a mission id", nameof(missionId));
        }

        audit.Write(
            actor: "owner",
            action: LimitsChangeAction,
            outcome: "allow",
            reason: "level 4 mission limits change",
            detail: $"kind=mission id={missionId} old={FormatMission(previous)} new={FormatMission(current)}");
    }

    private const string NoValue = "none";

    // At most 2 decimals and no trailing zeros ("1000000.0000000000000" -> "1000000"): a stored decimal keeps a scale of up to 28 digits.
    private static string FormatBudget(decimal eur) =>
        Math.Round(eur, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatCaps(GlobalMissionCaps caps) =>
        string.Create(CultureInfo.InvariantCulture, $"budget:{FormatBudget(caps.MaxBudgetEur)},hours:{caps.MaxDurationHours},steps:{caps.MaxSteps},cycles:{caps.MaxReviewCycles}");

    private static string FormatMission(MissionLimitsSnapshot limits)
    {
        // The stored deadline is parsed and re-formatted, so only a timestamp (never stored text) can reach the ledger.
        var deadline = DateTimeOffset.TryParse(limits.DeadlineUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.ToString("O", CultureInfo.InvariantCulture)
            : NoValue;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"budget:{FormatBudget(limits.BudgetEur)},deadline:{deadline},steps:{limits.MaxSteps?.ToString(CultureInfo.InvariantCulture) ?? NoValue},cycles:{limits.MaxReviewCycles?.ToString(CultureInfo.InvariantCulture) ?? NoValue}");
    }

    private static bool IsCapsValue(string part, string prefix, bool allowNone) =>
        part.StartsWith(prefix, StringComparison.Ordinal)
        && ((allowNone && part.AsSpan(prefix.Length).SequenceEqual(NoValue)) || CapsValuesPattern().IsMatch(part.AsSpan(prefix.Length)));

    private static bool IsMissionValue(string part, string prefix) =>
        part.StartsWith(prefix, StringComparison.Ordinal) && MissionValuesPattern().IsMatch(part.AsSpan(prefix.Length));

    [GeneratedRegex(@"^budget:\d{1,9}(\.\d{1,28})?,hours:\d{1,9},steps:\d{1,9},cycles:\d{1,9}$", RegexOptions.CultureInvariant)]
    private static partial Regex CapsValuesPattern();

    [GeneratedRegex(@"^budget:\d{1,9}(\.\d{1,28})?,deadline:(none|[0-9T:.+\-Z]{1,40}),steps:(none|\d{1,9}),cycles:(none|\d{1,9})$", RegexOptions.CultureInvariant)]
    private static partial Regex MissionValuesPattern();

    /// <summary>Appends the record of an owner change of one mission's limits: <c>kind=mission id=&lt;mission id&gt;</c> (the legacy line without values, still accepted by the history).</summary>
    /// <exception cref="ArgumentException">The id is not a mission id as the engine generates them.</exception>
    public static void RecordMissionLimitsChange(AuditLedger audit, string missionId)
    {
        if (!IsMissionId(missionId))
        {
            throw new ArgumentException("not a mission id", nameof(missionId));
        }

        audit.Write(
            actor: "owner",
            action: LimitsChangeAction,
            outcome: "allow",
            reason: "level 4 mission limits change",
            detail: $"kind=mission id={missionId}");
    }

    /// <summary>True for <c>mission-</c> followed by 12 lowercase hex digits: the only form <c>MissionService</c> generates.</summary>
    public static bool IsMissionId(string? value) =>
        value is { Length: MissionIdLength }
        && value.StartsWith(MissionIdPrefix, StringComparison.Ordinal)
        && value.AsSpan(MissionIdPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>The newest <paramref name="limit"/> changes (clamped to 1..<see cref="MaxLimit"/>), newest first.</summary>
    public IReadOnlyList<AutonomyChange> Recent(int limit) => Collect<AutonomyChange>(limit, TryParse);

    /// <summary>
    /// The newest <paramref name="limit"/> limits changes and limit hits (clamped to 1..<see cref="MaxLimit"/>), newest first. A line is
    /// accepted only in the exact formats written by <see cref="RecordCapsChange"/>, <see cref="RecordMissionLimitsChange"/> and
    /// <c>MissionLimitEnforcer</c>; anything else is skipped, so no free text of the ledger can reach the list.
    /// </summary>
    public IReadOnlyList<AutonomyLimitEvent> RecentLimits(int limit) => Collect<AutonomyLimitEvent>(limit, TryParseLimitEvent);

    private delegate bool Parser<T>(AuditRecord record, out T value);

    /// <summary>First window of ledger records read for a history query; each retry multiplies it by <see cref="WindowGrowth"/> (QUALFIX1-S7, audit R11).</summary>
    internal const int InitialWindow = 512;

    private const int WindowGrowth = 4;

    private List<T> Collect<T>(int limit, Parser<T> parse)
    {
        var take = Math.Clamp(limit, 1, MaxLimit);
        // Newest-first scan over a bounded recent window. The window grows only while it holds fewer than `take` matches and is not the whole
        // ledger (a short read means the file start was reached), so the answer equals the old full scan and the common case reads a few hundred
        // records instead of the whole file. A corrupt line older than the window is no longer seen; inside the window it still fails closed.
        for (var window = InitialWindow; ; window = checked(window * WindowGrowth))
        {
            var found = new List<T>(take);
            IReadOnlyList<AuditRecord> records;
            try
            {
                records = _audit.ReadRecent(window);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // A torn or unreadable ledger line: fail closed with an empty history, never an error and never the exception text.
                return [];
            }

            for (var i = records.Count - 1; i >= 0 && found.Count < take; i--)
            {
                if (parse(records[i], out var value))
                {
                    found.Add(value);
                }
            }

            if (found.Count >= take || records.Count < window)
            {
                return found;
            }
        }
    }

    private static bool TryParseLimitEvent(AuditRecord record, out AutonomyLimitEvent limitEvent)
    {
        limitEvent = null!;
        var parts = record.Detail.Split(' ');
        if (string.Equals(record.Action, LimitsChangeAction, StringComparison.Ordinal))
        {
            if (!string.Equals(record.Actor, "owner", StringComparison.Ordinal) || !string.Equals(record.Outcome, "allow", StringComparison.Ordinal))
            {
                return false;
            }

            // Exactly "kind=caps old=ok|unavailable new=ok" or "kind=mission id=<mission id>".
            if (parts is ["kind=caps", "old=ok" or "old=unavailable", "new=ok"]
                || (parts is ["kind=caps", var oldCaps, var newCaps] && IsCapsValue(oldCaps, "old=", allowNone: true) && IsCapsValue(newCaps, "new=", allowNone: false)))
            {
                limitEvent = new AutonomyLimitEvent(record.At, KindLimitsChange, ScopeCaps, null, null);
                return true;
            }

            if (parts.Length is 2 or 4 && parts[0] == "kind=mission" && parts[1].StartsWith("id=", StringComparison.Ordinal) && IsMissionId(parts[1][3..])
                && (parts.Length == 2 || (IsMissionValue(parts[2], "old=") && IsMissionValue(parts[3], "new="))))
            {
                var idPart = parts[1];
                limitEvent = new AutonomyLimitEvent(record.At, KindLimitsChange, ScopeMission, idPart[3..], null);
                return true;
            }

            return false;
        }

        // Exactly "kind=<closed label> mission=<mission id>", written by the engine as actor "assistant:mission:<same id>", outcome deny.
        if (string.Equals(record.Action, MissionLimitCodes.LimitHitAuditAction, StringComparison.Ordinal)
            && string.Equals(record.Outcome, "deny", StringComparison.Ordinal)
            && parts is [var kindPart, var missionPart]
            && kindPart.StartsWith("kind=", StringComparison.Ordinal) && LimitKinds.Contains(kindPart[5..])
            && missionPart.StartsWith("mission=", StringComparison.Ordinal) && IsMissionId(missionPart[8..])
            && string.Equals(record.Actor, "assistant:mission:" + missionPart[8..], StringComparison.Ordinal))
        {
            limitEvent = new AutonomyLimitEvent(record.At, KindLimitHit, ScopeMission, missionPart[8..], kindPart[5..]);
            return true;
        }

        return false;
    }

    private static bool TryParse(AuditRecord record, out AutonomyChange change)
    {
        change = null!;
        if (!string.Equals(record.Action, ModeChangeAction, StringComparison.Ordinal)
            || !Outcomes.Contains(record.Outcome)
            || !Actors.Contains(record.Actor))
        {
            return false;
        }

        // Exactly "from=<label> to=<label>": any extra token, missing part or unknown label drops the line.
        var parts = record.Detail.Split(' ');
        if (parts.Length != 2
            || !TryReadMode(parts[0], "from=", out var from)
            || !TryReadMode(parts[1], "to=", out var to))
        {
            return false;
        }

        change = new AutonomyChange(record.At, record.Actor, from, to, AutonomyLevels.ForMode(from).Number, AutonomyLevels.ForMode(to).Number, record.Outcome);
        return true;
    }

    private static bool TryReadMode(string part, string prefix, out AutonomyMode mode)
    {
        mode = default;
        if (!part.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var label = part[prefix.Length..];
        foreach (var candidate in Enum.GetValues<AutonomyMode>())
        {
            if (string.Equals(RyzhukJson.EnumLabel(candidate), label, StringComparison.Ordinal))
            {
                mode = candidate;
                return true;
            }
        }

        return false;
    }
}
