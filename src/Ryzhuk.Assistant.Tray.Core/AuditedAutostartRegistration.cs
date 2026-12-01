using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Decorator that audits every real autostart change (owner action, no paths or values recorded). A call that changes nothing is not audited.</summary>
public sealed class AuditedAutostartRegistration : IAutostartRegistration
{
    private readonly IAutostartRegistration _inner;
    private readonly AuditLedger _audit;

    public AuditedAutostartRegistration(IAutostartRegistration inner, AuditLedger audit)
    {
        _inner = inner;
        _audit = audit;
    }

    public bool IsRegistered() => _inner.IsRegistered();

    public void Register() => Change("install.autostart.on", wanted: true, _inner.Register);

    public void Unregister() => Change("install.autostart.off", wanted: false, _inner.Unregister);

    private void Change(string action, bool wanted, Action apply)
    {
        if (_inner.IsRegistered() == wanted)
        {
            return;
        }

        // Audit first: if the ledger cannot record it, the exception propagates and nothing is changed.
        _audit.Write("owner", action, "allowed");
        try
        {
            apply();
        }
        catch (Exception)
        {
            // The change did not happen: say so, so the ledger does not claim an autostart that is not there.
            _audit.Write("owner", action, "denied", "apply-failed");
            throw;
        }
    }
}
