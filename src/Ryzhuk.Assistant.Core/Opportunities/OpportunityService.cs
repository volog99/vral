using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>
/// Opportunity register service (TASK-045e): validates, scores deterministically (<see cref="OpportunityScore"/>), runs every registered
/// <see cref="IOpportunityRuleCheck"/> and records. The audit record ("opportunity.created|rescored|status_changed|rejected|refused") carries
/// ids, score and status only, never the title, the evidence links or free text. The audit write happens inside the store transaction, so a
/// failing audit write rolls the change back (fail closed). It starts no mission and calls no model. Access control belongs to the API layer.
/// </summary>
public sealed class OpportunityService
{
    public const int MaxTitleLength = 200;
    public const int MaxCategoryLength = 40;
    public const int MaxLinks = 20;
    public const int MaxLinkLength = 500;
    public const int MaxReasonLength = 500;
    public const int MinDistinctDomains = 2;

    private const string DefaultActor = "owner";

    private readonly OpportunityStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;

    private readonly IReadOnlyList<IOpportunityRuleCheck> _checks;
    private readonly CandidateCardConfigSource _cardConfig;
    private readonly CandidateProfileSource _profiles;

    public OpportunityService(OpportunityStore store, AuditLedger audit, TimeProvider time, IEnumerable<IOpportunityRuleCheck> checks, CandidateCardConfigSource? cardConfig = null, CandidateProfileSource? profiles = null)
    {
        _cardConfig = cardConfig ?? new CandidateCardConfigSource();
        _profiles = profiles ?? new CandidateProfileSource();
        _store = store;
        _audit = audit;
        _time = time;
        _checks = [.. checks];
    }

    /// <param name="scoutRunId">Set by the scout: the new id is recorded on that run's claim in the same transaction as the insert.</param>
    /// <param name="scoutClaimAt">The stamp of the claim the scout holds; if the claim was taken over meanwhile nothing is created.</param>
    /// <exception cref="ScoutClaimLostException">The scout's claim on the run is no longer its own.</exception>
    public Opportunity Create(OpportunityInput input, string actor = DefaultActor, CancellationToken ct = default, string? scoutRunId = null, string? scoutClaimAt = null)
    {
        ct.ThrowIfCancellationRequested();
        var score = ValidateAndScore(input, null, actor);
        var now = _time.GetUtcNow();
        var row = new Opportunity(
            OpportunityStore.NewId(), input.Category, input.Title, [.. input.Evidence], input.CostEur, input.ExpectedRevenue90dEur, input.Probability, input.OwnerHours,
            input.TimeToFirstEuroDays, input.Risk, input.Fit, OpportunityStatuses.Candidate, score, now, now, null);
        if (!_store.Insert(row, actor, saved => Audit("opportunity.created", saved, actor, ct), scoutRunId, scoutClaimAt))
        {
            throw new ScoutClaimLostException();
        }

        return row;
    }

    /// <summary>Replaces every input field of an existing opportunity, recomputes the score and appends a 'rescored' history entry; the status is kept.</summary>
    public Opportunity Update(string id, OpportunityInput input, string actor = DefaultActor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var score = ValidateAndScore(input, id, actor);
        var now = _time.GetUtcNow();
        return Mutate(id, "rescored", "opportunity.rescored", actor, ct, current => current with
        {
            Category = input.Category,
            Title = input.Title,
            Evidence = [.. input.Evidence],
            CostEur = input.CostEur,
            ExpectedRevenue90dEur = input.ExpectedRevenue90dEur,
            Probability = input.Probability,
            OwnerHours = input.OwnerHours,
            TimeToFirstEuroDays = input.TimeToFirstEuroDays,
            Risk = input.Risk,
            Fit = input.Fit,
            Score = score,
            UpdatedAt = now,
        });
    }

