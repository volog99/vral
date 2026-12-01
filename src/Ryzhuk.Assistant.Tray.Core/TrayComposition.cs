using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Composition of the tray's collaborators, kept out of the Windows shell so a test can pin it.</summary>
public static class TrayComposition
{
    /// <summary>The only way the shell gets an autostart registration: the raw one is always wrapped with the audit decorator.</summary>
    public static IAutostartRegistration CreateAutostart(IAutostartRegistration raw, AuditLedger audit)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(audit);
        return new AuditedAutostartRegistration(raw, audit);
    }
}
