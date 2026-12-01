using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// A proposed rule set. <paramref name="EnrollmentChallengeId"/> is only for turning on the first factor while the rules are in Shadow (bootstrap):
/// the enrollment challenge of that factor, proven by the request's own session.
/// </summary>
public sealed record RuleChangeRequest(ZoneRuleSet Proposed, string Summary, string? EnrollmentChallengeId = null);

/// <summary>
/// Signs, delays, activates and revokes (spec 10, 11). Every decision comes from <c>ZoneRuleSet.Authorize</c> on the active rules with the session
/// and place of the engine, never from the caller; a proof is consumed before anything is signed or queued; one gate serializes every change so a
/// stale diff can never be applied on top of a newer version.
/// </summary>
public sealed class RuleChangeService
{
    public const string ApplyKind = "trust.rules.apply";

    private readonly ZoneRuleSetProvider _rules;
    private readonly IRuleSetSigner[] _signers;
    private readonly IRuleVersionAnchor _anchor;
    private readonly TrustStore _store;
    private readonly TrustEngine _engine;
    private readonly IPendingChangeQueue _pending;
    private readonly IRedAlarm _alarm;
    private readonly ITrustAlertSink _alerts;
    private readonly AuditLedger _audit;
    private readonly AssistantDataPaths _paths;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public RuleChangeService(ZoneRuleSetProvider rules, IEnumerable<IRuleSetSigner> signers, IRuleVersionAnchor anchor, TrustStore store, TrustEngine engine,
        IPendingChangeQueue pending, IRedAlarm alarm, ITrustAlertSink alerts, AuditLedger audit, AssistantDataPaths paths, TimeProvider time)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _signers = [.. signers ?? throw new ArgumentNullException(nameof(signers))];
        _anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _pending = pending ?? throw new ArgumentNullException(nameof(pending));
        _alarm = alarm ?? throw new ArgumentNullException(nameof(alarm));
        _alerts = alerts ?? throw new ArgumentNullException(nameof(alerts));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _pending.RegisterHandler(ApplyKind, ApplyPendingAsync);
    }

    /// <summary>The text the owner proves for this exact proposal: the full body hash is in it, the summary is only the display part.</summary>
    public string TransactionTextFor(RuleChangeRequest change)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(change.Proposed);
        return Text(RuleDiff.Classify(_rules.Active, change.Proposed), change);
    }

    // The change kind is computed here from the two rule sets and written in fixed words: the caller's summary only ever follows, quoted.
    private static string Text(ChangeKind kind, RuleChangeRequest change) =>
        $"Modifica regole {KindWords(kind)} [{RuleSigning.Sha256Hex(change.Proposed.ToCanonicalJson())}] \"{Display(change.Summary)}\"";

    private static string Label(ChangeKind kind, string summary) => $"{KindWords(kind)}: \"{Display(summary)}\"";

    private static string KindWords(ChangeKind kind) => kind switch
    {
        ChangeKind.Tighten => "STRINGIMENTO",
        ChangeKind.Loosen => "ALLENTAMENTO",
        ChangeKind.ExtendDuration => "DURATA PIU LUNGA",
        ChangeKind.ToggleFactor => "FATTORI",
        _ => "MODIFICA",
    };

    public static string RevokeTextFor(FactorId factor) => $"Revoca fattore {factor}";

    public ZoneDecision Request(RuleChangeRequest change, OperationProof? proof)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            try
            {
                return Decide(change, proof);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                BestEffortAudit("trust.rules.change", "deny", ex is TrustException trust ? $"code={trust.Code}" : $"error={ex.GetType().Name}");
                throw;
            }
        }
    }

    /// <summary>VO-22: the two factors left prove the text <see cref="RevokeTextFor"/>, from any place and with no wait. False when the proof does not do that.</summary>
    public bool RevokeFactor(FactorId lost, OperationProof proofWithTheOtherTwo)
    {
        if (!Enum.IsDefined(lost))
        {
            throw new ArgumentOutOfRangeException(nameof(lost));
        }

        var others = Enum.GetValues<FactorId>().Where(f => f != lost).Aggregate(FactorSet.None, (set, f) => set.With(f));
        lock (_gate)
        {
            if (proofWithTheOtherTwo is null || !proofWithTheOtherTwo.Factors.Contains(others)
                || !string.Equals(proofWithTheOtherTwo.TransactionTextSha256, RuleSigning.Sha256Hex(RevokeTextFor(lost)), StringComparison.Ordinal)
                || !_engine.TryConsumeOperationProof(proofWithTheOtherTwo))
            {
                BestEffortAudit("trust.factor.revoke", "deny", $"code=proof_refused;factor={lost}");
                return false;
            }

            var now = _time.GetUtcNow();
            _audit.Write("trust", "trust.factor.revoke", "allow", detail: $"factor={lost}");
            _store.UpdateFactorState(lost, s => (s with { RevokedAt = now }, true));
            // The security state first: no session and no open challenge keeps the lost factor, whatever happens to the version below.
            _engine.DropSessionsWith(lost);
            ((ITrustEpoch)_engine).Bump("factor_revoked");
            try
            {
                var active = _rules.Active;
                if (active.EnabledFactors.Has(lost) && _rules.Status is RuleLoadStatus.Ok or RuleLoadStatus.Genesis)
                {
                    var left = Enum.GetValues<FactorId>().Where(f => f != lost && active.EnabledFactors.Has(f)).Aggregate(FactorSet.None, (set, f) => set.With(f));
                    _rules.Save(active with { EnabledFactors = left }, proofWithTheOtherTwo.ChallengeId);
                }
            }
            finally
            {
                ReloadAndRaise();
            }

            _alerts.Raise(new TrustAlert(TrustAlertKind.SensitiveAccess, "trust.factor.revoked", $"Factor {lost} was revoked.", now));
            return true;
        }
    }

    private ZoneDecision Decide(RuleChangeRequest change, OperationProof? proof)
    {
        if (_rules.Status is not (RuleLoadStatus.Ok or RuleLoadStatus.Genesis))
        {
            throw new TrustException("rules_unavailable");
        }

        var active = _rules.Active;
        var proposed = change.Proposed;
        EnsureOpenable(active, proposed);
        EnsureSignable(active, proposed);
        var kind = RuleDiff.Classify(active, proposed);
        var text = Text(kind, change);
        if (IsFirstFactor(active, proposed))
        {
            return Bootstrap(change, proposed);
        }

        var session = _engine.Current();
        var op = kind == ChangeKind.Tighten ? ZoneOperation.Tighten : ZoneOperation.Loosen;
        var decision = active.Authorize(ZoneIds.Rules, session.Place, op, session, new AuthorizationContext(text, _time.GetUtcNow(), Proof: proof), insideResolvedScope: false);
        if (decision is not (ZoneDecision.Allowed or ZoneDecision.Delayed))
        {
            return decision;
        }

        // Claimed before anything is signed or queued: a proof used once cannot queue two loosenings.
        if (proof is not null && !_engine.TryConsumeOperationProof(proof))
        {
            var req = active.RequirementFor(ZoneIds.Rules, session.Place, op);
            return req.Kind == RequirementKind.Proof
                ? new ZoneDecision.NeedsProof(req.AnyOf, req.MinLevel, text, req.OperationSignature, req.Notify)
                : new ZoneDecision.PhoneApproval(text, req.Notify);
        }

        if (decision is ZoneDecision.Delayed delayed)
        {
            var newest = _store.ListRuleVersionsNewestFirst(1).FirstOrDefault() ?? throw new TrustException("rules_unavailable");
            var body = proposed.ToCanonicalJson();
            using var bodyDocument = JsonDocument.Parse(body);
            var payload = JsonSerializer.Serialize(new PendingPayload(newest.Seq, newest.BodySha256, proof?.ChallengeId, RuleSigning.Sha256Hex(body), bodyDocument.RootElement.Clone()));
            var queued = _pending.Enqueue(new PendingRequest(ApplyKind, Label(kind, change.Summary), payload), delayed.Wait);
            _audit.Write("trust", "trust.rules.change", "ok", detail: $"queued={queued.Id};kind={kind};waitseconds={((long)delayed.Wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)}");
            return delayed with { PendingId = queued.Id };
        }

        Activate(proposed, proof?.ChallengeId);
        return decision;
    }

    // The body is embedded as JSON, not as an escaped string: the stored payload has a size cap.
    private sealed record PendingPayload(long BaseSeq, string BaseSha256, string? ProofRef, string BodySha256, JsonElement Body);

    /// <summary>The handler of a delayed change: the shutdown token is deliberately ignored (a change half applied is worse than one finished).</summary>
    private Task ApplyPendingAsync(PendingChange item, CancellationToken shutdown)
    {
        _ = shutdown;
        var payload = JsonSerializer.Deserialize<PendingPayload>(item.PayloadJson);
        if (payload is null || string.IsNullOrEmpty(payload.BaseSha256) || string.IsNullOrEmpty(payload.BodySha256) || payload.Body.ValueKind != JsonValueKind.Object)
        {
            throw new TrustException("payload_invalid");
        }

        lock (_gate)
        {
            var newest = _store.ListRuleVersionsNewestFirst(1).FirstOrDefault();
            if (_rules.Status is not (RuleLoadStatus.Ok or RuleLoadStatus.Genesis) || newest is null || newest.Seq != payload.BaseSeq
                || !string.Equals(newest.BodySha256, payload.BaseSha256, StringComparison.Ordinal) || _rules.Active.Version != newest.Seq)
            {
                throw new TrustException("base_changed");
            }

            // The proposed body is re-parsed from the stored text and judged again against what is active now, then signed by the registered signer only.
            var proposed = ZoneRuleSet.Parse(payload.Body.GetRawText());
            if (!string.Equals(RuleSigning.Sha256Hex(proposed.ToCanonicalJson()), payload.BodySha256, StringComparison.Ordinal))
            {
                throw new TrustException("payload_invalid");
            }

            EnsureOpenable(_rules.Active, proposed);
            EnsureSignable(_rules.Active, proposed);
            Activate(proposed, payload.ProofRef);
        }

        return Task.CompletedTask;
    }

    private void Activate(ZoneRuleSet proposed, string? proofRef)
    {
        var before = _store.ListRuleVersionsNewestFirst(1).FirstOrDefault()?.Seq;
        Exception? failure = null;
        try
        {
            _rules.Save(proposed, proofRef);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex;
        }

        // A row appended and then a failing audit write still counts: the epoch moves, the chain reloads (and raises if it cannot verify).
        if (failure is null || _store.ListRuleVersionsNewestFirst(1).FirstOrDefault()?.Seq != before)
        {
            try
            {
                if (proposed.Enforcement == TrustEnforcement.Enforce)
                {
                    // After the version is stored: a marker without its version would only lock the rules down, never open them.
                    Directory.CreateDirectory(_paths.TrustDirectory);
                    File.WriteAllText(_paths.TrustEnforcedMarkerPath, "enforced");
                }

                ((ITrustEpoch)_engine).Bump("rules_activated");
            }
            finally
            {
                ReloadAndRaise();
            }
        }

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private ZoneDecision Bootstrap(RuleChangeRequest change, ZoneRuleSet proposed)
    {
        var factor = Enum.GetValues<FactorId>().Single(f => proposed.EnabledFactors.Has(f) && !_rules.Active.EnabledFactors.Has(f));
        if (change.EnrollmentChallengeId is null || !_engine.TryConsumeEnrollment(change.EnrollmentChallengeId, factor))
        {
            throw new TrustException("enrollment_proof_required");
        }

        _audit.Write("trust", "trust.rules.change", "ok", detail: $"bootstrap_factor={factor}");
        Activate(proposed, change.EnrollmentChallengeId);
        _alerts.Raise(new TrustAlert(TrustAlertKind.SensitiveAccess, "trust.rules.factor_enabled", $"Factor {factor} was turned on.", _time.GetUtcNow()));
        return new ZoneDecision.Allowed(Notify: true);
    }

    /// <summary>While in Shadow, exactly one factor added and nothing else changed: no wait, but the proof of that factor itself.</summary>
    private bool IsFirstFactor(ZoneRuleSet active, ZoneRuleSet proposed)
    {
        var added = Enum.GetValues<FactorId>().Where(f => proposed.EnabledFactors.Has(f) && !active.EnabledFactors.Has(f)).ToList();
        // A revoked factor never comes back through the no-wait bootstrap (it needs the full path and its wait).
        return active.Enforcement == TrustEnforcement.Shadow && added.Count == 1 && _store.GetFactorState(added[0]).RevokedAt is null && proposed.EnabledFactors.Contains(active.EnabledFactors)
            && string.Equals((proposed with { Version = active.Version, EnabledFactors = active.EnabledFactors }).ToCanonicalJson(), active.ToCanonicalJson(), StringComparison.Ordinal);
    }

    /// <summary>Refused before any proof is spent: the strongest registered signer must be user-presence and the anchor must exist to go Shadow to Enforce.</summary>
    private void EnsureSignable(ZoneRuleSet active, ZoneRuleSet proposed)
    {
        if (proposed.Enforcement != TrustEnforcement.Enforce || active.Enforcement == TrustEnforcement.Enforce)
        {
            return;
        }

        if (_signers.Length == 0)
        {
            throw new TrustException("no_rule_signer");
        }

        if (_signers.Max(s => s.Assurance) != SignerAssurance.UserPresence)
        {
            throw new TrustException("signer_without_user_presence");
        }

        if (!_anchor.IsAvailable)
        {
            throw new TrustException("rules_anchor_unavailable");
        }
    }

    /// <summary>V7: no cell that can be opened today may become unopenable, and no level lifetime may be shorter than a challenge. Only revocation is exempt.</summary>
    private static void EnsureOpenable(ZoneRuleSet active, ZoneRuleSet proposed)
    {
        var minimum = TrustDefaults.ChallengeLifetime;
        if (proposed.Durations.L3 < minimum || proposed.Durations.L2 < minimum || proposed.Durations.L1 < minimum)
        {
            throw new TrustException("rules_unopenable");
        }

        var keys = active.Cells.Concat(proposed.Cells).Select(c => (c.Zone, c.Place, c.Op)).Distinct();
        if (keys.Any(k => Openable(active.RequirementFor(k.Zone, k.Place, k.Op), active.EnabledFactors, 0) && !Openable(proposed.RequirementFor(k.Zone, k.Place, k.Op), proposed.EnabledFactors, 0)))
        {
            throw new TrustException("rules_unopenable");
        }
    }

    private static bool Openable(ZoneRequirement r, FactorSet enabled, int depth)
    {
        var inside = r.Kind switch
        {
            RequirementKind.None => true,
            RequirementKind.Proof => r.AnyOf.Any(set => set.Mask != 0 && enabled.Contains(set)),
            _ => enabled.Has(FactorId.A),
        };
        return inside && (r.Exemption == ScopeExemption.None || (r.OutsideScope is { } outside && depth < 4 && Openable(outside, enabled, depth + 1)));
    }

    /// <summary>The only place that reloads: a failed load raises the red alarm once (the provider itself never knows the alarm).</summary>
    private RuleLoadResult ReloadAndRaise()
    {
        var result = _rules.Reload();
        if (result.IsFailed)
        {
            _alarm.Raise(RedAlarmReason.RulesSignatureInvalid, result.FailureReason!);
        }

        return result;
    }

    private void BestEffortAudit(string action, string outcome, string detail)
    {
        try
        {
            _audit.Write("trust", action, outcome, detail: detail);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The refusal itself already stands; the record is best effort here.
        }
    }

    private static string Display(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new TrustException("invalid_summary");
        }

        var builder = new StringBuilder();
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(summary.Trim());
        while (elements.MoveNext() && builder.Length + ((string)elements.Current).Length <= 160)
        {
            builder.Append((string)elements.Current);
        }

        return builder.ToString();
    }
}
