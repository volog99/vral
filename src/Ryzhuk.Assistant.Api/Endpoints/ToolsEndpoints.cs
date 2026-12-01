using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>Tool Registry (T-016, requisito 4): GET/POST /tools, PATCH/DELETE /tools/{id}, export/import.</summary>
public static class ToolsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/tools", (ToolRegistry tools) => Results.Ok(tools.List()));

        group.MapGet("/tools/{id}", (string id, ToolRegistry tools) =>
            tools.Get(id) is { } tool ? Results.Ok(tool) : ApiHelpers.NotFound($"tool non trovato: {id}"));

        group.MapPost("/tools", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            ToolCreateRequest? create;
            try
            {
                create = await request.ReadFromJsonAsync<ToolCreateRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (create is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var (_, validationError) = tools.ValidateCreate(create);
            if (validationError is not null)
            {
                return ApiHelpers.ValidationError(validationError.Message);
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "tool.create",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"tool:{create.Id}",
                PendingActionKind = "tool.create",
                PayloadJson = JsonSerializer.Serialize(create, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(tools.ApplyCreate(create)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPatch("/tools/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            var current = tools.Get(id);
            if (current is null)
            {
                return ApiHelpers.NotFound($"tool non trovato: {id}");
            }

            ToolPatchRequest? patch;
            try
            {
                patch = await request.ReadFromJsonAsync<ToolPatchRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (patch is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            if (tools.ValidatePatch(current, patch) is { } refusal)
            {
                return ApiHelpers.ValidationError(refusal);
            }

            var payload = new ToolRegistry.PatchPayload(id, patch);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = tools.RiskForStateChange(current, patch.State),
                ActionName = "tool.patch",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"tool:{id}",
                ResourceHash = tools.CurrentHash(id) ?? "",
                PendingActionKind = "tool.patch",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(tools.ApplyPatch(id, patch)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapDelete("/tools/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (tools.Get(id) is null)
            {
                return ApiHelpers.NotFound($"tool non trovato: {id}");
            }

            var payload = new ToolRegistry.DeletePayload(id);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                Destructive = true,
                ActionName = "tool.delete",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"tool:{id}",
                ResourceHash = tools.CurrentHash(id) ?? "",
                PendingActionKind = "tool.delete",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(new { deleted = tools.ApplyDelete(id) }));

            return ApiHelpers.ToHttpResult(result);
        });

        // Export/import JSON della configurazione dei tool (T-016 requisito 4).
        group.MapGet("/tools/export", (ToolRegistry tools) => Results.Ok(tools.List()));

        group.MapPost("/tools/import", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ToolRegistry tools) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            IReadOnlyList<ToolDescriptor>? imported;
            try
            {
                imported = await request.ReadFromJsonAsync<IReadOnlyList<ToolDescriptor>>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (imported is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                Destructive = true,
                ActionName = "tool.import",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = "tool:*",
                PendingActionKind = "tool.import",
                PayloadJson = JsonSerializer.Serialize(imported, RyzhukJson.Options),
            }, () =>
            {
                tools.RestoreFrom(imported);
                return Task.FromResult<object?>(tools.List());
            });

            return ApiHelpers.ToHttpResult(result);
        });
    }
}
