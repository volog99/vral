namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>What keeps a stream open: the session and its level (<see cref="Session"/>), or a proof or an ephemeral, lockdown or fresh-proof decision (<see cref="Proof"/>, which never looks at the session level).</summary>
public enum StreamBasis
{
    Session,
    Proof,
}

/// <summary>
/// The grant a stream was opened under, fixed when the filter let it through and never changed (the per-stream state of the check loop lives in the loop, not here).
/// <see cref="Epoch"/> and <see cref="DuressEpoch"/> are read before the decision, so a change in between closes the stream at the first round.
/// </summary>
public sealed record StreamGrant(string SessionKey, StreamBasis Basis, int MinLevel, DateTimeOffset Deadline, long Epoch, long DuressEpoch, bool Enforced);
