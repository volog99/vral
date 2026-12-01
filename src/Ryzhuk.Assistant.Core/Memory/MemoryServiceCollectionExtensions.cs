using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OllamaSharp;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Memory;

public static class MemoryServiceCollectionExtensions
{
    /// <summary>
    /// Registers the working memory (TASK-043a) and its semantic search (TASK-043b). Called by <c>AddRyzhukChat</c>, which needs it to
    /// build the answer prompt. The embedding generator is Ollama (same base URL as the chat, model <c>Memory:EmbeddingModel</c>) and
    /// a <c>TryAdd</c>, so tests plug in their own. Throws <see cref="InvalidOperationException"/> at startup if the <c>Memory</c>
    /// section is invalid.
    /// </summary>
    public static IServiceCollection AddRyzhukMemory(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(MemorySettings.SectionName).Get<MemorySettings>() ?? new MemorySettings();
        settings.Validate();
        var chat = configuration.GetSection(ChatSettings.SectionName).Get<ChatSettings>() ?? new ChatSettings();

        services.AddSingleton(settings);
        services.TryAddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(_ => new OllamaApiClient(new Uri(chat.OllamaBaseUrl), settings.EmbeddingModel));
        services.TryAddSingleton<IMemoryEmbedder>(sp => new OllamaMemoryEmbedder(sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(), settings));
        services.TryAddSingleton<MemoryStore>(); // the retention centre shares it
        services.AddSingleton<MemoryService>();
        return services;
    }
}
