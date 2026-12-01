namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Snapshot di configurazione (T-016, requisito 7): configurazione, permessi, policy,
/// modelli e tool, come JSON canonico + SHA-256 (RFC-008 §4.2/§9: "il grafo si
/// costruisce solo da registri reali", stesso principio per lo snapshot).
/// </summary>
public sealed record SnapshotDto
{
    public required string Id { get; init; }

    public required string CreatedAt { get; init; }

    public required string Sha256 { get; init; }

    public string Scope { get; init; } = "full";

    /// <summary>Vero se creato automaticamente dal motore di regole (snapshot_required), falso se richiesto esplicitamente.</summary>
    public bool Automatic { get; init; }
}

public sealed record SnapshotCreateRequest
{
    public string? Scope { get; init; }
}

public sealed record SnapshotContent
{
    public required ConfigDto Config { get; init; }

    public required IReadOnlyList<ModelConfig> Models { get; init; }

    public required IReadOnlyList<ToolDescriptor> Tools { get; init; }

    public required IReadOnlyList<McpServerDescriptor> McpServers { get; init; }
}
