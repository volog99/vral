using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// COORD7A: the owner's coordinator runs. <c>POST /orchestrator/runs</c> creates one from a goal, <c>GET /orchestrator/runs</c> lists them and
/// <c>GET /orchestrator/runs/{id}</c> reads one with its nodes. Behind the owner bearer middleware; every origin but <c>owner_command</c> gets 403
/// (audited as <c>coordinator.route_denied</c>, route pattern only) before the body or the id is looked at. Ids are validated before any use and
/// never echoed; bodies are strict JSON of at most 64 KiB. The service does the work and its audit; no token, path or provider text is answered.
/// </summary>
public static class CoordinatorRunEndpoints
{
    private const int DefaultListLimit = 50;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/orchestrator/runs", (HttpRequest request, AssistantService assistant, AuditLedger audit, CoordinatorRunService runs, CancellationToken ct) =>
        {
            // Fail closed: until the owner check has run, the origin is untrusted.
            var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
            return OwnerJsonBody.RunAsync<CreateRunBody>(
                request,
                () =>
                {
                    var rejected = RequireOwner(request, assistant, audit, "POST /orchestrator/runs", out var parsed);
                    origin = parsed;
                    return rejected;
                },
                ct,
                body => Task.FromResult(ToCreateResult(runs.Create(body.GoalId ?? string.Empty, origin))),
                OwnerRouteKit.StrictOptions);
        });

        group.MapGet("/orchestrator/runs", (HttpRequest request, AssistantService assistant, AuditLedger audit, CoordinatorRunService runs) =>
        {
            if (RequireOwner(request, assistant, audit, "GET /orchestrator/runs", out _) is { } rejected)
            {
                return rejected;
            }

            var raw = request.Query["limit"].FirstOrDefault();
            var limit = DefaultListLimit;
            if (!string.IsNullOrEmpty(raw) && !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out limit))
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_limit");
            }

            return Results.Json(new { runs = runs.List(limit).Select(RunJson).ToList() });
        });

        group.MapGet("/orchestrator/runs/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, CoordinatorRunService runs) =>
        {
            if (RequireOwner(request, assistant, audit, "GET /orchestrator/runs/{id}", out _) is { } rejected)
            {
                return rejected;
            }

            if (!CoordinatorIds.IsRunId(id))
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_id");
            }

            if (runs.Get(id) is not { } run)
            {
                return Error(StatusCodes.Status404NotFound, "not_found");
            }

            var nodes = runs.Nodes(id).Select(n => new { id = n.Id, activity_id = n.ActivityId, kind = n.Kind, state = n.State, attempt = n.Attempt, fix_round = n.FixRound }).ToList();
            return Results.Json(new { run = RunJson(run), nodes });
        });
    }

    private static IResult ToCreateResult(RunCommandResult result) => result.Outcome switch
    {
        RunOutcomes.Ok when result.Run is { } run => Results.Json(new { run = RunJson(run) }, statusCode: StatusCodes.Status201Created),
        RunOutcomes.InvalidId => Error(StatusCodes.Status400BadRequest, "invalid_id"),
        RunOutcomes.NotFound => Error(StatusCodes.Status404NotFound, "not_found"),
        RunOutcomes.NotOwner => Error(StatusCodes.Status403Forbidden, "forbidden"),
        RunOutcomes.PlanInvalid => Results.Json(new { error = "plan_invalid", code = result.Code }, statusCode: StatusCodes.Status409Conflict),
        _ => Error(StatusCodes.Status409Conflict, "conflict"),
    };

    private static object RunJson(CoordinatorRun run) => new
    {
        id = run.Id,
        goal_id = run.GoalId,
        state = run.State,
        classification = run.Classification,
        plan_version = run.PlanVersion,
        spent_eur = run.SpentCents / 100m,
        reserved_eur = run.ReservedCents / 100m,
        created_at = run.CreatedAt,
    };

    private static IResult Error(int status, string code) => Results.Json(new { error = code }, statusCode: status);

    /// <summary>Null for the owner. A refused caller is audited (<c>coordinator.route_denied</c>, route only); a failing audit write never turns the refusal into an allow.</summary>
    internal static IResult? RequireOwner(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, out ActionOrigin origin)
    {
        if (ResearchEndpoints.RequireOwner(request, assistant, out origin) is not { } rejected)
        {
            return null;
        }

        try
        {
            audit.Write(actor: "api", action: "coordinator.route_denied", outcome: "deny", reason: "origin is not owner_command", detail: "route=" + route);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The refusal stands without its audit row.
        }

        // The shared owner check words its 403 for the research routes: answer with the coordinator's own text.
        return rejected is IStatusCodeHttpResult { StatusCode: StatusCodes.Status403Forbidden }
            ? Results.Json(new { error = "forbidden", message = "solo il proprietario può gestire il coordinatore (owner_command)" }, statusCode: StatusCodes.Status403Forbidden)
            : rejected;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record CreateRunBody(string? GoalId);
}
