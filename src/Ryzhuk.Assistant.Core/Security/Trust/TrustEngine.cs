using System.Buffers;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Quarantine;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// The only place a trust level rises: <see cref="SubmitProofAsync"/> with a verified, non-duress proof. Sessions live in memory only
/// (a restart means L0); time comes only from the injected clock; a store error, an unknown state or a failed audit write never
/// raises a level and never applies a change. Every state a proof depends on (challenge, security epoch, alarm, factor lock) is
/// checked again inside the write that raises the level, because the verifier ran outside the lock.
/// </summary>
public sealed partial class TrustEngine(FactorRegistry factors, TrustStore store, ITrustSettingsSource settings, ITrustRequestContext request,
    ITrustAlertSink alerts, AuditLedger audit, TimeProvider time, ISilentAlarmSender? silent = null) : ITrustEngine, IIdentitySuspicion, ITrustEpoch
{
    private const int MaxPayloadBytes = 4096;
    private const int MaxRawTextChars = TrustDefaults.MaxTransactionText * 4;
    private const int MaxRawReasonChars = 65_536;
    private const string InvalidText = "invalid_transaction_text";

    private readonly FactorRegistry _factors = factors ?? throw new ArgumentNullException(nameof(factors));
    private readonly TrustStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly ITrustSettingsSource _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ITrustRequestContext _request = request ?? throw new ArgumentNullException(nameof(request));
    private readonly ITrustAlertSink _alerts = alerts ?? throw new ArgumentNullException(nameof(alerts));
    private readonly AuditLedger _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private readonly TrustSessionTable _table = new();
    private long _securityEpoch;
    private long _duressEpoch;
    private bool _suspicionOpen;
    private bool _shownSuspicionOpen;

    public long SecurityEpoch => Interlocked.Read(ref _securityEpoch);

    public long DuressEpoch => Interlocked.Read(ref _duressEpoch);

    public TrustSnapshot Current() => Snapshot(real: true);

    public TrustSnapshot Shown() => Snapshot(real: false);

    public TrustSnapshot? Peek(string sessionKey)
    {
        if (string.IsNullOrEmpty(sessionKey))
        {
            return null;
        }

        var lockdown = _store.GetAlarm().Kind;
        var now = _time.GetUtcNow();
        lock (_table.Gate)
        {
            var entry = _table.Find(sessionKey, now);
            return entry is null || entry.Real.Level == TrustLevel.L0 ? null : Build(sessionKey, entry.Place, entry.Real, lockdown, _suspicionOpen);
        }
    }

    public ProofChallenge IssueChallenge(string transactionText) => Issue(transactionText, enrollment: null);

    internal ProofChallenge IssueEnrollmentChallenge(FactorId factor)
    {
        if (!Enum.IsDefined(factor))
        {
            throw new ArgumentOutOfRangeException(nameof(factor));
        }

        return Issue($"Enroll factor {factor}", factor);
    }

    public async ValueTask<ProofResult> SubmitProofAsync(FactorProof proof, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ct.ThrowIfCancellationRequested();
        var ctx = ReadContext();
        var durations = _settings.Durations;
        var enabled = _settings.EnabledFactors;
        var now = _time.GetUtcNow();
        ChallengeEntry? entry = null;
        IFactorVerifier? verifier = null;
        string? rejection = null;
        var outcomeOnRejection = FactorOutcome.Rejected;
        var revocation = Enum.IsDefined(proof.Factor) ? RevocationOf(proof.Factor) : Revocation.Active;
        lock (_table.Gate)
        {
            entry = proof.ChallengeId is null ? null : _table.FindChallenge(proof.ChallengeId);
            if (!Enum.IsDefined(proof.Factor))
            {
                rejection = "unknown_factor";
            }
            else if (proof.Payload.Length > MaxPayloadBytes)
            {
                rejection = "payload_too_large";
            }
            else if (entry is null || entry.Closed || now >= entry.Challenge.ExpiresAt)
            {
                rejection = entry is null ? "challenge_unknown" : entry.Closed ? "challenge_closed" : "challenge_expired";
            }
            else if (entry.Epoch != SecurityEpoch)
            {
                // Issued under an older security state: dead even if it is still in the table (defence in depth next to ClearChallenges).
                rejection = "challenge_stale_epoch";
            }
            else if (entry.Binding != Binding(ctx) || entry.Challenge.Place != ctx.Place)
            {
                rejection = "challenge_mismatch";
            }
            else if (revocation != Revocation.Active)
            {
                // A revoked factor is never verified again, enrollment included; an unreadable record fails closed.
                (rejection, outcomeOnRejection) = revocation == Revocation.Revoked ? ("factor_revoked", FactorOutcome.Disabled) : ("store_unavailable", FactorOutcome.Unavailable);
            }
            else if (entry.Enrollment is { } only && only != proof.Factor)
            {
                rejection = "enrollment_factor_only";
            }
            else if (entry.Claimed.Contains(proof.Factor))
            {
                rejection = "factor_repeated";
            }
            else if (entry.Enrollment is null && !enabled.Has(proof.Factor))
            {
                (rejection, outcomeOnRejection) = ("factor_disabled", FactorOutcome.Disabled);
            }
            else if ((verifier = _factors.Get(proof.Factor)) is null)
            {
                (rejection, outcomeOnRejection) = ("no_verifier", FactorOutcome.Unavailable);
            }
            else
            {
                entry.Claimed.Add(proof.Factor);
            }
        }

        if (rejection is not null || entry is null || verifier is null)
        {
            return Finish(ctx, proof.Factor, outcomeOnRejection, "trust.proof.rejected", rejection ?? "challenge_unknown", entry?.Challenge.ChallengeId);
        }

        FactorVerification verification;
        try
        {
            verification = await verifier.VerifyAsync(entry.Challenge, proof, ct).ConfigureAwait(false);
            if (verification is null || verification.Factor != proof.Factor || !Enum.IsDefined(verification.Outcome))
            {
                verification = new FactorVerification(proof.Factor, FactorOutcome.Unavailable);
            }
        }
        catch (OperationCanceledException)
        {
            Release(entry, proof.Factor);
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            verification = new FactorVerification(proof.Factor, FactorOutcome.Unavailable);
        }

        switch (verification.Outcome)
        {
            case FactorOutcome.Rejected or FactorOutcome.Locked:
                var failures = _store.RecordProofFailure(proof.Factor, _time.GetUtcNow());
                if (failures >= TrustDefaults.RedAlarmFailures && _store.GetAlarm().Kind != LockdownKind.RedAlarm)
                {
                    RaiseRedAlarm(RedAlarmReason.TooManyFailedProofs, "failed_proofs");
                }

                var result = Finish(ctx, proof.Factor, verification.Outcome, "trust.proof.rejected", verification.Outcome == FactorOutcome.Locked ? "factor_locked" : "proof_rejected", entry.Challenge.ChallengeId);
                // The fifth wrong code sets the lock and says so at once (DEC-045): Rejected carries LockedUntil, a retry during the lock gives Locked.
                if (verification.Outcome == FactorOutcome.Locked || verification.LockedUntil is not null)
                {
                    _alerts.Raise(new TrustAlert(TrustAlertKind.FactorLocked, "trust.factor_locked", $"Factor {proof.Factor} is locked", _time.GetUtcNow()));
                }

                return result;
            case FactorOutcome.Verified:
                return Commit(ctx, entry, proof.Factor, verification.Duress, durations);
            default:
                Release(entry, proof.Factor);
                return Finish(ctx, proof.Factor, verification.Outcome, "trust.proof.unavailable", verification.Outcome == FactorOutcome.Disabled ? "factor_disabled" : "verifier_unavailable", entry.Challenge.ChallengeId);
        }
    }

    public bool TryConsumeOperationProof(OperationProof proof)
    {
        if (proof is null)
        {
            return false;
        }

        var ctx = ReadContext();
        var now = _time.GetUtcNow();
        lock (_table.Gate)
        {
            var entry = _table.FindChallenge(proof.ChallengeId);
            var own = entry?.Operation;
            if (entry is null || own is null || entry.Closed || entry.Epoch != SecurityEpoch || now >= own.VerifiedAt + TrustSessionTable.OperationLifetime
                || own.ChallengeId != proof.ChallengeId || own.SessionKey != proof.SessionKey || own.TransactionTextSha256 != proof.TransactionTextSha256
                || own.Factors != proof.Factors || own.Place != proof.Place || own.VerifiedAt != proof.VerifiedAt
                || own.SessionKey != Binding(ctx) || own.Place != ctx.Place)
            {
                return false;
            }

            // Claimed before anything is done with it: a second caller finds the challenge closed.
            entry.Closed = true;
            return true;
        }
    }

    public void ApplySignal(RiskSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.Kind == RiskSignalKind.Normal)
        {
            return;
        }

        var ctx = ReadContext();
        lock (_table.Gate)
        {
            if (signal.Kind is RiskSignalKind.NewDevice or RiskSignalKind.NewNetwork)
            {
                _table.Remove(ctx.Key);
                _table.RemoveChallengesOf(Binding(ctx));
            }
            else
            {
                // IntegrityFailed, and any signal this build does not know: lower everything (fail closed).
                _table.ClearSessions();
                _table.ClearChallenges();
            }
        }

        Audit("trust.signal", "deny", $"kind={signal.Kind};code={Code(signal.ReasonCode)}");
    }

    public void Suspect(string reason, string reporter)
    {
        var text = CleanReason(reason);
        var who = Code(reporter);
        var now = _time.GetUtcNow();
        lock (_table.Gate)
        {
            foreach (var session in _table.Sessions)
            {
                session.Real = CapAtL1(session.Real);
                session.Shown = CapAtL1(session.Shown);
            }

            _table.ClearChallenges();
            _suspicionOpen = true;
            _shownSuspicionOpen = true;
            Interlocked.Increment(ref _securityEpoch);
        }

        // The lowering is done; the record and the notice must both be attempted, and a failure of either is reported afterwards.
        Exception? failure = null;
        try
        {
            Audit("trust.suspect", "deny", $"reporter={who};reason={text}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex;
        }

        try
        {
            _alerts.Raise(new TrustAlert(TrustAlertKind.Suspicion, "trust.suspicion", text, now));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure ??= ex;
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    void ITrustEpoch.Bump(string reason)
    {
        lock (_table.Gate)
        {
            // Outstanding challenges were issued under the old security state: they die with it.
            Interlocked.Increment(ref _securityEpoch);
            _table.ClearChallenges();
        }

        Audit("trust.epoch", "ok", $"epoch={SecurityEpoch};reason={Code(reason)}");
    }

    void ITrustEpoch.BumpDuress()
    {
        Interlocked.Increment(ref _duressEpoch);
        Audit("trust.epoch", "ok", "kind=duress");
    }

    private static LevelState CapAtL1(LevelState state) =>
        state.Level <= TrustLevel.L1 ? state : new LevelState(TrustLevel.L1, state.Factors.Has(FactorId.C) ? FactorSet.Of(FactorId.C) : FactorSet.None, state.ExpiresAt);

    private static string Binding(Context ctx) => ctx.Ephemeral ? "ephemeral:bearer" : "session:" + ctx.Key;

    private static string SessionRef(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();

    /// <summary>A short token of letters, digits and <c>._:-</c>; anything else becomes <c>unknown</c>, so audit details stay one clean line of codes.</summary>
    private static string Code(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-') ? value : "unknown";

    private Context ReadContext()
    {
        var key = _request.SessionKey;
        var place = Enum.IsDefined(_request.Place) ? _request.Place : Place.Sconosciuto;
        // No usable key: the request cannot own a session, so it is ephemeral (fail closed).
        return new Context(key ?? string.Empty, place, _request.IsEphemeral || string.IsNullOrEmpty(key));
    }

    private TrustSnapshot Snapshot(bool real)
    {
        var ctx = ReadContext();
        var lockdown = _store.GetAlarm().Kind;
        var now = _time.GetUtcNow();
        lock (_table.Gate)
        {
            return Build(ctx.Key, ctx.Place, StateOf(ctx, now, real), real ? lockdown : ShownLockdown(lockdown), real ? _suspicionOpen : _shownSuspicionOpen);
        }
    }

    private LevelState StateOf(Context ctx, DateTimeOffset now, bool real)
    {
        if (ctx.Ephemeral || _table.Find(ctx.Key, now) is not { } entry || entry.Place != ctx.Place)
        {
            return LevelState.None;
        }

        return real ? entry.Real : entry.Shown;
    }

    /// <summary>The client never sees a duress lockdown: it is shown as none (VO-21).</summary>
    private static LockdownKind ShownLockdown(LockdownKind lockdown) => lockdown == LockdownKind.Duress ? LockdownKind.None : lockdown;

    private TrustSnapshot Build(string key, Place place, LevelState state, LockdownKind lockdown, bool freshProofRequired) =>
        new(key, place, state.Level, state.Level == TrustLevel.L0 ? FactorSet.None : state.Factors, state.Level == TrustLevel.L0 ? null : state.ExpiresAt, freshProofRequired, lockdown);

    private ProofChallenge Issue(string? transactionText, FactorId? enrollment)
    {
        var text = NormalizeTransactionText(transactionText);
        var ctx = ReadContext();
        var now = _time.GetUtcNow();
        var challenge = new ProofChallenge(RandomNumberGenerator.GetHexString(32, lowercase: true), text, RandomNumberGenerator.GetBytes(32), ctx.Place, now, now + TrustDefaults.ChallengeLifetime);
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        lock (_table.Gate)
        {
            _table.AddChallenge(new ChallengeEntry(challenge, Binding(ctx), enrollment, sha, SecurityEpoch, _table.NextOrder()), now);
        }

        return challenge;
    }

    private void Release(ChallengeEntry entry, FactorId factor)
    {
        lock (_table.Gate)
        {
            entry.Claimed.Remove(factor);
        }
    }

    /// <summary>The write that may raise a level: every dependency is checked again here, the audit record comes first, the mutation last.</summary>
    private ProofResult Commit(Context ctx, ChallengeEntry entry, FactorId factor, bool duressFromVerifier, TrustDurations durations)
    {
        lock (_table.Gate)
        {
            try
            {
                var now = _time.GetUtcNow();
                var alarm = _store.GetAlarm();
                var state = _store.GetFactorState(factor);
                var locked = state.LockedUntil is { } until && now < until;
                var revoked = state.RevokedAt is not null;
                var stale = _table.FindChallenge(entry.Challenge.ChallengeId) != entry || entry.Closed || now >= entry.Challenge.ExpiresAt || entry.Epoch != SecurityEpoch;
                var id = entry.Challenge.ChallengeId;
                if (stale || locked || revoked)
                {
                    entry.Claimed.Remove(factor);
                    var code = stale ? "challenge_closed" : revoked ? "factor_revoked" : "factor_locked";
                    Audit("trust.proof.rejected", "deny", $"code={code};factor={factor};challenge={id}");
                    return Result(ctx, now, alarm.Kind, stale ? FactorOutcome.Rejected : revoked ? FactorOutcome.Disabled : FactorOutcome.Locked, factor, null);
                }

                // A duress proof, any proof after one on the same challenge, or a proof that does not close a duress lockdown, is shown as a true one and never raises the real level.
                var shownVerified = entry.ShownVerified.With(factor);
                var verified = entry.Verified.With(factor);
                var proves = entry.Enrollment is null;
                var shownOnly = duressFromVerifier || entry.DuressSeen || (alarm.Kind == LockdownKind.Duress && !(proves && ClosesAlarm(verified, ctx.Place)));
                if (shownOnly)
                {
                    // The real levels go to L0 before any audit write (like the red alarm): a failing write never leaves a level up.
                    if (duressFromVerifier)
                    {
                        entry.DuressSeen = true;
                        EnterDuress(DuressSource.Pin);
                    }

                    Audit("trust.proof.duress", "deny", $"factor={factor};challenge={id};place={ctx.Place};session={SessionRef(ctx.Key)}");
                    CloseSuspicion(entry, factor, genuine: false);
                    entry.ShownVerified = shownVerified;
                    if (!duressFromVerifier)
                    {
                        entry.Verified = verified;
                    }

                    if (proves && !ctx.Ephemeral)
                    {
                        var session = _table.GetOrAdd(ctx.Key, ctx.Place, now);
                        session.Shown = Raise(session.Shown.At(now), shownVerified, ctx.Place, durations, now);
                    }

                    return Result(ctx, now, duressFromVerifier && alarm.Kind != LockdownKind.RedAlarm ? LockdownKind.Duress : alarm.Kind, FactorOutcome.Verified, factor, null);
                }

                Audit("trust.proof.verified", "allow", $"factor={factor};challenge={id};place={ctx.Place};session={SessionRef(ctx.Key)};textsha256={entry.TextSha256};enrollment={!proves}");
                var lockdown = alarm.Kind;
                if (proves && lockdown != LockdownKind.None && ClosesAlarm(verified, ctx.Place))
                {
                    CloseAlarm(lockdown, now, id);
                    lockdown = LockdownKind.None;
                }

                CloseSuspicion(entry, factor, genuine: true);
                entry.Verified = verified;
                entry.ShownVerified = shownVerified;
                if (!proves)
                {
                    return Result(ctx, now, lockdown, FactorOutcome.Verified, factor, null);
                }

                entry.Operation = new OperationProof(id, Binding(ctx), entry.TextSha256, entry.Verified, ctx.Place, now);
                if (!ctx.Ephemeral)
                {
                    var session = _table.GetOrAdd(ctx.Key, ctx.Place, now);
                    session.Real = Raise(session.Real.At(now), entry.Verified, ctx.Place, durations, now);
                    session.Shown = Raise(session.Shown.At(now), entry.ShownVerified, ctx.Place, durations, now);
                }

                return Result(ctx, now, lockdown, FactorOutcome.Verified, factor, entry.Operation);
            }
            catch
            {
                entry.Claimed.Remove(factor);
                throw;
            }
        }
    }

    /// <summary>
    /// A genuine proof ends an open suspicion. A duress proof ends it only in the shown view, so the client cannot tell the two apart (VO-21)
    /// while the real flag, which decisions read, stays open.
    /// </summary>
    private void CloseSuspicion(ChallengeEntry entry, FactorId factor, bool genuine)
    {
        if (entry.Enrollment is not null)
        {
            return;
        }

        if (genuine && _suspicionOpen)
        {
            Audit("trust.suspect.closed", "ok", $"factor={factor};challenge={entry.Challenge.ChallengeId}");
            _suspicionOpen = false;
            _shownSuspicionOpen = false;
        }
        else if (!genuine && _shownSuspicionOpen)
        {
            Audit("trust.suspect.shown_closed", "deny", $"factor={factor};challenge={entry.Challenge.ChallengeId}");
            _shownSuspicionOpen = false;
        }
    }

    private static LevelState Raise(LevelState current, FactorSet verified, Place place, TrustDurations durations, DateTimeOffset now)
    {
        var candidate = TrustLevelCalculator.LevelFor(verified, place);
        var lifetime = durations.For(candidate);
        if (candidate == TrustLevel.L0 || candidate < current.Level || lifetime <= TimeSpan.Zero)
        {
            return current;
        }

        // A weaker proof never extends a higher level; an equal one restarts the lifetime.
        var factorsHeld = candidate == current.Level ? current.Factors : FactorSet.None;
        return new LevelState(candidate, new FactorSet((byte)(factorsHeld.Mask | verified.Mask)), now + lifetime);
    }

    private ProofResult Result(Context ctx, DateTimeOffset now, LockdownKind lockdown, FactorOutcome outcome, FactorId factor, OperationProof? operation)
    {
        // Called with the gate held. Both views are rebuilt from the table, so a result is exactly what Current and Shown now say.
        return new ProofResult(
            Build(ctx.Key, ctx.Place, StateOf(ctx, now, real: true), lockdown, _suspicionOpen),
            Build(ctx.Key, ctx.Place, StateOf(ctx, now, real: false), ShownLockdown(lockdown), _shownSuspicionOpen),
            [new FactorVerification(factor, outcome)],
            operation);
    }

    private ProofResult Finish(Context ctx, FactorId factor, FactorOutcome outcome, string action, string code, string? challengeId)
    {
        var lockdown = _store.GetAlarm().Kind;
        Audit(action, outcome == FactorOutcome.Verified ? "allow" : "deny", $"code={code};factor={factor};challenge={challengeId ?? "none"};place={ctx.Place}");
        lock (_table.Gate)
        {
            return Result(ctx, _time.GetUtcNow(), lockdown, outcome, factor, null);
        }
    }

    private void Audit(string action, string outcome, string detail) => _audit.Write("trust", action, outcome, detail: detail);

    private static string CleanReason(string? reason)
    {
        var raw = reason is null ? string.Empty : reason.Length > MaxRawReasonChars ? reason[..MaxRawReasonChars] : reason;
        var clean = new StringBuilder(raw.Length);
        foreach (var rune in raw.EnumerateRunes())
        {
            clean.Append(IsInvisibleOrControl(rune) ? ' ' : rune.ToString());
        }

        var redacted = StoredSecretRedaction.Default.Text(clean.ToString().Trim());
        var kept = new StringBuilder();
        var count = 0;
        foreach (var rune in redacted.EnumerateRunes())
        {
            if (++count > TrustDefaults.MaxReason)
            {
                break;
            }

            kept.Append(rune.ToString());
        }

        return kept.ToString();
    }

    internal static bool IsInvisibleOrControl(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
        || rune.Value is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    /// <summary>NFC, non-empty, at most 500 code points, no control, format, separator or invisible code point: the phone shows exactly what is signed.</summary>
    private static string NormalizeTransactionText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxRawTextChars || !IsWellFormed(text))
        {
            throw new TrustException(InvalidText);
        }

        // The host runs with InvariantGlobalization, where Normalize is a no-op: the shared composition table makes e + U+0301 equal U+00E9.
        var normalized = CanonicalComposition.Compose(text.Normalize(NormalizationForm.FormC));
        var count = 0;
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (++count > TrustDefaults.MaxTransactionText || IsInvisibleOrControl(rune))
            {
                throw new TrustException(InvalidText);
            }
        }

        return normalized;
    }

    private static bool IsWellFormed(string text)
    {
        var span = text.AsSpan();
        while (!span.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(span, out _, out var consumed) != OperationStatus.Done)
            {
                return false;
            }

            span = span[consumed..];
        }

        return true;
    }

    private readonly record struct Context(string Key, Place Place, bool Ephemeral);
}
