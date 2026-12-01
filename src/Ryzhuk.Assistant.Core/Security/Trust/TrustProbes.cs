namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The real engine probe: the engine answers a read of the current session.</summary>
public sealed class EngineTrustProbe(ITrustEngine engine) : ITrustComponentProbe
{
    public TrustComponent Component => TrustComponent.Engine;

    public bool IsAvailable()
    {
        try
        {
            return engine.Current() is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>Stands in for a component a later sub-plan installs (Tpm: sub-plan 2, Vault: sub-plan 4): never available.</summary>
public sealed class NotInstalledProbe(TrustComponent component) : ITrustComponentProbe
{
    public TrustComponent Component => component;

    public bool IsAvailable() => false;
}
