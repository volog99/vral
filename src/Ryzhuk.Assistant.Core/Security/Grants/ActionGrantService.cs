using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Grants;

/// <summary>
/// Single-use capability grants per action (SEC1-S3b, E3): a grant is bound to one action, optionally a host and a recipient, and an
/// amount cap. It is claimed atomically (removed first, then checked) before the side effect, so two callers can never both win and a
/// failed check burns the grant. In memory on purpose: a restart revokes everything. The audit never holds the grant id, a recipient
/// text (length and a short hash only), a URL, a header or a body; the caller only passes the host.
/// </summary>
public sealed class ActionGrantService
{
    public const int MaxActionLength = 64;
    public const decimal MaxCapEur = 10_000m;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    private const int MaxFieldLength = 253;
    private const int MaxLoggedChars = 128;
    private const int HashChars = 8;

    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly int _maxLive;
    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, Entry> _live = new(StringComparer.Ordinal);
    private readonly Lock _issueLock = new();

    public ActionGrantService(AuditLedger audit, TimeProvider time, int maxLive = 256, TimeSpan? ttl = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLive, 1);
        _audit = audit;
        _time = time;
        _maxLive = maxLive;
        _ttl = ttl ?? DefaultTtl;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_ttl, TimeSpan.Zero);
    }

    /// <summary>Grants that are issued and neither used, revoked nor evicted.</summary>
    public int LiveCount => _live.Count;

    /// <summary>Issues a grant. Throws <see cref="ArgumentException"/> for an invalid scope and <see cref="InvalidOperationException"/> when full or when the audit write fails (no grant is left behind).</summary>
    public string Issue(GrantScope scope)
    {
        var normalized = Validate(scope);
        lock (_issueLock)
        {
            var now = _time.GetUtcNow();
            foreach (var pair in _live)
            {
                if (pair.Value.ExpiresAt <= now)
                {
                    _live.TryRemove(pair.Key, out _);
                }
            }

            if (_live.Count >= _maxLive)
            {
                throw new InvalidOperationException("grant_store_full");
            }

            var id = "g_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            try
            {
                _audit.Write(actor: "assistant", action: "grant.issue", outcome: "ok", detail: $"action={normalized.Action}{HostPart(normalized.Host)} cap={Money(normalized.MaxAmountEur)} binding={Clean(normalized.BindingId)}{RecipientPart(normalized.Recipient)}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException("grant_audit_error", ex);
            }

            _live[id] = new Entry(normalized, now + _ttl);
            return id;
        }
    }

    /// <summary>
    /// Claims the grant (removed first, so exactly one caller can win and any failed check burns it) and then verifies the use against it.
    /// Allow and deny are audited under one action name. A failing audit write denies with <c>audit_error</c> (fail closed).
    /// </summary>
    public GrantCheck Authorize(string id, GrantUse use)
    {
        Entry? claimed = null;
        if (!string.IsNullOrEmpty(id) && _live.TryRemove(id, out var entry))
        {
            claimed = entry;
        }

        var reason = Verify(claimed, use);
        try
        {
            _audit.Write(
                actor: "assistant",
                action: "grant.use",
                outcome: reason is null ? "allow" : "deny",
                reason: reason ?? "ok",
                detail: $"action={Clean(use.Action)}{HostPart(use.Host)} amount={Money(use.AmountEur)} binding={Clean(claimed?.Scope.BindingId ?? "-")}{RecipientPart(use.Recipient)}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new GrantCheck(false, "audit_error");
        }

        return new GrantCheck(reason is null, reason ?? "ok");
    }

    /// <summary>Removes an unused grant. Idempotent and silent.</summary>
    public void Revoke(string id)
    {
        if (!string.IsNullOrEmpty(id))
        {
            _live.TryRemove(id, out _);
        }
    }

    private string? Verify(Entry? claimed, GrantUse use)
    {
        if (claimed is null || claimed.ExpiresAt <= _time.GetUtcNow())
        {
            return "grant_unknown";
        }

        var scope = claimed.Scope;
        if (!string.Equals(scope.Action, use.Action, StringComparison.Ordinal))
        {
            return "action_mismatch";
        }

        if (!string.Equals(scope.Host, use.Host?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "host_mismatch";
        }

        if (use.AmountEur < 0m || use.AmountEur > scope.MaxAmountEur)
        {
            return "amount_over_cap";
        }

        return string.Equals(scope.Recipient, use.Recipient, StringComparison.Ordinal) ? null : "recipient_mismatch";
    }

    private static GrantScope Validate(GrantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var action = Text(scope.Action, nameof(scope.Action), MaxActionLength);
        var binding = Text(scope.BindingId, nameof(scope.BindingId), MaxFieldLength);
        if (scope.MaxAmountEur is < 0m or > MaxCapEur)
        {
            throw new ArgumentException("cap out of range", nameof(scope));
        }

        var host = scope.Host is null ? null : Text(scope.Host, nameof(scope.Host), MaxFieldLength).ToLowerInvariant();
        string? recipient = null;
        if (scope.Recipient is not null)
        {
            if (scope.Recipient.Length > MaxFieldLength || scope.Recipient.Any(char.IsControl))
            {
                throw new ArgumentException("invalid recipient", nameof(scope));
            }

            recipient = scope.Recipient;
        }

        return new GrantScope(action, host, scope.MaxAmountEur, recipient, binding);
    }

    private static string Text(string? value, string name, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException("invalid " + name, "scope");
        }

        return trimmed;
    }

    private static string HostPart(string? host) => string.IsNullOrEmpty(host) ? "" : " host=" + Clean(host);

    /// <summary>Length and a short hash only: the recipient text itself never reaches the audit.</summary>
    private static string RecipientPart(string? recipient) =>
        recipient is null
            ? ""
            : $" recipient_len={recipient.Length} recipient_hash={Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(recipient)))[..HashChars]}";

    private static string Money(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Clean(string value)
    {
        var builder = new StringBuilder(Math.Min(value.Length, MaxLoggedChars));
        foreach (var c in value.Take(MaxLoggedChars))
        {
            builder.Append(char.IsControl(c) ? '?' : c);
        }

        return builder.ToString();
    }

    private sealed record Entry(GrantScope Scope, DateTimeOffset ExpiresAt);
}
