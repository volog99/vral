namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>What the trust subsystem attested about a request (sub-plans 2 and 3). Never taken from a caller, a header or a client body.</summary>
[Flags]
public enum PlaceSignal
{
    None = 0,
    ConsoleSession = 1,
    PcDeviceKeyVerified = 2,
    HomeNetworkMatched = 4,
    PhoneSignatureVerified = 8,
    PhoneIntegrityOk = 16,
    NewDeviceOrNetwork = 32,
}

/// <summary>Spec section 5. Called only by the trust request context; any doubt is <see cref="Place.Sconosciuto"/>.</summary>
public static class PlaceResolver
{
    private const PlaceSignal HomeSignals = PlaceSignal.ConsoleSession | PlaceSignal.PcDeviceKeyVerified | PlaceSignal.HomeNetworkMatched;
    private const PlaceSignal OutsideSignals = PlaceSignal.PhoneSignatureVerified | PlaceSignal.PhoneIntegrityOk;

    public static Place Resolve(PlaceSignal s)
    {
        if ((s & PlaceSignal.NewDeviceOrNetwork) != 0)
        {
            return Place.Sconosciuto;
        }

        if ((s & HomeSignals) == HomeSignals)
        {
            return Place.Casa;
        }

        return (s & OutsideSignals) == OutsideSignals ? Place.Fuori : Place.Sconosciuto;
    }
}
