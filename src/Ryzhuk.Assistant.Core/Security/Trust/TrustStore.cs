using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// SQLite state of the owner-verification engine (<c>trust/trust.db</c>): factor counters, proof failures, the alarm, the signed rule
/// chain, delayed changes and small settings. One connection per operation; every write is one <c>BEGIN IMMEDIATE</c> transaction, so
/// two callers (or two instances) are serialized by the database. A row that fails validation on read is never skipped and never
/// replaced by a default: the operation fails with <see cref="TrustStoreUnavailableException"/> (the engine treats it as a fault).
/// </summary>
public sealed partial class TrustStore(AssistantDataPaths paths, TimeProvider time)
{
    public const string UnavailableCode = "trust_store_unavailable";
    public const string RuleChainBrokenCode = "rule_chain_broken";

    private static readonly TimeSpan FailureWindow = TimeSpan.FromHours(1);

    /// <summary>Runs <paramref name="update"/> on the factor's current state (a new factor starts at the defaults) and stores its <c>Next</c>, atomically.</summary>
    public T UpdateFactorState<T>(FactorId f, Func<FactorState, (FactorState Next, T Result)> update)
    {
        RequireDefined(f);
        ArgumentNullException.ThrowIfNull(update);
        return Write(c =>
        {
            var (next, result) = update(ReadFactor(c, f));
            if (next is null || next.Factor != f || next.ConsecutiveFailures < 0 || next.LastAcceptedStep < -1)
            {
                throw new ArgumentException("invalid factor state", nameof(update));
            }

            Execute(c, "INSERT INTO factor_state(factor, consecutive_failures, locked_until, last_accepted_step, device_id, revoked_at) " +
                "VALUES ($f, $n, $l, $s, $d, $r) ON CONFLICT(factor) DO UPDATE SET consecutive_failures = $n, locked_until = $l, " +
                "last_accepted_step = $s, device_id = $d, revoked_at = $r",
                ("$f", f.ToString()), ("$n", (long)next.ConsecutiveFailures), ("$l", Ms(next.LockedUntil)), ("$s", next.LastAcceptedStep),
                ("$d", OptionalCode(next.DeviceId, nameof(next.DeviceId))), ("$r", Ms(next.RevokedAt)));
            return result;
        });
    }

    public FactorState GetFactorState(FactorId f)
    {
        RequireDefined(f);
        return Read(c => ReadFactor(c, f));
    }

    /// <summary>
    /// Records a failed proof and returns the failures stamped at or after one hour before the earlier of <paramref name="at"/> and the
    /// clock, with no upper bound: a clock stepped backwards or a future-stamped row can only raise the count, never reset it. Rows older
    /// than that are deleted, so a caller-supplied future instant cannot wipe recent failures.
    /// </summary>
    public int RecordProofFailure(FactorId? f, DateTimeOffset at)
    {
        if (f is { } factor)
        {
            RequireDefined(factor);
        }

        var atMs = at.ToUnixTimeMilliseconds();
        var windowStart = Math.Min(atMs, time.GetUtcNow().ToUnixTimeMilliseconds()) - (long)FailureWindow.TotalMilliseconds;
        return Write(c =>
        {
            Execute(c, "DELETE FROM proof_failures WHERE at < $cut", ("$cut", windowStart));
            Execute(c, "INSERT INTO proof_failures(at, factor) VALUES ($at, $f)", ("$at", atMs), ("$f", f?.ToString()));
            return (int)Scalar(c, "SELECT COUNT(*) FROM proof_failures WHERE at >= $from", ("$from", windowStart));
        });
    }

    /// <summary>Forgets every recorded failed proof: called when a red alarm is closed, so the failures that raised it cannot raise it again.</summary>
    public void ClearProofFailures() => Write(c => Execute(c, "DELETE FROM proof_failures"));

    public AlarmState GetAlarm() => Read(ReadAlarm);

    public void SetAlarm(AlarmState s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!Enum.IsDefined(s.Kind))
        {
            throw new ArgumentException("unknown lockdown kind", nameof(s));
        }

