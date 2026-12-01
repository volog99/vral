using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class RunStates
{
    public const string Proposed = "proposed";
    public const string AwaitingPlan = "awaiting_plan";
    public const string Active = "active";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";

    public static IReadOnlyList<string> All { get; } = [Proposed, AwaitingPlan, Active, Paused, Completed, Cancelled, Failed];

    public static bool IsTerminal(string? state) => state is Completed or Cancelled or Failed;
}

public static class NodeStates
{
    public const string Proposed = "proposed";
    public const string Ready = "ready";
    public const string Running = "running";
    public const string ToVerify = "to_verify";
    public const string Verifying = "verifying";
    public const string Verified = "verified";
    public const string NeedsFix = "needs_fix";
    public const string Integrated = "integrated";
    public const string Closed = "closed";
    public const string AwaitingOwner = "awaiting_owner";
    public const string AwaitingCredential = "awaiting_credential";
    public const string Rejected = "rejected";
    public const string Failed = "failed";
    public const string Parked = "parked";
    public const string Cancelled = "cancelled";
    public const string Stalled = "stalled";
    public const string UnknownState = "unknown_state";

    public static IReadOnlyList<string> All { get; } =
    [
        Proposed, Ready, Running, ToVerify, Verifying, Verified, NeedsFix, Integrated, Closed,
        AwaitingOwner, AwaitingCredential, Rejected, Failed, Parked, Cancelled, Stalled, UnknownState,
    ];

    public static bool IsTerminal(string? state) => state is Closed or Rejected or Failed or Cancelled;
}

public static class NodeKinds
{
    public const string Research = "research";
    public const string Writing = "writing";
    public const string Code = "code";
    public const string Verify = "verify";
    public const string Fix = "fix";
    public const string Integrate = "integrate";

    public static IReadOnlyList<string> All { get; } = [Research, Writing, Code, Verify, Fix, Integrate];
}

public static class NodeRisks
{
    public const string Low = "low";
    public const string Medium = "medium";
    public const string High = "high";
    public const string Security = "security";

    public static IReadOnlyList<string> All { get; } = [Low, Medium, High, Security];
}

public static partial class CoordinatorIds
{
    [GeneratedRegex("^r-[0-9a-f]{16}$", RegexOptions.CultureInvariant)]
    private static partial Regex RunIdPattern();

    [GeneratedRegex("^n-[0-9a-f]{16}$", RegexOptions.CultureInvariant)]
    private static partial Regex NodeIdPattern();

    public static string NewRunId() => "r-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>Stable node id: first 16 hex characters of SHA-256 over <c>runId|activityId</c>.</summary>
    public static string NodeId(string runId, string activityId) =>
        "n-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(runId + "|" + activityId)))[..16];

    // The pattern's $ also matches before a trailing newline, so the length is checked first.
    public static bool IsRunId(string? id) => id is { Length: 18 } && RunIdPattern().IsMatch(id);

    public static bool IsNodeId(string? id) => id is { Length: 18 } && NodeIdPattern().IsMatch(id);
}

public sealed record CoordinatorRun(string Id, string GoalId, string State, string Classification, int PlanVersion, long SpentCents, long ReservedCents, DateTimeOffset CreatedAt);

public sealed record CoordinatorNode(string Id, string RunId, string ActivityId, string Kind, IReadOnlyList<string> DependsOn, string Area, string Risk, string State, int Attempt, int FixRound, string? IdemKey);

/// <summary>COORD11B: one slot row that holds an open reservation, as read by a sweep: the run, the node, the run state and the row as it was (cents and lease text).</summary>
public sealed record OpenReservation(string RunId, string NodeId, string RunState, long ReservedCents, string ExpiresAt);

public sealed record CoordinatorNodeInput(string ActivityId, string Kind, IReadOnlyList<string> DependsOnActivityIds, string Area, string Risk);
