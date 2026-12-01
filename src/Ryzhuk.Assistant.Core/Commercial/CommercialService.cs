using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;

namespace Ryzhuk.Assistant.Core.Commercial;

/// <summary>
/// The commercial cycle inside an approved experiment (TASK-047b): a minimal offer, business prospects and outreach drafts. Threat model: the assistant drafts
/// and asks, it NEVER sends anything and cannot mark anything sent (this namespace holds no HTTP, mail or Telegram client: a source-scan test enforces it).
/// A draft is sendable only when the experiment action of kind <c>contact</c> it points to is authorised RIGHT NOW (<see cref="OpportunityExperimentService.IsAuthorised"/>:
/// the owner approved it, or an ACTIVE owner rule allows it and still does): the answer is read at every read and transition, never cached. The owner sends
/// by hand and marks the draft sent; replies, losses and conversions are the owner's records too. A conversion books exactly one <c>revenue_collected</c>
/// budget entry (found again on a retry, never repeated); the collected total is read back from the budget, not stored. Free text passes the legality floor
/// (and any other registered rule check) and the secret redactor. Prospect names and addresses live only in their row: audit records, events and errors carry ids.
/// </summary>
public sealed class CommercialService
{
    public const int MaxTitle = 120;
    public const int MaxDescription = 2000;
    public const int MaxDemoUrl = 300;
    public const int MaxName = 120;
    public const int MaxAddress = 200;
    public const int MaxSource = 300;
    public const int MaxSubject = 150;
    public const int MaxBody = 3000;
    public const decimal MaxAmountEur = 1_000_000m;

    /// <summary>Contact approvals the commercial cycle may ask per experiment (any outcome), so the experiment's own action budget keeps room for the runner's plan steps.</summary>
    public const int MaxApprovalRequestsPerExperiment = 60;

    private readonly CommercialStore _store;
    private readonly OpportunityExperimentService _experiments;
    private readonly BudgetService _budget;
    private readonly BudgetStore _budgetStore;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly SecretRedactor _redactor;
    private readonly IReadOnlyList<IOpportunityRuleCheck> _checks;
    private readonly Lock _conversionGate = new();
    private readonly Lock _approvalGate = new();

    public CommercialService(
        CommercialStore store,
        OpportunityExperimentService experiments,
        BudgetService budget,
        BudgetStore budgetStore,
        AuditLedger audit,
        TimeProvider time,
        SecretRedactor redactor,
        IEnumerable<IOpportunityRuleCheck> checks)
    {
        _store = store;
        _experiments = experiments;
        _budget = budget;
        _budgetStore = budgetStore;
        _audit = audit;
        _time = time;
        _redactor = redactor;
        _checks = [.. checks];
    }

    public Offer AddOffer(string experimentId, string title, string description, decimal priceEur, string? demoUrl, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireWriter(actor);
        var experiment = RequireExperiment(experimentId, mustBeApproved: true);
        title = CommercialText.Required(title, MaxTitle, multiline: false, "title");
        description = CommercialText.Required(description, MaxDescription, multiline: true, "description");
        if (priceEur < 0 || priceEur > MaxAmountEur || decimal.Round(priceEur, 2) != priceEur)
        {
            throw new CommercialException(CommercialCodes.InvalidField, "The price is between 0 and 1000000 EUR with at most two decimals.");
        }

        demoUrl = string.IsNullOrEmpty(demoUrl) ? null : CommercialText.HttpsUrl(demoUrl, MaxDemoUrl, "demo_url");
        RequireLegal(experiment.Id, actor, title, description);
        var now = _time.GetUtcNow();
        var offer = new Offer(CommercialIds.NewOffer(), experiment.Id, Redact(title), Redact(description), priceEur, demoUrl, actor, now, now);
        return _store.InsertOffer(offer, now, actor, saved => Audit("commercial.offer_added", actor, $"experiment={saved.ExperimentId} offer={saved.Id}"));
    }

