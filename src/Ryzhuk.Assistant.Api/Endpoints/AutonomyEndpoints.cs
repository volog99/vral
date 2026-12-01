using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-044a: the autonomy levels 1-4 as a READ-ONLY view. <c>GET /autonomy</c> returns the current mode, its level, the stopped flag and
/// the level table; <c>GET /autonomy/history?limit=N</c> the most recent mode changes (N is 1..100, default 20, anything else is a 400).
/// There is no write route: the level follows the mode, and the mode changes only through the existing PATCH /config (owner policy,
/// approval and audit unchanged). A level never widens the capability policy, which these routes neither call nor alter. Every route
/// sits behind the owner bearer middleware and refuses every origin but <c>owner_command</c> (403, audited as <c>autonomy.denied</c>
/// with the route pattern only) before the query is looked at. The owner-only writes of the level 4 limits live in
/// <see cref="MissionLimitsEndpoints"/> (044b2), which reuses <see cref="RequireOwner"/>.
/// </summary>
public static class AutonomyEndpoints
{
    private const int DefaultLimit = 20;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/autonomy", (HttpRequest request, AssistantService assistant, AuditLedger audit) =>
        {
            if (RequireOwner(request, assistant, audit, "GET /autonomy") is { } rejected)
            {
                return rejected;
            }

            var mode = assistant.GetConfig().AutonomyMode;
            return Results.Json(
                new
                {
                    mode = RyzhukJson.EnumLabel(mode),
                    level = ToJson(AutonomyLevels.ForMode(mode)),
                    stopped = AutonomyLevels.IsStopped(mode),
                    levels = AutonomyLevels.All.Select(ToJson).ToList(),
                },
                RyzhukJson.Options);
        });

        group.MapGet("/autonomy/history", (HttpRequest request, AssistantService assistant, AuditLedger audit, AutonomyHistoryService history, DecisionFatigueService fatigue) =>
        {
            if (RequireOwner(request, assistant, audit, "GET /autonomy/history") is { } rejected)
            {
                return rejected;
            }

            if (!TryReadLimit(request, out var limit))
            {
                return ApiHelpers.BadRequest($"limit deve essere un numero intero da 1 a {AutonomyHistoryService.MaxLimit}");
            }

            // entries: the mode changes (044a); limits: the level 4 limits changes and limit hits (044b2), a separate closed-set list.
            return Results.Json(new { entries = history.Recent(limit), limits = history.RecentLimits(limit), fatigue = fatigue.Compute() }, RyzhukJson.Options);
        });

        // Broker/UIA plan S1: the owner undoes one done step of a finished plan; every gate (ids, stop, claim, audit) lives in PlanSummary.
        group.MapPost("/autonomy/plans/{id}/steps/{step}/undo", async (string id, string step, HttpRequest request, AssistantService assistant, AuditLedger audit, PlanSummary summary, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, audit, "POST /autonomy/plans/{id}/steps/{step}/undo") is { } rejected)
            {
                return rejected;
            }

            var outcome = await summary.UndoAsync(id, step, ct).ConfigureAwait(false);
            return outcome.Result switch
            {
                UndoResult.Undone => Results.Json(new { status = "rolled_back", proposed_rule_id = outcome.ProposedRuleId }, RyzhukJson.Options),
                UndoResult.InvalidId => ApiHelpers.BadRequest("id del piano o del passo non valido"),
                UndoResult.NotFound => UndoError(StatusCodes.Status404NotFound, "not_found", "piano o passo sconosciuto"),
                UndoResult.Stopped => UndoError(StatusCodes.Status409Conflict, "emergency_stop", "lo stop di emergenza è attivo: nessun annulla"),
                UndoResult.AuditFailed => UndoError(StatusCodes.Status503ServiceUnavailable, "audit_failed", "audit non scrivibile: annulla rifiutato"),
                UndoResult.RollbackFailed => UndoError(StatusCodes.Status500InternalServerError, "rollback_failed", "annulla non riuscito: il passo va controllato a mano"),
                _ => UndoError(StatusCodes.Status409Conflict, "not_undoable", "questo passo non si può annullare"),
            };
        });
    }

    private static IResult UndoError(int status, string error, string message) => Results.Json(new { error, message }, statusCode: status);

    /// <summary>No limit means the default; a present limit must be one plain integer in range (a repeated key, a sign or a blank is a 400).</summary>
    private static bool TryReadLimit(HttpRequest request, out int limit)
    {
        limit = DefaultLimit;
        if (!request.Query.TryGetValue("limit", out var values))
        {
            return true;
        }

        return values.Count == 1
            && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out limit)
            && limit is >= 1 and <= AutonomyHistoryService.MaxLimit;
    }

    /// <summary>Null for the owner; otherwise the 400/403 result. A refused caller is audited with the route pattern only.</summary>
    internal static IResult? RequireOwner(HttpRequest request, AssistantService assistant, AuditLedger audit, string route)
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

        audit.Write(actor: "api", action: "autonomy.denied", outcome: "deny", reason: "origin is not owner_command", detail: $"route={route}");
        return Results.Json(new { error = "forbidden", message = "solo il proprietario può usare i livelli di autonomia (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static object ToJson(AutonomyLevelInfo level) => new
    {
        number = level.Number,
        id = level.Id,
        label = level.Label,
        description = level.Description,
        modes = level.Modes.Select(RyzhukJson.EnumLabel).ToList(),
    };
}
