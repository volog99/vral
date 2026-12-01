using System.Diagnostics;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Observability;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// FEATS4a: what one chat turn tells its chat_turn span, collected as the turn runs and handed down as a parameter (never a field of the
/// shared service, so concurrent turns cannot mix). Only ids and a router reason label: no message, answer or memory text is ever held here.
/// </summary>
internal sealed class ChatTurnTrace
{
    private readonly List<string> _memoryIds = [];

    /// <summary>The reason of the last router decision of the turn, or null when no router decided.</summary>
    public string? RouteReason { get; private set; }

    /// <summary>Records the memory of the prompt that was actually sent: it replaces what an earlier, unsent block of the same turn recorded.</summary>
    public void SetMemory(MemoryPromptBlock block)
    {
        _memoryIds.Clear();
        AddMemory(block);
    }

    public void AddMemory(MemoryPromptBlock block)
    {
        foreach (var id in block.ItemIds)
        {
            if (!_memoryIds.Contains(id, StringComparer.Ordinal))
            {
                _memoryIds.Add(id);
            }
        }
    }

    public void SetRouteReason(string reason) => RouteReason = reason;

    /// <summary>Writes the collected ids (at most <see cref="SpanAttributes.MaxMemoryIds"/>, plus the true count), the model that answered and the reason on the span.</summary>
    public void Apply(Activity? span, string model)
    {
        if (_memoryIds.Count > 0)
        {
            AssistantTelemetry.Set(span, SpanAttributes.MemoryIds, _memoryIds.Take(SpanAttributes.MaxMemoryIds).ToArray());
            AssistantTelemetry.Set(span, SpanAttributes.MemoryCount, _memoryIds.Count);
        }

        if (model.Length > 0)
        {
            AssistantTelemetry.Set(span, SpanAttributes.RequestModel, model);
        }

        if (RouteReason is not null)
        {
            AssistantTelemetry.Set(span, SpanAttributes.RouteReason, RouteReason);
        }
    }
}
