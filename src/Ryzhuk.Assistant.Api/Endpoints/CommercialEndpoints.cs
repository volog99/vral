using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-047b: the commercial cycle of an approved experiment under <c>/v1/assistant/opportunity-experiments/{experimentId}/commercial</c> (next to the experiment
/// routes; the plain <c>/experiments</c> prefix belongs to TASK-017). The whole HTTP surface is owner only (<c>owner_command</c>): the assistant works through the
/// service, never through a route. Any other origin gets 403, audited as <c>commercial.denied</c> with the route pattern only, before a body is read. There is no
/// route that sends anything: <c>sent</c> only records that the owner sent the message, and only for a draft whose contact action is authorised right now.
/// Errors are fixed Italian texts with a code; prospect names and addresses never appear in them.
/// </summary>
public static class CommercialEndpoints
{
    private const string Denied = "commercial.denied";
    private const string Base = "/opportunity-experiments/{experimentId}/commercial";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [CommercialCodes.InvalidField] = "Campo non valido (testi semplici entro i limiti, prezzo e importo con al massimo due decimali, URL https, canale noto).",
        [CommercialCodes.LegalityFloor] = "Rifiutato: il testo descrive qualcosa che l'assistente non fa mai (illegale o ingannevole).",
        [CommercialCodes.NotFound] = "Esperimento, offerta, contatto o bozza non trovati.",
        [CommercialCodes.InvalidState] = "Operazione non consentita nello stato attuale (la bozza deve essere approvata prima di segnarla come inviata).",
        [CommercialCodes.Forbidden] = "Operazione riservata al proprietario.",
        [CommercialCodes.Duplicate] = "Questo contatto e gia presente nell'esperimento.",
        [CommercialCodes.TooMany] = "Troppe voci per questo esperimento.",
        [CommercialCodes.ApprovalLimit] = "Questo esperimento ha esaurito le richieste di approvazione dei contatti (contano tutte, anche quelle gia decise).",
        [CommercialCodes.StateNotUpdated] = "L'incasso e stato registrato ma il contatto non e stato aggiornato: ripeti la richiesta, non verra registrato due volte.",
        [CommercialCodes.DraftingBusy] = "Una bozza per questo contatto e gia in preparazione: attendi che finisca.",
        [CommercialDrafter.ExecutorOutputInvalid] = "Rifiutata: la risposta dell'esecutore non e una bozza valida (oggetto e testo semplici entro i limiti). Nulla e stato salvato.",
        [CommercialDrafter.ExecutorRefused] = "Nessun esecutore esterno ha accettato di scrivere la bozza (o l'approvazione non e stata concessa). Nulla e stato salvato.",
        [CommercialDrafter.ExecutorFailed] = "L'esecutore esterno non ha completato la bozza. Nulla e stato salvato.",
        [CommercialDrafter.AlreadyCollected] = "Questa proposta e gia stata raccolta o chiusa: nessuna nuova bozza.",
        [CommercialDrafter.ProposalExists] = "Questa proposta e gia in attesa della tua approvazione: nessuna nuova richiesta.",
        [CommercialDrafter.StoreFailed] = "La bozza non e stata salvata (registro non disponibile).",
        ["invalid_id"] = "Identificativo non valido.",
        [ExperimentCodes.InvalidStep] = "Passo o azione non validi per questo esperimento.",
        [ExperimentCodes.DeadlinePassed] = "La scadenza e passata.",
        [ExperimentCodes.ModeBlocked] = "La modalita attuale non consente di agire a nome del proprietario.",
        [ExperimentCodes.TooManyActions] = "L'esperimento ha raggiunto il numero massimo di richieste di azione (contano tutte, anche quelle gia decise).",
        [ExperimentCodes.RequesterActionLimit] = "Le richieste di azione dell'assistente e del proprietario per questo esperimento sono esaurite (contano tutte, anche quelle gia decise); restano riservate ai passi del piano.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Base, (string experimentId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service) =>
            Run(request, assistant, audit, "GET " + Base, () => Valid(CommercialIds.IsExperiment(experimentId)) ?? Results.Ok(SummaryJson(service.Summary(experimentId)))));

        group.MapPost(Base + "/offers", async (string experimentId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            await RunBody<OfferRequest>(request, assistant, audit, "POST " + Base + "/offers", ct, body => Valid(CommercialIds.IsExperiment(experimentId)) ??
                Results.Json(OfferJson(service.AddOffer(experimentId, body.Title ?? string.Empty, body.Description ?? string.Empty, body.PriceEur, body.DemoUrl, CommercialActors.Owner, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost(Base + "/prospects", async (string experimentId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            await RunBody<ProspectRequest>(request, assistant, audit, "POST " + Base + "/prospects", ct, body => Valid(CommercialIds.IsExperiment(experimentId)) ??
                Results.Json(ProspectJson(service.AddProspect(experimentId, body.Name ?? string.Empty, body.Channel ?? string.Empty, body.Address ?? string.Empty, body.Source ?? string.Empty, CommercialActors.Owner, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost(Base + "/drafts", async (string experimentId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            await RunBody<DraftRequest>(request, assistant, audit, "POST " + Base + "/drafts", ct, body => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsProspect(body.ProspectId), CommercialIds.IsOffer(body.OfferId)) ??
                Results.Json(DraftJson(service.AddDraft(experimentId, body.ProspectId!, body.OfferId!, body.Subject ?? string.Empty, body.Body ?? string.Empty, CommercialActors.Owner, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost(Base + "/drafts/{draftId}/request-approval", async (string experimentId, string draftId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            await RunBody<ApprovalRequest>(request, assistant, audit, "POST " + Base + "/drafts/{draftId}/request-approval", ct, body => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsDraft(draftId)) ??
                InExperiment(service.GetDraft(draftId), experimentId) ?? Results.Json(DraftJson(service.RequestApproval(draftId, body.StepIndex, CommercialActors.Owner, ct)), statusCode: StatusCodes.Status201Created),
                emptyBody: () => new ApprovalRequest(null)));

        group.MapPost(Base + "/drafts/{draftId}/sent", (string experimentId, string draftId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST " + Base + "/drafts/{draftId}/sent", () => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsDraft(draftId)) ??
                InExperiment(service.GetDraft(draftId), experimentId) ?? Results.Ok(DraftJson(service.MarkSent(draftId, CommercialActors.Owner, ct)))));

        group.MapPost(Base + "/prospects/{prospectId}/replied", (string experimentId, string prospectId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST " + Base + "/prospects/{prospectId}/replied", () => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsProspect(prospectId)) ??
                ProspectInExperiment(service.GetProspect(prospectId), experimentId) ?? Results.Ok(ProspectJson(service.MarkReplied(prospectId, CommercialActors.Owner, ct)))));

        group.MapPost(Base + "/prospects/{prospectId}/lost", (string experimentId, string prospectId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST " + Base + "/prospects/{prospectId}/lost", () => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsProspect(prospectId)) ??
                ProspectInExperiment(service.GetProspect(prospectId), experimentId) ?? Results.Ok(ProspectJson(service.MarkLost(prospectId, CommercialActors.Owner, ct)))));

        // TASK-047b2: the assistant proposes a draft written by an external executor; the run itself is never cancelled by the request token (a paid run is not lost).
        group.MapPost(Base + "/drafts/propose", async (string experimentId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialDrafter drafter, CancellationToken ct) =>
        {
            ProposeRequest? parsed = null;
            var read = await RunBody<ProposeRequest>(request, assistant, audit, "POST " + Base + "/drafts/propose", ct, body =>
            {
                parsed = body;
                return Results.Empty;
            });
            if (parsed is null)
            {
                return read;
            }

            return Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsProspect(parsed.ProspectId), CommercialIds.IsOffer(parsed.OfferId))
                ?? await GuardAsync(async () => ProposalResult(await drafter.ProposeAsync(experimentId, parsed.ProspectId!, parsed.OfferId!, CommercialActors.Owner, ct)));
        });

        group.MapPost(Base + "/drafts/proposals/{approvalId}/collect", async (string experimentId, string approvalId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialDrafter drafter, CancellationToken ct) =>
            OwnerRouteKit.Authorize(request, assistant, audit, Denied, "POST " + Base + "/drafts/proposals/{approvalId}/collect", allowSelfInitiative: false, out _) is { } refused
                ? refused
                : Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsApproval(approvalId))
                    ?? await GuardAsync(async () => ProposalResult(await drafter.CollectAsync(experimentId, approvalId, CommercialActors.Owner, ct))));

        // A conversion that began is finished even if the client disconnects: no token reaches the booking.
        // The real request origin goes to the budget booking (its own owner check and audit), not one rebuilt from the actor name.
        group.MapPost(Base + "/prospects/{prospectId}/converted", async (string experimentId, string prospectId, HttpRequest request, AssistantService assistant, AuditLedger audit, CommercialService service, CancellationToken ct) =>
            await RunBody<ConvertedRequest>(request, assistant, audit, "POST " + Base + "/prospects/{prospectId}/converted", ct, body => Valid(CommercialIds.IsExperiment(experimentId), CommercialIds.IsProspect(prospectId)) ??
                ProspectInExperiment(service.GetProspect(prospectId), experimentId) ??
                (ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var originError)
                    ? Results.Ok(ProspectJson(service.MarkConverted(prospectId, body.AmountEur, body.Date, CommercialActors.Owner, origin)))
                    : originError!)));
    }

    /// <summary>The proposal outcome as HTTP: 201 with the draft, 202 while the owner's executor approval is pending, 422 with a fixed text and the reason code when refused.</summary>
    private static IResult ProposalResult(DraftProposal proposal) => proposal switch
    {
        { Outcome: CommercialDrafter.Drafted, Draft: { } draft } => Results.Json(DraftJson(draft), statusCode: StatusCodes.Status201Created),
        { Outcome: CommercialDrafter.ApprovalRequiredOutcome or CommercialDrafter.Pending } => Results.Json(new { outcome = proposal.Outcome, approval_id = proposal.ApprovalId }, statusCode: StatusCodes.Status202Accepted),
        _ => OwnerRouteKit.Error(StatusCodes.Status422UnprocessableEntity, proposal.ReasonCode, Messages.GetValueOrDefault(proposal.ReasonCode, "Bozza rifiutata. Nulla e stato salvato.")),
    };

    private static async Task<IResult> GuardAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (Map(ex) is { } mapped)
        {
            return mapped;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
        }
    }

    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative: false, out _) is { } refused
            ? refused
            : OwnerRouteKit.Guard(action, Map);

    private static async Task<IResult> RunBody<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct, Func<T, IResult> action, Func<T>? emptyBody = null)
        where T : class =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative: false, out _) is { } refused
            ? refused
            : await OwnerRouteKit.ReadAsync(request, ct, action, emptyBody, Map, rejectDuplicateKeys: true);

    /// <summary>400 when any id has the wrong shape, otherwise null (the route goes on).</summary>
    private static IResult? Valid(params bool[] ok) =>
        ok.All(static v => v) ? null : OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_id", Messages["invalid_id"]);

    /// <summary>404 when the draft is unknown or belongs to another experiment than the one in the route.</summary>
    private static IResult? InExperiment(OutreachDraft? draft, string experimentId) =>
        draft is not null && draft.ExperimentId == experimentId ? null : OwnerRouteKit.NotFound(CommercialCodes.NotFound, Messages[CommercialCodes.NotFound]);

    /// <summary>404 when the prospect is unknown or belongs to another experiment than the one in the route.</summary>
    private static IResult? ProspectInExperiment(Prospect? prospect, string experimentId) =>
        prospect is not null && prospect.ExperimentId == experimentId ? null : OwnerRouteKit.NotFound(CommercialCodes.NotFound, Messages[CommercialCodes.NotFound]);

    private static IResult? Map(Exception ex)
    {
        var (status, code) = ex switch
        {
            CommercialException c => (c.Code switch
            {
                CommercialCodes.NotFound => StatusCodes.Status404NotFound,
                CommercialCodes.Forbidden => StatusCodes.Status403Forbidden,
                CommercialCodes.InvalidState or CommercialCodes.Duplicate or CommercialCodes.DraftingBusy => StatusCodes.Status409Conflict,
                CommercialCodes.TooMany or CommercialCodes.ApprovalLimit => StatusCodes.Status429TooManyRequests,
                CommercialCodes.StateNotUpdated => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status400BadRequest,
            }, c.Code),
            ExperimentException e => (e.Code switch
            {
                ExperimentCodes.NotFound => StatusCodes.Status404NotFound,
                ExperimentCodes.Forbidden or ExperimentCodes.OwnerRuleDenied => StatusCodes.Status403Forbidden,
                ExperimentCodes.TooManyActions or ExperimentCodes.RequesterActionLimit => StatusCodes.Status429TooManyRequests,
                ExperimentCodes.InvalidState or ExperimentCodes.DeadlinePassed or ExperimentCodes.ModeBlocked => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            }, e.Code),
            _ => (0, string.Empty),
        };
        return status == 0 ? null : OwnerRouteKit.Error(status, code, Messages.GetValueOrDefault(code, "Richiesta rifiutata."));
    }

    private static object OfferJson(Offer o) => new
    {
        id = o.Id,
        experiment_id = o.ExperimentId,
        title = o.Title,
        description = o.Description,
        price_eur = o.PriceEur,
        demo_url = o.DemoUrl,
        created_by = o.CreatedBy,
        created_at = o.CreatedAt,
        updated_at = o.UpdatedAt,
    };

    private static object ProspectJson(Prospect p) => new
    {
        id = p.Id,
        experiment_id = p.ExperimentId,
        name = p.Name,
        channel = p.Channel,
        address = p.Address,
        source = p.Source,
        status = p.Status,
        budget_entry_id = p.BudgetEntryId,
        created_at = p.CreatedAt,
        updated_at = p.UpdatedAt,
        contacted_at = p.ContactedAt,
        replied_at = p.RepliedAt,
        converted_at = p.ConvertedAt,
    };

    private static object DraftJson(OutreachDraft d) => new
    {
        id = d.Id,
        experiment_id = d.ExperimentId,
        prospect_id = d.ProspectId,
        offer_id = d.OfferId,
        subject = d.Subject,
        body = d.Body,
        status = d.Status,
        action_id = d.ActionId,
        created_by = d.CreatedBy,
        created_at = d.CreatedAt,
        updated_at = d.UpdatedAt,
        sent_at = d.SentAt,
    };

    private static object SummaryJson(CommercialSummary s) => new
    {
        offers = s.Offers.Select(OfferJson).ToList(),
        prospects = s.Prospects.Select(ProspectJson).ToList(),
        drafts = s.Drafts.Select(DraftJson).ToList(),
        proposals = s.Proposals.Select(p => new { approval_id = p.ApprovalId, prospect_id = p.ProspectId, offer_id = p.OfferId, created_at = p.CreatedAt }).ToList(),
        metrics = new
        {
            prospects = s.Metrics.Prospects,
            by_status = s.Metrics.ByStatus,
            contacted = s.Metrics.Contacted,
            replied = s.Metrics.Replied,
            converted = s.Metrics.Converted,
            drafts_sent = s.Metrics.DraftsSent,
            conversion_rate = s.Metrics.ConversionRate,
            collected_eur = s.Metrics.CollectedEur,
        },
    };

    private sealed record OfferRequest(
        [property: JsonRequired] string? Title,
        [property: JsonRequired] string? Description,
        [property: JsonRequired] decimal PriceEur,
        string? DemoUrl);

    private sealed record ProspectRequest(
        [property: JsonRequired] string? Name,
        [property: JsonRequired] string? Channel,
        [property: JsonRequired] string? Address,
        [property: JsonRequired] string? Source);

    private sealed record DraftRequest(
        [property: JsonRequired] string? ProspectId,
        [property: JsonRequired] string? OfferId,
        [property: JsonRequired] string? Subject,
        [property: JsonRequired] string? Body);

    private sealed record ApprovalRequest(int? StepIndex);

    private sealed record ProposeRequest(
        [property: JsonRequired] string? ProspectId,
        [property: JsonRequired] string? OfferId);

    private sealed record ConvertedRequest(
        [property: JsonRequired] decimal AmountEur,
        DateOnly? Date);
}
