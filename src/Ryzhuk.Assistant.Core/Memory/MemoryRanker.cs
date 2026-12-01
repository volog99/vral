using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>An item with its cosine score against the query.</summary>
public sealed record MemoryScoredItem(MemoryItem Item, double Score);

/// <summary>Items by decreasing score, the embedder that scored them all and whether it is the deterministic fallback.</summary>
public sealed record MemoryRanking(IReadOnlyList<MemoryScoredItem> Items, string Embedder, bool FellBack);

/// <summary>
/// TASK-043b: ranks memory items against a query by cosine similarity. The query and every item are ALWAYS embedded by the same
/// embedder: if the model cannot embed the query, or any batch of items, the whole ranking is redone with the deterministic
/// embedder and reported as a fallback. Only model vectors are cached (<c>memory_embeddings</c>), keyed by item, embedder and the
/// SHA-256 of the embedded text; deterministic vectors are cheap and recomputed.
/// </summary>
internal sealed class MemoryRanker
{
    private const int BatchSize = 32;

    private readonly MemoryStore _store;
    private readonly IMemoryEmbedder _embedder;

    public MemoryRanker(MemoryStore store, IMemoryEmbedder embedder)
    {
        _store = store;
        _embedder = embedder;
    }

    public async Task<MemoryRanking> RankAsync(string query, IReadOnlyList<MemoryItem> items, CancellationToken ct)
    {
        var queryEmbedding = await _embedder.EmbedAsync([query], ct).ConfigureAwait(false);
        if (queryEmbedding.Vectors.Count != 1 || queryEmbedding.Vectors[0].Length == 0)
        {
            return RankDeterministic(query, items);
        }

        var queryVector = queryEmbedding.Vectors[0];
        if (queryEmbedding.Embedder == HashingMemoryEmbedder.Name)
        {
            return Rank(queryVector, items, [.. items.Select(i => HashingMemoryEmbedder.Embed(EmbedText(i)))], HashingMemoryEmbedder.Name, queryEmbedding.FellBack);
        }

        var vectors = await ItemVectorsAsync(queryEmbedding, items, ct).ConfigureAwait(false);
        return vectors is null
            ? RankDeterministic(query, items)
            : Rank(queryVector, items, vectors, queryEmbedding.Embedder, fellBack: false);
    }

    /// <summary>The text that stands for an item in the embedding: its text plus its reason or resume point.</summary>
    internal static string EmbedText(MemoryItem item) => string.IsNullOrWhiteSpace(item.Reason) ? item.Text : item.Text + "\n" + item.Reason;

    internal static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
        {
            return 0;
        }

        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        return normA <= 0 || normB <= 0 ? 0 : dot / Math.Sqrt(normA * normB);
    }

    private static MemoryRanking RankDeterministic(string query, IReadOnlyList<MemoryItem> items) =>
        Rank(HashingMemoryEmbedder.Embed(query), items, [.. items.Select(i => HashingMemoryEmbedder.Embed(EmbedText(i)))], HashingMemoryEmbedder.Name, fellBack: true);

    private static MemoryRanking Rank(float[] queryVector, IReadOnlyList<MemoryItem> items, float[][] vectors, string embedder, bool fellBack)
    {
        var scored = items
            .Select((item, i) => new MemoryScoredItem(item, Cosine(queryVector, vectors[i])))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Item.Id, StringComparer.Ordinal)
            .ToList();
        return new MemoryRanking(scored, embedder, fellBack);
    }

    /// <summary>The vectors of <paramref name="items"/> from the model of the query (cached or freshly embedded), or null when the model fails on any of them.</summary>
    private async Task<float[][]?> ItemVectorsAsync(MemoryEmbedding queryEmbedding, IReadOnlyList<MemoryItem> items, CancellationToken ct)
    {
        var dims = queryEmbedding.Vectors[0].Length;
        var cached = _store.GetEmbeddings(queryEmbedding.Embedder);
        var vectors = new float[items.Count][];
        var missing = new List<(int Index, string Text, string Hash)>();
        for (var i = 0; i < items.Count; i++)
        {
            var text = EmbedText(items[i]);
            var hash = Sha256(text);
            if (cached.TryGetValue(items[i].Id, out var hit) && hit.TextHash == hash && hit.Vector.Length == dims)
            {
                vectors[i] = hit.Vector;
            }
            else
            {
                missing.Add((i, text, hash));
            }
        }

        // Batches, so that a first run over many items makes progress (and caches it) even if one call is slow.
        foreach (var batch in missing.Chunk(BatchSize))
        {
            var embedded = await _embedder.EmbedAsync([.. batch.Select(b => b.Text)], ct).ConfigureAwait(false);
            if (embedded.FellBack || embedded.Embedder != queryEmbedding.Embedder || embedded.Vectors.Count != batch.Length || embedded.Vectors.Any(v => v.Length != dims))
            {
                return null;
            }

            for (var j = 0; j < batch.Length; j++)
            {
                vectors[batch[j].Index] = embedded.Vectors[j];
                _store.SaveEmbedding(items[batch[j].Index].Id, embedded.Embedder, batch[j].Hash, embedded.Vectors[j]);
            }
        }

        return vectors;
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
