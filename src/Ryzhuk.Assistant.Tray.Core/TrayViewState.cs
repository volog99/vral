namespace Ryzhuk.Assistant.Tray;

/// <summary>What the tray icon can say about the host. Wire labels (<see cref="TrayHealthLabels.Label"/>) are stable.</summary>
public enum TrayHealth
{
    /// <summary>Host reachable and online.</summary>
    Ok,

    /// <summary>Host reachable but not running work: offline, error, or emergency_stop.</summary>
    Stopped,

    /// <summary>Host reachable, paused or still starting.</summary>
    Paused,

    /// <summary>Host not reachable on loopback (not started, wrong port, bad response).</summary>
    Unreachable,

    /// <summary>The owner token cannot be read (missing/unreadable) or the host refused it.</summary>
    TokenUnavailable,

    /// <summary>Something listens on the loopback port but it is not verified as our host: no request (and no token) was sent.</summary>
    ListenerNotVerified,
}

public static class TrayHealthLabels
{
    public static string Label(TrayHealth health) => health switch
    {
        TrayHealth.Ok => "ok",
        TrayHealth.Stopped => "stopped",
        TrayHealth.Paused => "paused",
        TrayHealth.Unreachable => "unreachable",
        TrayHealth.TokenUnavailable => "token_unavailable",
        TrayHealth.ListenerNotVerified => "listener_not_verified",
        _ => "unreachable",
    };
}

/// <summary>Immutable snapshot rendered by the shell. Every string is already sanitized.</summary>
/// <param name="Health">Icon state.</param>
/// <param name="AutonomyMode">Autonomy mode label (snake_case) or null when unknown.</param>
/// <param name="PresenceMode">work|focus|silent|private|emergency, or null when unknown.</param>
/// <param name="ActiveModel">Primary model or <see cref="TrayViewState.UnknownModel"/>.</param>
/// <param name="Tooltip">Italian tooltip, at most <see cref="TraySanitizer.MaxTooltipLength"/> characters, no control characters.</param>
public sealed record TrayViewState(TrayHealth Health, string? AutonomyMode, string? PresenceMode, string ActiveModel, string Tooltip)
{
    public const string UnknownModel = "sconosciuto";

    public static TrayViewState Initial { get; } = new(TrayHealth.Unreachable, null, null, UnknownModel, "Ryzhuk Assistant - connessione in corso");
}

/// <summary>Outcome of a menu action (Stop, Resume), already in Italian and sanitized, ready for a balloon.</summary>
public sealed record TrayActionResult(bool Success, string Message);
