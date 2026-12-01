using System.Collections.Frozen;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>
/// The single list of local and API model providers (AUDITFIX1A, GAP-S1). Every <see cref="ModelProvider"/> value is listed in
/// exactly one set (a test enumerates the enum); a provider in neither set is treated as an API provider (fail closed).
/// </summary>
public static class ModelProviderLocality
{
    /// <summary>Providers that run on a local runtime (Ollama, llama.cpp, LM Studio, vLLM).</summary>
    public static readonly FrozenSet<ModelProvider> LocalProviders = new[]
    {
        ModelProvider.Ollama, ModelProvider.LlamaCpp, ModelProvider.LmStudio, ModelProvider.Vllm,
    }.ToFrozenSet();

    /// <summary>Providers reached through a remote paid API.</summary>
    public static readonly FrozenSet<ModelProvider> ApiProviders = new[]
    {
        ModelProvider.OpenRouter, ModelProvider.DeepSeekApi,
    }.ToFrozenSet();

    public static bool IsLocalProvider(ModelProvider provider) => LocalProviders.Contains(provider);

    /// <summary>
    /// The single locality rule (AUDITFIX1D): a service is local only for a local provider kind whose base URL parses as an absolute
    /// http(s) URL with a loopback host (localhost, 127.0.0.0/8, ::1). A vLLM or Ollama on a remote host sends prompts off the machine.
    /// Any other provider value, including a future one, or a missing, unparsable or non-http(s) URL is external (fail closed).
    /// </summary>
    public static bool IsLocalService(ModelProvider provider, string? baseUrl) =>
        IsLocalProvider(provider)
        && Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && ChatSettings.IsLoopbackHost(uri);

    /// <summary>
    /// Only <see cref="ModelRouteDataClassification.Public"/> data may go to an external service; Internal, Confidential, Restricted and
    /// any unknown value are treated as Restricted and allow a truly local service only (<see cref="IsLocalService"/>).
    /// </summary>
    public static bool IsAllowedFor(ModelProvider provider, string? baseUrl, ModelRouteDataClassification classification) =>
        classification == ModelRouteDataClassification.Public || IsLocalService(provider, baseUrl);
}
