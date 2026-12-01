namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// TASK-043a: configuration of the working memory, bound from the <c>Memory</c> section of <c>appsettings.json</c> (and, as
/// usual, from <c>Memory__*</c> environment variables). The production value lives in the shipped appsettings.json; the default
/// here only applies when the key is missing.
/// </summary>
public sealed class MemorySettings
{
    public const string SectionName = "Memory";
    public const int DefaultPromptMaxChars = 4000;
    public const int DefaultMaxLearnedHypotheses = 50;
    public const string DefaultEmbeddingModel = "qwen3-embedding:0.6b";
    public const int DefaultEmbeddingTimeoutSeconds = 5;
    public const int DefaultRelevantItems = 6;
    public const double DefaultMinRelevance = 0.25;

    /// <summary>Longest "Memoria" block added to the answer prompt, in characters. Rules are kept first when it has to be cut.</summary>
    public int PromptMaxChars { get; set; } = DefaultPromptMaxChars;

    /// <summary>
    /// TASK-043b: when true the chat learns preferences from the owner's own messages (cue phrases such as "d'ora in poi"), always
    /// stored as "ipotesi". Messages of any other origin are never learned, whatever this says.
    /// </summary>
    public bool AutoLearn { get; set; } = true;

    /// <summary>Most learned hypotheses kept at once (source <c>learned:...</c>, class ipotesi); when reached nothing more is learned and nothing is evicted.</summary>
    public int MaxLearnedHypotheses { get; set; } = DefaultMaxLearnedHypotheses;

    /// <summary>TASK-043b: Ollama model that embeds memory items and queries for the semantic search (it must be installed in Ollama).</summary>
    public string EmbeddingModel { get; set; } = DefaultEmbeddingModel;

    /// <summary>TASK-043b: longest wait for one embedding call, in seconds; after that the search falls back to the deterministic embedder.</summary>
    public int EmbeddingTimeoutSeconds { get; set; } = DefaultEmbeddingTimeoutSeconds;

    /// <summary>TASK-043b: most non-rule items (preferences, hypotheses, decisions) added to the answer prompt; rules are always added. 0 = rules and last summary only.</summary>
    public int RelevantItems { get; set; } = DefaultRelevantItems;

    /// <summary>TASK-043b: lowest cosine score (0 to 1) for an item to enter the answer prompt.</summary>
    public double MinRelevance { get; set; } = DefaultMinRelevance;

    /// <summary>Throws <see cref="InvalidOperationException"/> naming the bad key.</summary>
    public void Validate()
    {
        if (PromptMaxChars is < 200 or > 20000)
        {
            throw new InvalidOperationException("Memory:PromptMaxChars deve essere fra 200 e 20000.");
        }

        if (MaxLearnedHypotheses is < 0 or > 500)
        {
            throw new InvalidOperationException("Memory:MaxLearnedHypotheses deve essere fra 0 e 500.");
        }

        if (string.IsNullOrWhiteSpace(EmbeddingModel))
        {
            throw new InvalidOperationException("Memory:EmbeddingModel non può essere vuoto.");
        }

        if (EmbeddingTimeoutSeconds is < 1 or > 60)
        {
            throw new InvalidOperationException("Memory:EmbeddingTimeoutSeconds deve essere fra 1 e 60.");
        }

        if (RelevantItems is < 0 or > 50)
        {
            throw new InvalidOperationException("Memory:RelevantItems deve essere fra 0 e 50.");
        }

        if (double.IsNaN(MinRelevance) || MinRelevance is < 0 or > 1)
        {
            throw new InvalidOperationException("Memory:MinRelevance deve essere fra 0 e 1.");
        }
    }
}
