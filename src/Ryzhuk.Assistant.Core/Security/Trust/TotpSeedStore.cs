namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Where the TOTP seed lives (the vault, §4). A read hands out a fresh copy the caller zeroes after use.</summary>
public interface ITotpSeedStore
{
    bool IsAvailable { get; }

    ValueTask<byte[]?> ReadSeedAsync(CancellationToken ct);

    ValueTask WriteSeedAsync(ReadOnlyMemory<byte> seed, CancellationToken ct);
}

/// <summary>Production default until the vault exists: factor C is <c>Unavailable</c>, never silently open and never backed by a file.</summary>
public sealed class UnavailableTotpSeedStore : ITotpSeedStore
{
    public bool IsAvailable => false;

    public ValueTask<byte[]?> ReadSeedAsync(CancellationToken ct) => ValueTask.FromResult<byte[]?>(null);

    public ValueTask WriteSeedAsync(ReadOnlyMemory<byte> seed, CancellationToken ct) =>
        throw new TrustException("totp_seed_store_unavailable");
}
