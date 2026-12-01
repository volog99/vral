using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Model Router lato assistente (T-018a2, RFC-009 §3.4): POST /models/route. Ryzhuk OS
/// raggiungibile -&gt; decisione dell'Adapter (source=ryzhuk_os, stessa funzione
/// `model_routing.route()`, nessuna logica duplicata). Irraggiungibile o in 423 -&gt;
/// fallback locale deterministico dal registro modelli dell'assistente (source=
/// local_fallback: primario del ruolo, poi il fallback). Mai una decisione inventata:
/// nessun modello idoneo -&gt; 409.
/// </summary>
public static class ModelRoutingEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/models/route", async (
            HttpRequest request,
            AssistantService assistant,
            ControlPlaneGate gate,
            ModelRegistry models,
            RyzhukOsAdapterClient adapterClient,
            CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            ModelRouteApiRequest? routeRequest;
            try
            {
                routeRequest = await request.ReadFromJsonAsync<ModelRouteApiRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (routeRequest is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_route",
                RiskClass = RiskClass.G0Observation,
                ActionName = "model.route",
                CorrelationId = correlationId,
                ResourceRef = $"model_route:{RyzhukJson.EnumLabel(routeRequest.Role)}",
                PendingActionKind = "model.route",
                PayloadJson = JsonSerializer.Serialize(routeRequest, RyzhukJson.Options),
            }, async () => await ComputeAsync(routeRequest, models, adapterClient, correlationId, ct));

            if (result.Status == GateStatus.Executed)
            {
                var outcome = (ModelRouteOutcome)result.Value!;
                if (outcome.NotFoundReason is { } reason)
                {
                    return ApiHelpers.Conflict(reason);
                }

                return Results.Ok(new { decision = result.Decision, result = outcome.Decision });
            }

            return ApiHelpers.ToHttpResult(result);
        });
    }

    /// <summary>
    /// Calcola davvero la decisione (dentro il Gate, cosi' finisce in audit come ogni
    /// altro comando): mai un source inventato, la logica di Ryzhuk OS non e' duplicata
    /// (si chiama l'Adapter), il fallback locale usa solo il registro reale.
    /// </summary>
    private static async Task<object?> ComputeAsync(
        ModelRouteApiRequest request, ModelRegistry models, RyzhukOsAdapterClient adapterClient, string correlationId, CancellationToken ct)
    {
        var adapterRequest = new RyzhukOsModelRouteRequest
        {
            Alias = ModelRoleAliasMap.AliasFor(request.Role),
            Role = RyzhukJson.EnumLabel(request.Role),
            Risk = RyzhukJson.EnumLabel(request.Risk),
            DataClassification = RyzhukJson.EnumLabel(request.DataClassification),
            BudgetUsd = request.BudgetUsd?.ToString(CultureInfo.InvariantCulture),
            Purpose = request.Purpose,
        };

        var adapterResult = await adapterClient.RouteModelAsync(adapterRequest, correlationId, ct).ConfigureAwait(false);

        if (adapterResult.IsOk)
        {
            var value = adapterResult.Value!;
            return new ModelRouteOutcome
            {
                Decision = new ModelRouteApiResult
                {
                    SelectedModel = value.SelectedModel,
                    FallbackModel = value.FallbackModel,
                    Reason = value.Reason,
                    Source = ModelRouteSource.RyzhukOs,
                    Confidence = value.Confidence,
                    ExpectedCost = value.ExpectedCost,
                },
            };
        }

        if (adapterResult.Outcome is RyzhukOsAdapterOutcome.Unreachable or RyzhukOsAdapterOutcome.Blocked)
        {
            var fallback = models.LocalRoute(request.Role, request.DataClassification);
            if (fallback is null)
            {
                var why = adapterResult.Outcome == RyzhukOsAdapterOutcome.Blocked
                    ? "Ryzhuk OS ha bloccato le scritture (emergenza attiva)"
                    : "Ryzhuk OS e' irraggiungibile";
                return new ModelRouteOutcome
                {
                    NotFoundReason = $"nessun modello idoneo per il ruolo {RyzhukJson.EnumLabel(request.Role)}: "
                        + $"{why} e il registro locale dell'assistente non ha un primario o un fallback idoneo per questo ruolo "
                        + $"con dati {RyzhukJson.EnumLabel(request.DataClassification)} (i dati non pubblici vanno solo a servizi locali su questa macchina: provider locale con indirizzo loopback)",
                };
            }

            return new ModelRouteOutcome
            {
                Decision = new ModelRouteApiResult
                {
                    SelectedModel = fallback.SelectedModelId,
                    FallbackModel = fallback.FallbackModelId,
                    Reason = fallback.Reason,
                    Source = ModelRouteSource.LocalFallback,
                },
            };
        }

        // Denied/ClientError dall'Adapter: nessuna decisione inventata (incarico requisito 2).
        return new ModelRouteOutcome
        {
            NotFoundReason = "l'Adapter di Ryzhuk OS ha rifiutato la richiesta: " + (adapterResult.Error ?? "errore sconosciuto"),
        };
    }

    private sealed record ModelRouteOutcome
    {
        public ModelRouteApiResult? Decision { get; init; }

        public string? NotFoundReason { get; init; }
    }
}
