using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-047a2: the owner's requests under <c>/v1/assistant/owner-requests</c>. The assistant (<c>self_initiative</c>) or the owner opens one with
/// <c>POST</c>; reads, <c>POST .../answer</c> (yes|no|partial) and <c>POST .../done</c> are owner only (<c>owner_command</c>). Every other origin gets 403,
/// audited as <c>owner_request.denied</c> with the route pattern only, before any body is read. A request is a question: it grants nothing.
/// </summary>
public static class OwnerRequestsEndpoints
{
    private const string Denied = "owner_request.denied";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [OwnerRequestCodes.InvalidField] = "Campo non valido (testi 1..500 caratteri, passi in italiano, costo >= 0, scadenza futura, blocco con missione).",
        [OwnerRequestCodes.InvalidKind] = "Tipo non valido (human_action, capital, tool_or_software, access, other).",
        [OwnerRequestCodes.InvalidAnswer] = "Risposta non valida (yes, no o partial).",
        [OwnerRequestCodes.InvalidMission] = "Missione sconosciuta: nessuna richiesta aperta.",
        [OwnerRequestCodes.InvalidState] = "La richiesta non e piu aperta o l'operazione non e consentita.",
        [OwnerRequestCodes.DuplicateOpen] = "La stessa richiesta e gia aperta.",
        [OwnerRequestCodes.NoNewEvidence] = "Richiesta gia rifiutata o scaduta: si puo ripetere solo con nuove evidenze.",
        [OwnerRequestCodes.TooManyOpen] = "Troppe richieste aperte: attendi le risposte del proprietario.",
        [OwnerRequestCodes.NotFound] = "Richiesta non trovata.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/owner-requests", (HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service) =>
            Run(request, assistant, audit, "GET /owner-requests", false, _ =>
            {
                var status = request.Query["status"].FirstOrDefault();
                if (status is { Length: 0 })
                {
                    status = null;
                }

                if (!OwnerRouteKit.TryParseLimit(request.Query["limit"].FirstOrDefault(), out var limit) || (status is not null && !OwnerRequestStatuses.IsKnown(status)))
                {
                    return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_query", "Parametri di ricerca non validi (status noto, limit intero da 1 a 200).");
                }

                return Results.Ok(service.List(status, limit).Select(ToJson).ToList());
            }));

        group.MapGet("/owner-requests/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service) =>
            Run(request, assistant, audit, "GET /owner-requests/{id}", false, _ => service.Get(id) is { } row ? Results.Ok(ToJson(row)) : NotFound()));

        group.MapGet("/owner-requests/{id}/history", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service) =>
            Run(request, assistant, audit, "GET /owner-requests/{id}/history", false, _ => service.Get(id) is null
                ? NotFound()
                : Results.Ok(service.History(id).Select(h => new { at = h.At, @event = h.Event, status = h.Status, actor = h.Actor }).ToList())));

        group.MapPost("/owner-requests", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service, CancellationToken ct) =>
            await RunBody<OpenRequest>(request, assistant, audit, "POST /owner-requests", true, ct, null, (body, actor) =>
                Results.Json(ToJson(service.Open(body.ToInput(), actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost("/owner-requests/{id}/answer", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service, CancellationToken ct) =>
            await RunBodyAsync<AnswerRequest>(request, assistant, audit, "POST /owner-requests/{id}/answer", false, ct, null, async (body, actor) =>
                Results.Ok(ToJson(await service.AnswerAsync(id, body.Answer ?? string.Empty, body.Note, actor, ct)))));

        group.MapPost("/owner-requests/{id}/done", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRequestService service, CancellationToken ct) =>
            await RunBodyAsync<NoteRequest>(request, assistant, audit, "POST /owner-requests/{id}/done", false, ct, () => new NoteRequest(null), async (body, actor) =>
                Results.Ok(ToJson(await service.MarkDoneAsync(id, body.Note, actor, ct)))));
    }

    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, Func<string, IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused
            ? refused
            : OwnerRouteKit.Guard(() => action(actor), Map);

    private static async Task<IResult> RunBody<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, CancellationToken ct, Func<T>? emptyBody, Func<T, string, IResult> action)
        where T : class =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused
            ? refused
            : await OwnerRouteKit.ReadAsync<T>(request, ct, body => action(body, actor), emptyBody, Map);

    private static async Task<IResult> RunBodyAsync<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, CancellationToken ct, Func<T>? emptyBody, Func<T, string, Task<IResult>> action)
        where T : class =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused
            ? refused
            : await OwnerRouteKit.ReadAndRunAsync<T>(request, ct, body => action(body, actor), emptyBody, Map);

    private static IResult? Map(Exception ex)
    {
        if (ex is not OwnerRequestException e)
        {
            return null;
        }

        var status = e.Code switch
        {
            OwnerRequestCodes.NotFound => StatusCodes.Status404NotFound,
            OwnerRequestCodes.InvalidState or OwnerRequestCodes.DuplicateOpen or OwnerRequestCodes.NoNewEvidence => StatusCodes.Status409Conflict,
            OwnerRequestCodes.TooManyOpen => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status400BadRequest,
        };
        return OwnerRouteKit.Error(status, e.Code, Messages.GetValueOrDefault(e.Code, "Richiesta rifiutata."));
    }

    private static IResult NotFound() => OwnerRouteKit.NotFound(OwnerRequestCodes.NotFound, Messages[OwnerRequestCodes.NotFound]);

    private static object ToJson(OwnerRequest r) => new
    {
        id = r.Id,
        kind = r.Kind,
        what = r.What,
        why = r.Why,
        steps = r.Steps,
        cost_eur = r.CostEur,
        expected_benefit = r.ExpectedBenefit,
        deadline = r.Deadline,
        fallback = r.Fallback,
        blocker = r.Blocker,
        mission_id = r.MissionId,
        subject_id = r.SubjectId,
        evidence = r.Evidence,
        status = r.Status,
        answer_note = r.AnswerNote,
        budget_zero = r.BudgetZero,
        created_by = r.CreatedBy,
        created_at = r.CreatedAt,
        updated_at = r.UpdatedAt,
        resolved_at = r.ResolvedAt,
    };

    private sealed record OpenRequest(
        [property: JsonRequired] string? Kind,
        [property: JsonRequired] string? What,
        [property: JsonRequired] string? Why,
        List<string>? Steps,
        [property: JsonRequired] double CostEur,
        [property: JsonRequired] string? ExpectedBenefit,
        DateTimeOffset? Deadline,
        [property: JsonRequired] string? Fallback,
        string? Blocker,
        string? MissionId,
        string? SubjectId,
        string? Evidence)
    {
        public OwnerRequestInput ToInput() => new(Kind!, What!, Why!, Steps ?? [], CostEur, ExpectedBenefit!, Deadline, Fallback!, Blocker, MissionId, SubjectId, Evidence);
    }

    private sealed record AnswerRequest([property: JsonRequired] string? Answer, string? Note);

    private sealed record NoteRequest(string? Note);
}