    public Prospect AddProspect(string experimentId, string name, string channel, string address, string source, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireWriter(actor);
        var experiment = RequireExperiment(experimentId, mustBeApproved: true);
        name = Redact(CommercialText.Required(name, MaxName, multiline: false, "name"));
        address = NoSecret(CommercialText.Required(address, MaxAddress, multiline: false, "address").Trim(), "address");
        source = NoSecret(CommercialText.HttpsUrl(source, MaxSource, "source"), "source");
        if (!ProspectChannels.IsKnown(channel))
        {
            throw new CommercialException(CommercialCodes.InvalidField, "The channel is email, web_form, marketplace, social or other.");
        }

        var now = _time.GetUtcNow();
        var prospect = new Prospect(CommercialIds.NewProspect(), experiment.Id, name, channel, address, source, ProspectStatuses.New, null, now, now, null, null, null);
        return Guarded(() => _store.InsertProspect(prospect, now, actor, saved => Audit("commercial.prospect_added", actor, $"experiment={saved.ExperimentId} prospect={saved.Id} channel={saved.Channel}")), actor, experiment.Id);
    }

    public OutreachDraft AddDraft(string experimentId, string prospectId, string offerId, string subject, string body, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return AddDraftCore(experimentId, prospectId, offerId, subject, body, actor, maxAssistantDraftsPerProspect: null, consumeProposal: null);
    }

    /// <summary>
    /// The one draft path (owner, assistant and <see cref="CommercialDrafter"/>): code-point check, legality floor and rule checks, redaction, store caps, status
    /// <c>draft</c>. The drafter adds its per-prospect cap and the pending proposal to consume, both checked inside the writing transaction.
    /// </summary>
    internal OutreachDraft AddDraftCore(string experimentId, string prospectId, string offerId, string subject, string body, string actor, int? maxAssistantDraftsPerProspect, string? consumeProposal)
    {
        RequireWriter(actor);
        var experiment = RequireExperiment(experimentId, mustBeApproved: true);
        if (!CommercialIds.IsProspect(prospectId) || !CommercialIds.IsOffer(offerId))
        {
            throw new CommercialException(CommercialCodes.InvalidField, "Invalid prospect or offer id.");
        }

        subject = CommercialText.Required(subject, MaxSubject, multiline: false, "subject");
        body = CommercialText.Required(body, MaxBody, multiline: true, "body");
        RequireLegal(experiment.Id, actor, subject, body);
        var now = _time.GetUtcNow();
        var draft = new OutreachDraft(CommercialIds.NewDraft(), experiment.Id, prospectId, offerId, Redact(subject), Redact(body), DraftStatuses.Draft, null, actor, now, now, null);
        return Guarded(() => _store.InsertDraft(draft, now, actor, saved => Audit("commercial.draft_added", actor, $"experiment={saved.ExperimentId} draft={saved.Id} prospect={saved.ProspectId} offer={saved.OfferId}"),
            maxAssistantDraftsPerProspect, consumeProposal), actor, experiment.Id);
    }

