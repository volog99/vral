namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Start-with-Windows registration (HKCU Run on Windows; a fake in tests). The tray never registers itself: only
/// <see cref="AutostartToggle"/>, driven by an explicit and confirmed menu click, may change it.
/// </summary>
public interface IAutostartRegistration
{
    /// <summary>The real state (read from the system, never cached).</summary>
    bool IsRegistered();

    void Register();

    void Unregister();
}

public static class AutostartCommand
{
    /// <summary>Name of the HKCU Run value.</summary>
    public const string ValueName = "RyzhukAssistantTray";

    /// <summary>The Run value: the executable path in double quotes (so spaces cannot split the command). Rejects quotes and control characters.</summary>
    public static string Quote(string exePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        if (!Path.IsPathFullyQualified(exePath) || exePath.Any(c => c == '"' || char.IsControl(c)))
        {
            throw new ArgumentException("The executable path must be absolute and free of quotes and control characters.", nameof(exePath));
        }

        return $"\"{exePath}\"";
    }
}

/// <summary>Menu toggle "Avvia con Windows": reflects the real registration, changes it only after an explicit confirmation.</summary>
public sealed class AutostartToggle
{
    private readonly IAutostartRegistration _registration;

    public AutostartToggle(IAutostartRegistration registration)
    {
        _registration = registration;
    }

    /// <summary>The shell must show a confirmation dialog before calling <see cref="Toggle"/> with <c>confirmed: true</c>.</summary>
    public bool RequiresConfirmation => true;

    /// <summary>Current system state (default after a clean install: false).</summary>
    public bool IsEnabled => _registration.IsRegistered();

    /// <summary>Flips the registration when <paramref name="confirmed"/>; otherwise changes nothing. Returns the resulting state.</summary>
    public bool Toggle(bool confirmed)
    {
        if (!confirmed)
        {
            return _registration.IsRegistered();
        }

        if (_registration.IsRegistered())
        {
            _registration.Unregister();
        }
        else
        {
            _registration.Register();
        }

        return _registration.IsRegistered();
    }
}