        var reason = OptionalCode(s.ReasonCode, nameof(s.ReasonCode));
        Write(c => Execute(c, "INSERT INTO alarm(id, kind, reason_code, since) VALUES (1, $k, $r, $s) " +
            "ON CONFLICT(id) DO UPDATE SET kind = $k, reason_code = $r, since = $s",
            ("$k", s.Kind.ToString()), ("$r", reason), ("$s", Ms(s.Since))));
    }

    /// <summary>Appends the next version of the rule chain; only <c>max+1</c> with the previous body hash is accepted, checked in the writing transaction.</summary>
    public long AppendRuleVersion(SignedRuleSet v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var body = Text(v.BodyJson, MaxBodyRunes, nameof(v.BodyJson), allowWhitespaceControls: true);
        var signature = IsToken(v.Signature, MaxSignatureLength) ? v.Signature : throw new ArgumentException("invalid signature", nameof(v));
        var keyId = Code(v.KeyId, nameof(v.KeyId));
        var proofRef = OptionalCode(v.ProofRef, nameof(v.ProofRef));
        var hash = Sha256Hex(v.BodySha256, nameof(v.BodySha256));
        var prev = v.PrevBodySha256 == string.Empty ? string.Empty : Sha256Hex(v.PrevBodySha256, nameof(v.PrevBodySha256));
        return Write(c =>
        {
            var newest = ReadRules(c, 1).FirstOrDefault();
            var expectedSeq = (newest?.Seq ?? 0) + 1;
            var expectedPrev = newest?.BodySha256 ?? string.Empty;
            if (v.Seq != expectedSeq || !string.Equals(prev, expectedPrev, StringComparison.Ordinal))
            {
                throw new TrustStoreUnavailableException(RuleChainBrokenCode);
            }

            Execute(c, "INSERT INTO rule_versions(seq, prev_body_sha256, body_json, body_sha256, signature, key_id, created_at, proof_ref) " +
                "VALUES ($q, $p, $b, $h, $g, $k, $t, $r)",
                ("$q", v.Seq), ("$p", prev), ("$b", body), ("$h", hash), ("$g", signature), ("$k", keyId), ("$t", Ms(v.CreatedAt)), ("$r", proofRef));
            return v.Seq;
        });
    }

    public IReadOnlyList<SignedRuleSet> ListRuleVersionsNewestFirst(int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(max);
        return max == 0 ? [] : Read(c => ReadRules(c, max));
    }

    public void InsertPending(PendingChange p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.State != PendingState.Waiting || p.HalfwayNotified || p.ActivatesAt < p.RequestedAt)
        {
            throw new ArgumentException("a new pending change starts waiting, not notified, and activates after it was requested", nameof(p));
        }

        var id = Code(p.Id, nameof(p.Id));
        var kind = Code(p.Kind, nameof(p.Kind));
        var summary = Text(p.Summary, MaxSummaryRunes, nameof(p.Summary), allowWhitespaceControls: true);
        var payload = Text(p.PayloadJson, MaxPayloadRunes, nameof(p.PayloadJson), allowWhitespaceControls: true);
        RequireJson(payload);
        var payloadHash = Sha256Hex(p.PayloadSha256, nameof(p.PayloadSha256));
        var inserted = Write(c => Execute(c, "INSERT INTO pending_changes(id, kind, summary, payload_json, payload_sha256, requested_at, activates_at, state, halfway_notified) " +
            "VALUES ($i, $k, $s, $p, $h, $rq, $ac, $st, 0) ON CONFLICT(id) DO NOTHING",
            ("$i", id), ("$k", kind), ("$s", summary), ("$p", payload), ("$h", payloadHash), ("$rq", Ms(p.RequestedAt)), ("$ac", Ms(p.ActivatesAt)),
            ("$st", nameof(PendingState.Waiting))));
        if (inserted == 0)
        {
            throw new InvalidOperationException("duplicate pending id");
        }
    }

    public IReadOnlyList<PendingChange> ListPending(PendingState? state = null)
    {
        if (state is { } s && !Enum.IsDefined(s))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }

        return Read(c => ReadPending(c).Where(p => state is null || p.State == state).ToList());
    }

    /// <summary>Compare-and-set on the stored state. Only a waiting change moves, and never back to waiting; anything else changes nothing and returns false.</summary>
    public bool TryTransitionPending(string id, PendingState from, PendingState to)
    {
        if (from != PendingState.Waiting || to == PendingState.Waiting || !Enum.IsDefined(to) || !IsCode(id))
        {
            return false;
        }

        return Write(c => Execute(c, "UPDATE pending_changes SET state = $to WHERE id = $i AND state = $from",
            ("$to", to.ToString()), ("$i", id), ("$from", from.ToString()))) == 1;
    }

    /// <summary>Marks the halfway notice once: true only for the call that flipped it on a still-waiting change.</summary>
    public bool MarkHalfwayNotified(string id) =>
        IsCode(id) && Write(c => Execute(c, "UPDATE pending_changes SET halfway_notified = 1 WHERE id = $i AND halfway_notified = 0 AND state = $w",
            ("$i", id), ("$w", nameof(PendingState.Waiting)))) == 1;

    /// <summary>One compare-and-set statement: a still-waiting change whose halfway notice was never recorded gets the marker and its new activation instant together (never earlier than the stored one). False when it moved or was already notified.</summary>
    public bool TryMarkHalfwayAndReschedule(string id, DateTimeOffset newActivatesAt) =>
        IsCode(id) && Write(c => Execute(c, "UPDATE pending_changes SET halfway_notified = 1, activates_at = MAX(activates_at, $ac) WHERE id = $i AND halfway_notified = 0 AND state = $w",
            ("$ac", Ms(newActivatesAt)), ("$i", id), ("$w", nameof(PendingState.Waiting)))) == 1;

    public byte[]? GetSetting(string key)
    {
        var k = Code(key, nameof(key));
        return Read(c =>
        {
            using var cmd = Command(c, "SELECT value FROM settings WHERE key = $k", ("$k", k));
            using var r = cmd.ExecuteReader();
            return r.Read() ? (r.GetValue(0) as byte[] ?? throw Corrupt()) : null;
        });
    }

    public void SetSetting(string key, byte[] value)
    {
        var k = Code(key, nameof(key));
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > MaxSettingBytes)
        {
            throw new ArgumentException("setting too large", nameof(value));
        }

        Write(c => Execute(c, "INSERT INTO settings(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = $v", ("$k", k), ("$v", value)));
    }

    private static void RequireDefined(FactorId f)
    {
        if (!Enum.IsDefined(f))
        {
            throw new ArgumentOutOfRangeException(nameof(f));
        }
    }

    private static void RequireJson(string payload)
    {
        try
        {
            using var _ = JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            throw new ArgumentException("payload is not JSON", nameof(payload));
        }
    }
}
