using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.PrivilegedBroker;

public sealed record BrokerLease(string Id, string Scope, DateTimeOffset ExpiresAt, int MaxUses, string Reason);

/// <summary>
/// In-memory leases (RFC-020 §3.2 semantics): expiry, scope, use limit, reason. Engaging the emergency stop revokes every lease
/// issued before it; while the stop is active no lease can be consumed. Persistence is out of scope (BROKERPROTO1).
/// </summary>
public sealed class BrokerLeaseStore : IDisposable
{
    private sealed class Entry(BrokerLease lease)
    {
        public BrokerLease Lease { get; } = lease;
        public int Uses;
        public bool Revoked;
    }

    private readonly CapabilityEmergencyStop _stop;
    private readonly TimeProvider _clock;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _leases = new(StringComparer.Ordinal);

    public BrokerLeaseStore(CapabilityEmergencyStop stop, TimeProvider clock)
    {
        _stop = stop;
        _clock = clock;
        _stop.Changed += OnStopChanged;
    }

    /// <summary>
    /// The scope a lease binds (spec §4): the operation AND the canonical hash of its argument values, so a lease approved for one
    /// target or argument value is refused for another (<c>lease_scope</c>). '#' cannot occur in an operation name.
    /// </summary>
    public static string ScopeFor(string operation, IReadOnlyDictionary<string, string> args) =>
        operation + "#" + Convert.ToHexStringLower(SHA256.HashData(BrokerRequestSigner.CanonicalArgs(args)));

    public BrokerLease Issue(string scope, TimeSpan ttl, int maxUses, string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxUses, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        var lease = new BrokerLease(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), scope, _clock.GetUtcNow() + ttl, maxUses, reason);
        lock (_lock)
            _leases[lease.Id] = new Entry(lease) { Revoked = _stop.IsActive };
        return lease;
    }

    /// <summary>Check and use are one step under the lock, so a lease with maxUses = n is consumed at most n times.</summary>
    public bool TryConsume(string leaseId, string scope, DateTimeOffset now, out string? reason)
    {
        lock (_lock)
        {
            if (!_leases.TryGetValue(leaseId, out var entry))
                reason = "lease_unknown";
            else if (entry.Revoked || _stop.IsActive)
                reason = "lease_revoked";
            else if (now > entry.Lease.ExpiresAt)
                reason = "lease_expired";
            else if (!string.Equals(entry.Lease.Scope, scope, StringComparison.Ordinal))
                reason = "lease_scope";
            else if (entry.Uses >= entry.Lease.MaxUses)
                reason = "lease_exhausted";
            else
            {
                entry.Uses++;
                reason = null;
                return true;
            }
            return false;
        }
    }

    public void RevokeAll()
    {
        lock (_lock)
            foreach (var entry in _leases.Values)
                entry.Revoked = true;
    }

    public void Dispose() => _stop.Changed -= OnStopChanged;

    private void OnStopChanged(bool engaged)
    {
        if (engaged)
            RevokeAll();
    }
}