    /// <summary>
    /// Asks the owner to authorise the contact: a <c>contact</c> experiment action is requested (an active owner rule may answer at once, cited by the experiment
    /// service) and its id is stored on the draft. The returned draft carries the live status.
    /// </summary>
    public OutreachDraft RequestApproval(string draftId, int? stepIndex, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireWriter(actor);
        var draft = RequireDraft(draftId);
        var experiment = RequireExperiment(draft.ExperimentId, mustBeApproved: true);
        var prospect = _store.GetProspect(draft.ProspectId) ?? throw NotFound();
        if (draft.Status != DraftStatuses.Draft || ProspectStatuses.IsTerminal(prospect.Status))
        {
            throw Refuse(actor, draft.ExperimentId, new CommercialException(CommercialCodes.InvalidState, "The draft is not waiting to be submitted."));
        }

        var step = stepIndex ?? experiment.Plan.FirstOrDefault(s => s.ActionKind == ExperimentActionKinds.Contact)?.Index ?? 0;

        // The reason names ids only (never the business): a repeated ask for the same draft returns the same pending action. The commercial share of the
        // experiment's action budget is capped (count and request under one lock) so the runner keeps room for its plan steps.
        ExperimentAction action;
        lock (_approvalGate)
        {
            if (_experiments.Actions(experiment.Id).Count(IsCommercialRequest) >= MaxApprovalRequestsPerExperiment)
            {
                throw Refuse(actor, draft.ExperimentId, new CommercialException(CommercialCodes.ApprovalLimit, "This experiment has used all its contact approval requests."));
            }

            action = _experiments.RequestAction(
                experiment.Id, step, ExperimentActionKinds.Contact, 0, ReasonPrefix + $"{prospect.Id} bozza {draft.Id}", $"Possibile cliente per l'offerta {draft.OfferId}", actor, ct);
        }

        var next = _store.MutateDraft(draft.Id, "approval_requested", actor, _time.GetUtcNow(), d =>
            d.Status == DraftStatuses.Draft
                ? d with { Status = DraftStatuses.PendingApproval, ActionId = action.Id }
                : throw new CommercialException(CommercialCodes.InvalidState, "The draft is not waiting to be submitted."),
            saved => Audit("commercial.approval_requested", actor, $"experiment={saved.ExperimentId} draft={saved.Id} action={action.Id} status={action.Status}")) ?? throw NotFound();
        return Resolve(next);
    }

    /// <summary>
    /// The owner records that THEY sent the message. Refused unless the draft is approved right now (the action is re-read, a revoked rule or a closed experiment
    /// counts) and its prospect is still open. The prospect moves new -> contacted in the same transaction.
    /// </summary>
    public OutreachDraft MarkSent(string draftId, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var draft = Resolve(RequireDraft(draftId));
        if (draft.Status != DraftStatuses.Approved || draft.ActionId is null)
        {
            throw Refuse(actor, draft.ExperimentId, new CommercialException(CommercialCodes.InvalidState, "The draft is not approved: nothing can be marked as sent."));
        }

        var actionId = draft.ActionId;
        var sent = _store.Send(draft.Id, actor, _time.GetUtcNow(), (d, p) =>
        {
            // Read again inside the writing transaction: an approval revoked since the check above still stops the send.
            if (d.Status != DraftStatuses.PendingApproval || ProspectStatuses.IsTerminal(p.Status) || !_experiments.IsAuthorised(actionId))
            {
                throw new CommercialException(CommercialCodes.InvalidState, "The draft is not approved: nothing can be marked as sent.");
            }
        }, saved => Audit("commercial.draft_sent", actor, $"experiment={saved.ExperimentId} draft={saved.Id} prospect={saved.ProspectId} action={actionId}"));
        return (sent ?? throw NotFound()).Draft;
    }

    public Prospect MarkReplied(string prospectId, string actor, CancellationToken ct = default) =>
        Advance(prospectId, ProspectStatuses.Replied, "commercial.prospect_replied", actor, ct);

    public Prospect MarkLost(string prospectId, string actor, CancellationToken ct = default) =>
        Advance(prospectId, ProspectStatuses.Lost, "commercial.prospect_lost", actor, ct);

