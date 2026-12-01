using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Pure mapping from host DTOs to the tray view state (no I/O, fully unit-testable).</summary>
public static class TrayStateMapper
{
    private static readonly HashSet<string> KnownPresence = new(StringComparer.Ordinal)
    {
        "work", "focus", "silent", "private", PresenceModes.Emergency,
    };

    public static TrayViewState Unreachable() =>
        new(TrayHealth.Unreachable, null, null, TrayViewState.UnknownModel, "Ryzhuk Assistant - non raggiungibile");

    public static TrayViewState TokenUnavailable() =>
        new(TrayHealth.TokenUnavailable, null, null, TrayViewState.UnknownModel, "Ryzhuk Assistant - Token non disponibile");

    public static TrayViewState ListenerNotVerified() =>
        new(TrayHealth.ListenerNotVerified, null, null, TrayViewState.UnknownModel, "Ryzhuk Assistant - listener non verificato");

    public static TrayViewState FromStatus(AssistantStatusDto status, string? presenceFromConfig)
    {
        var autonomy = RyzhukJson.EnumLabel(status.AutonomyMode);
        var emergency = status.AutonomyMode == AutonomyMode.EmergencyStop;

        // Presence comes from /config (which already reports "emergency" while stopped); an emergency autonomy mode wins
        // even if /config could not be read, and an unknown label is dropped rather than shown.
        var presence = emergency
            ? PresenceModes.Emergency
            : presenceFromConfig is not null && KnownPresence.Contains(presenceFromConfig) ? presenceFromConfig : null;

        var health = emergency
            ? TrayHealth.Stopped
            : status.State switch
            {
                AssistantState.Online => TrayHealth.Ok,
                AssistantState.Paused or AssistantState.Starting => TrayHealth.Paused,
                _ => TrayHealth.Stopped,
            };

        var model = TraySanitizer.Clean(status.PrimaryModel, 60);
        if (model.Length == 0)
        {
            model = TrayViewState.UnknownModel;
        }

        var stateText = emergency ? "Stop di emergenza" : health switch
        {
            TrayHealth.Ok => "Attivo",
            TrayHealth.Paused => status.State == AssistantState.Starting ? "In avvio" : "In pausa",
            _ => "Fermo",
        };

        var tooltip = TraySanitizer.Clean(
            $"Ryzhuk Assistant - {stateText} | Modo: {autonomy} | Presenza: {presence ?? "?"} | Modello: {model}",
            TraySanitizer.MaxTooltipLength);

        return new TrayViewState(health, autonomy, presence, model, tooltip);
    }
}