    /// <summary>Moves to candidate or shortlisted; 'experimenting' only with <paramref name="allowExperimenting"/>; rejection goes through <see cref="Reject"/>.</summary>
    public Opportunity SetStatus(string id, string status, bool allowExperimenting = false, string actor = DefaultActor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (status is null || !OpportunityStatuses.IsKnown(status) || status == OpportunityStatuses.Rejected || (status == OpportunityStatuses.Experimenting && !allowExperimenting))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidStatus, "Status not allowed for this caller.");
        }

        var now = _time.GetUtcNow();
        return Mutate(id, "status_changed", "opportunity.status_changed", actor, ct, current => current with { Status = status, RejectedReason = null, UpdatedAt = now });
    }

    public Opportunity Reject(string id, string? reason, string actor = DefaultActor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (reason is not null && (reason.Length > MaxReasonLength || reason.Any(IsForbiddenControl)))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidReason, $"The reason is at most {MaxReasonLength} characters of plain text.");
        }

        var now = _time.GetUtcNow();
        var stored = string.IsNullOrWhiteSpace(reason) ? null : reason;
        return Mutate(id, "status_changed", "opportunity.rejected", actor, ct, current => current with { Status = OpportunityStatuses.Rejected, RejectedReason = stored, UpdatedAt = now });
    }

    public Opportunity? Get(string id) => _store.Get(id);

    /// <summary>Highest score first. A null <paramref name="status"/> hides rejected rows; ask for 'rejected' explicitly to see them.</summary>
    public IReadOnlyList<Opportunity> List(string? status, int limit)
    {
        if (status is not null && !OpportunityStatuses.IsKnown(status))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidStatus, "Unknown status filter.");
        }

        return _store.List(status, limit);
    }

    /// <summary>
    /// The six-evaluation card of a candidate (SCORE1). Value comes from the register score, cost from cost + owner hours, reliability from the audit
    /// outcomes of the same category; risks and effort need a <paramref name="profile"/> (without one the register's own risk field is the only
    /// ops_risk source and data_risk is not computable, i.e. maximum risk). The card only proposes: it changes nothing and decides nothing.
    /// </summary>
    /// <param name="profile">An explicit profile; when null the owner's <c>candidate-profiles.json</c> entry for the category is used (none = not computable).</param>
    /// <param name="session">A list of candidates passes one session (<see cref="BeginCards"/>): the config, the profiles and each category's history are then read once.</param>
    public CandidateCard Card(Opportunity row, CandidateRiskProfile? profile = null, CardSession? session = null)
    {
        profile ??= ProfileOf(row.Category, session);
        var value = new CardEstimate((int)Math.Round(row.Score, MidpointRounding.AwayFromZero), $"opp_formula score {row.Score.ToString("0.##", CultureInfo.InvariantCulture)}; {row.Evidence.Count} evidence links");
        var spend = row.CostEur + row.OwnerHours * OpportunityScore.HourlyValueEur;
        var cost = new CardEstimate((int)Math.Round(100 * spend / (spend + 100), MidpointRounding.AwayFromZero), "register cost_eur + owner_hours (no COST1 table: tokens/time/RAM not measured)");
        // The register field is the source only when there is no profile at all; a profile that cannot be evaluated stays not computable (max risk).
        var ops = profile is not null ? CandidateCardEvaluator.OpsRisk(profile) : new CardEstimate((int)Math.Round(row.Risk * 100, MidpointRounding.AwayFromZero), "register risk field");
        var config = ConfigOf(session);
        return CandidateCardEvaluator.Evaluate(value, OutcomesOf(row.Category, config, session), row.Category, CandidateCardEvaluator.DataRisk(profile), ops, cost, CandidateCardEvaluator.OwnerEffort(profile), config);
    }

    /// <summary>One request's worth of card inputs (see <see cref="CardSession"/>).</summary>
    public CardSession BeginCards() => new();

    /// <summary>
    /// Records how an executed opportunity ended (feeds the reliability of its category); the card at that moment is stored with it. The outcome row and the
    /// audit line are one transaction. Production callers: closing an experiment (<c>OpportunityExperimentService</c>); the owner endpoint is not needed.
    /// </summary>
    public void RecordOutcome(string id, bool success, string actor = DefaultActor)
    {
        var row = _store.Get(id) ?? throw new OpportunityValidationException(OpportunityCodes.NotFound, "Unknown opportunity.");
        _store.AddOutcome(
            row,
            success,
            _time.GetUtcNow(),
            () => _audit.Write(actor: actor, action: "opportunity.outcome", outcome: success ? "ok" : "fail", detail: $"id={row.Id} category={row.Category} result={(success ? "success" : "failure")} {Card(row).ToAuditText()}"));
    }

    private CandidateCardConfigResult ConfigOf(CardSession? session)
    {
        if (session is null)
        {
            return _cardConfig.Resolve();
        }

        return session.Config ??= _cardConfig.Resolve();
    }

    private CandidateRiskProfile? ProfileOf(string category, CardSession? session)
    {
        IReadOnlyDictionary<string, CandidateRiskProfile>? all;
        if (session is null)
        {
            all = _profiles.Resolve();
        }
        else
        {
            if (!session.ProfilesRead)
            {
                session.Profiles = _profiles.Resolve();
                session.ProfilesRead = true;
            }

            all = session.Profiles;
        }

        return all is not null && all.TryGetValue(category, out var profile) ? profile : null;
    }

    // Null when the history cannot be read: the reliability is then not computable (worst case), never a flattering 50.
    private OutcomeHistory? OutcomesOf(string category, CandidateCardConfigResult config, CardSession? session)
    {
        if (session is not null && session.Outcomes.TryGetValue(category, out var cached))
        {
            return cached;
        }

        OutcomeHistory? history;
        try
        {
            history = _store.OutcomeHistory(category, config.Config.ReliabilityWindow);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            history = null;
        }

        session?.Outcomes[category] = history;
        return history;
    }

    public IReadOnlyList<OpportunityHistoryEntry> History(string id) => _store.History(id);

    private Opportunity Mutate(string id, string eventName, string auditAction, string actor, CancellationToken ct, Func<Opportunity, Opportunity> change) =>
        _store.Mutate(id, eventName, actor, change, saved => Audit(auditAction, saved, actor, ct))
        ?? throw new OpportunityValidationException(OpportunityCodes.NotFound, "Unknown opportunity.");

    private void Audit(string action, Opportunity row, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _audit.Write(actor: actor, action: action, outcome: "ok", detail: $"id={row.Id} score={row.Score.ToString(CultureInfo.InvariantCulture)} status={row.Status}");
        if (action is "opportunity.status_changed" or "opportunity.rejected")
        {
            // The decision is stored together with the card it was taken on (SCORE1); in the same transaction, so a failing write rolls back.
            _audit.Write(actor: actor, action: "opportunity.card", outcome: "ok", detail: $"id={row.Id} decision={action} status={row.Status} {Card(row).ToAuditText()}");
        }
    }

    private double ValidateAndScore(OpportunityInput input, string? id, string actor)
    {
        ValidateTitle(input.Title);
        ValidateCategory(input.Category);
        ValidateEvidence(input.Evidence);
        var score = ValidateNumbers(input);
        foreach (var check in _checks)
        {
            if (check.Refuse(input) is { } code)
            {
                _audit.Write(actor: actor, action: "opportunity.refused", outcome: "deny", reason: code, detail: id is null ? string.Empty : $"id={id}");
                throw new OpportunityValidationException(code, "Refused by a rule check.");
            }
        }

        return score;
    }

    private static void ValidateTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength || title.Any(IsForbiddenControl))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidTitle, $"The title is 1..{MaxTitleLength} characters of plain text.");
        }
    }

    private static bool IsForbiddenControl(char c) => char.IsControl(c) && c is not ('\r' or '\n' or '\t');

    private static void ValidateCategory(string? category)
    {
        if (string.IsNullOrEmpty(category) || category.Length > MaxCategoryLength || !category.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidCategory, $"The category is 1..{MaxCategoryLength} characters of [a-z0-9_-].");
        }
    }

    /// <summary>Every link must be an absolute http/https URL (at most 500 chars, no whitespace or control chars); at least two distinct registrable domains (<see cref="EvidenceDomains"/>).</summary>
    private static void ValidateEvidence(IReadOnlyList<string>? evidence)
    {
        var hosts = new HashSet<string>(StringComparer.Ordinal);
        if (evidence is null || evidence.Count > MaxLinks)
        {
            throw Insufficient();
        }

        foreach (var link in evidence)
        {
            if (string.IsNullOrEmpty(link) || link.Length > MaxLinkLength || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
                || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || string.IsNullOrEmpty(uri.IdnHost))
            {
                throw Insufficient();
            }

            hosts.Add(EvidenceDomains.Of(uri.IdnHost));
        }

        if (hosts.Count < MinDistinctDomains)
        {
            throw Insufficient();
        }

        static OpportunityValidationException Insufficient() =>
            new(OpportunityCodes.InsufficientEvidence, $"Evidence needs at least {MinDistinctDomains} distinct domains, at most {MaxLinks} absolute http/https links of {MaxLinkLength} characters.");
    }

    private static double ValidateNumbers(OpportunityInput input)
    {
        static bool NonNegative(double v) => double.IsFinite(v) && v >= 0;
        static bool Unit(double v) => double.IsFinite(v) && v is >= 0 and <= 1;
        if (!NonNegative(input.CostEur) || !NonNegative(input.ExpectedRevenue90dEur) || !NonNegative(input.OwnerHours) || input.TimeToFirstEuroDays < 0
            || !Unit(input.Probability) || !Unit(input.Risk) || !Unit(input.Fit))
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidNumber, "Numbers must be finite; cost, revenue, hours, days >= 0; probability, risk, fit in 0..1.");
        }

        try
        {
            return OpportunityScore.Compute(input.CostEur, input.OwnerHours, input.ExpectedRevenue90dEur, input.Probability, input.TimeToFirstEuroDays, input.Fit, input.Risk).Score;
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new OpportunityValidationException(OpportunityCodes.InvalidNumber, "The numbers are out of range for a finite score.");
        }
    }
}

