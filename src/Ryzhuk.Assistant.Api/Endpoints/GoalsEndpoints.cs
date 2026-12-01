using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-041b: the owner's goals and plans on top of <see cref="GoalService"/>. <c>GET /goals</c> lists the top-level goals (or the
/// direct sub-goals of <c>parent_id</c>, optionally filtered by <c>status</c>), <c>POST /goals</c> creates one, <c>GET|PATCH|DELETE
/// /goals/{id}</c> read, change and remove it with its sub-goals, <c>GET|POST /goals/{id}/activities</c> and <c>PATCH
/// /goals/activities/{activityId}</c> manage the steps, and <c>GET /goals/next-actions</c> is the plan: what can be worked on now.
/// Every route sits behind the owner bearer middleware and refuses every origin but <c>owner_command</c> (403, audited as
/// <c>goal.denied</c> with the route pattern only): the service itself does no authorisation. A validation error is a 400 and an unknown
/// goal or activity a 404, both with the service's fixed message, never the request text; nothing is stored in either case.
/// </summary>
public static class GoalsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/goals", (HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals) =>
            Run(request, assistant, audit, "GET /goals", () =>
            {
                var parentId = Query(request, "parent_id");
                var views = goals.ListGoals(parentId, Query(request, "status"));

                // parent_id omitted means the top level only (the service's null means every goal at any level).
                return Results.Ok((parentId is null ? views.Where(v => v.Goal.ParentId is null) : views).Select(ToJson).ToList());
            }));

        group.MapPost("/goals", async (HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals, CancellationToken ct) =>
            await RunWithBodyAsync<GoalRequest>(request, assistant, audit, "POST /goals", ct, body =>
            {
                var goal = goals.CreateGoal(new NewGoal(
                    body.Title ?? "",
                    body.Target ?? 0,
                    body.Current ?? 0,
                    body.Metric ?? "",
                    body.Unit ?? "",
                    body.Criteria,
                    body.Deadline,
                    string.IsNullOrEmpty(body.ParentId) ? null : body.ParentId,
                    body.Status ?? GoalStatuses.Active));
                return Results.Json(ToJson(goals.GetGoal(goal.Id)!), statusCode: StatusCodes.Status201Created);
            }));

        group.MapGet("/goals/next-actions", (HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals) =>
            Run(request, assistant, audit, "GET /goals/next-actions", () => Results.Ok(goals.NextActions().Select(ToJson).ToList())));

        group.MapGet("/goals/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals) =>
            Run(request, assistant, audit, "GET /goals/{id}", () =>
                goals.GetGoal(id) is { } view ? Results.Ok(ToJson(view)) : GoalNotFound()));

        group.MapPatch("/goals/{id}", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals, CancellationToken ct) =>
            await RunWithBodyAsync<GoalRequest>(request, assistant, audit, "PATCH /goals/{id}", ct, body =>
            {
                goals.UpdateGoal(id, new GoalUpdate(
                    body.Title,
                    body.Metric,
                    body.Unit,
                    body.Target,
                    body.Current,
                    body.Criteria,
                    body.Deadline,
                    body.ClearDeadline ?? false,
                    body.Status));
                return Results.Ok(ToJson(goals.GetGoal(id)!));
            }));

        group.MapDelete("/goals/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals) =>
            Run(request, assistant, audit, "DELETE /goals/{id}", () => goals.DeleteGoal(id) ? Results.NoContent() : GoalNotFound()));

        group.MapGet("/goals/{id}/activities", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals) =>
            Run(request, assistant, audit, "GET /goals/{id}/activities", () =>
                goals.GetGoal(id) is null ? GoalNotFound() : Results.Ok(goals.ListActivities(id).Select(ToJson).ToList())));

        group.MapPost("/goals/{id}/activities", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals, CancellationToken ct) =>
            await RunWithBodyAsync<ActivityRequest>(request, assistant, audit, "POST /goals/{id}/activities", ct, body =>
            {
                if (goals.GetGoal(id) is null)
                {
                    return GoalNotFound();
                }

                var activity = goals.AddActivity(new NewActivity(id, body.Title ?? "", body.DependsOn, body.Deadline, body.NextAction, body.MissionId));
                return Results.Json(ToJson(activity), statusCode: StatusCodes.Status201Created);
            }));

        // Distinct from /goals/{id}/activities by segment count and from /goals/{id} by the literal "activities" segment.
        group.MapPatch("/goals/activities/{activityId}", async (string activityId, HttpRequest request, AssistantService assistant, AuditLedger audit, GoalService goals, CancellationToken ct) =>
            await RunWithBodyAsync<ActivityRequest>(request, assistant, audit, "PATCH /goals/activities/{activityId}", ct, body =>
                Results.Ok(ToJson(goals.UpdateActivity(activityId, new ActivityUpdate(
                    body.Title,
                    body.Status,
                    body.DependsOn,
                    body.Deadline,
                    body.ClearDeadline ?? false,
                    body.NextAction,
                    body.MissionId))))));

        // TASK-046b: hands one activity to the best executor. No body is read (the ids in the path are everything); the orchestrator
        // validates them (400), finds them (404), refuses a non-open activity or a stop (409) and only then asks an executor.
        group.MapPost("/goals/{goalId}/activities/{activityId}/delegate", async (string goalId, string activityId, HttpRequest request, AssistantService assistant, AuditLedger audit, Orchestrator orchestrator, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, audit, "POST /goals/{goalId}/activities/{activityId}/delegate") is { } rejected)
            {
                return rejected;
            }

            // RequireOwner parsed the same headers successfully a line ago.
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out _))
            {
                return ApiHelpers.BadRequest("origine non valida");
            }

            var result = await orchestrator.DelegateActivityAsync(goalId, activityId, origin, ct);
            return result.Outcome switch
            {
                DelegationOutcomes.Ran => Results.Ok(new
                {
                    outcome = result.Outcome,
                    run_id = result.Run!.RunId,
                    executor_id = result.Run.ExecutorId,
                    status = result.Run.Status.ToString(),
                    reason = result.Run.ReasonCode,
                    certainty = result.Certainty,
                }),
                DelegationOutcomes.InvalidId => ApiHelpers.BadRequest("Identificativo di obiettivo o attività non valido."),
                DelegationOutcomes.NotFound => ApiHelpers.NotFound("Obiettivo o attività non trovati."),
                DelegationOutcomes.Conflict => ApiHelpers.Conflict("L'attività non può essere delegata ora (già in corso, conclusa, con dipendenze aperte o già in delega)."),
                DelegationOutcomes.EmergencyStop => Results.Json(new { error = "emergency_stop_active", message = "emergency stop attivo: lascia lo stop prima di delegare" }, statusCode: StatusCodes.Status409Conflict),
                _ => Results.Json(new { error = "forbidden", message = "solo il proprietario può delegare (owner_command)" }, statusCode: StatusCodes.Status403Forbidden),
            };
        });

        // TASK-046d: the owner's verdict on a delegated run: {"run_id","verdict":"accepted"|"rejected"}. accepted closes the activity
        // (doing -> done) only when the run is completed with an artifact; rejected reopens it (doing -> todo). The body is read after the
        // owner check and never echoed; ids and verdict are validated by the orchestrator (400), a run of another activity is a 404.
        group.MapPost("/goals/{goalId}/activities/{activityId}/verdict", async (string goalId, string activityId, HttpRequest request, AssistantService assistant, AuditLedger audit, Orchestrator orchestrator, CancellationToken ct) =>
            await RunWithBodyAsync<VerdictRequest>(request, assistant, audit, "POST /goals/{goalId}/activities/{activityId}/verdict", ct, async body =>
            {
                // RequireOwner parsed the same headers successfully before the body was read.
                if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out _))
                {
                    return ApiHelpers.BadRequest("origine non valida");
                }

                var result = await orchestrator.RecordActivityVerdictAsync(goalId, activityId, body.RunId, body.Verdict, origin, ct);
                return result.Outcome switch
                {
                    DelegationOutcomes.Recorded => Results.Ok(new { outcome = result.Outcome, activity_status = result.ActivityStatus }),
                    DelegationOutcomes.InvalidId => ApiHelpers.BadRequest("Identificativo di obiettivo, attività o esecuzione non valido."),
                    DelegationOutcomes.InvalidVerdict => ApiHelpers.BadRequest("Verdetto non valido: usa \"accepted\" o \"rejected\"."),
                    DelegationOutcomes.NotFound => ApiHelpers.NotFound("Obiettivo, attività o esecuzione di questa attività non trovati."),
                    DelegationOutcomes.Conflict => ApiHelpers.Conflict("Verdetto non applicabile ora (attività non in corso, esecuzione senza risultato verificato o già in aggiornamento)."),
                    DelegationOutcomes.EmergencyStop => Results.Json(new { error = "emergency_stop_active", message = "emergency stop attivo: lascia lo stop prima di dare il verdetto" }, statusCode: StatusCodes.Status409Conflict),
                    _ => Results.Json(new { error = "forbidden", message = "solo il proprietario può dare il verdetto (owner_command)" }, statusCode: StatusCodes.Status403Forbidden),
                };
            }));
    }

    /// <summary>Owner check, then the action with the goal exceptions mapped to 400 / 404.</summary>
    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<IResult> action)
    {
        if (RequireOwner(request, assistant, audit, route) is { } rejected)
        {
            return rejected;
        }

        return Guard(action);
    }

    /// <summary>Like <see cref="Run"/> but reads the JSON body only after the owner check, so a refused caller costs nothing.</summary>
    private static Task<IResult> RunWithBodyAsync<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct, Func<T, IResult> action)
        where T : class =>
        RunWithBodyAsync<T>(request, assistant, audit, route, ct, body => Task.FromResult(Guard(() => action(body))));

    /// <summary>The owner check, the body cap and the JSON parse of <see cref="OwnerJsonBody"/>, then an asynchronous action that maps its own errors.</summary>
    private static Task<IResult> RunWithBodyAsync<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct, Func<T, Task<IResult>> action)
        where T : class =>
        OwnerJsonBody.RunAsync(request, () => RequireOwner(request, assistant, audit, route), ct, action);

    /// <summary>Runs the action and maps the goal exceptions to 400 (fixed validation message) / 404.</summary>
    private static IResult Guard(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (GoalValidationException ex)
        {
            return ApiHelpers.BadRequest(ex.Message);
        }
        catch (GoalNotFoundException ex)
        {
            return ApiHelpers.NotFound(ex.Message);
        }
    }

    /// <summary>Null for the owner; otherwise the 400/403 result. A refused caller is audited with the route pattern only.</summary>
    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant, AuditLedger audit, string route)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        // ChatTurnOrigin.IsOwner: an owner command below the ASR confidence threshold is not the owner.
        if (ChatTurnOrigin.IsOwner(origin))
        {
            return null;
        }

        audit.Write(actor: "api", action: "goal.denied", outcome: "deny", reason: "origin is not owner_command", detail: $"route={route}");
        return Results.Json(new { error = "forbidden", message = "solo il proprietario può gestire gli obiettivi (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static string? Query(HttpRequest request, string key) =>
        request.Query[key].FirstOrDefault() is { Length: > 0 } value ? value : null;

    private static IResult GoalNotFound() => ApiHelpers.NotFound("Obiettivo non trovato.");

    private static object ToJson(GoalView view) => new
    {
        id = view.Goal.Id,
        parent_id = view.Goal.ParentId,
        title = view.Goal.Title,
        metric = view.Goal.Metric,
        unit = view.Goal.Unit,
        target = view.Goal.Target,
        current = view.Goal.Current,
        criteria = view.Goal.Criteria,
        status = view.Goal.Status,
        deadline = view.Goal.Deadline,
        created_at = view.Goal.CreatedAt,
        updated_at = view.Goal.UpdatedAt,
        progress_percent = view.ProgressPercent,
        child_ids = view.ChildIds,
    };

    private static object ToJson(Activity activity) => new
    {
        id = activity.Id,
        goal_id = activity.GoalId,
        title = activity.Title,
        status = activity.Status,
        depends_on = activity.DependsOn,
        deadline = activity.Deadline,
        next_action = activity.NextAction,
        mission_id = activity.MissionId,
        created_at = activity.CreatedAt,
        updated_at = activity.UpdatedAt,
    };

    // One request shape for create and patch: on create a missing value takes the service default (and is validated there), on patch
    // a missing value leaves the field unchanged. Property names are snake_case through RyzhukJson.Options, like the Budget routes.
    private sealed record GoalRequest(
        string? Title,
        string? Metric,
        string? Unit,
        double? Target,
        double? Current,
        List<string>? Criteria,
        DateTimeOffset? Deadline,
        bool? ClearDeadline,
        string? Status,
        string? ParentId);

    private sealed record VerdictRequest(string? RunId, string? Verdict);

    private sealed record ActivityRequest(
        string? Title,
        string? Status,
        List<string>? DependsOn,
        DateTimeOffset? Deadline,
        bool? ClearDeadline,
        string? NextAction,
        string? MissionId);
}
