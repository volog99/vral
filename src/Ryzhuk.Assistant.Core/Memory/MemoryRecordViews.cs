using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>MEMLOCAL1B1: the filters of one page of <c>GET /memories</c>. <see cref="State"/> is <c>active</c> or <c>dormant</c>, never <c>archived</c>.</summary>
public sealed record MemoryQuery(string? Area, string? Form, string State, int Limit, string? Cursor);

/// <summary>MEMARCH1D: one page of <c>GET /memories/archive</c>: archived items only, so no area, kind or state filter; the keyset cursor is the one of <see cref="MemoryQuery"/>.</summary>
public sealed record MemoryArchiveQuery(int Limit, string? Cursor);

/// <summary>
/// MEMLOCAL1B1: the keyset cursor of a page, base64url of <c>updated_at|id</c>. The store compares it against two columns, so a
/// cursor that does not decode to a real timestamp and a real id is refused before it reaches SQL.
/// </summary>
public static class MemoryCursor
{
    private const char Separator = '|';

    public static string Encode(string updatedAt, string id) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(updatedAt + Separator + id));

    public static bool TryDecode(string? cursor, out string updatedAt, out string id)
    {
        updatedAt = "";
        id = "";
        if (string.IsNullOrEmpty(cursor))
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(cursor);
        }
        catch (FormatException)
        {
            return false;
        }

        // Canonical form only: a cursor that decodes but re-encodes differently carries stray bits, so it was not issued by Encode.
        if (Base64Url.EncodeToString(bytes) != cursor)
        {
            return false;
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var separator = text.IndexOf(Separator);
        if (separator < 0)
        {
            return false;
        }

        var candidateAt = text[..separator];
        var candidateId = text[(separator + 1)..];
        if (!MemoryService.MemoryIdPattern().IsMatch(candidateId)
            || !DateTimeOffset.TryParseExact(candidateAt, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || parsed.ToString("O", CultureInfo.InvariantCulture) != candidateAt)
        {
            return false;
        }

        updatedAt = candidateAt;
        id = candidateId;
        return true;
    }
}

/// <summary>MEMLOCAL1B1: one memory as <c>/memories</c> shows it. <see cref="Kind"/> holds the form; the legacy kind column is not exposed.</summary>
public sealed record MemoryRecordView(
    string Id,
    string Area,
    string Kind,
    string? PreferenceClass,
    string Text,
    string? Detail,
    string Author,
    string State,
    string CreatedAt,
    string UpdatedAt,
    string? ValidFrom,
    string? InvalidatedAt)
{
    public const string FromOwner = "from-owner";
    public const string FromAssistant = "from-assistant";
    public const string External = "external";

    public static MemoryRecordView From(MemoryItem item) => new(
        item.Id,
        item.Area ?? MemoryAreas.DefaultFor(item.Kind),
        item.Form ?? MemoryForms.FromKind(item.Kind),
        item.PreferenceClass,
        item.Text,
        item.Reason,
        AuthorOf(item),
        item.State ?? MemoryStates.Active,
        item.CreatedAt,
        item.UpdatedAt,
        item.ValidFrom,
        item.InvalidatedAt);

    // Untrusted provenance wins; a summary and a learned hypothesis were written by the assistant, everything else by the owner.
    private static string AuthorOf(MemoryItem item) =>
        MemoryTrust.IsUntrusted(item.Source) ? External
        : item.Kind == MemoryKinds.SessionSummary || item.Source?.StartsWith(MemoryService.LearnedSourcePrefix, StringComparison.Ordinal) == true ? FromAssistant
        : FromOwner;
}

/// <summary>MEMLOCAL1B1: outcome of <see cref="MemoryService.ListRecords"/>: one page, newest first, and the cursor of the next one (null on the last).</summary>
public sealed record MemoryPageResult(MemoryOutcome Outcome, IReadOnlyList<MemoryRecordView>? Items, string? NextCursor, string? Message)
{
    public static MemoryPageResult Ok(IReadOnlyList<MemoryRecordView> items, string? next) => new(MemoryOutcome.Ok, items, next, null);