    /// <summary>
    /// The owner records a sale: books ONE <c>revenue_collected</c> budget entry (project = the experiment, description = the offer id, category = the prospect id)
    /// and then moves the prospect to converted. Idempotent on the prospect: a converted prospect is returned as is; a retry after
    /// <see cref="CommercialCodes.StateNotUpdated"/> finds the entry already booked and only finishes the state change. Once booked, the call is not cancelled.
    /// </summary>
    public Prospect MarkConverted(string prospectId, decimal amountEur, DateOnly? date, string actor, ActionOrigin origin, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        if (amountEur <= 0 || amountEur > MaxAmountEur || decimal.Round(amountEur, 2) != amountEur)
        {
            throw new CommercialException(CommercialCodes.InvalidField, "The amount is above 0 and at most 1000000 EUR with at most two decimals.");
        }

        lock (_conversionGate)
        {
            var prospect = RequireProspect(prospectId);
            if (prospect.Status == ProspectStatuses.Converted)
            {
                return prospect;
            }

            if (!ProspectStatuses.CanMove(prospect.Status, ProspectStatuses.Converted))
            {
                throw Refuse(actor, prospect.ExperimentId, new CommercialException(CommercialCodes.InvalidState, "Only a contacted prospect can be converted."));
            }

            var offerId = _store.ListDrafts(prospect.ExperimentId).Where(d => d.ProspectId == prospect.Id && d.Status == DraftStatuses.Sent).OrderBy(d => d.SentAt).Select(d => d.OfferId).LastOrDefault()
                ?? throw Refuse(actor, prospect.ExperimentId, new CommercialException(CommercialCodes.InvalidState, "No message was sent to this prospect."));
            var entryId = prospect.BudgetEntryId ?? FindBooking(prospect)?.Id ?? Book(prospect, offerId, amountEur, date, origin);
            var now = _time.GetUtcNow();
            try
            {
                return _store.MutateProspect(prospect.Id, "converted", actor, now, p =>
                    p.Status == ProspectStatuses.Converted ? p
                    : ProspectStatuses.CanMove(p.Status, ProspectStatuses.Converted)
                        ? p with { Status = ProspectStatuses.Converted, BudgetEntryId = entryId, ConvertedAt = now, RepliedAt = p.RepliedAt ?? now }
                        : throw new CommercialException(CommercialCodes.InvalidState, "Only a contacted prospect can be converted."),
                    saved => Audit("commercial.prospect_converted", actor, $"experiment={saved.ExperimentId} prospect={saved.Id} budget={entryId}")) ?? throw NotFound();
            }
            catch (Exception ex) when (IsStoreFailure(ex))
            {
                Refused("commercial.state_not_updated", actor, $"experiment={prospect.ExperimentId} prospect={prospect.Id} budget={entryId}");
                throw new CommercialException(CommercialCodes.StateNotUpdated, "The income was booked but the prospect was not updated: repeat the request, nothing is booked twice.");
            }
        }
    }

    public CommercialSummary Summary(string experimentId)
    {
        RequireExperiment(experimentId, mustBeApproved: false);
        return new CommercialSummary(_store.ListOffers(experimentId), _store.ListProspects(experimentId), ListDrafts(experimentId), MetricsFor(experimentId))
        {
            Proposals = _store.ListPendingProposals(experimentId),
        };
    }

    public CommercialMetrics Metrics(string experimentId)
    {
        RequireExperiment(experimentId, mustBeApproved: false);
        return MetricsFor(experimentId);
    }

    public IReadOnlyList<OutreachDraft> ListDrafts(string experimentId)
    {
        RequireExperiment(experimentId, mustBeApproved: false);
        return _store.ListDrafts(experimentId).Select(Resolve).ToList();
    }

    public Prospect? GetProspect(string prospectId) => CommercialIds.IsProspect(prospectId) ? _store.GetProspect(prospectId) : null;

    public OutreachDraft? GetDraft(string draftId) => CommercialIds.IsDraft(draftId) && _store.GetDraft(draftId) is { } draft ? Resolve(draft) : null;

    public IReadOnlyList<CommercialEvent> History(string experimentId) => _store.History(experimentId);

