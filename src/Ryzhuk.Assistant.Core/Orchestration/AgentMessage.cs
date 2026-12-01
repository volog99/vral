using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Core.Orchestration;

/// <summary>
/// TASK-046a (vision V7): one line of the unified agent-message registry. It says who sent what to whom, for which project and
/// activity, with what certainty and what the recipient was allowed to see. Ids, codes and lengths only: never the text of an
/// answer (that lives in the run's artifact) and never a secret (<see cref="Summary"/> is redacted before it gets here).
/// </summary>
/// <param name="Sender">Agent id: <see cref="AgentIds.Assistant"/> or an executor id.</param>
/// <param name="Recipient">Agent id: <see cref="AgentIds.Assistant"/> or an executor id.</param>
/// <param name="Kind">One of <see cref="AgentMessageKinds"/>.</param>
/// <param name="ProjectId">Goal id this work belongs to, or null.</param>
/// <param name="ActivityId">Goal activity id this work belongs to, or null.</param>
/// <param name="Certainty">"alta" | "media" | "bassa" for a result or verdict, null otherwise (see <see cref="AgentCertainty"/>).</param>
/// <param name="Summary">At most <see cref="AgentMessageStore.MaxSummaryChars"/> characters, one line.</param>
/// <param name="Visibility">What the recipient received, as lengths only ("obiettivo 120 car.; contesto 0 car.; ...").</param>
public sealed record AgentMessage(
    string Id,
    DateTimeOffset CreatedAt,
    string Sender,
    string Recipient,
    string Kind,
    string? ProjectId,
    string? ActivityId,
    string CorrelationId,
    string RunId,
    string? Certainty,
    string Summary,
    string Visibility);

public static class AgentIds
{
    public const string Assistant = "assistant";
}

public static class AgentMessageKinds
{
    public const string Request = "request";
    public const string Result = "result";

    /// <summary>The brain's later judgment of a run (<see cref="ExecutionVerdict"/>): the registry is append-only, so a verdict is a new line, never an edit of the result.</summary>
    public const string Verdict = "verdict";
}

/// <summary>How far a result can be trusted, derived from the run status and the brain's verdict only.</summary>
public static class AgentCertainty
{
    public const string Alta = "alta";
    public const string Media = "media";
    public const string Bassa = "bassa";

    /// <summary>Completed+Accepted alta; Completed+Unverified media; Completed+Rejected or Failed bassa; anything else (refused, submitted, waiting for approval) null.</summary>
    public static string? For(ExecutionStatus status, ExecutionVerdict verdict) => (status, verdict) switch
    {
        (ExecutionStatus.Completed, ExecutionVerdict.Accepted) => Alta,
        (ExecutionStatus.Completed, ExecutionVerdict.Unverified) => Media,
        (ExecutionStatus.Completed, ExecutionVerdict.Rejected) => Bassa,
        (ExecutionStatus.Failed, _) => Bassa,
        _ => null,
    };
}

/// <summary>Query of the registry. <see cref="Agent"/> matches the sender or the recipient; <see cref="Limit"/> is clamped to 1..200.</summary>
public sealed record AgentMessageFilter(string? ProjectId = null, string? ActivityId = null, string? Agent = null, string? CorrelationId = null, int Limit = AgentMessageStore.DefaultLimit);
