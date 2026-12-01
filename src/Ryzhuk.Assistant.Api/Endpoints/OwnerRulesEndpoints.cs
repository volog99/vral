using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-047a1: the owner rules register under <c>/v1/assistant/owner-rules</c>. Reads, <c>POST</c> (new rule, stored <c>proposed</c>),
/// <c>PATCH</c> (amend: back to proposed), <c>POST .../activate</c> and <c>POST .../revoke</c> take an <c>owner_command</c> origin only
/// (403 for every other origin, audited as <c>owner_rule.denied</c> with the route pattern). The one exception is
/// <c>POST /owner-rules/proposals</c>: the assistant (<c>self_initiative</c>) may propose, which only ever stores a <c>proposed</c> rule
/// that no evaluation reads until the owner activates it. <c>untrusted_content</c> is refused everywhere.
/// </summary>
public static class OwnerRulesEndpoints
{
    private const string Denied = "owner_rule.denied";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [OwnerRuleCodes.InvalidText] = "Testo non valido (1..500 caratteri di testo semplice).",
        [OwnerRuleCodes.InvalidScope] = "Ambito non valido (scoring, experiment, request oppure action:<tipo>).",
        [OwnerRuleCodes.InvalidEffect] = "Effetto non valido (allow, ask o deny).",
        [OwnerRuleCodes.InvalidAmount] = "Tetto non valido (importo finito >= 0, solo per una regola allow).",
        [OwnerRuleCodes.InvalidState] = "Operazione non consentita nello stato attuale della regola.",
        [OwnerRuleCodes.Forbidden] = "Operazione riservata al proprietario.",
        [OwnerRuleCodes.NotFound] = "Regola non trovata.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/owner-rules", (HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service) =>
            Run(request, assistant, audit, "GET /owner-rules", false, (_) =>
            {
                var status = request.Query["status"].FirstOrDefault();
                if (status is { Length: 0 })
                {
                    status = null;
                }

                if (!OwnerRouteKit.TryParseLimit(request.Query["limit"].FirstOrDefault(), out var limit) || (status is not null && !OwnerRuleStatuses.IsKnown(status)))
                {
                    return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_query", "Parametri di ricerca non validi (status noto, limit intero da 1 a 200).");
                }

                return Results.Ok(service.List(status, limit).Select(ToJson).ToList());
            }));

        group.MapGet("/owner-rules/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service) =>
            Run(request, assistant, audit, "GET /owner-rules/{id}", false, (_) => service.Get(id) is { } row ? Results.Ok(ToJson(row)) : NotFound()));

        group.MapGet("/owner-rules/{id}/history", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service) =>
            Run(request, assistant, audit, "GET /owner-rules/{id}/history", false, (_) => service.Get(id) is null
                ? NotFound()
                : Results.Ok(service.History(id).Select(h => new { version = h.Version, at = h.At, @event = h.Event, text = h.Text, scope = h.Scope, effect = h.Effect, max_amount_eur = h.MaxAmountEur, status = h.Status, actor = h.Actor }).ToList())));

        group.MapPost("/owner-rules", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service, CancellationToken ct) =>
            await RunBody<RuleRequest>(request, assistant, audit, "POST /owner-rules", false, ct, (body, actor) =>
                Results.Json(ToJson(service.Propose(body.ToInput(), actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost("/owner-rules/proposals", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service, CancellationToken ct) =>
            await RunBody<RuleRequest>(request, assistant, audit, "POST /owner-rules/proposals", true, ct, (body, actor) =>
                Results.Json(ToJson(service.Propose(body.ToInput(), actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPatch("/owner-rules/{id}", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service, CancellationToken ct) =>
            await RunBody<RuleRequest>(request, assistant, audit, "PATCH /owner-rules/{id}", false, ct, (body, actor) =>
                Results.Ok(ToJson(service.Amend(id, body.ToInput(), actor, ct)))));

        group.MapPost("/owner-rules/{id}/activate", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST /owner-rules/{id}/activate", false, actor => Results.Ok(ToJson(service.Activate(id, actor, ct)))));

        group.MapPost("/owner-rules/{id}/revoke", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OwnerRuleService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST /owner-rules/{id}/revoke", false, actor => Results.Ok(ToJson(service.Revoke(id, actor, ct)))));
    }

    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, Func<string, IResult> action) =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused
            ? refused
            : OwnerRouteKit.Guard(() => action(actor), Map);

    private static async Task<IResult> RunBody<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, CancellationToken ct, Func<T, string, IResult> action)
        where T : class =>
        OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused
            ? refused
            : await OwnerRouteKit.ReadAsync<T>(request, ct, body => action(body, actor), null, Map);

    private static IResult? Map(Exception ex) => ex is OwnerRuleException e
        ? e.Code == OwnerRuleCodes.NotFound
            ? NotFound()
            : OwnerRouteKit.Error(e.Code == OwnerRuleCodes.Forbidden ? StatusCodes.Status403Forbidden : e.Code == OwnerRuleCodes.InvalidState ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest,
                e.Code, Messages.GetValueOrDefault(e.Code, "Richiesta rifiutata."))
        : null;

    private static IResult NotFound() => OwnerRouteKit.NotFound(OwnerRuleCodes.NotFound, Messages[OwnerRuleCodes.NotFound]);

    private static object ToJson(OwnerRule r) => new
    {
        id = r.Id,
        text = r.Text,
        scope = r.Scope,
        effect = r.Effect,
        max_amount_eur = r.MaxAmountEur,
        status = r.Status,
        version = r.Version,
        proposed_by = r.ProposedBy,
        created_at = r.CreatedAt,
        updated_at = r.UpdatedAt,
        activated_at = r.ActivatedAt,
        revoked_at = r.RevokedAt,
    };

    private sealed record RuleRequest(
        [property: JsonRequired] string? Text,
        [property: JsonRequired] string? Scope,
        [property: JsonRequired] string? Effect,
        double? MaxAmountEur)
    {
        public OwnerRuleInput ToInput() => new(Text!, Scope!, Effect!, MaxAmountEur);
    }
}
