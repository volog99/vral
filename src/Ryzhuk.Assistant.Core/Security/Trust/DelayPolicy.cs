namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>What a change does to the rules; the wait follows from it (spec section 10). The zero value is the longest wait.</summary>
public enum ChangeKind
{
    RecoveryOnNewPc = 0,
    Tighten = 1,
    DisableZone = 2,
    RevokeDevice = 3,
    Loosen = 4,
    ExtendDuration = 5,
    ToggleFactor = 6,
    AddDevice = 7,
    CreateOrWidenFromOutside = 8,
}

/// <summary>
/// The security waits of spec section 10: tightening, switching a zone off and revoking wait 0; loosening, lengthening a duration,
/// toggling a factor and adding a device wait 24 h (1 h from Casa with L3); creating or widening a mandate or pairing 1 h, 24 h from
/// Sconosciuto; recovery on a new PC 24 h. An unknown kind, rule, place or level waits 24 h (fail closed).
/// </summary>
public static class DelayPolicy
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    public static TimeSpan For(ChangeKind kind, Place place, TrustLevel level) => kind switch
    {
        ChangeKind.Tighten or ChangeKind.DisableZone or ChangeKind.RevokeDevice => TimeSpan.Zero,
        ChangeKind.Loosen or ChangeKind.ExtendDuration or ChangeKind.ToggleFactor or ChangeKind.AddDevice => Loosening(place, level),
        ChangeKind.CreateOrWidenFromOutside => place is Place.Casa or Place.Fuori ? Hour : Day,
        _ => Day,
    };

    /// <summary><see cref="DelayRule.Standard"/> is the loosening row. Compare two rules by this value, never by enum position.</summary>
    public static TimeSpan For(DelayRule rule, Place place, TrustLevel level) => rule switch
    {
        DelayRule.None => TimeSpan.Zero,
        DelayRule.OneHour => Hour,
        DelayRule.Standard => Loosening(place, level),
        _ => Day,
    };

    private static TimeSpan Loosening(Place place, TrustLevel level) => place == Place.Casa && level == TrustLevel.L3 ? Hour : Day;
}
