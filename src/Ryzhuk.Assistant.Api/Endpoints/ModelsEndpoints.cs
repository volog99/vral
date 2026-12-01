using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>Model Registry (T-016, requisito 3): GET/POST /models, PATCH/DELETE /models/{id}, POST /models/{id}/test, POST /models/discover.</summary>
public static class ModelsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/models", (ModelRegistry models) => Results.Ok(models.List()));

        group.MapGet("/models/{id}", (string id, ModelRegistry models) =>
            models.Get(id) is { } model ? Results.Ok(model) : ApiHelpers.NotFound($"modello non trovato: {id}"));

        group.MapPost("/models", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            ModelCreateRequest? create;
            try
            {
                create = await request.ReadFromJsonAsync<ModelCreateRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (create is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var (_, validationError) = models.ValidateCreate(create);
            if (validationError is not null)
            {
                return ApiHelpers.ValidationError(validationError.Message);
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "model.create",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"model:{create.Id}",
                PendingActionKind = "model.create",
                PayloadJson = JsonSerializer.Serialize(create, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(models.ApplyCreate(create)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPatch("/models/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (models.Get(id) is null)
            {
                return ApiHelpers.NotFound($"modello non trovato: {id}");
            }

            ModelPatchRequest? patch;
            try
            {
                patch = await request.ReadFromJsonAsync<ModelPatchRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (patch is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            // DEC-040 p.5: a non-local primary for a decision role is refused before the gate (no approval is ever created).
            if (models.ValidatePatch(id, patch) is { } refusal)
            {
                return ApiHelpers.ValidationError(refusal);
            }

            // Promuovere a stable = self_improve_stable a rischio g3 (T-016 requisito 3):
            // il motore la mette sempre in require_approval (PolicyEngine, regola trasversale).
            var promotion = models.IsPromotionToStable(id, patch);
            var payload = new ModelRegistry.ModelPatchPayload(id, patch);

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = promotion ? "self_improve_stable" : "model_manage",
                RiskClass = promotion ? RiskClass.G3ControlledChange : RiskClass.G1SafeOptimization,
                ActionName = "model.patch",
                ApprovalKind = promotion ? ApprovalKind.Promotion : ApprovalKind.Approval,
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"model:{id}",
                ResourceHash = models.CurrentHash(id) ?? "",
                PendingActionKind = "model.patch",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(models.ApplyPatch(id, patch)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapDelete("/models/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (models.Get(id) is null)
            {
                return ApiHelpers.NotFound($"modello non trovato: {id}");
            }

            var payload = new ModelRegistry.ModelDeletePayload(id);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                Destructive = true,
                ActionName = "model.delete",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"model:{id}",
                ResourceHash = models.CurrentHash(id) ?? "",
                PendingActionKind = "model.delete",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(new { deleted = models.ApplyDelete(id) }));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/models/{id}/test", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (models.Get(id) is null)
            {
                return ApiHelpers.NotFound($"modello non trovato: {id}");
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "model.test",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"model:{id}",
                PendingActionKind = "model.test",
                PayloadJson = JsonSerializer.Serialize(new ModelRegistry.ModelTestPayload(id), RyzhukJson.Options),
            }, async () => await models.TestAsync(id, ct));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/models/discover", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            ModelDiscoverRequest? discover;
            try
            {
                discover = await request.ReadFromJsonAsync<ModelDiscoverRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (discover is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "model.discover",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"model:discover:{discover.Provider}",
                PendingActionKind = "model.discover",
                PayloadJson = JsonSerializer.Serialize(discover, RyzhukJson.Options),
            }, async () =>
            {
                var (success, discovered, error) = await models.DiscoverAsync(discover, ct).ConfigureAwait(false);
                return new { success, models = discovered, error };
            });

            return ApiHelpers.ToHttpResult(result);
        });
    }
}
