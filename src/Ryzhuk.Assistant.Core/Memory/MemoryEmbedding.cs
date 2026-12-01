using System.Globalization;
using System.Text;
using Microsoft.Extensions.AI;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// The vectors of a batch of texts, the name of the embedder that produced them and whether it is a fallback. Vectors of different
/// embedders are never compared: <see cref="Embedder"/> is part of the contract of every consumer.
/// </summary>
public sealed record MemoryEmbedding(IReadOnlyList<float[]> Vectors, string Embedder, bool FellBack);

/// <summary>TASK-043b: turns texts into vectors for the memory search. Implementations never throw because of a model failure.</summary>
public interface IMemoryEmbedder
{
    Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

/// <summary>
/// Deterministic embedder, no model: lower-case, accents stripped, words plus character trigrams, feature hashing (FNV-1a, stable
/// across runs and machines) into <see cref="Dimensions"/> signed buckets, L2-normalized. An empty text gives the zero vector.
/// </summary>
public sealed class HashingMemoryEmbedder : IMemoryEmbedder
{
    public const string Name = "deterministico";
    public const int Dimensions = 512;

    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;
    private const float TrigramWeight = 0.5f;

    public static HashingMemoryEmbedder Instance { get; } = new();

    public Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        Task.FromResult(new MemoryEmbedding(Embed(texts), Name, FellBack: false));

    public static float[][] Embed(IReadOnlyList<string> texts) => [.. texts.Select(Embed)];

    public static float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        foreach (var token in Tokenize(text))
        {
            Add(vector, "w:" + token, 1f);
            var padded = "_" + token + "_";
            for (var i = 0; i + 3 <= padded.Length; i++)
            {
                Add(vector, "t:" + padded.Substring(i, 3), TrigramWeight);
            }
        }

        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        if (norm > 0f)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] /= norm;
            }
        }

        return vector;
    }

    private static void Add(float[] vector, string feature, float weight)
    {
        var hash = FnvOffset;
        foreach (var b in Encoding.UTF8.GetBytes(feature))
        {
            hash = (hash ^ b) * FnvPrime;
        }

        var bucket = (int)(hash % Dimensions);
        vector[bucket] += ((hash >> 40) & 1UL) == 0UL ? weight : -weight;
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var raw in text.ToLowerInvariant())
        {
            // Accents are folded with an explicit table, not string.Normalize: the host runs with InvariantGlobalization, where
            // normalization of non-ASCII text is not reliable across platforms.
            var c = FoldAccent(raw);
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static char FoldAccent(char c) => c switch
    {
        'à' or 'á' or 'â' or 'ä' or 'ã' or 'å' => 'a',
        'è' or 'é' or 'ê' or 'ë' => 'e',
        'ì' or 'í' or 'î' or 'ï' => 'i',
        'ò' or 'ó' or 'ô' or 'ö' or 'õ' => 'o',
        'ù' or 'ú' or 'û' or 'ü' => 'u',
        'ç' => 'c',
        'ñ' => 'n',
        'ý' or 'ÿ' => 'y',
        _ => c,
    };
}

/// <summary>
/// Embeds with a local Ollama model through <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/>, bounded by
/// <see cref="MemorySettings.EmbeddingTimeoutSeconds"/> for each call. Any failure, timeout or unusable answer returns the
/// <see cref="HashingMemoryEmbedder"/> vectors with <see cref="MemoryEmbedding.FellBack"/> set, so the caller always gets vectors and
/// can show that the search was not semantic. Only a cancellation requested by the caller propagates.
/// </summary>
public sealed class OllamaMemoryEmbedder : IMemoryEmbedder
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;
    private readonly MemorySettings _settings;

    public OllamaMemoryEmbedder(IEmbeddingGenerator<string, Embedding<float>> generator, MemorySettings settings)
    {
        _generator = generator;
        _settings = settings;
    }

    public string Name => "ollama:" + _settings.EmbeddingModel;

    public async Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0)
        {
            return new MemoryEmbedding([], Name, FellBack: false);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_settings.EmbeddingTimeoutSeconds));
            var generated = await _generator.GenerateAsync(texts, new EmbeddingGenerationOptions { ModelId = _settings.EmbeddingModel }, timeout.Token).ConfigureAwait(false);
            if (TryNormalize(generated, texts.Count) is { } vectors)
            {
                return new MemoryEmbedding(vectors, Name, FellBack: false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Any model, network or timeout failure means "use the deterministic embedder", never an error for the caller.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        return new MemoryEmbedding(HashingMemoryEmbedder.Embed(texts), HashingMemoryEmbedder.Name, FellBack: true);
    }

    /// <summary>The L2-normalized vectors, or null when the answer has the wrong count, an empty, non-finite or all-zero vector, or mixed sizes.</summary>
    private static float[][]? TryNormalize(IReadOnlyList<Embedding<float>> generated, int expected)
    {
        if (generated.Count != expected)
        {
            return null;
        }

        var vectors = new float[expected][];
        for (var i = 0; i < expected; i++)
        {
            var source = generated[i].Vector.ToArray();
            if (source.Length == 0 || source.Length != generated[0].Vector.Length)
            {
                return null;
            }

            var sum = 0d;
            foreach (var v in source)
            {
                if (!float.IsFinite(v))
                {
                    return null;
                }

                sum += (double)v * v;
            }

            if (sum <= 0d)
            {
                return null;
            }

            var norm = (float)Math.Sqrt(sum);
            for (var j = 0; j < source.Length; j++)
            {
                source[j] /= norm;
            }

            vectors[i] = source;
        }

        return vectors;
    }
}

/// <summary>A cached embedding (TASK-043b): valid for the embedder it was read for, and only while <see cref="TextHash"/> matches the item text.</summary>
public sealed record StoredEmbedding(string TextHash, float[] Vector);