    /// <summary>
    /// The draft as it is right now. A stored <c>pending_approval</c> becomes <c>approved</c> only while its action is authorised (never remembered), and
    /// <c>rejected</c> (stored, final) once the action was denied. Anything unreadable stays pending: fail closed.
    /// </summary>
    public OutreachDraft Resolve(OutreachDraft draft)
    {
        if (draft.Status != DraftStatuses.PendingApproval || draft.ActionId is null || _experiments.GetAction(draft.ActionId) is not { } action)
        {
            return draft;
        }

        if (action.Status == ExperimentActionStatuses.Denied)
        {
            try
            {
                return _store.MutateDraft(draft.Id, "rejected", "system", _time.GetUtcNow(),
                    d => d.Status == DraftStatuses.PendingApproval ? d with { Status = DraftStatuses.Rejected } : d,
                    saved => Audit("commercial.draft_rejected", "system", $"experiment={saved.ExperimentId} draft={saved.Id} action={action.Id}")) ?? draft with { Status = DraftStatuses.Rejected };
            }
            catch (Exception ex) when (IsStoreFailure(ex))
            {
                return draft with { Status = DraftStatuses.Rejected };
            }
        }

        return _experiments.IsAuthorised(draft.ActionId) ? draft with { Status = DraftStatuses.Approved } : draft;
    }

    private Prospect Advance(string prospectId, string to, string auditAction, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var current = RequireProspect(prospectId);
        var now = _time.GetUtcNow();
        return Guarded(() => _store.MutateProspect(current.Id, to, actor, now, p =>
            ProspectStatuses.CanMove(p.Status, to)
                ? p with { Status = to, RepliedAt = to == ProspectStatuses.Replied ? now : p.RepliedAt }
                : throw new CommercialException(CommercialCodes.InvalidState, "The prospect cannot move to this state."),
            saved => Audit(auditAction, actor, $"experiment={saved.ExperimentId} prospect={saved.Id}")), actor, current.ExperimentId) ?? throw NotFound();
    }

    private BudgetEntry? FindBooking(Prospect prospect) =>
        _budgetStore.List().FirstOrDefault(e => e.Kind == BudgetEntryKinds.RevenueCollected && e.Project == prospect.ExperimentId && e.Category == BookingCategory(prospect.Id));

    /// <summary>The booking carries the caller's real origin: the budget refuses (and audits) anything but an owner command above the ASR threshold.</summary>
    private string Book(Prospect prospect, string offerId, decimal amountEur, DateOnly? date, ActionOrigin origin)
    {
        try
        {
            return _budget.AddEntry(
                new NewBudgetEntry(BudgetEntryKinds.RevenueCollected, amountEur, date, "Incasso offerta " + offerId, prospect.ExperimentId, BookingCategory(prospect.Id), null),
                origin, "commercial-" + prospect.Id).Id;
        }
        catch (BudgetValidationException)
        {
            throw new CommercialException(CommercialCodes.InvalidField, "The budget refused the amount or the date.");
        }
        catch (BudgetForbiddenException)
        {
            throw new CommercialException(CommercialCodes.Forbidden, "Only the owner can book an income.");
        }
    }

    private static string BookingCategory(string prospectId) => "commercial:" + prospectId;

    private const string ReasonPrefix = "Contatto ";

    /// <summary>A contact approval this service asked for (owner or assistant, the commercial reason), never one of the runner's.</summary>
    private static bool IsCommercialRequest(ExperimentAction a) =>
        a.ActionKind == ExperimentActionKinds.Contact && a.RequestedBy != ExperimentActors.System && a.Reason.StartsWith(ReasonPrefix + CommercialIds.ProspectPrefix, StringComparison.Ordinal);

    private CommercialMetrics MetricsFor(string experimentId)
    {
        var prospects = _store.ListProspects(experimentId);
        var byStatus = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [ProspectStatuses.New] = 0, [ProspectStatuses.Contacted] = 0, [ProspectStatuses.Replied] = 0, [ProspectStatuses.Converted] = 0, [ProspectStatuses.Lost] = 0,
        };
        foreach (var prospect in prospects)
        {
            byStatus[prospect.Status] = byStatus.GetValueOrDefault(prospect.Status) + 1;
        }

