using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Core.Graph;

/// <summary>
/// Costruisce il grafo Ryzhuk Neural Core (T-015/AS-3, RFC-008 §6/§9, D9) SOLO da
/// registri reali: lato assistente, i registri gia' esistenti (T-016: modelli, tool,
/// server MCP, permessi, approvazioni in attesa, snapshot); lato Ryzhuk OS, il grafo
/// reale ottenuto tramite <see cref="RyzhukOsAdapterClient"/> (T-017 lato server).
/// <c>mock</c> e' sempre <c>false</c>: anche quando Ryzhuk OS non risponde, il nodo
/// <c>ryzhuk_os</c> con <c>status=offline</c> e' un fatto vero (nessun modulo inventato
/// sotto di lui), non un dato di prova (RFC-008 D9). Gli id dei nodi/archi lato Ryzhuk
/// OS sono prefissati con <c>os:</c> per restare stabili e mai in collisione con quelli
/// lato assistente (namespace separato per costruzione, non per convenzione fragile).
/// </summary>
public sealed class GraphService
{
    private readonly AssistantService _assistant;
    private readonly ModelRegistry _models;
    private readonly ToolRegistry _tools;
    private readonly McpServerRegistry _mcpServers;
    private readonly ApprovalsService _approvals;
    private readonly SnapshotService _snapshots;
    private readonly RyzhukOsAdapterClient _adapter;

    public GraphService(
        AssistantService assistant,
        ModelRegistry models,
        ToolRegistry tools,
        McpServerRegistry mcpServers,
        ApprovalsService approvals,
        SnapshotService snapshots,
        RyzhukOsAdapterClient adapter)
    {
        _assistant = assistant;
        _models = models;
        _tools = tools;
        _mcpServers = mcpServers;
        _approvals = approvals;
        _snapshots = snapshots;
        _adapter = adapter;
    }

    public async Task<NeuralCoreGraphDto> BuildAsync(CancellationToken ct)
    {
        var nodes = new List<GraphNodeDto>();
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        var edges = new List<GraphEdgeDto>();
        var edgeSeq = 0;

        void AddNode(GraphNodeDto node)
        {
            nodes.Add(node);
            nodeIds.Add(node.Id);
        }

        void AddEdge(string type, string source, string target, string? label = null)
        {
            edgeSeq++;
            edges.Add(new GraphEdgeDto { Id = $"e{edgeSeq}:{type}", Type = type, Source = source, Target = target, Label = label, Mock = false });
        }

        // -------------------------------------------------------- assistant_core
        var status = _assistant.GetStatus();
        AddNode(new GraphNodeDto
        {
            Id = "assistant_core",
            Type = "assistant_core",
            Label = "Ryzhuk Assistant",
            Owner = "assistant",
            Status = MapAssistantStatus(status.State),
            AutonomyMode = RyzhukJson.EnumLabel(status.AutonomyMode),
            ConfigRef = "config://assistant/current",
            RuntimeRef = "runtime://assistant/status",
            Metrics = new Dictionary<string, object?>
            {
                ["tasks_running"] = status.ActiveTasks ?? 0,
            },
            Mock = false,
        });

        // -------------------------------------------------------------- modelli
        var seenProviders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in _models.List())
        {
            var nodeId = $"model:{model.Id}";

            // rz.data.neural_core_node.metrics.latency_ms e' "number" (mai null): la
            // chiave va OMESSA finche' nessun test e' mai stato eseguito, non inclusa
            // con valore null (romperebbe la validazione dello schema).
            var modelMetrics = new Dictionary<string, object?> { ["errors"] = model.LastTest is { Success: false } ? 1 : 0 };
            if (model.LastTest?.LatencyMs is { } latencyMs)
            {
                modelMetrics["latency_ms"] = latencyMs;
            }

            AddNode(new GraphNodeDto
            {
                Id = nodeId,
                Type = "model",
                Label = model.Id,
                Owner = "assistant",
                Status = MapModelStatus(model.Status),
                ConfigRef = $"config://models/{model.Id}",
                RuntimeRef = $"runtime://models/{model.Id}",
                Metrics = modelMetrics,
                Mock = false,
            });

            if (model.IsPrimaryForRole || model.IsFallbackForRole)
            {
                AddEdge("uses_model", "assistant_core", nodeId, model.IsPrimaryForRole ? "primario" : "fallback");
            }

            var providerLabel = RyzhukJson.EnumLabel(model.Provider);
            var providerId = $"provider:{providerLabel}";
            if (seenProviders.Add(providerLabel))
            {
                AddNode(new GraphNodeDto { Id = providerId, Type = "provider", Label = providerLabel, Owner = "assistant", Status = "idle", Mock = false });
            }

            AddEdge("calls_api", nodeId, providerId);
        }

        // ----------------------------------------------------------------- tool
        foreach (var tool in _tools.List())
        {
            var nodeId = $"tool:{tool.Id}";
            AddNode(new GraphNodeDto
            {
                Id = nodeId,
                Type = "tool",
                Label = tool.Name,
                Owner = "assistant",
                Status = tool.State == PermissionToggle.On ? "idle" : "offline",
                RiskLevel = RyzhukJson.EnumLabel(tool.Risk),
                ConfigRef = $"config://tools/{tool.Id}",
                PermissionsRef = tool.Capability is null ? null : $"policy://permissions/{tool.Capability}",
                Metrics = new Dictionary<string, object?> { ["errors"] = tool.LastError is null ? 0 : 1 },
                Mock = false,
            });

            if (tool.State == PermissionToggle.On)
            {
                AddEdge("uses_tool", "assistant_core", nodeId);
            }

            if (tool.Capability is not null)
            {
                AddEdge("requires_permission", nodeId, $"permission:{tool.Capability}");
            }

            if (tool.SourceServer is not null)
            {
                AddEdge("depends_on", nodeId, $"mcp:{tool.SourceServer}");
            }
        }

