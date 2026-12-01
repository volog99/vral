using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Nodes;

/// <summary>
/// Nodi generici (T-016, requisito 8): GET /nodes/{id}, PATCH /nodes/{id}/config,
/// POST /nodes/{id}/actions/{action}. Solo i 4 tipi di questo incarico: model, tool,
/// mcp_server, permission, con id "model:&lt;id&gt;", "tool:&lt;id&gt;", "mcp:&lt;id&gt;",
/// "permission:&lt;nome&gt;" (RFC-008 §6/§7, D9). Azioni supportate: test, enable, disable.
/// </summary>
public sealed class NodeService
{
    private readonly ModelRegistry _models;
    private readonly ToolRegistry _tools;
    private readonly McpServerRegistry _mcpServers;
    private readonly AssistantService _assistant;

    public NodeService(ModelRegistry models, ToolRegistry tools, McpServerRegistry mcpServers, AssistantService assistant)
    {
        _models = models;
        _tools = tools;
        _mcpServers = mcpServers;
        _assistant = assistant;
    }

    public static bool TrySplit(string nodeId, out string type, out string id)
    {
        var separator = nodeId.IndexOf(':');
        if (separator < 0)
        {
            type = "";
            id = "";
            return false;
        }

        type = nodeId[..separator];
        id = nodeId[(separator + 1)..];
        return type is "model" or "tool" or "mcp" or "permission";
    }

    public NodeDto? Get(string nodeId)
    {
        if (!TrySplit(nodeId, out var type, out var id))
        {
            return null;
        }

        return type switch
        {
            "model" => _models.Get(id) is { } model ? FromModel(model) : null,
            "tool" => _tools.Get(id) is { } tool ? FromTool(tool) : null,
            "mcp" => _mcpServers.Get(id) is { } server ? FromMcp(server) : null,
            "permission" => _assistant.GetConfig().Permissions.TryGetValue(id, out var entry) ? FromPermission(id, entry) : null,
            _ => null,
        };
    }

    private static NodeDto FromModel(ModelConfig model) => new()
    {
        Id = $"model:{model.Id}",
        Type = "model",
        Label = model.Id,
        Status = RyzhukJson.EnumLabel(model.Status),
        ConfigRef = $"config://models/{model.Id}",
        RuntimeRef = $"runtime://models/{model.Id}",
        Metrics = new Dictionary<string, object?>
        {
            ["has_key"] = model.HasKey,
            ["last_test_success"] = model.LastTest?.Success,
            ["last_test_latency_ms"] = model.LastTest?.LatencyMs,
        },
    };

    private static NodeDto FromTool(ToolDescriptor tool) => new()
    {
        Id = $"tool:{tool.Id}",
        Type = "tool",
        Label = tool.Name,
        Status = RyzhukJson.EnumLabel(tool.State),
        RiskLevel = RyzhukJson.EnumLabel(tool.Risk),
        ConfigRef = $"config://tools/{tool.Id}",
        PermissionsRef = tool.Capability is null ? null : $"policy://permissions/{tool.Capability}",
        Metrics = new Dictionary<string, object?>
        {
            ["last_invoked_at"] = tool.LastInvokedAt,
            ["last_error"] = tool.LastError,
        },
    };

    private static NodeDto FromMcp(McpServerDescriptor server) => new()
    {
        Id = $"mcp:{server.Id}",
        Type = "mcp_server",
        Label = server.Name,
        Status = server.Enabled ? "on" : "off",
        ConfigRef = $"config://mcp/{server.Id}",
        Metrics = new Dictionary<string, object?>
        {
            ["tool_count"] = server.ToolCount,
            ["last_refresh_at"] = server.LastRefreshAt,
            ["last_error"] = server.LastError,
        },
    };

    private static NodeDto FromPermission(string name, PermissionEntry entry) => new()
    {
        Id = $"permission:{name}",
        Type = "permission",
        Label = name,
        Status = RyzhukJson.EnumLabel(entry.State),
        PermissionsRef = $"policy://permissions/{name}",
        Metrics = new Dictionary<string, object?> { ["scope"] = entry.Scope },
    };
}
