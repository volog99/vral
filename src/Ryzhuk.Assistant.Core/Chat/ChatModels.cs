namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>What the owner wants from a message: ask (domanda), command (ordine) or set a goal (obiettivo).</summary>
public enum ChatIntent
{
    Domanda,
    Ordine,
    Obiettivo,
}

public static class ChatIntentNames
{
    public static string ToWire(this ChatIntent intent) => intent switch
    {
        ChatIntent.Ordine => "ordine",
        ChatIntent.Obiettivo => "obiettivo",
        _ => "domanda",
    };

    public static bool TryParse(string? value, out ChatIntent intent)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "domanda":
                intent = ChatIntent.Domanda;
                return true;
            case "ordine":
                intent = ChatIntent.Ordine;
                return true;
            case "obiettivo":
                intent = ChatIntent.Obiettivo;
                return true;
            default:
                intent = ChatIntent.Domanda;
                return false;
        }
    }
}

public static class ProposalStatus
{
    public const string AwaitingOwnerConfirmation = "awaiting_owner_confirmation";
    public const string Confirming = "confirming";
    public const string Confirmed = "confirmed";
}

/// <summary>
/// A stored turn. <see cref="Role"/> is "user" or "assistant". <see cref="Origin"/> and <see cref="Channel"/> (TASK-043b) say who
/// sent a user turn and through which channel; see <see cref="ChatTurnOrigin"/>. Turns stored before they existed have none (NULL).
/// <see cref="IdentityInPrompt"/> (IDENT1C) marks an assistant turn answered by a local model whose prompt held the confidential identity block: such a turn
/// never goes to a cloud model. A turn stored before the column existed reads false: no prompt held an identity block before the column was added.
/// </summary>
public sealed record ChatTurn(
    string Role,
    string Text,
    string? Intent,
    string? MissionId,
    string? JobId,
    string? ProposalId,
    string At,
    string? Origin = null,
    string? Channel = null,
    bool IdentityInPrompt = false);

/// <summary>A plan proposed for a goal, waiting for the owner. <see cref="Delegation"/> ("goalId/activityId", TASK046C) marks a proposal that delegates a goal activity instead of creating a mission.</summary>
public sealed record ChatProposal(
    string Id,
    string ConversationId,
    string Summary,
    IReadOnlyList<string> Steps,
    string Status,
    string? MissionId,
    string CreatedAt,
    string? ConfirmedAt,
    string? RepositoryId = null,
    string? Delegation = null);

/// <summary>Answer of POST /chat. Unset ids are omitted from the JSON.</summary>
public sealed record ChatReply
{
    public required string ConversationId { get; init; }

    public required string Intent { get; init; }

    public required string Reply { get; init; }

    public string? MissionId { get; init; }

    public string? JobId { get; init; }

    public string? ProposalId { get; init; }

    /// <summary>Repository a confirmed proposal will work in (fixed when the proposal is made). Null = not determined yet.</summary>
    public string? Repository { get; init; }

    public IReadOnlyList<string>? Steps { get; init; }

    public string? ApprovalId { get; init; }

    public string? TurnId { get; init; }
}

public enum ChatOutcome
{
    /// <summary>200: the message was handled.</summary>
    Ok,

    /// <summary>403: the policy (safe mode, emergency stop, locked, not the owner) refused the action. Nothing was created.</summary>
    Denied,

    /// <summary>409: the action was allowed but could not be carried out right now.</summary>
    Rejected,

    /// <summary>404: unknown proposal.</summary>
    NotFound,

    /// <summary>422: invalid input.</summary>
    Invalid,

    /// <summary>503: the local model is not available.</summary>
    ModelUnavailable,
}

/// <summary>Outcome plus the body to send; <see cref="Message"/> is always a plain Italian sentence.</summary>
public sealed record ChatResult(ChatOutcome Outcome, ChatReply? Response, string? Message)
{
    public static ChatResult Ok(ChatReply response) => new(ChatOutcome.Ok, response, response.Reply);

    public static ChatResult Fail(ChatOutcome outcome, string message, ChatReply? response = null) => new(outcome, response, message);
}