/// <summary>The scout's claim on a research run was taken over by another call while it was working; its insert was rolled back.</summary>
internal sealed class ScoutClaimLostException : Exception
{
    public ScoutClaimLostException()
        : base("The scout claim on this run is no longer held.")
    {
    }
}

/// <summary>
/// The only fixed limit the coordinator sets (owner 2026-10-16): no illegal acts, no deception or fraud. A small deterministic deny-list of
/// obviously illegal or deceptive business types (English and Italian) matched on word boundaries against category + title after
/// <see cref="LegalityTextFold"/> (explicit tables, because invariant globalization makes Unicode normalisation a no-op: mathematical, enclosed
/// and fullwidth letters, accents, combining marks and Cyrillic/Greek look-alikes fold to plain Latin; zero-width and control characters are
/// removed; whitespace, '_' and '-' read as spaces). A match, or a word that mixes Latin with Cyrillic/Greek letters (a look-alike no table knows),
/// refuses with <see cref="OpportunityCodes.LegalityFloor"/>. Words directly after "anti" ("anti-fraud") and "fraud" followed by
/// detect/prevent/protect/monitor are not matched unless an evasion verb (bypass, evade, avoid, beat, circumvent, defeat, aggirare, eludere, evitare) comes first in the phrase. Owner rules (047a) are further <see cref="IOpportunityRuleCheck"/> registrations.
/// </summary>
public sealed class OpportunityLegalityFloor : IOpportunityRuleCheck
{
    private const string Prefix = @"(?<!\banti\s)\b(?:";

