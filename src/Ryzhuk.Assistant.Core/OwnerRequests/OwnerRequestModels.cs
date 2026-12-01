namespace Ryzhuk.Assistant.Core.OwnerRequests;

public static class OwnerRequestKinds
{
    public const string HumanAction = "human_action";
    public const string Capital = "capital";
    public const string ToolOrSoftware = "tool_or_software";
    public const string Access = "access";
    public const string Other = "other";

    public static bool IsKnown(string? kind) => kind is HumanAction or Capital or ToolOrSoftware or Access or Other;
}

/// <summary>What stops the work until a human does it. A ticket with a blocker pauses its mission and resumes it when it is resolved.</summary>
public static class OwnerRequestBlockers
{
    public const string Captcha = "captcha";
    public const string Kyc = "kyc";
    public const string TwoFactor = "2fa";
    public const string Signature = "signature";
    public const string Funds = "funds";

    public static bool IsKnown(string? blocker) => blocker is Captcha or Kyc or TwoFactor or Signature or Funds;
}

/// <summary>open -> yes | no | partial | expired | done. Every state but open is final.</summary>
public static class OwnerRequestStatuses
{
    public const string Open = "open";
    public const string Yes = "yes";
    public const string No = "no";
    public const string Partial = "partial";
    public const string Expired = "expired";
    public const string Done = "done";

    public static bool IsKnown(string? status) => status is Open or Yes or No or Partial or Expired or Done;

    /// <summary>The owner did not (fully) give what was asked: the work continues on the fallback at budget zero.</summary>
    public static bool IsFallback(string status) => status is No or Partial or Expired;
}

public static class OwnerRequestAnswers
{
    public static bool IsKnown(string? answer) => answer is OwnerRequestStatuses.Yes or OwnerRequestStatuses.No or OwnerRequestStatuses.Partial;
}

public static class OwnerRequestCodes
{
    public const string InvalidField = "invalid_field";
    public const string InvalidKind = "invalid_kind";
    public const string InvalidAnswer = "invalid_answer";
    public const string InvalidMission = "invalid_mission";
    public const string InvalidState = "invalid_state";
    public const string DuplicateOpen = "duplicate_open";
    public const string NoNewEvidence = "no_new_evidence";
    public const string TooManyOpen = "too_many_open";
    public const string NotFound = "not_found";
}

public sealed class OwnerRequestException(string code, string message) : ArgumentException(message)
{
    public string Code { get; } = code;
}

/// <summary>What the assistant hands in: a request is a question, never a grant. <see cref="Evidence"/> is what is new since an earlier refusal.</summary>
public sealed record OwnerRequestInput(
    string Kind,
    string What,
    string Why,
    IReadOnlyList<string> Steps,
    double CostEur,
    string ExpectedBenefit,
    DateTimeOffset? Deadline,
    string Fallback,
    string? Blocker,
    string? MissionId,
    string? SubjectId,
    string? Evidence);

public sealed record OwnerRequest(
    string Id,
    string Kind,
    string What,
    string Why,
    IReadOnlyList<string> Steps,
    double CostEur,
    string ExpectedBenefit,
    DateTimeOffset? Deadline,
    string Fallback,
    string? Blocker,
    string? MissionId,
    string? SubjectId,
    string? Evidence,
    string Status,
    string? AnswerNote,
    bool BudgetZero,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt,
    bool PausedMission = false);

/// <summary>One append-only row: opened, answered, done or expired.</summary>
public sealed record OwnerRequestEvent(long Id, string RequestId, DateTimeOffset At, string Event, string Status, string Actor);

/// <summary>Pauses and resumes the mission a blocker ticket belongs to (the mission service in production).</summary>
public interface IMissionPauser
{
    bool Exists(string missionId);

    /// <summary>Asks the mission to pause at its next safe point. True only when THIS call changed something (the mission was running or a draft); false when it does not exist or was already paused (by the owner, the emergency stop or a limit).</summary>
    bool Pause(string missionId, string reason);

    /// <summary>True when the mission is paused right now with a blocker ticket's reason (<see cref="OwnerRequestService.PauseReasonPrefix"/>): a mission the owner paused by hand, or one that moved on, is not.</summary>
    bool IsPausedForRequest(string missionId);

    /// <summary>Resumes the mission, or withdraws the ticket's own pending pause. True only when THIS call really did one of them; false when the pause no longer is the ticket's (the owner took it over in the meantime) and nothing changed.</summary>
    Task<bool> ResumeAsync(string missionId, CancellationToken ct);
}

/// <summary>Where a resolved request is remembered (the working memory in production).</summary>
public interface IRequestMemorySink
{
    void RecordDecision(string text, string reason, string source);
}
