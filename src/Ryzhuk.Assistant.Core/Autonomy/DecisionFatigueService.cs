using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>FEATS2-B: the one place of the fatigue thresholds.</summary>
public static class DecisionFatigueThresholds
{
    /// <summary>An owner decision faster than this is a quick decision.</summary>
    public static readonly TimeSpan QuickDecision = TimeSpan.FromSeconds(3);

    /// <summary>Consecutive quick approvals that make one streak.</summary>
    public const int StreakLength = 5;

    /// <summary>Only audit rows newer than now minus this count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>Approvals at or above this class are the high-risk ones.</summary>
    public const RiskClass HighRiskMinimum = RiskClass.G3ControlledChange;
}

/// <summary>
/// FEATS2-B: counts only, never an id, a resource or a text. <c>Available</c> is false when the ledger could not be read;
/// <c>Partial</c> is true when the read hit <see cref="DecisionFatigueService.MaxRecords"/> and its oldest record is still inside the window, so older decisions of the window are missing.
/// </summary>
public sealed record DecisionFatigue(
    int Decisions,
    int QuickDecisions,
    int QuickApprovalStreaks,
    int HighRiskApprovals,
    int HighRiskQuickApprovals,
    int? HighRiskQuickSharePercent,
    bool Available,
    bool Partial = false);

/// <summary>
/// FEATS2-B: a read-only fatigue signal over the last 7 days of owner decisions (the decision time of slice A, <see cref="DecisionTiming"/>).
/// It reads a bounded recent window of the audit ledger, writes nothing and never blocks anything; a torn ledger is "not available".
/// </summary>
public sealed class DecisionFatigueService(AuditLedger audit, TimeProvider time)
{
    /// <summary>Most recent ledger records read per computation.</summary>
    public const int MaxRecords = 4096;

    private const int MaxDigits = 11;

    private const string MissionActorPrefix = "assistant:mission:";

    private static readonly DecisionFatigue Unavailable = new(0, 0, 0, 0, 0, null, false);

    private static readonly HashSet<string> HighRiskLabels =
        [.. Enum.GetValues<RiskClass>().Where(r => r >= DecisionFatigueThresholds.HighRiskMinimum).Select(RyzhukJson.EnumLabel)];

    private readonly record struct Decision(DateTimeOffset At, long Seq, bool Approve, bool Quick, bool HighRisk);

    public DecisionFatigue Compute()
    {
        IReadOnlyList<AuditRecord> records;
        try
        {
            records = audit.ReadRecent(MaxRecords);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A torn or unreadable ledger line: fail closed with "not available", never an error and never the exception text.
            return Unavailable;
        }

        var now = time.GetUtcNow();
        var oldest = now - DecisionFatigueThresholds.Window;
        var decisions = new List<Decision>();
        var oldestSeen = DateTimeOffset.MaxValue;
        var unreadableAt = false;
        foreach (var record in records)
        {
            if (DateTimeOffset.TryParse(record.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var seen))
            {
                oldestSeen = seen < oldestSeen ? seen : oldestSeen;
            }
            else
            {
                unreadableAt = true;
            }

            if (TryParse(record, out var decision) && decision.At > oldest && decision.At <= now)
            {
                decisions.Add(decision);
            }
        }

        // "at" is not guaranteed monotonic: the streaks follow time, ties follow the ledger order.
        decisions.Sort(static (a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Seq.CompareTo(b.Seq));
        int streaks = 0, run = 0, highRisk = 0, highRiskQuick = 0;
        foreach (var d in decisions)
        {
            run = d.Approve && d.Quick ? run + 1 : 0;
            streaks += run == DecisionFatigueThresholds.StreakLength ? 1 : 0;
            highRisk += d.HighRisk ? 1 : 0;
            highRiskQuick += d.HighRisk && d.Quick ? 1 : 0;
        }

        return new DecisionFatigue(
            decisions.Count,
            decisions.Count(static d => d.Quick),
            streaks,
            highRisk,
            highRiskQuick,
            highRisk == 0 ? null : highRiskQuick * 100 / highRisk,
            Available: true,
            Partial: records.Count >= MaxRecords && (unreadableAt || oldestSeen > oldest));
    }

    private static bool TryParse(AuditRecord record, out Decision decision)
    {
        decision = default;
        var (accepted, approve, mission) = record switch
        {
            { Action: "approval_approve", Outcome: "approved", Actor: "owner" } => (true, true, false),
            { Action: "approval_deny", Outcome: "denied", Actor: "owner" } => (true, false, false),
            { Action: "mission.approve", Outcome: "allow" } when IsMissionActor(record.Actor) => (true, true, true),
            { Action: "mission.reject", Outcome: "allow" } when IsMissionActor(record.Actor) => (true, false, true),
            _ => (false, false, false),
        };
        if (!accepted
            || !TryReadMs(record.Detail, mission, out var ms)
            || !DateTimeOffset.TryParse(record.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            return false;
        }

        // Only an approval_approve carries the approval's risk class; an unknown or empty label is not high risk.
        var highRisk = record.Action == "approval_approve" && HighRiskLabels.Contains(record.RiskClass);
        decision = new Decision(at, record.Seq, approve, ms < (long)DecisionFatigueThresholds.QuickDecision.TotalMilliseconds, highRisk);
        return true;
    }

    private static bool IsMissionActor(string actor) =>
        actor.StartsWith(MissionActorPrefix, StringComparison.Ordinal) && AutonomyHistoryService.IsMissionId(actor[MissionActorPrefix.Length..]);

    /// <summary>
    /// Approvals: the time is read ONLY from the second token, and only when the first one is a server-shaped id (<c>id=appr-</c> and 32 lowercase hex digits);
    /// whatever follows (the resource) is never looked at. Missions: the whole detail is exactly one time token.
    /// </summary>
    private static bool TryReadMs(string detail, bool mission, out long ms)
    {
        ms = 0;
        var text = detail.AsSpan();
        if (mission)
        {
            return TryReadToken(text, out ms);
        }

        const string IdPrefix = "id=appr-";
        const int IdLength = 8 + 32;
        if (text.Length <= IdLength || text[IdLength] != ' ' || !text.StartsWith(IdPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in text[IdPrefix.Length..IdLength])
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        var rest = text[(IdLength + 1)..];
        var end = rest.IndexOf(' ');
        return TryReadToken(end < 0 ? rest : rest[..end], out ms);
    }

    /// <summary>Exactly <c>decide_ms=&lt;1-11 ASCII digits&gt;</c> within <see cref="DecisionTiming.MaxMs"/>.</summary>
    private static bool TryReadToken(ReadOnlySpan<char> token, out long ms)
    {
        ms = 0;
        const string Prefix = DecisionTiming.Token + "=";
        if (!token.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var digits = token[Prefix.Length..];
        return digits.Length is >= 1 and <= MaxDigits
            && digits.IndexOfAnyExceptInRange('0', '9') < 0
            && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out ms)
            && ms <= DecisionTiming.MaxMs;
    }
}