    public static MemoryPageResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, null, message);
}

/// <summary>MEMLOCAL1B1: the numbers of <c>GET /memories/status</c>; nothing here is fetched from the network.</summary>
public sealed record MemoryStatusView(int Active, int Dormant, int Archived, string SemanticSearch, string? LastSleep, string SharedMemory, string Integrity)
{
    public const string TextOnly = "text_only";
    public const string NotChecked = "not_checked";
}

/// <summary>MEMLOCAL1B1: outcome of <see cref="MemoryService.Status"/>.</summary>
public sealed record MemoryStatusResult(MemoryOutcome Outcome, MemoryStatusView? Status, string? Message)
{
    public static MemoryStatusResult Ok(MemoryStatusView status) => new(MemoryOutcome.Ok, status, null);

    public static MemoryStatusResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>MEMLOCAL1B2: outcome of <see cref="MemoryService.GetRecord"/>: the card of one not-archived memory.</summary>
public sealed record MemoryRecordResult(MemoryOutcome Outcome, MemoryRecordView? Record, string? Message)
{
    public static MemoryRecordResult Ok(MemoryRecordView record) => new(MemoryOutcome.Ok, record, null);

    public static MemoryRecordResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>MEMLOCAL1C1: one hit of <c>GET /memories/search</c>: the card and its bm25 rank (smaller is a better match).</summary>
public sealed record MemoryRecordSearchHit(MemoryRecordView Record, double Rank);

/// <summary>MEMLOCAL1C1: outcome of <see cref="MemoryService.SearchRecordsAsync"/>; <see cref="Embedder"/> is null in text mode. In hybrid mode each rank is a cosine score (larger is better), in text mode a bm25 rank (smaller is better).</summary>
public sealed record MemorySearchRecordsResult(MemoryOutcome Outcome, IReadOnlyList<MemoryRecordSearchHit>? Hits, string Mode, string? Embedder, bool FellBack, string? Message)
{
    public const string TextMode = "text";
    public const string HybridMode = "hybrid";

    public static MemorySearchRecordsResult Ok(IReadOnlyList<MemoryRecordSearchHit> hits) => new(MemoryOutcome.Ok, hits, TextMode, null, false, null);

    /// <summary>MEMLOCAL1C2: the result of <c>mode=hybrid</c>; <paramref name="embedder"/> and <paramref name="fellBack"/> are the step the semantic ranking used.</summary>
    public static MemorySearchRecordsResult OkHybrid(IReadOnlyList<MemoryRecordSearchHit> hits, string? embedder, bool fellBack) => new(MemoryOutcome.Ok, hits, HybridMode, embedder, fellBack, null);

    public static MemorySearchRecordsResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, TextMode, null, false, message);
}

/// <summary>MEMLOCAL1C2: one dot of the galaxy: no text, only a preview of at most <see cref="MemoryService.GalaxyPreviewChars"/> cleaned characters. The panel places it from a hash of <see cref="Id"/> inside its area.</summary>
public sealed record GalaxyNodeView(string Id, string Area, string Kind, string? PreferenceClass, string State, string UpdatedAt, string Preview, string Author);

/// <summary>MEMLOCAL1C2: how many galaxy nodes sit in one area.</summary>
public sealed record MemoryAreaCount(string Id, int Count);

/// <summary>MEMLOCAL1C2: outcome of <see cref="MemoryService.Galaxy"/>: all eight areas, the active nodes (newest first) and whether more existed than the cap.</summary>
public sealed record MemoryGalaxyResult(MemoryOutcome Outcome, IReadOnlyList<MemoryAreaCount>? Areas, IReadOnlyList<GalaxyNodeView>? Nodes, bool Truncated, string? Message)
{
    public static MemoryGalaxyResult Ok(IReadOnlyList<MemoryAreaCount> areas, IReadOnlyList<GalaxyNodeView> nodes, bool truncated) => new(MemoryOutcome.Ok, areas, nodes, truncated, null);

    public static MemoryGalaxyResult Fail(MemoryOutcome outcome, string message) => new(outcome, null, null, false, message);
}
