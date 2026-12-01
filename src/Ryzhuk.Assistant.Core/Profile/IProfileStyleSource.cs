namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// The identity <c>style</c> layer seen as the assistant profile (IDENT1B3). It lives here so that <c>Core.Profile</c> never references <c>Core.Identity</c>.
/// Implementations throw <see cref="ProfileException"/> with the fixed <see cref="ProfileCodes"/>, never a message that echoes a value.
/// </summary>
public interface IProfileStyleSource
{
    /// <summary>Null means no usable identity style yet (no genesis, or the identity is unavailable): <see cref="ProfileService"/> then shows the legacy file view, read-only.</summary>
    ProfileView? TryGet();

    /// <summary>
    /// The style the chat prompt may use (IDENT1C). False only when the identity store is unavailable (a fault, not an identity state): the caller then keeps the
    /// legacy file view, as <see cref="TryGet"/> does. True with a null <paramref name="profile"/> is final (no genesis yet, nothing verified, no eligible style): no block,
    /// never the legacy file. A profile comes only from verified entries that are neither <c>theory</c>, <c>retired</c> nor untrusted.
    /// </summary>
    bool TryGetPromptProfile(out AssistantProfile? profile);

    /// <summary>Owner: proposal and owner decision in one call. Assistant: an open style proposal, nothing becomes active.</summary>
    AssistantProfile Update(ProfileInput input, string actor);

    /// <summary>Decides the <paramref name="shown"/> proposal (an identity proposal, or the first-run default) when <paramref name="expectedHash"/> still matches it.</summary>
    AssistantProfile Accept(string actor, string? expectedHash, ProfileView shown);
}
