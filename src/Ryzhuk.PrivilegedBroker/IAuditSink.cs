namespace Ryzhuk.PrivilegedBroker;

/// <summary>
/// Audit destination of the Broker. The service runs as LocalSystem, outside the owner's data root, so it does not reuse
/// the per-user <c>AuditLedger</c> directly; B2b wires the real sink. A write that throws makes the caller fail closed.
/// </summary>
public interface IAuditSink
{
    void Write(string action, string outcome, string detail);
}
