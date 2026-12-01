namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// rz.data.neural_core_node 1.0 per intero (T-015/AS-3, RFC-008 §6, D9): a differenza
/// di <see cref="NodeDto"/> (T-016, ridotto ai 4 tipi model/tool/mcp_server/permission),
/// questo copre TUTTI i 34 tipi nodo dello schema canonico
/// (docs/contracts/data/graph-node.schema.json) — usato solo da GET /graph e da
/// GET /nodes/{id} quando l'id non e' uno dei 4 tipi di T-016. <c>Mock</c> e' sempre
/// false in questo incarico: ogni nodo qui viene o da un registro reale
/// dell'assistente, o dal registro reale di Ryzhuk OS (via l'Adapter) — mai inventato,
/// nemmeno quando Ryzhuk OS e' irraggiungibile (in quel caso si aggiunge un solo nodo
/// "ryzhuk_os" con status=offline, un fatto vero, non un dato di prova).
/// </summary>
public sealed record GraphNodeDto
{
    public required string Id { get; init; }

    public required string Type { get; init; }

    public required string Label { get; init; }

    public required string Owner { get; init; }

    public required string Status { get; init; }

    public string? RiskLevel { get; init; }

    /// <summary>Solo per assistant_core/agent/subagent/mission/governor (RFC-008 §6).</summary>
    public string? AutonomyMode { get; init; }

    public string? ConfigRef { get; init; }

    public string? PermissionsRef { get; init; }

    public string? RuntimeRef { get; init; }

    public IReadOnlyDictionary<string, object?> Metrics { get; init; } = new Dictionary<string, object?>();

    public required bool Mock { get; init; }
}

/// <summary>rz.data.neural_core_edge 1.0 (T-015/AS-3, RFC-008 §6).</summary>
public sealed record GraphEdgeDto
{
    public required string Id { get; init; }

    public required string Type { get; init; }

    public required string Source { get; init; }

    public required string Target { get; init; }

    public string? Label { get; init; }

    public string? ConfigRef { get; init; }

    public required bool Mock { get; init; }
}

/// <summary>GET /v1/assistant/graph e GET /api/assistant-adapter/v1/graph (stessa forma sui due lati, D9/D10).</summary>
public sealed record NeuralCoreGraphDto
{
    public required IReadOnlyList<GraphNodeDto> Nodes { get; init; }

    public required IReadOnlyList<GraphEdgeDto> Edges { get; init; }
}
