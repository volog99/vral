using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Memoria condivisa lato assistente (T-018b3a, RFC-009 §3.2 - decisione del Director):
/// l'assistente puo' SOLO cercare (in lettura, con l'ACL dell'attore dedicato di Ryzhuk
/// OS, mai come proprietario) e proporre ricordi - ogni proposta passa SEMPRE dal Memory
/// Curator di Ryzhuk OS, mai una scrittura diretta da qui. GET /memory e POST
/// /memory/propose inoltrano tramite l'Adapter (nessuna logica di curatela duplicata);
/// Ryzhuk OS irraggiungibile o in emergenza -&gt; 503, MAI risultati finti (D7/D9).
///
/// Le rotte gia' dichiarate nel contratto <c>PATCH|DELETE /memory/{id}</c> restano
/// riservate al proprietario dal pannello di Ryzhuk OS (T-018b3b): qui rispondono
/// SEMPRE 403, senza toccare l'Adapter - l'assistente non ha mai un percorso per
/// modificare o cancellare un ricordo condiviso.
/// </summary>
public static class MemoryEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/memory", async (
            HttpRequest request,
            AssistantService assistant,
            ControlPlaneGate gate,
            RyzhukOsAdapterClient adapterClient,
            CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            var query = request.Query["q"].FirstOrDefault() ?? "";
            var levels = request.Query["levels"].FirstOrDefault()?
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var status = request.Query["status"].FirstOrDefault();
            int? limit = int.TryParse(request.Query["limit"].FirstOrDefault(), out var parsedLimit) ? parsedLimit : null;

            var correlationId = ApiHelpers.CorrelationId(request);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "memory_search",
                RiskClass = RiskClass.G0Observation,
                ActionName = "memory.search",
                CorrelationId = correlationId,
                ResourceRef = "memory:search",
                PendingActionKind = "memory.search",
                PayloadJson = JsonSerializer.Serialize(new { q = query, levels, status, limit }, RyzhukJson.Options),
            }, async () => await SearchAsync(query, levels, status, limit, adapterClient, correlationId, ct));

            if (result.Status == GateStatus.Executed)
            {
                var outcome = (MemorySearchOutcome)result.Value!;
                if (outcome.UnavailableReason is { } reason)
                {
                    return Results.Json(
                        new { error = "ryzhuk_os_unavailable", message = reason },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(new { decision = result.Decision, result = outcome.Result });
            }

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/memory/propose", async (
            HttpRequest request,
            AssistantService assistant,
            ControlPlaneGate gate,
            RyzhukOsAdapterClient adapterClient,
            CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            RyzhukOsMemoryProposeRequest? proposeRequest;
            try
            {
                proposeRequest = await request.ReadFromJsonAsync<RyzhukOsMemoryProposeRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (proposeRequest is null || proposeRequest.Candidates.Count == 0)
            {
                return ApiHelpers.ValidationError("serve almeno un candidato in candidates");
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "memory_propose",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "memory.propose",
                CorrelationId = correlationId,
                ResourceRef = "memory:propose",
                PendingActionKind = "memory.propose",
                PayloadJson = JsonSerializer.Serialize(proposeRequest, RyzhukJson.Options),
            }, async () => await ProposeAsync(proposeRequest, origin.Type, adapterClient, correlationId, ct));

            if (result.Status == GateStatus.Executed)
            {
                var outcome = (MemoryProposeOutcome)result.Value!;
                if (outcome.UnavailableReason is { } reason)
                {
                    return Results.Json(
                        new { error = "ryzhuk_os_unavailable", message = reason },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(new { decision = result.Decision, result = outcome.Result });
            }

            return ApiHelpers.ToHttpResult(result);
        });

        // Il contratto dichiara PATCH/DELETE /memory/{id} (memoria "propria" dell'assistente,
        // mai implementata prima d'ora): ora che GET /memory agisce sulla memoria CONDIVISA
        // di Ryzhuk OS, modificarla o cancellarla resta riservato al proprietario dal
        // pannello di Ryzhuk OS (T-018b3b) - qui SEMPRE 403, nessun accesso all'Adapter.
        group.MapPatch("/memory/{id}", (string id) => ReservedToOwner());
        group.MapDelete("/memory/{id}", (string id) => ReservedToOwner());
    }

    private static IResult ReservedToOwner() => Results.Json(
        new
        {
            error = "reserved_to_owner",
            message = "riservato al proprietario da Ryzhuk OS: la memoria condivisa si modifica o si "
                + "archivia solo dal pannello di Ryzhuk OS, mai dall'assistente (T-018b3a/T-018b3b)",
        },
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>Cerca davvero (dentro il Gate, cosi' finisce in audit): mai risultati finti se Ryzhuk OS non risponde.</summary>
    private static async Task<object?> SearchAsync(
        string query, IReadOnlyList<string>? levels, string? status, int? limit,
        RyzhukOsAdapterClient adapterClient, string correlationId, CancellationToken ct)
    {
        var adapterResult = await adapterClient.SearchMemoryAsync(query, levels, status, limit, correlationId, ct).ConfigureAwait(false);
        if (adapterResult.IsOk)
        {
            return new MemorySearchOutcome { Result = adapterResult.Value };
        }

        return new MemorySearchOutcome { UnavailableReason = UnavailableReasonFor(adapterResult) };
    }

    /// <summary>Propone davvero (dentro il Gate): SEMPRE tramite il Memory Curator di Ryzhuk OS, mai una scrittura diretta.</summary>
    private static async Task<object?> ProposeAsync(
        RyzhukOsMemoryProposeRequest request, ActionOriginType originType,
        RyzhukOsAdapterClient adapterClient, string correlationId, CancellationToken ct)
    {
        var adapterResult = await adapterClient.ProposeMemoryAsync(request, originType, "memory_propose", correlationId, ct).ConfigureAwait(false);
        if (adapterResult.IsOk)
        {
            return new MemoryProposeOutcome { Result = adapterResult.Value };
        }

        return new MemoryProposeOutcome { UnavailableReason = UnavailableReasonFor(adapterResult) };
    }

    private static string UnavailableReasonFor<T>(RyzhukOsAdapterResult<T> adapterResult) => adapterResult.Outcome switch
    {
        RyzhukOsAdapterOutcome.Blocked => "Ryzhuk OS ha bloccato le scritture (emergenza attiva)",
        RyzhukOsAdapterOutcome.Unreachable => "Ryzhuk OS e' irraggiungibile",
        _ => "l'Adapter di Ryzhuk OS ha rifiutato la richiesta: " + (adapterResult.Error ?? "errore sconosciuto"),
    };

    private sealed record MemorySearchOutcome
    {
        public RyzhukOsMemorySearchResult? Result { get; init; }

        public string? UnavailableReason { get; init; }
    }

    private sealed record MemoryProposeOutcome
    {
        public RyzhukOsMemoryProposeResult? Result { get; init; }

        public string? UnavailableReason { get; init; }
    }
}