        // ---------------------------------------------------------- server MCP
        foreach (var server in _mcpServers.List())
        {
            var nodeId = $"mcp:{server.Id}";
            AddNode(new GraphNodeDto
            {
                Id = nodeId,
                Type = "mcp_server",
                Label = server.Name,
                Owner = "assistant",
                Status = server.Enabled ? "idle" : "offline",
                ConfigRef = $"config://mcp/{server.Id}",
                Metrics = new Dictionary<string, object?> { ["tool_count"] = server.ToolCount, ["errors"] = server.LastError is null ? 0 : 1 },
                Mock = false,
            });
            AddEdge("controls", "assistant_core", nodeId);
        }

        // --------------------------------------------------------- permessi D8
        foreach (var (name, entry) in _assistant.GetConfig().Permissions)
        {
            AddNode(new GraphNodeDto
            {
                Id = $"permission:{name}",
                Type = "permission",
                Label = name,
                Owner = "assistant",
                // PERMREAL1A: a permission with no enforcement site is never shown as available.
                Status = entry.State == PermissionToggle.On && PermissionCatalog.IsEnforced(name) ? "idle" : "blocked",
                PermissionsRef = $"policy://permissions/{name}",
                Mock = false,
            });
        }

        // ------------------------------------------------- approvazioni in attesa
        foreach (var approval in _approvals.ListPending())
        {
            var nodeId = $"task:approval:{approval.Id}";
            AddNode(new GraphNodeDto
            {
                Id = nodeId,
                Type = "task",
                Label = Truncate(approval.Reason, 120),
                Owner = "assistant",
                Status = "waiting_approval",
                RuntimeRef = $"runtime://approvals/{approval.Id}",
                Mock = false,
            });

            // L'arco parte dalla risorsa che aspetta conferma (se e' un nodo noto: il
            // resource_ref di un'approvazione non lo e' sempre, es. "config:current"),
            // mai un arco verso un id inventato.
            if (nodeIds.Contains(approval.ResourceRef))
            {
                AddEdge("requires_approval", approval.ResourceRef, nodeId);
            }
        }

        // --------------------------------------------------- snapshot come eventi
        foreach (var snapshot in _snapshots.List().Take(20))
        {
            var nodeId = $"event:snapshot:{snapshot.Id}";
            AddNode(new GraphNodeDto
            {
                Id = nodeId,
                Type = "event",
                Label = snapshot.Automatic ? $"Snapshot automatico ({snapshot.Scope})" : "Snapshot",
                Owner = "assistant",
                Status = "idle",
                RuntimeRef = $"runtime://snapshots/{snapshot.Id}",
                Mock = false,
            });
            AddEdge("created_by", nodeId, "assistant_core");
        }

        // -------------------------------------------------------------- Ryzhuk OS
        var osResult = await _adapter.GetGraphAsync(ct).ConfigureAwait(false);
        if (osResult.IsOk && osResult.Value is not null)
        {
            var idMap = osResult.Value.Nodes.ToDictionary(n => n.Id, n => "os:" + n.Id, StringComparer.Ordinal);
            foreach (var osNode in osResult.Value.Nodes)
            {
                AddNode(osNode with { Id = idMap[osNode.Id], Mock = false });
            }

            foreach (var osEdge in osResult.Value.Edges)
            {
                if (!idMap.TryGetValue(osEdge.Source, out var mappedSource) || !idMap.TryGetValue(osEdge.Target, out var mappedTarget))
                {
                    continue; // arco verso un id che Ryzhuk OS non ha elencato fra i suoi nodi: scartato, mai un nodo fantasma.
                }

                edges.Add(osEdge with { Id = "os:" + osEdge.Id, Source = mappedSource, Target = mappedTarget, Mock = false });
            }
        }
        else
        {
            // D7: Ryzhuk OS irraggiungibile/bloccato -> un solo nodo, status reale (offline),
            // nessun modulo inventato sotto di lui.
            AddNode(new GraphNodeDto { Id = "os:ryzhuk_os", Type = "ryzhuk_os", Label = "Ryzhuk OS", Owner = "ryzhuk_os", Status = "offline", Mock = false });
        }

        if (nodeIds.Contains("os:ryzhuk_os"))
        {
            AddEdge("observes", "assistant_core", "os:ryzhuk_os");
        }

        return new NeuralCoreGraphDto { Nodes = nodes, Edges = edges };
    }

    /// <summary>
    /// Dettaglio di un nodo qualunque del grafo unificato (T-015, requisito 8: pannello
    /// laterale via GET /nodes/{id}): ricostruisce il grafo intero e cerca l'id. Usato
    /// come RIPIEGO da NodesEndpoints solo per i tipi che T-016 non copriva gia'
    /// (model/tool/mcp_server/permission restano serviti da NodeService, piu' diretto).
    /// </summary>
    public async Task<GraphNodeDto?> FindNodeAsync(string id, CancellationToken ct)
    {
        var graph = await BuildAsync(ct).ConfigureAwait(false);
        return graph.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
    }

    private static string MapAssistantStatus(AssistantState state) => state switch
    {
        AssistantState.Online => "online",
        AssistantState.Offline => "offline",
        AssistantState.Starting => "starting",
        // "paused" non esiste nell'enum status del grafo (schema unione A+C): nessuna
        // azione viene eseguita in pausa (RFC-008 §4.3), il piu' vicino e' "blocked".
        AssistantState.Paused => "blocked",
        AssistantState.Error => "error",
        _ => "idle",
    };

    private static string MapModelStatus(ModelStatus status) => status == ModelStatus.Disabled ? "offline" : "idle";

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
