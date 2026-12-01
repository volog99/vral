namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// The assistant's personal profile (task 048): a name, how it addresses the owner, a tone, a collaboration style and a few traits.
/// It shapes the style of the chat answers only and is ALWAYS below the owner's rules: the chat prompt says so, and the profile text
/// is validated so that it cannot carry instructions or markers into the prompt.
/// </summary>
/// <param name="Status"><c>proposed</c> (not used by the chat) or <c>active</c> (the owner accepted or edited it).</param>
/// <param name="UpdatedBy"><c>assistant</c> (can only ever store a proposal) or <c>owner</c>.</param>
public sealed record AssistantProfile(
    string Name,
    string Address,
    string Tone,
    string Style,
    IReadOnlyList<string> Traits,
    string Status,
    DateTimeOffset UpdatedAt,
    string UpdatedBy);

/// <summary>What the owner (or the assistant, as a proposal) submits; status and authorship are decided by the service, never by the caller.</summary>
public sealed record ProfileInput(string? Name, string? Address, string? Tone, string? Style, IReadOnlyList<string?>? Traits);

/// <summary>
/// The two slots of the stored file: <see cref="Active"/> is the only profile the chat ever reads (set by the owner); <see cref="Proposal"/>
/// is what the assistant suggested and waits for the owner (accept moves it to the active slot).
/// </summary>
public sealed record ProfileSlots(AssistantProfile? Active, AssistantProfile? Proposal);

/// <summary>
/// The profile as read. <see cref="Status"/> is <c>active</c> when an active profile exists, <c>proposed</c> when only a proposal does,
/// <c>unavailable</c> when the file is unusable (<see cref="Error"/> carries the fixed code).
/// </summary>
public sealed record ProfileView(AssistantProfile? Active, AssistantProfile? Proposal, string Status, string? Error);

public static class ProfileLimits
{
    public const int MaxName = 40;
    public const int MaxTraits = 5;
    public const int MaxTrait = 60;
}

public static class ProfileStatuses
{
    public const string Proposed = "proposed";
    public const string Active = "active";
    public const string Unavailable = "unavailable";
    public const string None = "none";
}

public static class ProfileActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
}

/// <summary>Fixed error codes (also the HTTP <c>error</c> field); the field codes name the rejected field and never echo its value.</summary>
public static class ProfileCodes
{
    public const string FileInvalid = "profile_file_invalid";
    public const string InvalidName = "invalid_name";
    public const string InvalidAddress = "invalid_address";
    public const string InvalidTone = "invalid_tone";
    public const string InvalidStyle = "invalid_style";
    public const string InvalidTraits = "invalid_traits";
    public const string InvalidStatus = "invalid_status";
    public const string EmergencyStop = "emergency_stop";
    public const string NoProposal = "no_proposal";
    public const string ProposalChanged = "proposal_changed";
    public const string Forbidden = "forbidden";
}

public sealed class ProfileException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
