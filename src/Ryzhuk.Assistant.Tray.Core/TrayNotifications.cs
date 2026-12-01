using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tray;

public enum NotificationCategory
{
    ApprovalRequested,
    EmergencyStop,
    Resumed,
    Failure,
    PresenceChanged,
    UpdateApplied,
}

/// <summary>A balloon to show. <see cref="PresenceAfter"/> is set when the event itself changes presence.</summary>
public sealed record TrayNotification(NotificationCategory Category, string Text, string? PresenceAfter = null);

/// <summary>
/// Turns SSE events into notifications through an allowlist of event types (everything else is ignored). Only the event
/// type and a few enum-like fields are read from the payload; payload free text never reaches the balloon, so every text
/// below is a fixed Italian sentence (plus, for presence, one validated label).
/// </summary>
public sealed class TrayEventInterpreter
{
    private const string ApprovalChanged = "rz.assistant.approval_changed";
    private const string StatusChanged = "rz.assistant.status_changed";
    private const string ConfigChanged = "rz.assistant.config_changed";
    private const string PresenceChanged = "rz.assistant.presence_changed";
    private const string MissionFailed = "rz.assistant.mission_failed";
    private const string CodingTaskChanged = "rz.assistant.coding_task_changed";
    private const string UpdateApplied = "rz.assistant.update_applied";

    private static readonly Regex VersionShape = new(@"^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly HashSet<string> Presences = new(StringComparer.Ordinal) { "work", "focus", "silent", "private" };

    private string? _autonomy;
    private string? _state;

    public TrayNotification? Interpret(SseEvent evt)
    {
        switch (evt.Type)
        {
            case ApprovalChanged:
                return ReadString(evt.Data, "state") == "pending"
                    ? new TrayNotification(NotificationCategory.ApprovalRequested, "Richiesta di approvazione in attesa.")
                    : null;
            case StatusChanged or ConfigChanged:
                return InterpretStatus(evt.Data);
            case PresenceChanged:
                return ReadString(evt.Data, "current") is { } current && Presences.Contains(current)
                    ? new TrayNotification(NotificationCategory.PresenceChanged, $"Modalità di presenza: {current}.", current)
                    : null;
            case MissionFailed:
                return new TrayNotification(NotificationCategory.Failure, "Una missione è fallita.");
            case CodingTaskChanged:
                return ReadString(evt.Data, "status") is "failed" or "timed_out"
                    ? new TrayNotification(NotificationCategory.Failure, "Un compito di programmazione è fallito.")
                    : null;
            case UpdateApplied:
                // Only a strict MAJOR.MINOR.PATCH version is echoed; any other payload text is dropped.
                return new TrayNotification(
                    NotificationCategory.UpdateApplied,
                    ReadString(evt.Data, "version") is { } version && VersionShape.IsMatch(version) ? $"Aggiornamento applicato: versione {version}." : "Aggiornamento applicato.");
            default:
                return null;
        }
    }

    private TrayNotification? InterpretStatus(string data)
    {
        var autonomy = ReadString(data, "autonomy_mode");
        var state = ReadString(data, "state");
        var previousAutonomy = _autonomy;
        var previousState = _state;
        _autonomy = autonomy ?? _autonomy;
        _state = state ?? _state;

        if (autonomy == "emergency_stop" && previousAutonomy != "emergency_stop")
        {
            return new TrayNotification(NotificationCategory.EmergencyStop, "Stop di emergenza attivato.", PresenceAfter: "emergency");
        }

        var leftEmergency = previousAutonomy == "emergency_stop" && autonomy is not null && autonomy != "emergency_stop";
        var leftPause = previousState == "paused" && state == "online";
        return leftEmergency || leftPause
            ? new TrayNotification(NotificationCategory.Resumed, "Assistente ripreso.")
            : null;
    }

    private static string? ReadString(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            // The SSE payload is the event envelope; the interesting fields live under "data".
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                return text is { Length: <= 64 } ? text : null;
            }
        }
        catch (JsonException)
        {
            // Malformed payload: ignored, never reported with its content.
        }

        return null;
    }
}

/// <summary>Presence filter (RFC-020): which categories may interrupt the owner in each presence mode. Unknown presence fails closed.</summary>
public static class TrayNotificationFilter
{
    public static bool Allows(NotificationCategory category, string? presence) => presence switch
    {
        "work" or "silent" or "private" => true,
        "emergency" => category is NotificationCategory.EmergencyStop or NotificationCategory.Resumed,
        // "focus" and anything unknown/not yet polled: only what needs the owner right now.
        _ => category is NotificationCategory.ApprovalRequested or NotificationCategory.EmergencyStop,
    };
}

/// <summary>
/// At most one balloon per window (10 s); notifications arriving inside the window are counted and reported once as a
/// summary. Emergency-stop notifications are never held back.
/// </summary>
public sealed class NotificationRateLimiter
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private long? _lastShownAt;
    private int _pending;

    public NotificationRateLimiter(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>The text to show now, or null when the notification was coalesced into the pending count.</summary>
    public string? Offer(TrayNotification notification)
    {
        lock (_lock)
        {
            if (notification.Category != NotificationCategory.EmergencyStop && !WindowElapsed())
            {
                _pending++;
                return null;
            }

            var text = _pending > 0 ? $"{notification.Text} (+{_pending} altre)" : notification.Text;
            _pending = 0;
            _lastShownAt = _time.GetTimestamp();
            return TraySanitizer.Clean(text, TraySanitizer.MaxNotificationLength);
        }
    }

    /// <summary>A summary of coalesced notifications once the window has passed, else null.</summary>
    public string? Flush()
    {
        lock (_lock)
        {
            if (_pending == 0 || !WindowElapsed())
            {
                return null;
            }

            var text = _pending == 1 ? "1 altra notifica dall'assistente." : $"{_pending} altre notifiche dall'assistente.";
            _pending = 0;
            _lastShownAt = _time.GetTimestamp();
            return text;
        }
    }

    private bool WindowElapsed() => _lastShownAt is not { } last || _time.GetElapsedTime(last) >= Window;
}

/// <summary>Where balloons go (the shell's NotifyIcon; a fake in tests).</summary>
public interface ITrayNotificationSink
{
    void Show(string text);
}

/// <summary>Event stream -> interpreter -> presence filter -> rate limiter -> sink.</summary>
public sealed class TrayNotificationService
{
    private readonly TrayEventInterpreter _interpreter = new();
    private readonly NotificationRateLimiter _limiter;
    private readonly ITrayNotificationSink _sink;
    private readonly Func<string?> _currentPresence;

    /// <param name="currentPresence">Presence as last polled from /config (may be null before the first poll).</param>
    public TrayNotificationService(ITrayNotificationSink sink, Func<string?> currentPresence, TimeProvider? time = null)
    {
        _sink = sink;
        _currentPresence = currentPresence;
        _limiter = new NotificationRateLimiter(time ?? TimeProvider.System);
    }

    public void OnEvent(SseEvent evt)
    {
        var notification = _interpreter.Interpret(evt);
        if (notification is null)
        {
            return;
        }

        // An event that itself changes presence is fresher than the last poll, so its own presence wins.
        var presence = notification.PresenceAfter ?? _currentPresence();
        if (!TrayNotificationFilter.Allows(notification.Category, presence))
        {
            return;
        }

        if (_limiter.Offer(notification) is { } text)
        {
            _sink.Show(text);
        }
    }

    /// <summary>Call periodically: shows the coalesced summary once the rate-limit window has passed.</summary>
    public void Flush()
    {
        if (_limiter.Flush() is { } text)
        {
            _sink.Show(text);
        }
    }
}
