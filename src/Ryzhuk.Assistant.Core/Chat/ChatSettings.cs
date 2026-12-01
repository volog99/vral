using System.Net;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// TASK-040a: configuration of the owner chat, bound from the <c>Chat</c> section of <c>appsettings.json</c> (and, as usual,
/// from <c>Chat__*</c> environment variables). The production values live in the shipped appsettings.json; the defaults here
/// only apply when a key is missing. Named <c>ChatSettings</c> to stay clear of <c>Microsoft.Extensions.AI.ChatOptions</c>.
/// </summary>
public sealed class ChatSettings
{
    public const string SectionName = "Chat";
    public const string DefaultOllamaBaseUrl = "http://localhost:11434";
    public const string DefaultModel = "qwen3.5:4b";
    public const int DefaultHistoryTurns = 10;
    public const int DefaultNumCtx = 8192;
    public const int MinNumCtx = 2048;
    public const int MaxNumCtx = 131072;

    private static readonly string[] DefaultFallbackModels = ["qwen3:8b"];

    /// <summary>Base URL of the local Ollama server.</summary>
    public string OllamaBaseUrl { get; set; } = DefaultOllamaBaseUrl;

    /// <summary>Model used for classification, answers and plans.</summary>
    public string Model { get; set; } = DefaultModel;

    /// <summary>
    /// Models tried, in order, when <see cref="Model"/> fails. Null = the built-in default (kept null on purpose: the
    /// configuration binder APPENDS to a pre-filled array, which would duplicate the default).
    /// </summary>
    public string[]? FallbackModels { get; set; }

    /// <summary>How many of the latest turns of a conversation are given to the model when answering a question.</summary>
    public int HistoryTurns { get; set; } = DefaultHistoryTurns;

    /// <summary>Context window (Ollama <c>num_ctx</c>, in tokens) sent with every request; Ollama's own default silently drops the start of a long prompt.</summary>
    public int NumCtx { get; set; } = DefaultNumCtx;

    /// <summary>Longest accepted owner message, in characters.</summary>
    public int MaxMessageChars { get; set; } = 4000;

    /// <summary>Repository (from command-allowlist.json) a confirmed proposal works in. Null = the only configured one; with several, the owner must set it.</summary>
    public string? MissionRepositoryId { get; set; }

    /// <summary>Budget cap, in euro, of a mission created from a confirmed proposal.</summary>
    public decimal MissionBudgetCapEur { get; set; } = 1m;

    /// <summary>TASK-042b: routing of hard owner questions to a stronger model (<c>Chat:Routing</c>); off unless a strong model is configured.</summary>
    public ModelRoutingSettings Routing { get; set; } = new();

    public IReadOnlyList<string> EffectiveFallbackModels => FallbackModels ?? DefaultFallbackModels;

    /// <summary>The primary model followed by the distinct fallbacks, blanks removed.</summary>
    public IReadOnlyList<string> ModelChain() =>
        new[] { Model }.Concat(EffectiveFallbackModels)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>True for <c>localhost</c> or a parsed loopback IP (127.0.0.0/8, ::1); decided on the parsed host, never on a string prefix.</summary>
    internal static bool IsLoopbackHost(Uri uri) => uri.HostNameType switch
    {
        UriHostNameType.IPv4 or UriHostNameType.IPv6 =>
            IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) && !address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address),
        UriHostNameType.Dns => string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>Throws <see cref="InvalidOperationException"/> naming the bad key (never a value that could be a secret).</summary>
    public void Validate()
    {
        if (!Uri.TryCreate(OllamaBaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Chat:OllamaBaseUrl deve essere un URL http(s) assoluto.");
        }

        if (!IsLoopbackHost(uri))
        {
            throw new InvalidOperationException("Chat:OllamaBaseUrl deve puntare a localhost o a un indirizzo di loopback (Ollama resta sul PC).");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            throw new InvalidOperationException("Chat:Model e' obbligatorio.");
        }

        if (HistoryTurns is < 0 or > 100)
        {
            throw new InvalidOperationException("Chat:HistoryTurns deve essere fra 0 e 100.");
        }

        if (NumCtx is < MinNumCtx or > MaxNumCtx)
        {
            throw new InvalidOperationException($"Chat:NumCtx deve essere fra {MinNumCtx} e {MaxNumCtx}.");
        }

        if (MaxMessageChars is < 1 or > 20000)
        {
            throw new InvalidOperationException("Chat:MaxMessageChars deve essere fra 1 e 20000.");
        }

        if (MissionBudgetCapEur <= 0)
        {
            throw new InvalidOperationException("Chat:MissionBudgetCapEur deve essere positivo.");
        }

        Routing.Validate();
    }
}
