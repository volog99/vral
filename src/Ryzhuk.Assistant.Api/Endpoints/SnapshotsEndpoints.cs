using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Snapshot e rollback (T-016, requisito 7): POST/GET /snapshots, POST /rollback/{id}.
/// Il ripristino e' un'operazione di Control Plane (capability "config_change", sempre
/// consentita al proprietario, RFC-008 §4.3): distruttiva per definizione (sovrascrive
/// configurazione, modelli, tool e server MCP correnti), quindi il motore impone
/// comunque uno snapshot automatico dello stato attuale PRIMA di ripristinare
/// (ControlPlaneGate: decision.SnapshotRequired -&gt; snapshot creato prima di eseguire).
/// </summary>
public static class SnapshotsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/snapshots", (SnapshotService snapshots) => Results.Ok(snapshots.List()));

        group.MapPost("/snapshots", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, SnapshotService snapshots) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            SnapshotCreateRequest? createRequest = null;
            if (request.ContentLength is > 0)
            {
                try
                {
                    createRequest = await request.ReadFromJsonAsync<SnapshotCreateRequest>(RyzhukJson.Options);
                }
                catch (JsonException ex)
                {
                    return ApiHelpers.ValidationError(ex.Message);
                }
            }

            var scope = createRequest?.Scope ?? "full";
            var payload = new SnapshotService.CreatePayload(scope);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "config_change",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "snapshot.create",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = "config:current",
                PendingActionKind = "snapshot.create",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, async () => await snapshots.CreateAsync(scope, automatic: false));

            if (result.Status == Ryzhuk.Assistant.Core.Runtime.GateStatus.Executed)
            {
                return Results.Json(new { decision = result.Decision, result = result.Value }, statusCode: StatusCodes.Status201Created);
            }

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/rollback/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, SnapshotService snapshots) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (snapshots.Get(id) is null)
            {
                return ApiHelpers.NotFound($"snapshot non trovato: {id}");
            }

            var payload = new SnapshotService.RollbackPayload(id);
            var outcome = SnapshotRestoreOutcome.NotFound;
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "config_change",
                RiskClass = RiskClass.G3ControlledChange,
                Destructive = true,
                ActionName = "snapshot.rollback",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"snapshot:{id}",
                ResourceHash = snapshots.Get(id)?.Sha256 ?? "",
                PendingActionKind = "snapshot.rollback",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () =>
            {
                outcome = snapshots.TryRestore(id);
                return Task.FromResult<object?>(new { restored = outcome == SnapshotRestoreOutcome.Restored, id });
            });

            // DEC-054: the stop's audit records are late; nothing was restored and the stop stays in force.
            return result.Status == Ryzhuk.Assistant.Core.Runtime.GateStatus.Executed && outcome == SnapshotRestoreOutcome.StopAuditPending
                ? Results.Json(new { error = AssistantService.StopAuditPendingErrorCode, message = "registro di audit in ritardo: lo stop resta attivo, riprova" }, statusCode: StatusCodes.Status409Conflict)
                : ApiHelpers.ToHttpResult(result);
        });
    }
}
