using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-047a3: opportunity experiments under <c>/v1/assistant/opportunity-experiments</c> (the <c>/experiments</c> route belongs to TASK-017). The assistant
/// (<c>self_initiative</c>) or the owner proposes an experiment and asks to act on the owner's behalf; everything else (reads, approve, reject, deciding an
/// action, results, close) is owner only (<c>owner_command</c>). Any other origin gets 403, audited as <c>experiment.denied</c> with the route pattern only,
/// before a body is read. An auto-approval needs an ACTIVE owner rule and is returned with the cited rule id.
/// </summary>
public static class OpportunityExperimentsEndpoints
{
    private const string Denied = "experiment.denied";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [ExperimentCodes.InvalidField] = "Campo non valido (testi, obiettivo > 0, budget >= 0, scadenza futura entro un anno, 1..10 condizioni di stop, 1..20 passi).",
        [ExperimentCodes.UnknownGoal] = "Obiettivo sconosciuto.",
        [ExperimentCodes.UnknownOpportunity] = "Opportunita sconosciuta.",
        [ExperimentCodes.OpportunityNotEligible] = "Si puo provare solo un'opportunita candidata o in lista breve.",
        [ExperimentCodes.AlreadyActive] = "L'opportunita ha gia un esperimento proposto o in corso.",
        [ExperimentCodes.OwnerRuleDenied] = "Una regola del proprietario lo vieta.",
        [ExperimentCodes.InvalidState] = "Operazione non consentita nello stato attuale.",
        [ExperimentCodes.InvalidStep] = "Passo o azione non validi per questo esperimento.",
        [ExperimentCodes.BudgetExceeded] = "Importo oltre il budget del passo o dell'esperimento.",
        [ExperimentCodes.DeadlinePassed] = "La scadenza e passata.",
        [ExperimentCodes.ModeBlocked] = "La modalita attuale non consente di agire a nome del proprietario.",
        [ExperimentCodes.Forbidden] = "Operazione riservata al proprietario.",
        [ExperimentCodes.NotFound] = "Esperimento o azione non trovati.",
        [ExperimentCodes.TooManyActions] = "L'esperimento ha raggiunto il numero massimo di richieste di azione (contano tutte, anche quelle gia decise).",
        [ExperimentCodes.RequesterActionLimit] = "Le richieste di azione dell'assistente e del proprietario per questo esperimento sono esaurite (contano tutte, anche quelle gia decise); restano riservate ai passi del piano.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        const string root = "/opportunity-experiments";

        group.MapGet(root, (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service) =>
            Run(request, assistant, audit, "GET /opportunity-experiments", false, _ =>
            {
                var status = request.Query["status"].FirstOrDefault();
                if (status is { Length: 0 })
                {
                    status = null;
                }

                if (!OwnerRouteKit.TryParseLimit(request.Query["limit"].FirstOrDefault(), out var limit) || (status is not null && !ExperimentStatuses.IsKnown(status)))
                {
                    return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_query", "Parametri di ricerca non validi (status noto, limit intero da 1 a 200).");
                }

                return Results.Ok(service.List(status, limit).Select(ToJson).ToList());
            }));

        group.MapGet(root + "/actions/pending", (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service) =>
            Run(request, assistant, audit, "GET /opportunity-experiments/actions/pending", false, _ => Results.Ok(service.PendingActions(200).Select(ActionJson).ToList())));

        group.MapPost(root + "/actions/{actionId}/approve", async (string actionId, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, CancellationToken ct) =>
            await RunApprove(request, assistant, audit, "POST /opportunity-experiments/actions/{actionId}/approve", (zones, stash, context, time), "approve opportunity-action", actionId, ct,
                () => service.GetAction(actionId) is { } action ? ExperimentApprovalContent.ActionJson(action) : null,
                (actor, sha) => Results.Ok(ActionJson(service.DecideAction(actionId, true, actor, ct, sha)))));

        group.MapPost(root + "/actions/{actionId}/deny", (string actionId, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST /opportunity-experiments/actions/{actionId}/deny", false, actor => Results.Ok(ActionJson(service.DecideAction(actionId, false, actor, ct)))));

        group.MapGet(root + "/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service) =>
            Run(request, assistant, audit, "GET /opportunity-experiments/{id}", false, _ => service.Get(id) is { } row ? Results.Ok(ToJson(row)) : NotFound()));

        group.MapGet(root + "/{id}/history", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service) =>
            Run(request, assistant, audit, "GET /opportunity-experiments/{id}/history", false, _ => service.Get(id) is null
                ? NotFound()
                : Results.Ok(service.History(id).Select(h => new { at = h.At, @event = h.Event, detail = h.Detail, actor = h.Actor }).ToList())));

        group.MapGet(root + "/{id}/actions", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service) =>
            Run(request, assistant, audit, "GET /opportunity-experiments/{id}/actions", false, _ => service.Get(id) is null ? NotFound() : Results.Ok(service.Actions(id).Select(ActionJson).ToList())));

