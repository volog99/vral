using Microsoft.Win32;

namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run value "RyzhukAssistantTray" = quoted exe path. Per-user, no elevation.
/// It is only ever written by <see cref="AutostartToggle"/> after the owner confirmed; nothing here runs at startup.
/// </summary>
internal sealed class WindowsAutostartRegistration : IAutostartRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly string _command;

    public WindowsAutostartRegistration(string exePath)
    {
        _command = AutostartCommand.Quote(exePath);
    }

    public bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(AutostartCommand.ValueName) is string value && string.Equals(value, _command, StringComparison.OrdinalIgnoreCase);
    }

    public void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(AutostartCommand.ValueName, _command, RegistryValueKind.String);
    }

    public void Unregister()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(AutostartCommand.ValueName, throwOnMissingValue: false);
    }
}
