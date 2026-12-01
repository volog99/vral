using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Graph;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Nodes;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Nodi generici (T-016, requisito 8): GET /nodes/{id}, PATCH /nodes/{id}/config,
/// POST /nodes/{id}/actions/{action}. Solo model/tool/mcp_server/permission, solo
/// test/enable/disable (le altre azioni dell'OpenAPI, start/stop/pause/reset, restano
/// di AS-3/AS-7: nessun nodo di questo incarico ha un ciclo di vita proprio da avviare
/// o mettere in pausa). Ogni dispatch riusa la stessa capability/pendingActionKind gia'
/// registrata dagli endpoint tipizzati (models/tools/mcp/permissions): un solo punto di
/// verita' per la mutazione, il nodo e' solo un altro modo di raggiungerla.
/// </summary>
public static class NodesEndpoints
{
    private static readonly HashSet<string> SupportedActions = ["test", "enable", "disable"];

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/nodes/{id}", async (string id, NodeService nodes, GraphService graph, CancellationToken ct) =>
        {
            if (nodes.Get(id) is { } node)
            {
                return Results.Ok(node);
            }

            // T-016 copriva solo model/tool/mcp_server/permission (NodeService). T-015
            // (AS-3, requisito B.4/B.8) estende /nodes/{id} a QUALUNQUE nodo del grafo
            // unificato (assistant_core, provider, task, event, e i nodi lato Ryzhuk OS
            // con prefisso "os:"): ripiego sul grafo intero solo quando NodeService non
            // lo conosce gia' (piu' diretto, nessuna doppia fonte di verita').
            var fromGraph = await graph.FindNodeAsync(id, ct).ConfigureAwait(false);
            return fromGraph is not null ? Results.Ok(fromGraph) : ApiHelpers.NotFound($"nodo non trovato: {id}");
        });

        group.MapPatch("/nodes/{id}/config", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, ModelRegistry models, ToolRegistry tools) =>
        {
            if (!NodeService.TrySplit(id, out var type, out var nodeId))
            {
                return ApiHelpers.NotFound($"nodo non trovato: {id}");
            }

            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            JsonElement body;
            try
            {
                body = await request.ReadFromJsonAsync<JsonElement>();
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            switch (type)
            {
                case "model":
                {
                    if (models.Get(nodeId) is null)
                    {
                        return ApiHelpers.NotFound($"nodo non trovato: {id}");
                    }

                    var patch = JsonSerializer.Deserialize<ModelPatchRequest>(body.GetRawText(), RyzhukJson.Options)!;
                    if (models.ValidatePatch(nodeId, patch) is { } modelRefusal)
                    {
                        return ApiHelpers.ValidationError(modelRefusal);
                    }

                    var promotion = models.IsPromotionToStable(nodeId, patch);
                    var payload = new ModelRegistry.ModelPatchPayload(nodeId, patch);
                    var result = await gate.ExecuteAsync(new GateRequest
                    {
                        Origin = origin,
                        Capability = promotion ? "self_improve_stable" : "model_manage",
                        RiskClass = promotion ? RiskClass.G3ControlledChange : RiskClass.G1SafeOptimization,
                        ActionName = "model.patch",
                        CorrelationId = correlationId,
                        ResourceRef = $"model:{nodeId}",
                        ResourceHash = models.CurrentHash(nodeId) ?? "",
                        PendingActionKind = "model.patch",
                        PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
                    }, () => Task.FromResult<object?>(models.ApplyPatch(nodeId, patch)));
                    return ApiHelpers.ToHttpResult(result);
                }

                case "tool":
                {
                    var current = tools.Get(nodeId);
                    if (current is null)
                    {
                        return ApiHelpers.NotFound($"nodo non trovato: {id}");
                    }

                    var patch = JsonSerializer.Deserialize<ToolPatchRequest>(body.GetRawText(), RyzhukJson.Options)!;
                    if (tools.ValidatePatch(current, patch) is { } patchRefusal)
                    {
                        return ApiHelpers.ValidationError(patchRefusal);
                    }

                    var payload = new ToolRegistry.PatchPayload(nodeId, patch);
                    var result = await gate.ExecuteAsync(new GateRequest
                    {
                        Origin = origin,
                        Capability = "tool_manage",
                        RiskClass = tools.RiskForStateChange(current, patch.State),
                        ActionName = "tool.patch",
                        CorrelationId = correlationId,
                        ResourceRef = $"tool:{nodeId}",
                        ResourceHash = tools.CurrentHash(nodeId) ?? "",
                        PendingActionKind = "tool.patch",
                        PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
                    }, () => Task.FromResult<object?>(tools.ApplyPatch(nodeId, patch)));
                    return ApiHelpers.ToHttpResult(result);
                }

                default:
                    return ApiHelpers.NotFound($"PATCH /nodes/{{id}}/config non supportato per il tipo '{type}' in questo incarico (T-016: model, tool)");
            }
        });

        group.MapPost("/nodes/{id}/actions/{action}", async (string id, string action, HttpRequest request, AssistantService assistant, ControlPlaneGate gate,
            ModelRegistry models, ToolRegistry tools, McpServerRegistry mcpServers, CancellationToken ct) =>
        {
            if (!NodeService.TrySplit(id, out var type, out var nodeId))
            {
                return ApiHelpers.NotFound($"nodo non trovato: {id}");
            }

            if (!SupportedActions.Contains(action))
            {
                return ApiHelpers.Conflict($"azione non supportata su questo nodo in T-016: {action} (solo test, enable, disable)");
            }

            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            var correlationId = ApiHelpers.CorrelationId(request);

            switch (type)
            {
                case "model":
                    return await RunModelAction(nodeId, action, origin, correlationId, gate, models, ct);
                case "tool":
                    return await RunToolAction(nodeId, action, origin, correlationId, gate, tools);
                case "mcp":
                    return await RunMcpAction(nodeId, action, origin, correlationId, gate, mcpServers, ct);
                case "permission":
                    return await RunPermissionAction(nodeId, action, origin, correlationId, assistant);
                default:
                    return ApiHelpers.NotFound($"nodo non trovato: {id}");
            }
        });
    }

    private static async Task<IResult> RunModelAction(string id, string action, ActionOrigin origin, string correlationId, ControlPlaneGate gate, ModelRegistry models, CancellationToken ct)
    {
        if (models.Get(id) is null)
        {
            return ApiHelpers.NotFound($"nodo non trovato: model:{id}");
        }

        if (action == "test")
        {
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "model_manage",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "model.test",
                CorrelationId = correlationId,
                ResourceRef = $"model:{id}",
                PendingActionKind = "model.test",
                PayloadJson = JsonSerializer.Serialize(new ModelRegistry.ModelTestPayload(id), RyzhukJson.Options),
            }, async () => await models.TestAsync(id, ct));
            return ApiHelpers.ToHttpResult(result);
        }

        var patch = new ModelPatchRequest { Status = action == "enable" ? ModelStatus.Experimental : ModelStatus.Disabled };
        if (models.ValidatePatch(id, patch) is { } patchRefusal)
        {
            return ApiHelpers.ValidationError(patchRefusal);
        }

        var payload = new ModelRegistry.ModelPatchPayload(id, patch);
        var patchResult = await gate.ExecuteAsync(new GateRequest
        {
            Origin = origin,
            Capability = "model_manage",
            RiskClass = RiskClass.G1SafeOptimization,
            ActionName = "model.patch",
            CorrelationId = correlationId,
            ResourceRef = $"model:{id}",
            ResourceHash = models.CurrentHash(id) ?? "",
            PendingActionKind = "model.patch",
            PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
        }, () => Task.FromResult<object?>(models.ApplyPatch(id, patch)));
        return ApiHelpers.ToHttpResult(patchResult);
    }

    private static async Task<IResult> RunToolAction(string id, string action, ActionOrigin origin, string correlationId, ControlPlaneGate gate, ToolRegistry tools)
    {
        var current = tools.Get(id);
        if (current is null)
        {
            return ApiHelpers.NotFound($"nodo non trovato: tool:{id}");
        }

        if (action == "test")
        {
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G0Observation,
                ActionName = "tool.test",
                CorrelationId = correlationId,
                ResourceRef = $"tool:{id}",
                PendingActionKind = "tool.test",
                PayloadJson = "{}",
            }, () => Task.FromResult<object?>(current));
            return ApiHelpers.ToHttpResult(result);
        }

        var newState = action == "enable" ? PermissionToggle.On : PermissionToggle.Off;
        var patch = new ToolPatchRequest { State = newState };
        if (tools.ValidatePatch(current, patch) is { } patchRefusal)
        {
            return ApiHelpers.ValidationError(patchRefusal);
        }

        var payload = new ToolRegistry.PatchPayload(id, patch);
        var patchResult = await gate.ExecuteAsync(new GateRequest
        {
            Origin = origin,
            Capability = "tool_manage",
            RiskClass = tools.RiskForStateChange(current, newState),
            ActionName = "tool.patch",
            CorrelationId = correlationId,
            ResourceRef = $"tool:{id}",
            ResourceHash = tools.CurrentHash(id) ?? "",
            PendingActionKind = "tool.patch",
            PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
        }, () => Task.FromResult<object?>(tools.ApplyPatch(id, patch)));
        return ApiHelpers.ToHttpResult(patchResult);
    }

    private static async Task<IResult> RunMcpAction(string id, string action, ActionOrigin origin, string correlationId, ControlPlaneGate gate, McpServerRegistry mcpServers, CancellationToken ct)
    {
        if (mcpServers.Get(id) is null)
        {
            return ApiHelpers.NotFound($"nodo non trovato: mcp:{id}");
        }

        if (action == "test")
        {
            var payload = new McpServerRegistry.RefreshPayload(id);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "mcp.server.refresh",
                CorrelationId = correlationId,
                ResourceRef = $"mcp:{id}",
                PendingActionKind = "mcp.server.refresh",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, async () => await mcpServers.RefreshAsync(id, ct));
            return ApiHelpers.ToHttpResult(result);
        }

        var enabled = action == "enable";
        var setPayload = new McpServerRegistry.SetEnabledPayload(id, enabled);
        var patchResult = await gate.ExecuteAsync(new GateRequest
        {
            Origin = origin,
            Capability = "tool_manage",
            RiskClass = RiskClass.G1SafeOptimization,
            ActionName = "mcp.server.set_enabled",
            CorrelationId = correlationId,
            ResourceRef = $"mcp:{id}",
            ResourceHash = mcpServers.CurrentHash(id) ?? "",
            PendingActionKind = "mcp.server.set_enabled",
            PayloadJson = JsonSerializer.Serialize(setPayload, RyzhukJson.Options),
        }, () => Task.FromResult<object?>(mcpServers.ApplySetEnabled(id, enabled)));
        return ApiHelpers.ToHttpResult(patchResult);
    }

    private static Task<IResult> RunPermissionAction(string name, string action, ActionOrigin origin, string correlationId, AssistantService assistant)
    {
        if (action == "test")
        {
            return Task.FromResult(ApiHelpers.Conflict("azione 'test' non ha senso per un nodo permission"));
        }

        if (!assistant.GetConfig().Permissions.TryGetValue(name, out var current))
        {
            return Task.FromResult(ApiHelpers.NotFound($"nodo non trovato: permission:{name}"));
        }

        var updated = current with { State = action == "enable" ? PermissionToggle.On : PermissionToggle.Off };
        var patchResult = assistant.PatchConfig(new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [name] = updated } }, origin, correlationId);
        if (patchResult.ValidationError is not null)
        {
            return Task.FromResult(ApiHelpers.ValidationError(patchResult.ValidationError));
        }

        if (patchResult.Decision!.Decision == PolicyOutcome.RequireApproval)
        {
            return Task.FromResult(Results.Json(new { decision = patchResult.Decision, approval_id = patchResult.ApprovalId }, statusCode: StatusCodes.Status202Accepted));
        }

        if (patchResult.Decision.Decision != PolicyOutcome.Allow)
        {
            return Task.FromResult(Results.Json(new { decision = patchResult.Decision }, statusCode: StatusCodes.Status403Forbidden));
        }

        return Task.FromResult(Results.Ok(new { decision = patchResult.Decision, result = patchResult.UpdatedConfig!.Permissions[name] }));
    }
}
