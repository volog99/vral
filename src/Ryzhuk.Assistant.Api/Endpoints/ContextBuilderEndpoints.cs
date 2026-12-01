using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Context Builder lato assistente (T-018a2, RFC-009 §3.3): POST /context/build. Ryzhuk
/// OS raggiungibile -&gt; risultato dell'Adapter (stessa funzione, nessuna logica
/// duplicata). Irraggiungibile o in 423 -&gt; 503 con motivo esplicito: MAI un contesto
/// finto (incarico requisito 3). Passa dal Control Plane Gate come ogni altro comando
/// (origine, decisione, audit).
/// </summary>
public static class ContextBuilderEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/context/build", async (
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

            ContextBuildApiRequest? buildRequest;
            try
            {
                buildRequest = await request.ReadFromJsonAsync<ContextBuildApiRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (buildRequest is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "context_build",
                RiskClass = RiskClass.G0Observation,
                ActionName = "context.build",
                CorrelationId = correlationId,
                ResourceRef = "context_build",
                PendingActionKind = "context.build",
                PayloadJson = JsonSerializer.Serialize(buildRequest, RyzhukJson.Options),
            }, async () => await ComputeAsync(buildRequest, adapterClient, correlationId, ct));

            if (result.Status == GateStatus.Executed)
            {
                var outcome = (ContextBuildOutcome)result.Value!;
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
    }

    /// <summary>Calcola davvero il context build (dentro il Gate, cosi' finisce in audit): mai un contesto finto se Ryzhuk OS non risponde.</summary>
    private static async Task<object?> ComputeAsync(
        ContextBuildApiRequest request, RyzhukOsAdapterClient adapterClient, string correlationId, CancellationToken ct)
    {
        var adapterRequest = new RyzhukOsContextBuildRequest
        {
            Query = request.Query,
            MemoryScopes = request.MemoryScopes,
            Constraints = request.Constraints,
            TokenBudgetMax = request.TokenBudgetMax,
        };

        var adapterResult = await adapterClient.BuildContextAsync(adapterRequest, correlationId, ct).ConfigureAwait(false);

        if (adapterResult.IsOk)
        {
            return new ContextBuildOutcome { Result = new ContextBuildApiResult { Run = adapterResult.Value!.Run } };
        }

        var why = adapterResult.Outcome switch
        {
            RyzhukOsAdapterOutcome.Blocked => "Ryzhuk OS ha bloccato le scritture (emergenza attiva)",
            RyzhukOsAdapterOutcome.Unreachable => "Ryzhuk OS e' irraggiungibile",
            _ => "l'Adapter di Ryzhuk OS ha rifiutato la richiesta: " + (adapterResult.Error ?? "errore sconosciuto"),
        };
        return new ContextBuildOutcome { UnavailableReason = why };
    }

    private sealed record ContextBuildOutcome
    {
        public ContextBuildApiResult? Result { get; init; }

        public string? UnavailableReason { get; init; }
    }
}