        group.MapPost(root, async (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            await RunBody<ProposeRequest>(request, assistant, audit, "POST /opportunity-experiments", true, ct, null, (body, actor) =>
                Results.Json(ToJson(service.Propose(body.ToInput(), actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost(root + "/{id}/approve", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, CancellationToken ct) =>
            await RunApprove(request, assistant, audit, "POST /opportunity-experiments/{id}/approve", (zones, stash, context, time), "approve opportunity-experiment", id, ct,
                () => service.Get(id) is { } row ? ExperimentApprovalContent.ExperimentJson(row) : null,
                (actor, sha) => Results.Ok(ToJson(service.Approve(id, actor, ct, sha)))));

        group.MapPost(root + "/{id}/reject", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            Run(request, assistant, audit, "POST /opportunity-experiments/{id}/reject", false, actor => Results.Ok(ToJson(service.Reject(id, actor, ct)))));

        group.MapPost(root + "/{id}/actions", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            await RunBody<ActionRequest>(request, assistant, audit, "POST /opportunity-experiments/{id}/actions", true, ct, null, (body, actor) =>
                Results.Json(ActionJson(service.RequestAction(id, body.StepIndex, body.ActionKind ?? string.Empty, body.AmountEur, body.Reason ?? string.Empty, body.ExpectedBenefit ?? string.Empty, actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPost(root + "/{id}/result", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            await RunBody<ResultRequest>(request, assistant, audit, "POST /opportunity-experiments/{id}/result", false, ct, null, (body, actor) =>
                Results.Ok(ToJson(service.RecordResult(id, body.ActualValue, actor, ct)))));

        // TASK-047a4: the durable run. Start/resume only queues the run (the supervisor executes it), so a client that disconnects loses nothing.
        group.MapPost(root + "/{id}/run", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, ExperimentRunner runner) =>
            Run(request, assistant, audit, "POST /opportunity-experiments/{id}/run", false, actor => Results.Json(new { started = runner.Start(id, actor), run = RunJson(runner.GetRun(id)) }, statusCode: StatusCodes.Status202Accepted)));

        group.MapGet(root + "/{id}/run", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, ExperimentRunner runner) =>
            Run(request, assistant, audit, "GET /opportunity-experiments/{id}/run", false, _ => service.Get(id) is null
                ? NotFound()
                : Results.Ok(new
                {
                    run = RunJson(runner.GetRun(id)),
                    steps = runner.Steps(id).Select(s => new { step_index = s.StepIndex, state = s.State, attempts = s.Attempts, started_at = s.StartedAt, finished_at = s.FinishedAt, outcome_code = s.OutcomeCode }).ToList(),
                })));

        group.MapPost(root + "/{id}/steps/{index:int}/resolve", async (string id, int index, HttpRequest request, AssistantService assistant, AuditLedger audit, ExperimentRunner runner, CancellationToken ct) =>
            await RunBody<ResolveRequest>(request, assistant, audit, "POST /opportunity-experiments/{id}/steps/{index}/resolve", false, ct, null, (body, actor) =>
            {
                runner.ResolveStep(id, index, body.Outcome ?? string.Empty, actor);
                return Results.Ok(new { run = RunJson(runner.GetRun(id)), steps = runner.Steps(id).Select(s => new { step_index = s.StepIndex, state = s.State }).ToList() });
            }));

        group.MapPost(root + "/{id}/close", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityExperimentService service, CancellationToken ct) =>
            await RunBody<CloseRequest>(request, assistant, audit, "POST /opportunity-experiments/{id}/close", false, ct, null, (body, actor) =>
                Results.Ok(ToJson(service.Close(id, body.Decision ?? string.Empty, actor, ct)))));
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

    /// <summary>
    /// TRUST10B3: an approve route. After the owner check and before anything changes, the zone check runs on the stored content (its text comes from the record, never from the request);
    /// the approve then only applies to that content (compare-and-swap), else 409 content_changed. A record that does not exist goes on to the usual 404.
    /// </summary>
    private static async Task<IResult> RunApprove(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, (IZoneAuthorizer Zones, OperationProofStash Stash, ITrustRequestContext Context, TimeProvider Time) trust, string verb, string id, CancellationToken ct, Func<string?> content, Func<string, string?, IResult> approve)
    {
        if (OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, false, out var actor) is { } refused)
        {
            return refused;
        }

        var body = await ApproveRouteGuard.ReadBodyAsync(request, ct);
        if (body.Refusal is { } badBody)
        {
            return badBody;
        }

        var (challengeId, badChallenge) = ApproveRouteGuard.ChallengeIdOf(body.Root);
        if (badChallenge is not null)
        {
            return badChallenge;
        }

        string? authorizedSha256 = null;
        if (content() is { } json)
        {
            if (ApproveRouteGuard.Check(trust.Zones, trust.Stash, trust.Context, trust.Time, (ZoneIds.Jobs, ZoneOperation.Write), TrustTransactionText.Build(verb, id, json), challengeId) is { } notProven)
            {
                return notProven;
            }

            authorizedSha256 = ContentHash.Sha256Hex(json);
        }

        return OwnerRouteKit.Guard(() => approve(actor, authorizedSha256), Map);
    }

    private static IResult? Map(Exception ex)
    {
        if (ex is ExperimentContentChangedException)
        {
            return ApiHelpers.ContentChanged();
        }

        if (ex is not ExperimentException e)
        {
            return null;
        }

        var status = e.Code switch
        {
            ExperimentCodes.NotFound => StatusCodes.Status404NotFound,
            ExperimentCodes.Forbidden or ExperimentCodes.OwnerRuleDenied => StatusCodes.Status403Forbidden,
            ExperimentCodes.TooManyActions or ExperimentCodes.RequesterActionLimit => StatusCodes.Status429TooManyRequests,
            ExperimentCodes.InvalidState or ExperimentCodes.AlreadyActive or ExperimentCodes.DeadlinePassed or ExperimentCodes.ModeBlocked or ExperimentCodes.OpportunityNotEligible => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return OwnerRouteKit.Error(status, e.Code, Messages.GetValueOrDefault(e.Code, "Richiesta rifiutata."));
    }

    private static IResult NotFound() => OwnerRouteKit.NotFound(ExperimentCodes.NotFound, Messages[ExperimentCodes.NotFound]);

    // One projection with the approval text (ExperimentApprovalContent): the response and the hash cannot drift apart.
    private static object ToJson(OpportunityExperiment e) => ExperimentApprovalContent.ExperimentProjection(e);

    private static object ActionJson(ExperimentAction a) => ExperimentApprovalContent.ActionProjection(a);

    private sealed record StepRequest(
        [property: JsonRequired] string? Description,
        [property: JsonRequired] string? ExecutorKind,
        [property: JsonRequired] double BudgetEur,
        [property: JsonRequired] string? SuccessCheck,
        [property: JsonRequired] string? ActionKind);

    private sealed record ProposeRequest(
        [property: JsonRequired] string? GoalId,
        [property: JsonRequired] string? OpportunityId,
        [property: JsonRequired] string? Hypothesis,
        [property: JsonRequired] string? Metric,
        [property: JsonRequired] double Target,
        [property: JsonRequired] double BudgetEur,
        [property: JsonRequired] DateTimeOffset Deadline,
        [property: JsonRequired] List<string>? StopConditions,
        [property: JsonRequired] List<StepRequest>? Plan)
    {
        // Steps are numbered by position, so a client cannot send a gap or a duplicate index.
        public ExperimentInput ToInput() => new(
            GoalId ?? string.Empty, OpportunityId ?? string.Empty, Hypothesis ?? string.Empty, Metric ?? string.Empty, Target, BudgetEur, Deadline, StopConditions ?? [],
            (Plan ?? []).Select((s, i) => new ExperimentStep(i, s.Description ?? string.Empty, s.ExecutorKind ?? string.Empty, s.BudgetEur, s.SuccessCheck ?? string.Empty, s.ActionKind ?? string.Empty)).ToList());
    }

    private sealed record ActionRequest(
        [property: JsonRequired] int StepIndex,
        [property: JsonRequired] string? ActionKind,
        [property: JsonRequired] double AmountEur,
        [property: JsonRequired] string? Reason,
        [property: JsonRequired] string? ExpectedBenefit);

    private sealed record ResultRequest([property: JsonRequired] double ActualValue);

    private static object? RunJson(ExperimentRun? run) =>
        run is null ? null : new { state = run.State, pause_reason = run.PauseReason, heartbeat_at = run.HeartbeatAt, updated_at = run.UpdatedAt };

    private sealed record ResolveRequest([property: JsonRequired] string? Outcome);

    private sealed record CloseRequest([property: JsonRequired] string? Decision);
}
