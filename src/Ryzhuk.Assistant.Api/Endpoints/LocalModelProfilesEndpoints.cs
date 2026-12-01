using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Profili dei modelli locali di Ryzhuk OS, visti dall'Assistant (T-041b, RFC-011 §3.2
/// "una sola fonte, due pannelli"; RFC-008 D7 "modalita' ridotta"). Ryzhuk OS
/// (tramite l'Adapter) resta l'UNICA fonte scrivibile: GET risponde dalla fonte viva o,
/// se Ryzhuk OS e' spento/irraggiungibile, dalla copia locale di sola lettura con
/// <c>stale: true</c> (<see cref="LocalModelProfileCache"/>); PUT inoltra SEMPRE
/// all'Adapter (mai una scrittura sulla copia) - con Ryzhuk OS spento risponde 503,
/// mai un successo finto (D7/D9, stesso stile di <c>MemoryEndpoints</c>).
/// </summary>
public static class LocalModelProfilesEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/models/local-profiles", async (LocalModelProfileCache cache, CancellationToken ct) =>
        {
            var view = await cache.GetAsync(ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                profiles = view.Profiles,
                stale = view.Stale,
                last_synced_at = view.LastSyncedAt,
                unavailable_reason = view.UnavailableReason,
            });
        });

        group.MapGet("/models/local-profiles/{id}", async (string id, LocalModelProfileCache cache, CancellationToken ct) =>
        {
            var (profile, stale, lastSyncedAt, reason) = await cache.GetOneAsync(id, ct).ConfigureAwait(false);
            if (profile is null)
            {
                return stale
                    ? ApiHelpers.NotFound($"profilo sconosciuto nella copia locale (Ryzhuk OS irraggiungibile: {reason}): {id}")
                    : ApiHelpers.NotFound($"profilo sconosciuto: {id}");
            }

            return Results.Ok(new { profile, stale, last_synced_at = lastSyncedAt });
        });

        group.MapPut("/models/local-profiles/{id}", async (
            string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate,
            RyzhukOsAdapterClient adapterClient, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            JsonElement body;
            try
            {
                body = await request.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            // Corpo inoltrato COSI' COM'E' all'Adapter (mai riscritto: e' un puntatore
            // grezzo verso PUT /local-models/profiles/{id} di Ryzhuk OS, stessa forma di
            // POST /audit con EventEnvelope): "expectedRevision" resta camelCase, come lo
            // vuole quella rotta - non la convenzione snake_case del resto dell'API
            // dell'Assistant, che qui non si applica a un corpo non tipizzato.
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("expectedRevision", out _))
            {
                return ApiHelpers.ValidationError("serve un corpo JSON con expectedRevision (stesso campo di PUT .../local-models/profiles/{id} sull'Adapter)");
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "local_model_profile.put",
                CorrelationId = correlationId,
                ResourceRef = $"local_model_profile:{id}",
                PendingActionKind = "local_model_profile.put",
                PayloadJson = JsonSerializer.Serialize(body, RyzhukJson.Options),
            }, async () => await PutAsync(id, body, origin.Type, adapterClient, correlationId, ct));

            if (result.Status == GateStatus.Executed)
            {
                var outcome = (LocalModelProfilePutOutcome)result.Value!;
                if (outcome.UnavailableReason is { } reason)
                {
                    return Results.Json(
                        new { error = "ryzhuk_os_unavailable", message = reason },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                if (outcome.Conflict is { } conflict)
                {
                    return ApiHelpers.Conflict(conflict);
                }

                return Results.Ok(new { decision = result.Decision, result = outcome.Result });
            }

            return ApiHelpers.ToHttpResult(result);
        });
    }

    /// <summary>Salva davvero (dentro il Gate, cosi' finisce in audit): mai una scrittura sulla copia locale, mai un successo finto se Ryzhuk OS non risponde.</summary>
    private static async Task<object?> PutAsync(
        string id, JsonElement body, ActionOriginType originType,
        RyzhukOsAdapterClient adapterClient, string correlationId, CancellationToken ct)
    {
        var adapterResult = await adapterClient.PutLocalModelProfileAsync(id, body, originType, "local_model_profile", correlationId, ct).ConfigureAwait(false);
        if (adapterResult.IsOk)
        {
            return new LocalModelProfilePutOutcome { Result = adapterResult.Value };
        }

        if (adapterResult.StatusCode == StatusCodes.Status409Conflict)
        {
            return new LocalModelProfilePutOutcome { Conflict = adapterResult.Error ?? "revisione superata" };
        }

        return new LocalModelProfilePutOutcome { UnavailableReason = UnavailableReasonFor(adapterResult) };
    }

    private static string UnavailableReasonFor<T>(RyzhukOsAdapterResult<T> adapterResult) => adapterResult.Outcome switch
    {
        RyzhukOsAdapterOutcome.Blocked => "Ryzhuk OS ha bloccato le scritture (emergenza attiva)",
        RyzhukOsAdapterOutcome.Unreachable => "Ryzhuk OS e' irraggiungibile",
        _ => "l'Adapter di Ryzhuk OS ha rifiutato la richiesta: " + (adapterResult.Error ?? "errore sconosciuto"),
    };

    private sealed record LocalModelProfilePutOutcome
    {
        public RyzhukOsLocalModelProfilePutResult? Result { get; init; }

        public string? UnavailableReason { get; init; }

        public string? Conflict { get; init; }
    }
}
