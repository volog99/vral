using System.Globalization;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Explain;

/// <summary>
/// FEATS4b: «Perché?» for one chat turn. Built only from the stored <c>chat_turn</c> span (memory ids and count, answering model, router reason;
/// the turn id is the span's trace id) and from the closed <see cref="MemoryItem.Area"/> of each id. It never reads a message, an answer or the
/// text of a memory item. A value the span does not hold as a plain allowlisted label is shown as «non registrato», never guessed.
/// The source is the local trace, not the signed ledger, so the explanation is never <c>ledger_verified</c>.
/// </summary>
internal sealed class ChatTurnExplainer
{
    internal const string NotRecordedReason = "motivo non registrato";
    internal const string UnknownArea = "sconosciuta";
    internal const string MemoryReason = "ricordo incluso nel prompt";
    private const string UnknownModel = "sconosciuto";
    private const int TurnIdChars = 32;

    private readonly SpanStore _spans;
    private readonly MemoryStore _memory;

    private readonly IPermissionCheck _permissions;

    public ChatTurnExplainer(SpanStore spans, MemoryStore memory, IPermissionCheck permissions)
    {
        _spans = spans;
        _memory = memory;
        _permissions = permissions;
    }

    /// <summary>True for exactly 32 lower-case hex characters, the form of a trace id; anything else cannot be a turn.</summary>
    internal static bool IsTurnId(string id) => id.Length == TurnIdChars && id.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Null when the id is not a turn id, the trace is unknown or its root is not a chat turn (the caller answers the same 404).</summary>
    public Explanation? Explain(string turnId)
    {
        if (!IsTurnId(turnId) || _spans.GetTree(turnId)?.Span is not { Kind: SpanKinds.ChatTurn } span)
        {
            return null;
        }

        // PERMREAL1D: the memory part (ids and areas) is a read of the memory; with memory_read off the explanation has none. The check is the
        // assistant's own (the explain route already admitted the owner), audited once per refused explanation.
        var memoryAllowed = MemoryReadGate.CheckSelfInitiative(_permissions, "memory.explain_read", "explain-" + turnId[..12]).Allowed;
        var ids = memoryAllowed ? ReadIds(span.Attributes.GetValueOrDefault(SpanAttributes.MemoryIds)) : [];
        var count = memoryAllowed ? ReadCount(span.Attributes.GetValueOrDefault(SpanAttributes.MemoryCount), ids.Count) : 0;
        var model = ReadModel(span.Attributes.GetValueOrDefault(SpanAttributes.RequestModel));
        var reason = ReadReason(span.Attributes.GetValueOrDefault(SpanAttributes.RouteReason));
        var at = span.StartedAt.ToString("O", CultureInfo.InvariantCulture);

        var steps = new List<ExplanationStep>(ids.Count + 1);
        foreach (var id in ids)
        {
            steps.Add(new ExplanationStep { At = at, Action = "memory:" + id, Outcome = AreaOf(id), ReasonIt = MemoryReason, Capability = "", RiskClass = "" });
        }

        steps.Add(new ExplanationStep { At = at, Action = "model:" + model, Outcome = "", ReasonIt = reason ?? NotRecordedReason, Capability = "", RiskClass = "" });

        return new Explanation
        {
            Kind = ExplanationService.ChatTurnKind,
            Id = turnId,
            Found = true,
            SummaryIt = ExplanationRenderer.RenderChatTurn(model, reason, count, ids.Count),
            Steps = steps,
            ApprovedBy = null,
            LedgerVerified = false,
            Truncated = count > ids.Count,
        };
    }

    private string AreaOf(string id)
    {
        var area = _memory.Get(id, includeInvalidated: true)?.Area;
        return area is not null && MemoryAreas.All.Contains(area, StringComparer.Ordinal) ? area : UnknownArea;
    }

    /// <summary>The stored ids in order; an unrecorded, oversized or malformed list counts as no ids at all (fail closed as a whole).</summary>
    private static List<string> ReadIds(string? value)
    {
        if (string.IsNullOrEmpty(value) || value == SpanAttributes.Redacted)
        {
            return [];
        }

        var ids = value.Split(',');
        return ids.Length <= SpanAttributes.MaxMemoryIds && ids.All(IsIdentifier) ? [.. ids] : [];
    }

    /// <summary>The shape the span store itself enforces on an identifier: 1 to 64 characters, letters, digits and <c>. _ : -</c>, starting alphanumeric.</summary>
    private static bool IsIdentifier(string text) =>
        text.Length is >= 1 and <= 64 && char.IsAsciiLetterOrDigit(text[0]) && text.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-');

    private static int ReadCount(string? value, int shown) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? Math.Max(count, shown) : shown;

    private static string ReadModel(string? value) =>
        string.IsNullOrEmpty(value) || value == SpanAttributes.Redacted || !IsIdentifier(value) ? UnknownModel : value;

    private static string? ReadReason(string? value) => value is not null && RouteReasons.All.Contains(value, StringComparer.Ordinal) ? value : null;
}
