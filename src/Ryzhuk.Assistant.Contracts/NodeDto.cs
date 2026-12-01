namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Nodo generico del grafo (T-016, requisito 8): solo i tipi model, tool, mcp_server e
/// permission sono serviti da questo incarico (id "model:&lt;id&gt;", "tool:&lt;id&gt;",
/// "mcp:&lt;id&gt;", "permission:&lt;nome&gt;"); gli altri tipi (RFC-008 §6, D9) restano
/// di AS-3/AS-7. rz.data.neural_core_node 1.0 ridotto ai campi che questo incarico popola
/// davvero: nessun campo mock (il nodo si costruisce sempre da un registro reale, D9).
/// </summary>
public sealed record NodeDto
{
    public required string Id { get; init; }

    public required string Type { get; init; }

    public required string Label { get; init; }

    public string Owner { get; init; } = "assistant";

    public required string Status { get; init; }

    public string? RiskLevel { get; init; }

    public string? ConfigRef { get; init; }

    public string? PermissionsRef { get; init; }

    public string? RuntimeRef { get; init; }

    public IReadOnlyDictionary<string, object?> Metrics { get; init; } = new Dictionary<string, object?>();

    /// <summary>Sempre false qui: costruito da un registro reale (D9), mai da dati inventati.</summary>
    public bool Mock { get; init; }
}

public sealed record NodeConfigPatch
{
    public IReadOnlyDictionary<string, object?> Fields { get; init; } = new Dictionary<string, object?>();
}
