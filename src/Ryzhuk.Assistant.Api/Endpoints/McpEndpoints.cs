using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>MCP Gateway (T-016, requisito 4): GET/POST /mcp/servers, DELETE e refresh /mcp/servers/{id}, PUT /mcp/servers/{id}/allowlist.</summary>
public static class McpEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/mcp/servers", (McpServerRegistry servers) => Results.Ok(servers.List()));

        group.MapGet("/mcp/servers/{id}", (string id, McpServerRegistry servers) =>
            servers.Get(id) is { } server ? Results.Ok(server) : ApiHelpers.NotFound($"server MCP non trovato: {id}"));

        group.MapPost("/mcp/servers", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, McpServerRegistry servers) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            McpServerCreateRequest? create;
            try
            {
                create = await request.ReadFromJsonAsync<McpServerCreateRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return ApiHelpers.ValidationError(ex.Message);
            }

            if (create is null)
            {
                return ApiHelpers.ValidationError("corpo JSON mancante");
            }

            var (_, validationError) = servers.ValidateCreate(create);
            if (validationError is not null)
            {
                return ApiHelpers.ValidationError(validationError.Message);
            }

            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "mcp.server.create",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"mcp:{create.Id}",
                PendingActionKind = "mcp.server.create",
                PayloadJson = JsonSerializer.Serialize(create, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(servers.ApplyCreate(create)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapDelete("/mcp/servers/{id}", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, McpServerRegistry servers) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (servers.Get(id) is null)
            {
                return ApiHelpers.NotFound($"server MCP non trovato: {id}");
            }

            var payload = new McpServerRegistry.DeletePayload(id);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                Destructive = true,
                ActionName = "mcp.server.delete",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"mcp:{id}",
                ResourceHash = servers.CurrentHash(id) ?? "",
                PendingActionKind = "mcp.server.delete",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(new { deleted = servers.ApplyDelete(id) }));

            return ApiHelpers.ToHttpResult(result);
        });

        // MCP1BA: owner edit of the tool allowlist; same gate and ResourceHash binding as DELETE.
        group.MapPut("/mcp/servers/{id}/allowlist", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, McpServerRegistry servers, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (servers.Get(id) is null)
            {
                return ApiHelpers.NotFound($"server MCP non trovato: {id}");
            }

            if (request.ContentLength > OwnerRouteKit.MaxBodyBytes)
            {
                return OwnerRouteKit.TooLarge();
            }

            if (!request.HasJsonContentType())
            {
                return OwnerRouteKit.InvalidBody();
            }

            if (OwnerRouteKit.ApplyBodyCap(request, OwnerRouteKit.MaxBodyBytes))
            {
                return OwnerRouteKit.TooLarge();
            }

            AllowlistBody? body;
            try
            {
                body = await request.ReadFromJsonAsync<AllowlistBody>(OwnerRouteKit.StrictOptions, ct);
            }
            catch (BadHttpRequestException)
            {
                return OwnerRouteKit.TooLarge();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return OwnerRouteKit.InvalidBody();
            }

            if (body?.Allowlist is not { } allowlist)
            {
                return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_body", "allowlist obbligatoria");
            }

            if (McpServerRegistry.AllowlistRefusal(allowlist) is { } refusal)
            {
                return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_allowlist", refusal);
            }

            // Hash read after the body: a server deleted while the body streamed is 404, never an approval with an empty (unchecked) hash.
            if (servers.CurrentHash(id) is not { } resourceHash)
            {
                return ApiHelpers.NotFound($"server MCP non trovato: {id}");
            }

            var names = allowlist.Select(n => n!).ToList();
            var payload = new McpServerRegistry.SetAllowlistPayload(id, names);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G2ReversibleExperiment,
                ActionName = "mcp.server.set_allowlist",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"mcp:{id}",
                ResourceHash = resourceHash,
                PendingActionKind = "mcp.server.set_allowlist",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, () => Task.FromResult<object?>(servers.ApplySetAllowlist(id, names)));

            return ApiHelpers.ToHttpResult(result);
        });

        group.MapPost("/mcp/servers/{id}/refresh", async (string id, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, McpServerRegistry servers, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (servers.Get(id) is null)
            {
                return ApiHelpers.NotFound($"server MCP non trovato: {id}");
            }

            var payload = new McpServerRegistry.RefreshPayload(id);
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "tool_manage",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "mcp.server.refresh",
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"mcp:{id}",
                PendingActionKind = "mcp.server.refresh",
                PayloadJson = JsonSerializer.Serialize(payload, RyzhukJson.Options),
            }, async () => await servers.RefreshAsync(id, ct));

            return ApiHelpers.ToHttpResult(result);
        });
    }

    /// <summary>Body of PUT /mcp/servers/{id}/allowlist.</summary>
    private sealed record AllowlistBody(List<string?>? Allowlist);
}
