namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The verifiers of the catalog, one per <see cref="FactorId"/>; a duplicate is a wiring error.</summary>
public sealed class FactorRegistry
{
    private readonly Dictionary<FactorId, IFactorVerifier> _verifiers = [];

    public FactorRegistry(IEnumerable<IFactorVerifier> verifiers)
    {
        ArgumentNullException.ThrowIfNull(verifiers);
        foreach (var verifier in verifiers)
        {
            if (!_verifiers.TryAdd(verifier.Factor, verifier))
            {
                throw new InvalidOperationException($"More than one verifier is registered for factor {verifier.Factor}.");
            }
        }
    }

    /// <summary>The verifier of <paramref name="f"/>, or null when none is registered.</summary>
    public IFactorVerifier? Get(FactorId f) => _verifiers.GetValueOrDefault(f);
}
