using System.Diagnostics.CodeAnalysis;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>
/// Source of the public keys of trusted peers (TASK-019b). A key is trusted only because pairing put it here, never because an
/// envelope claims it. The verifier asks by fingerprint and then re-derives the fingerprint of the returned key itself.
/// </summary>
public interface IPeerKeyResolver
{
    /// <param name="fingerprint">Normalised (lowercase) <c>sha256:</c> + hex fingerprint claimed by the envelope.</param>
    /// <param name="publicKey">Raw 32-byte Ed25519 public key of the trusted peer.</param>
    bool TryResolve(string fingerprint, [NotNullWhen(true)] out byte[]? publicKey);
}

/// <summary>Default resolver: no peer is trusted until pairing exists, so every inbound 1.2 envelope is refused as <c>envelope_key_unknown</c>.</summary>
public sealed class EmptyPeerKeyResolver : IPeerKeyResolver
{
    public bool TryResolve(string fingerprint, [NotNullWhen(true)] out byte[]? publicKey)
    {
        publicKey = null;
        return false;
    }
}