        var contacted = prospects.Count(p => p.ContactedAt is not null);
        var converted = byStatus[ProspectStatuses.Converted];
        var collectedCents = prospects
            .Where(p => p.Status == ProspectStatuses.Converted && p.BudgetEntryId is not null)
            .Sum(p => _budgetStore.Get(p.BudgetEntryId!) is { Kind: BudgetEntryKinds.RevenueCollected } entry ? entry.AmountCents : 0);
        return new CommercialMetrics(
            prospects.Count, byStatus, contacted, prospects.Count(p => p.RepliedAt is not null), converted,
            _store.ListDrafts(experimentId).Count(d => d.Status == DraftStatuses.Sent),
            contacted == 0 ? 0 : Math.Round((double)converted / contacted, 4), BudgetMoney.ToEuros(collectedCents));
    }

    internal OpportunityExperiment RequireExperiment(string experimentId, bool mustBeApproved)
    {
        var experiment = CommercialIds.IsExperiment(experimentId) ? _experiments.Get(experimentId) : null;
        if (experiment is null)
        {
            throw NotFound();
        }

        if (mustBeApproved && experiment.Status != ExperimentStatuses.Approved)
        {
            throw new CommercialException(CommercialCodes.InvalidState, "The experiment is not approved.");
        }

        return experiment;
    }

    private OutreachDraft RequireDraft(string draftId) =>
        CommercialIds.IsDraft(draftId) && _store.GetDraft(draftId) is { } draft ? draft : throw NotFound();

    private Prospect RequireProspect(string prospectId) =>
        CommercialIds.IsProspect(prospectId) && _store.GetProspect(prospectId) is { } prospect ? prospect : throw NotFound();

    private static CommercialException NotFound() => new(CommercialCodes.NotFound, "Unknown experiment, prospect, offer or draft.");

    internal static void RequireWriter(string actor)
    {
        if (actor is not (CommercialActors.Owner or CommercialActors.Assistant))
        {
            throw new CommercialException(CommercialCodes.Forbidden, "Only the owner or the assistant can do this.");
        }
    }

    private static void RequireOwner(string actor)
    {
        if (actor != CommercialActors.Owner)
        {
            throw new CommercialException(CommercialCodes.Forbidden, "Only the owner can do this.");
        }
    }

    private void RequireLegal(string experimentId, string actor, params string[] texts)
    {
        var input = new OpportunityInput("commercial", string.Join(' ', texts), [], 0, 0, 0, 0, 0, 0, 0);
        if (_checks.Any(c => c.Refuse(input) is not null))
        {
            throw Refuse(actor, experimentId, new CommercialException(CommercialCodes.LegalityFloor, "The text describes something the assistant never does (illegal or deceptive)."));
        }
    }

    /// <summary>Secrets out of the stored text; text the redactor could not scan completely is refused.</summary>
    private string Redact(string text) =>
        _redactor.RedactChunked(text) is { Complete: true } result ? result.Text : throw new CommercialException(CommercialCodes.InvalidField, "The text could not be checked for secrets.");

    /// <summary>A value that must be stored as given (an address, a URL) is refused when the redactor would change it.</summary>
    private string NoSecret(string text, string field) =>
        _redactor.RedactChunked(text) is { Complete: true } result && string.Equals(result.Text, text, StringComparison.Ordinal)
            ? text
            : throw new CommercialException(CommercialCodes.InvalidField, $"Invalid {field}: it looks like a secret.");

    /// <summary>Audits a duplicate or cap refusal (code and ids only) and rethrows it.</summary>
    private T Guarded<T>(Func<T> action, string actor, string experimentId)
    {
        try
        {
            return action();
        }
        catch (CommercialException ex)
        {
            throw Refuse(actor, experimentId, ex);
        }
    }

    private CommercialException Refuse(string actor, string experimentId, CommercialException ex)
    {
        Refused("commercial.refused", actor, $"experiment={experimentId} code={ex.Code}");
        return ex;
    }

    private void Audit(string action, string actor, string detail) => _audit.Write(actor: actor, action: action, outcome: "ok", detail: detail);

    private void Refused(string action, string actor, string detail)
    {
        try
        {
            _audit.Write(actor: actor, action: action, outcome: "deny", detail: detail);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // The refusal itself already happened; nothing more can be recorded.
        }
    }

    private static bool IsStoreFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;
}
