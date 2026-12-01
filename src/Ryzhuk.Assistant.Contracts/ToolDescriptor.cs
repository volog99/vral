using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Da dove viene un tool (T-016, requisito 4): built-in del processo o scoperto via un server MCP.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ToolProvider
{
    [JsonStringEnumMemberName("local")]
    Local,

    [JsonStringEnumMemberName("mcp")]
    Mcp,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ToolRiskLevel
{
    [JsonStringEnumMemberName("low")]
    Low,

    [JsonStringEnumMemberName("medium")]
    Medium,

    [JsonStringEnumMemberName("high")]
    High,

    [JsonStringEnumMemberName("critical")]
    Critical,
}

/// <summary>Voce del Tool Registry (T-016, RFC-008 §7 "Tools"): MCP Gateway + adattatori locali.</summary>
public sealed record ToolDescriptor
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required ToolProvider Provider { get; init; }

    /// <summary>Id del server MCP sorgente (solo Provider == Mcp).</summary>
    public string? SourceServer { get; init; }

    /// <summary>Capability della matrice D8 che questo tool consuma quando invocato (es. read_files, write_files, execute_commands). Solo per i 4 tool locali integrati.</summary>
    public string? Capability { get; init; }

    /// <summary>Schema JSON dell'input, come dichiarato dal server MCP (o fisso per i tool locali).</summary>
    public string? InputSchemaJson { get; init; }

    public ToolRiskLevel Risk { get; init; } = ToolRiskLevel.Medium;

    public PermissionToggle State { get; init; } = PermissionToggle.Off;

    public bool ConfirmationRequired { get; init; }

    public string? LastInvokedAt { get; init; }

    public string? LastError { get; init; }

    /// <summary>Description as declared by the MCP server (untrusted text, MCP1a).</summary>
    public string? Description { get; init; }

    /// <summary>SHA-256 over (name, description, input schema) at the last refresh (MCP1a); null for tools stored before the column existed.</summary>
    public string? DefinitionSha256 { get; init; }

    /// <summary>Definition hash the owner approved (the pin). A call is allowed only while it equals <see cref="DefinitionSha256"/>; null means never approved (MCPPIN1).</summary>
    public string? ApprovedDefinitionSha256 { get; init; }

    /// <summary>Alarm recorded when the server changed the tool definition: escaped old/new text, labelled untrusted (MCP1a).</summary>
    public string? ChangeAlarm { get; init; }

    public required string CreatedAt { get; init; }
}

/// <summary>Corpo di POST /tools: registra un tool (default OFF, D8/D10), salvo i 4 built-in locali (gia' ON tramite la matrice permessi).</summary>
public sealed record ToolCreateRequest
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? SourceServer { get; init; }

    public string? InputSchemaJson { get; init; }

    public ToolRiskLevel Risk { get; init; } = ToolRiskLevel.Medium;

    public bool ConfirmationRequired { get; init; }
}

/// <summary>Corpo di PATCH /tools/{id}: schema/rischio/stato.</summary>
public sealed record ToolPatchRequest
{
    public ToolRiskLevel? Risk { get; init; }

    public PermissionToggle? State { get; init; }

    public bool? ConfirmationRequired { get; init; }

    public string? InputSchemaJson { get; init; }
}

/// <summary>Trasporto di un server MCP (T-016, requisito 4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum McpTransportKind
{
    [JsonStringEnumMemberName("stdio")]
    Stdio,

    [JsonStringEnumMemberName("http")]
    Http,
}

/// <summary>Un server MCP registrato (GET/POST /mcp/servers, DELETE/refresh /mcp/servers/{id}).</summary>
public sealed record McpServerDescriptor
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required McpTransportKind Transport { get; init; }

    /// <summary>Richiesto quando Transport == Stdio.</summary>
    public string? Command { get; init; }

    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>Richiesto quando Transport == Http (URL o SSE).</summary>
    public string? Url { get; init; }

    public bool Enabled { get; init; } = true;

    public int ToolCount { get; init; }

    public string? LastRefreshAt { get; init; }

    public string? LastError { get; init; }

    /// <summary>SHA-256 of the pinned launch identity (transport + command/args or URL), set at create or first refresh (MCP1a).</summary>
    public string? PinFingerprint { get; init; }

    /// <summary>SHA-256 of the pinned executable file (stdio only, MCP1a).</summary>
    public string? PinExecutableSha256 { get; init; }

    /// <summary>Owner allowlist of tool names; a tool not listed stays OFF. Null or empty allows none (MCP1a).</summary>
    public IReadOnlyList<string>? ToolAllowlist { get; init; }

    public required string CreatedAt { get; init; }
}

public sealed record McpServerCreateRequest
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required McpTransportKind Transport { get; init; }

    public string? Command { get; init; }

    public IReadOnlyList<string>? Arguments { get; init; }

    public string? Url { get; init; }

    /// <summary>Owner allowlist of tool names (MCP1a); empty allows none.</summary>
    public IReadOnlyList<string>? ToolAllowlist { get; init; }
}

/// <summary>Corpo/risposta di POST /tool-calls/preview e /tool-calls.</summary>
public sealed record ToolCallRequest
{
    public required string ToolId { get; init; }

    public IReadOnlyDictionary<string, object?> Input { get; init; } = new Dictionary<string, object?>();
}

public sealed record ToolCallPreview
{
    public required string PreviewId { get; init; }

    public required string ToolId { get; init; }

    public required bool ValidatedAgainstSchema { get; init; }

    public string? ValidationError { get; init; }

    public required ToolRiskLevel Risk { get; init; }

    public required bool SnapshotRequired { get; init; }

    public required string WouldTouch { get; init; }

    public required string ExpiresAt { get; init; }
}

public sealed record ToolCallApproveRequest
{
    public required string PreviewId { get; init; }
}

public sealed record ToolCallResult
{
    public required bool Success { get; init; }

    public string? OutputExcerpt { get; init; }

    public string? Error { get; init; }

    /// <summary>True when OutputExcerpt/Error came from an external MCP server and must be treated as untrusted data (MCP1a, SEC1).</summary>
    public bool UntrustedOutput { get; init; }
}
