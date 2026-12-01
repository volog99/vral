using System.Collections.Frozen;
using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.PrivilegedBroker;

/// <summary>
/// Gate in front of the LocalSystem broker: version, shape, signature, catalog, freshness, anti-replay and lease, in this order. Every
/// rejection writes <c>broker.reject.&lt;reason&gt;</c> to the audit ledger without the signature or any argument value; an audit
/// failure propagates, so the request is still refused.
/// </summary>
public sealed class BrokerRequestValidator
{
    private readonly BrokerRequestSigner signer;
    private readonly BrokerLeaseStore leases;
    private readonly AuditLedger audit;
    private readonly FrozenSet<string> operations;
    private readonly int maxTrackedNonces;

    /// <param name="operations">Fixed catalog of operation names, copied here; any other name is <c>unknown_operation</c>. Empty by default: B1 ships no operation.</param>
    public BrokerRequestValidator(BrokerRequestSigner signer, BrokerLeaseStore leases, AuditLedger audit, IEnumerable<string>? operations = null)
        : this(signer, leases, audit, operations, MaxTrackedNonces)
    {
    }

    /// <summary>Test seam (InternalsVisibleTo): a small nonce capacity so the full-store path is reachable.</summary>
    internal BrokerRequestValidator(BrokerRequestSigner signer, BrokerLeaseStore leases, AuditLedger audit, IEnumerable<string>? operations, int maxTrackedNonces)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(leases);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTrackedNonces, 1);
        var catalog = (operations ?? []).ToFrozenSet(StringComparer.Ordinal);
        if (catalog.Any(name => !IsName(name, MaxNameChars)))
            throw new ArgumentException("Every catalog entry must be a valid operation name.", nameof(operations));
        this.signer = signer;
        this.leases = leases;
        this.audit = audit;
        this.operations = catalog;
        this.maxTrackedNonces = maxTrackedNonces;
    }

    public const int MaxArgs = 32;
    public const int MaxNameChars = 64;
    public const int MaxIdChars = 128;
    public const int MaxValueChars = 16 * 1024;
    public const int MaxTotalArgChars = 64 * 1024;
    public const int MaxTrackedNonces = 100_000;
    public static readonly TimeSpan MaxSkew = TimeSpan.FromSeconds(60);
    // A nonce is kept twice the skew window past the newest "now" seen, so a request still fresh for any accepted clock is never accepted twice.
    private static readonly TimeSpan NonceRetention = MaxSkew * 2;

    private readonly Lock _nonceLock = new();
    private readonly Dictionary<string, DateTimeOffset> _nonces = new(StringComparer.Ordinal);
    private DateTimeOffset _newestNow = DateTimeOffset.MinValue;

    public BrokerValidation Validate(BrokerRequest request, DateTimeOffset now)
    {
        var reason = Check(request, now);
        if (reason is null)
            return new BrokerValidation(true, null);
        var operation = reason is "malformed" or "bad_version" || !IsName(request.Operation, MaxNameChars) ? "?" : request.Operation;
        var argCount = request.Args?.Count.ToString(CultureInfo.InvariantCulture) ?? "?";
        audit.Write("broker", "broker.reject." + reason, "denied", reason, capability: "privileged_broker",
            detail: $"operation={operation} args={argCount}");
        return new BrokerValidation(false, reason);
    }

    private string? Check(BrokerRequest request, DateTimeOffset now)
    {
        if (!string.Equals(request.Version, BrokerProtocol.Version, StringComparison.Ordinal))
            return "bad_version";
        if (!IsWellFormed(request))
            return "malformed";
        if (!signer.Verify(request))
            return "bad_signature";
        // Unknown = deny, before the nonce and the lease are touched: a signed request for no operation burns neither.
        if (!operations.Contains(request.Operation))
            return "unknown_operation";
        if ((now - request.IssuedAt).Duration() > MaxSkew)
            return "stale";
        var nonceReason = RecordNonce(request.Nonce, request.IssuedAt, now);
        if (nonceReason is not null)
            return nonceReason;
        return leases.TryConsume(request.LeaseId, BrokerLeaseStore.ScopeFor(request.Operation, request.Args), now, out var leaseReason) ? null : leaseReason ?? "lease_unknown";
    }

    // Bounds are checked before anything is hashed: the count first, so a huge body is refused without walking it.
    private static bool IsWellFormed(BrokerRequest request)
    {
        if (request.Args is null || request.Args.Count > MaxArgs || request.Signature is null)
            return false;
        if (!IsName(request.Operation, MaxNameChars) || !IsName(request.LeaseId, MaxIdChars) || !IsName(request.Nonce, MaxIdChars))
            return false;
        var total = 0;
        foreach (var (key, value) in request.Args)
        {
            if (!IsName(key, MaxNameChars) || value is null || value.Length > MaxValueChars || value.Contains('\0') || !IsValidUtf16(value))
                return false;
            total += key.Length + value.Length;
            if (total > MaxTotalArgChars)
                return false;
        }
        return true;
    }

    private static bool IsName(string? value, int maxChars) =>
        !string.IsNullOrEmpty(value) && value.Length <= maxChars && value.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-');

    // An unpaired surrogate would be encoded as U+FFFD, so two different values would sign and hash alike.
    private static bool IsValidUtf16(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                i++;
            else if (char.IsSurrogate(value[i]))
                return false;
        }
        return true;
    }

    /// <summary>Null when the nonce is new and recorded; "stale" when the clock went back past the skew window, "replay" when seen or untrackable.</summary>
    private string? RecordNonce(string nonce, DateTimeOffset issuedAt, DateTimeOffset now)
    {
        lock (_nonceLock)
        {
            if (now > _newestNow)
                _newestNow = now;
            // Against the newest "now" ever seen, not only this call's: an evicted nonce is older than this bound, so it never comes back.
            if (issuedAt < _newestNow - MaxSkew)
                return "stale";
            if (_nonces.ContainsKey(nonce))
                return "replay";
            if (_nonces.Count >= maxTrackedNonces)
            {
                var cutoff = _newestNow - NonceRetention;
                foreach (var old in _nonces.Where(p => p.Value < cutoff).Select(p => p.Key).ToList())
                    _nonces.Remove(old);
                if (_nonces.Count >= maxTrackedNonces)
                    return "replay"; // fail closed: refuse rather than forget a nonce that may still be fresh
            }
            _nonces[nonce] = issuedAt;
            return null;
        }
    }
}
