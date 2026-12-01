using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Provider di un modello (T-016, RFC-008 §7 "Models"). Valori = assistant-control.openapi.yaml ModelConfig.provider.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelProvider
{
    [JsonStringEnumMemberName("ollama")]
    Ollama,

    [JsonStringEnumMemberName("llama_cpp")]
    LlamaCpp,

    [JsonStringEnumMemberName("lm_studio")]
    LmStudio,

    [JsonStringEnumMemberName("vllm")]
    Vllm,

    [JsonStringEnumMemberName("openrouter")]
    OpenRouter,

    [JsonStringEnumMemberName("deepseek_api")]
    DeepSeekApi,
}

/// <summary>Gli 8 ruoli di ModelConfig (T-016 incarico, requisito 3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelRole
{
    [JsonStringEnumMemberName("planner")]
    Planner,

    [JsonStringEnumMemberName("coder")]
    Coder,

    [JsonStringEnumMemberName("reviewer")]
    Reviewer,

    [JsonStringEnumMemberName("voice_dialogue")]
    VoiceDialogue,

    [JsonStringEnumMemberName("tool_operator")]
    ToolOperator,

    [JsonStringEnumMemberName("memory_curator")]
    MemoryCurator,

    [JsonStringEnumMemberName("researcher")]
    Researcher,

    [JsonStringEnumMemberName("governor_advisor")]
    GovernorAdvisor,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelStatus
{
    [JsonStringEnumMemberName("stable")]
    Stable,

    [JsonStringEnumMemberName("candidate")]
    Candidate,

    [JsonStringEnumMemberName("experimental")]
    Experimental,

    [JsonStringEnumMemberName("disabled")]
    Disabled,
}

/// <summary>
/// rz Model Registry (T-016, RFC-008 §7 "Models"). La chiave API non e' mai qui:
/// solo <see cref="HasKey"/> (mai il segreto in chiaro fuori dal processo).
/// </summary>
public sealed record ModelConfig
{
    public required string Id { get; init; }

    public required ModelProvider Provider { get; init; }

    public required ModelRole Role { get; init; }

    public ModelStatus Status { get; init; } = ModelStatus.Experimental;

    /// <summary>Vero se questo modello e' primario per il proprio ruolo (al piu' uno per ruolo).</summary>
    public bool IsPrimaryForRole { get; init; }

    /// <summary>Vero se questo modello e' fallback per il proprio ruolo.</summary>
    public bool IsFallbackForRole { get; init; }

    public required string BaseUrl { get; init; }

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? MaxTokens { get; init; }

    public int? ContextWindow { get; init; }

    /// <summary>Mai il segreto: solo se una chiave API e' configurata (DPAPI/0600, come il token del proprietario).</summary>
    public bool HasKey { get; init; }

    public required string CreatedAt { get; init; }

    public required string UpdatedAt { get; init; }

    public ModelTestResult? LastTest { get; init; }
}

/// <summary>Corpo di POST /models: la chiave (se presente) e' scritta e mai piu' restituita.</summary>
public sealed record ModelCreateRequest
{
    public required string Id { get; init; }

    public required ModelProvider Provider { get; init; }

    public required ModelRole Role { get; init; }

    public string? BaseUrl { get; init; }

    public string? ApiKey { get; init; }

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? MaxTokens { get; init; }

    public int? ContextWindow { get; init; }
}

/// <summary>Corpo di PATCH /models/{id}: solo i campi da cambiare. ApiKey = "" cancella la chiave, null = non toccarla.</summary>
public sealed record ModelPatchRequest
{
    public ModelStatus? Status { get; init; }

    public bool? IsPrimaryForRole { get; init; }

    public bool? IsFallbackForRole { get; init; }

    public string? BaseUrl { get; init; }

    public string? ApiKey { get; init; }

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? MaxTokens { get; init; }

    public int? ContextWindow { get; init; }
}

/// <summary>Esito di POST /models/{id}/test: latenza e successo, mai la chiave.</summary>
public sealed record ModelTestResult
{
    public required bool Success { get; init; }

    public required long LatencyMs { get; init; }

    public string? ResponseExcerpt { get; init; }

    public string? Error { get; init; }

    public required string TestedAt { get; init; }
}

/// <summary>Corpo/risposta di POST /models/discover: interroga il provider (Ollama /api/tags, OpenAI-compatibili /v1/models).</summary>
public sealed record ModelDiscoverRequest
{
    public required ModelProvider Provider { get; init; }

    public string? BaseUrl { get; init; }

    public string? ApiKey { get; init; }
}

public sealed record DiscoveredModel
{
    public required string Id { get; init; }

    public string? Description { get; init; }
}
