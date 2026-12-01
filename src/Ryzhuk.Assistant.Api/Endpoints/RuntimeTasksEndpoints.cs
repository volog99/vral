using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// POST /runtime/tasks, POST /runtime/tasks/{id}/cancel (T-019b, RFC-008 §7). Un task
/// del runtime e' un obiettivo isolato dentro una missione (mission_id) o standalone:
/// qui uno standalone diventa una missione "leggera" (stessa cartella di lavoro
/// dell'assistente, budget dal Behavior Profile corrente) — nessun motore separato da
/// mantenere allineato al motore missioni.
/// </summary>
public static class RuntimeTasksEndpoints
{
    private sealed record RuntimeTaskCreateRequest(string? MissionId, string Goal);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/runtime/tasks", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, MissionService missions) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            RuntimeTaskCreateRequest? taskRequest;
            try
            {
                taskRequest = await request.ReadFromJsonAsync<RuntimeTaskCreateRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (taskRequest is null || string.IsNullOrWhiteSpace(taskRequest.Goal))
            {
                return ApiHelpers.ValidationError("goal obbligatorio");
            }

            if (taskRequest.MissionId is { Length: > 0 } missionId)
            {
                // Sotto una missione approvata: eredita l'origine dell'ordine approvato
                // (RFC-008 §4.1, modalita' mission - "la missione approvata vale come
                // ordine per le sue sotto-azioni"). T-019b requisito 5: accodato per
                // davvero (MissionRecord.PendingSubTasks) - MissionRunner lo inietta nella
                // trascrizione come messaggio utente al turno successivo del motore, non
                // solo una nota descrittiva.
                var updated = missions.EnqueueSubTask(missionId, taskRequest.Goal);
                if (updated is null)
                {
                    return ApiHelpers.NotFound($"missione non trovata: {missionId}");
                }

                return Results.Json(new { mission_id = missionId, goal = taskRequest.Goal, note = "sotto-task accodato alla missione esistente (esecuzione al prossimo turno del motore missioni)" }, statusCode: StatusCodes.Status201Created);
            }

            var create = new MissionCreateRequest
            {
                Goal = taskRequest.Goal,
                WorkingFolder = ".",
                Branch = "runtime-task-" + Guid.NewGuid().ToString("n")[..8],
                BudgetCapEur = 1m,
            };
            var validation = missions.Validate(create);
            if (!validation.Ok)
            {
                return ApiHelpers.ValidationError(validation.Error!);
            }

            GateResult result;
            try
            {
                result = await gate.ExecuteAsync(new GateRequest
                {
                    Origin = origin,
                    Capability = "missions",
                    RiskClass = RiskClass.G2ReversibleExperiment,
                    ActionName = "runtime_task.create",
                    CorrelationId = ApiHelpers.CorrelationId(request),
                    ResourceRef = "mission:new",
                    PendingActionKind = "runtime_task.create",
                    PayloadJson = JsonSerializer.Serialize(create, RyzhukJson.Options),
                }, async () => MissionService.ToDto(await missions.CreateAsync(create, validation.ResolvedWorkingFolder!, request.HttpContext.RequestAborted)));
            }
            catch (CapabilityEmergencyStopException)
            {
                // The stop engaged after the gate's decision (a stopped mode is already denied by the gate): nothing was cloned, stored or queued.
                return MissionsEndpoints.EmergencyStopActive();
            }

            if (result.Status == GateStatus.Executed)
            {
                return Results.Json(new { decision = result.Decision, result = result.Value }, statusCode: StatusCodes.Status201Created);
            }

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/runtime/tasks/{id}/cancel", async (string id, CancellationToken ct, HttpRequest request, AssistantService assistant, MissionService missions) =>
        {
            // Alias of /missions/{id}/cancel: same owner-origin rule (a cancel is the owner's explicit decision, never untrusted content).
            if (MissionsEndpoints.RequireOwnerCommand(request, assistant) is { } refused)
            {
                return refused;
            }

            var cancelled = await missions.CancelAsync(id, ct);
            return cancelled is null ? ApiHelpers.NotFound($"task/missione non trovato: {id}") : Results.Ok(new { result = MissionService.ToDto(cancelled) });
        });
    }
}