    private static readonly Regex Denied = new(
        Prefix + string.Join('|',
            @"fake\s+(?:reviews?|testimonials?)",
            @"recensioni?\s+(?:false|falsa|falso|falsi|fasulle|fasulla|finte|finta)",
            @"(?:false|fasulle|finte)\s+recension[ie]",
            @"phishing",
            @"malware|ransomware|spyware|keylogger",
            @"scam(?:s|mer|mers|ming)?",
            @"truffa|truffe|truffare|truffaldin\w*",
            @"carding|carte\s+clonate|clonazione\s+(?:di\s+)?carte",
            @"fraud(?:s|ulent)?(?!\s+(?:detect|prevent|protect|monitor))|frode|frodi|fraudolent\w*",
            // An evasion verb earlier in the same phrase turns "fraud detection" from a defence into a target.
            @"(?:bypass\w*|evad\w*|avoid\w*|beat(?:ing)?|circumvent\w*|defeat\w*|aggirar\w*|elud\w*|evit\w*)\b[^.,;:!?\r\n]*?\bfraud\s+(?:detect|prevent|protect|monitor)\w*",
            @"counterfeit\w*|contraffa\w*",
            @"money\s+laundering|launder\w*\s+money|riciclaggio") + @")\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public string? Refuse(OpportunityInput input)
    {
        try
        {
            var text = input.Category + " " + input.Title;
            return LegalityTextFold.HasMixedScriptWord(text) || Denied.IsMatch(LegalityTextFold.Fold(text)) ? OpportunityCodes.LegalityFloor : null;
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            // Unreadable text cannot be shown to be legal: fail closed.
            return OpportunityCodes.LegalityFloor;
        }
    }
}
