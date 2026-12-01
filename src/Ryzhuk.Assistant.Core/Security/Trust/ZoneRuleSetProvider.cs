using System.Globalization;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security.Trust;

public enum RuleLoadStatus
{
    Genesis,
    Ok,
    FellBackToOlderVersion,
    FellBackToDefaults,
    StoreUnavailable,
}

/// <summary>The outcome of a load. <see cref="IsFailed"/> means tamper: the caller of <c>Reload</c> raises the red alarm; an unreadable store is a fault, not a tamper.</summary>
public sealed record RuleLoadResult(RuleLoadStatus Status, string? FailureReason)
{
    public bool IsFailed => FailureReason is not null;

    public static RuleLoadResult Ok(RuleLoadStatus status) => new(status, null);

    public static RuleLoadResult Failed(RuleLoadStatus status, string reason) => new(status, reason);
}

/// <summary>
/// The active zone rules, loaded from the signed chain in <c>trust.db</c> (spec 7.1, 10). A version counts only when its body hash, signature
/// (over seq + previous hash + body hash), signer assurance, chain link and anchor all verify; anything else is tamper and the newest valid
/// version, or the starting table in <c>Enforce</c>, stays active (never a weaker rule). It knows no alarm: <c>Reload</c> never raises one.
/// </summary>
public sealed class ZoneRuleSetProvider(TrustStore store, IEnumerable<IRuleSetSigner> signers, IRuleVersionAnchor anchor,
    ITrustAlertSink alerts, AuditLedger audit, AssistantDataPaths paths, TimeProvider time) : ITrustSettingsSource
{
    private static readonly ZoneRuleSet Locked = ZoneRuleSet.Default with { Enforcement = TrustEnforcement.Enforce };

    private static readonly RuleAnchor GenesisAnchor = new(1, RuleSigning.Sha256Hex(ZoneRuleSet.Default.ToCanonicalJson()));

    private readonly IRuleSetSigner[] _signers = [.. signers];
    private readonly Lock _gate = new();
    private readonly HashSet<string> _reported = [];
    private volatile State _state = new(Locked, RuleLoadStatus.StoreUnavailable);

    private sealed record State(ZoneRuleSet Active, RuleLoadStatus Status);

    /// <summary>Before the first <see cref="Reload"/> this is the starting table in <c>Enforce</c> (fail closed).</summary>
    public ZoneRuleSet Active => _state.Active;

    public RuleLoadStatus Status => _state.Status;

    /// <summary>True once rules were enforced at least once (spec 3.5); a failed check answers true.</summary>
    public bool EnforcedMarkerExists
    {
        get
        {
            try
            {
                return File.Exists(paths.TrustEnforcedMarkerPath);
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    public TrustDurations Durations => Active.Durations;

    public FactorSet EnabledFactors => Active.EnabledFactors;

    /// <summary>Loads again. Never throws and never raises an alarm; a rejected version is never put in <see cref="Active"/>.</summary>
    public RuleLoadResult Reload()
    {
        lock (_gate)
        {
            RuleLoadResult result;
            var active = Locked;
            try
            {
                (result, active) = Load();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A fault, not a tamper: only the chat stays open. Best-effort record, once per cause.
                result = RuleLoadResult.Ok(RuleLoadStatus.StoreUnavailable);
                Report("unavailable:" + ex.GetType().Name, "trust.rules_store.unavailable", $"type={ex.GetType().Name}", alert: false);
            }

            _state = new State(active, result.Status);
            return result;
        }
    }

    private (RuleLoadResult, ZoneRuleSet) Load()
    {
        var ascending = store.ListRuleVersionsNewestFirst(int.MaxValue).Reverse().ToList();
        var marker = File.Exists(paths.TrustEnforcedMarkerPath);
        var anchored = anchor.Read();
        var records = audit.ReadAll().Where(r => r.Actor == "trust" && r.Action.StartsWith("trust.rules.", StringComparison.Ordinal)).ToList();
        if (ascending.Count == 0)
        {
            // The marker and the anchor are read from outside the rule rows: an empty chain with either is a deletion, never a new start.
            // Only a saved or tampered record proves a prior chain: the genesis intent record is written before the row (a crash in between
            // is recoverable) and a store fault is recorded under "trust.rules_store.", so neither can lock the first start out.
            // An anchor equal to the starting table at seq 1 is the crash between the anchor advance and the append of a user-presence genesis: not a deletion.
            return marker ? Tamper("marker_without_rules", 0)
                : anchored is not null && anchored != GenesisAnchor ? Tamper("genesis_after_anchor", 0)
                : records.Any(r => r.Action is "trust.rules.saved" or "trust.rules.tampered") ? Tamper("rollback_audit", 0)
                : Genesis();
        }

        var newest = ascending[^1];
        if (anchored is not null && !ascending.Any(v => v.Seq == anchored.Seq && string.Equals(v.BodySha256, anchored.BodySha256, StringComparison.Ordinal)))
        {
            return Tamper("rollback_anchor", newest.Seq);
        }

        var maxSaved = records.Where(r => r.Action == "trust.rules.saved").Select(r => SeqOf(r.Detail)).DefaultIfEmpty(0).Max();
        if (maxSaved > newest.Seq || !records.Any(r => r.Action == "trust.rules.genesis"))
        {
            return Tamper("rollback_audit", newest.Seq);
        }

        var winner = Newest(ascending, marker || anchored is not null);
        if (winner is null || winner.Value.Seq < (anchored?.Seq ?? 0))
        {
            return Tamper(winner is null ? "no_valid_version" : "rollback_anchor", newest.Seq);
        }

        if (winner.Value.Seq == newest.Seq)
        {
            return (RuleLoadResult.Ok(RuleLoadStatus.Ok), winner.Value.Rules);
        }

        Report($"newest_invalid:{newest.Seq}", "trust.rules.tampered", $"code=newest_invalid;seq={newest.Seq}", alert: true);
        return (RuleLoadResult.Failed(RuleLoadStatus.FellBackToOlderVersion, "newest_invalid"), winner.Value.Rules);
    }

    /// <summary>The newest version that verifies in full; the chain is walked from seq 1 so a break invalidates everything after it.</summary>
    private (long Seq, ZoneRuleSet Rules)? Newest(List<SignedRuleSet> ascending, bool outsideAnchor)
    {
        var keyIds = _signers.Select(s => (Signer: s, Id: KeyIdOf(s))).Where(s => s.Id is not null).ToList();
        (long, ZoneRuleSet)? winner = null;
        var chainOk = true;
        var presenceSeen = false;
        for (var i = 0; i < ascending.Count; i++)
        {
            var v = ascending[i];
            chainOk = chainOk && v.Seq == i + 1 && string.Equals(v.PrevBodySha256, i == 0 ? string.Empty : ascending[i - 1].BodySha256, StringComparison.Ordinal);
            var signer = keyIds.FirstOrDefault(s => s.Id == v.KeyId).Signer;
            // The assurance is the registered signer's, never a value read from the row.
            var weaker = signer?.Assurance == SignerAssurance.Software && (outsideAnchor || presenceSeen);
            presenceSeen |= signer?.Assurance == SignerAssurance.UserPresence;
            if (!chainOk || signer is null || weaker || !string.Equals(RuleSigning.Sha256Hex(v.BodyJson), v.BodySha256, StringComparison.Ordinal) || !SignatureOk(signer, v))
            {
                continue;
            }

            var rules = TryParse(v.BodyJson);
            if (rules is not null && (signer.Assurance == SignerAssurance.UserPresence || SoftwareMaySign(rules)))
            {
                winner = (v.Seq, rules);
            }
        }

        return winner;
    }

    /// <summary>What the software key (usable by any process of the same user) may ever sign: Shadow, no level lifetime longer than the starting table, every cell at least as strong as the starting table.</summary>
    internal static bool SoftwareMaySign(ZoneRuleSet rules)
    {
        if (rules.Enforcement != TrustEnforcement.Shadow)
        {
            return false;
        }

        // A longer level lifetime loosens the rules (one proof would last longer): every duration must be at most the starting table's.
        var max = ZoneRuleSet.Default.Durations;
        if (rules.Durations.L3 > max.L3 || rules.Durations.L2 > max.L2 || rules.Durations.L1 > max.L1)
        {
            return false;
        }

        var keys = rules.Cells.Concat(ZoneRuleSet.Default.Cells).Select(c => (c.Zone, c.Place, c.Op)).Distinct();
        return keys.All(k => RequirementOrder.IsAtLeastAsStrong(rules.RequirementFor(k.Zone, k.Place, k.Op), ZoneRuleSet.Default.RequirementFor(k.Zone, k.Place, k.Op), k.Place));
    }

    /// <summary>True when a stronger signer than the software key already left a trace: the enforced marker, a user-presence version or an anchor.</summary>
    internal bool HighAnchor() =>
        File.Exists(paths.TrustEnforcedMarkerPath) || anchor.Read() is not null
        || store.ListRuleVersionsNewestFirst(int.MaxValue).Any(v => _signers.Any(s => s.Assurance == SignerAssurance.UserPresence && KeyIdOf(s) == v.KeyId));

    /// <summary>Signs, anchors (user-presence signers, before the version can become active) and stores the next version, then audits it. Throws <see cref="TrustException"/> when it must not be signed.</summary>
    internal SignedRuleSet Save(ZoneRuleSet rules, string? proofRef) => Save(rules, proofRef, genesis: false);

    private SignedRuleSet Save(ZoneRuleSet rules, string? proofRef, bool genesis)
    {
        ArgumentNullException.ThrowIfNull(rules);
        lock (_gate)
        {
            var signer = _signers.Where(s => KeyIdOf(s) is not null).OrderByDescending(s => s.Assurance).FirstOrDefault() ?? throw new TrustException("no_rule_signer");
            if (signer.Assurance == SignerAssurance.Software && (HighAnchor() || !SoftwareMaySign(rules)))
            {
                throw new TrustException("signer_without_user_presence");
            }

            if (rules.Enforcement == TrustEnforcement.Enforce && Active.Enforcement != TrustEnforcement.Enforce && !anchor.IsAvailable)
            {
                throw new TrustException("rules_anchor_unavailable");
            }

            var newest = store.ListRuleVersionsNewestFirst(1).FirstOrDefault();
            var seq = (newest?.Seq ?? 0) + 1;
            var prev = newest?.BodySha256 ?? string.Empty;
            var body = (rules with { Version = checked((int)seq) }).ToCanonicalJson();
            var hash = RuleSigning.Sha256Hex(body);
            // Save runs inside lock (_gate) and Reload is synchronous by contract, so it cannot await. Today's signers complete inline (the
            // returned ValueTask is already completed), so this wait never blocks; a truly asynchronous signer (the future TPM one) first needs Save converted to async.
            var signature = signer.SignAsync(RuleSigning.Digest(seq, prev, hash), CancellationToken.None).AsTask().GetAwaiter().GetResult();
            if (genesis)
            {
                // Before anything durable changes: an audit line without a row is recoverable, a row without its audit is not.
                audit.Write("trust", "trust.rules.genesis", "ok", detail: $"seq={seq.ToString(CultureInfo.InvariantCulture)};sha256={hash}");
            }

            // Idempotent for the same version: a retry after a failed append must not hit anchor_not_monotonic forever.
            var next = new RuleAnchor(seq, hash);
            if (signer.Assurance == SignerAssurance.UserPresence && anchor.Read() != next)
            {
                // Same reason as the signer above: today's anchor completes inline or throws synchronously, so the wait never blocks.
                anchor.AdvanceAsync(next, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            }

            var saved = new SignedRuleSet(seq, prev, body, hash, Convert.ToBase64String(signature), KeyIdOf(signer)!, time.GetUtcNow(), proofRef);
            store.AppendRuleVersion(saved);
            audit.Write("trust", "trust.rules.saved", "ok", detail: $"seq={seq.ToString(CultureInfo.InvariantCulture)};sha256={hash};key={saved.KeyId};assurance={signer.Assurance.ToString().ToLowerInvariant()}");
            return saved;
        }
    }

    private (RuleLoadResult, ZoneRuleSet) Genesis()
    {
        var saved = Save(ZoneRuleSet.Default, null, genesis: true);
        alerts.Raise(new TrustAlert(TrustAlertKind.SensitiveAccess, "trust.rules.genesis", "The zone rules were created (Shadow).", time.GetUtcNow()));
        return (RuleLoadResult.Ok(RuleLoadStatus.Genesis), ZoneRuleSet.Parse(saved.BodyJson));
    }

    private (RuleLoadResult, ZoneRuleSet) Tamper(string code, long newestSeq)
    {
        Report($"{code}:{newestSeq}", "trust.rules.tampered", $"code={code};seq={newestSeq}", alert: true);
        return (RuleLoadResult.Failed(RuleLoadStatus.FellBackToDefaults, code), Locked);
    }

    /// <summary>Audit and alert once per cause; the marker is recorded only after both succeeded, so a failed write is reported again at the next load.</summary>
    private void Report(string key, string action, string detail, bool alert)
    {
        if (_reported.Contains(key))
        {
            return;
        }

        try
        {
            audit.Write("trust", action, "deny", detail: detail);
            if (alert)
            {
                alerts.Raise(new TrustAlert(TrustAlertKind.RulesTampered, "trust.rules.tampered", "The zone rules were changed outside the assistant: the last valid rules stay in force.", time.GetUtcNow()));
            }

            _reported.Add(key);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The load result already fails closed; nothing more can be recorded now.
        }
    }

    private static ZoneRuleSet? TryParse(string json)
    {
        try
        {
            return ZoneRuleSet.Parse(json);
        }
        catch (TrustException)
        {
            return null;
        }
    }

    private static bool SignatureOk(IRuleSetSigner signer, SignedRuleSet v)
    {
        try
        {
            return signer.Verify(RuleSigning.Digest(v.Seq, v.PrevBodySha256, v.BodySha256), Convert.FromBase64String(v.Signature));
        }
        catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }

    private static string? KeyIdOf(IRuleSetSigner signer)
    {
        try
        {
            return signer.KeyId;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long SeqOf(string detail)
    {
        foreach (var part in detail.Split(';'))
        {
            if (part.StartsWith("seq=", StringComparison.Ordinal) && long.TryParse(part.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var seq))
            {
                return seq;
            }
        }

        return 0;
    }
}
