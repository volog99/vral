namespace Ryzhuk.Assistant.Core.Audit.Witness;

/// <summary>Per-SID witness state with compare-and-swap; an implementation may throw, the core maps that to <c>unavailable</c>.</summary>
public interface IAuditWitnessStore
{
    /// <summary>The state of the SID, or null when it is not enrolled.</summary>
    AuditWitnessState? Read(string sid);

    /// <summary>Stores <paramref name="next"/> only if the stored version is still <paramref name="expectedVersion"/> (0 when no state exists); false otherwise.</summary>
    bool TryReplace(string sid, long expectedVersion, AuditWitnessState next);
}

/// <summary>Thread-safe in-memory store; reads and writes copy the byte arrays so a caller cannot alter the stored state.</summary>
public sealed class InMemoryAuditWitnessStore : IAuditWitnessStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, AuditWitnessState> _states = new(StringComparer.Ordinal);

    public AuditWitnessState? Read(string sid)
    {
        lock (_gate)
        {
            return _states.TryGetValue(sid, out var state) ? Copy(state) : null;
        }
    }

    public bool TryReplace(string sid, long expectedVersion, AuditWitnessState next)
    {
        lock (_gate)
        {
            var current = _states.TryGetValue(sid, out var state) ? state.Version : 0;
            if (current != expectedVersion)
            {
                return false;
            }

            _states[sid] = Copy(next);
            return true;
        }
    }

    private static AuditWitnessState Copy(AuditWitnessState s) => s with
    {
        PublicKey = (byte[])s.PublicKey.Clone(),
        Head = (byte[])s.Head.Clone(),
        FirstFork = s.FirstFork is null ? null : s.FirstFork with { Head = (byte[])s.FirstFork.Head.Clone() },
    };
}
