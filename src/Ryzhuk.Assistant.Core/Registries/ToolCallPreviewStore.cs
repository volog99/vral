using System.Collections.Concurrent;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>
/// Anteprime di POST /tool-calls/preview (T-016 requisito 4): vive solo in memoria, un
/// processo per proprietario (D3), scade dopo 10 minuti. POST /tool-calls/approve la
/// consuma per rieseguire davvero la stessa chiamata previsualizzata.
/// </summary>
public sealed class ToolCallPreviewStore(TimeProvider? time = null)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (ToolCallRequest Request, DateTimeOffset ExpiresAt)> _previews = new();

    /// <summary>Stores the call and returns its id with the deadline the store itself enforces (injected clock plus 10 minutes).</summary>
    public (string Id, DateTimeOffset ExpiresAt) Add(ToolCallRequest request)
    {
        var id = "prev-" + Guid.NewGuid().ToString("n");
        var expiresAt = _time.GetUtcNow().Add(Ttl);
        _previews[id] = (request, expiresAt);
        return (id, expiresAt);
    }

    public ToolCallRequest? Consume(string previewId)
    {
        if (!_previews.TryRemove(previewId, out var entry))
        {
            return null;
        }

        return entry.ExpiresAt > _time.GetUtcNow() ? entry.Request : null;
    }
}
