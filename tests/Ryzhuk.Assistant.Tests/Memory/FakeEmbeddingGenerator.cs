using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// Scripted Ollama embedding model (TASK-043b): no network. Working mode returns the deterministic vectors (a stand-in for a real
/// model, stable and cheap) and records every text it was asked to embed; the failure modes cover Ollama down, hanging and answering nonsense.
/// </summary>
internal sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly Lock _lock = new();
    private readonly List<string> _embedded = [];

    /// <summary>Every call throws this (Ollama down, model not installed).</summary>
    public Exception? Throw { get; set; }

    /// <summary>Every call waits until it is cancelled (Ollama hangs).</summary>
    public bool Hang { get; set; }

    /// <summary>Every call answers with an empty vector per text.</summary>
    public bool EmptyVectors { get; set; }

    public IReadOnlyList<string> Embedded
    {
        get
        {
            lock (_lock)
            {
                return [.. _embedded];
            }
        }
    }

    public int Calls { get; private set; }

    public string? LastModelId { get; private set; }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        var texts = values.ToList();
        lock (_lock)
        {
            Calls++;
            LastModelId = options?.ModelId;
            _embedded.AddRange(texts);
        }

        if (Throw is not null)
        {
            throw Throw;
        }

        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return new GeneratedEmbeddings<Embedding<float>>(texts.Select(t => new Embedding<float>(EmptyVectors ? Array.Empty<float>() : HashingMemoryEmbedder.Embed(t))));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>An <see cref="IMemoryEmbedder"/> that breaks its contract and throws (the chat must still answer).</summary>
internal sealed class ThrowingMemoryEmbedder : IMemoryEmbedder
{
    public Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) => throw new InvalidOperationException("embedder down");
}
