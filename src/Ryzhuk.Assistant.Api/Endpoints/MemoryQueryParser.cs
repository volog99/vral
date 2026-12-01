using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// MEMLOCAL1B1: validates the query string of <c>GET /memories</c>. Pure: no I/O. Each known parameter takes at most one value,
/// unknown parameters are ignored, and <c>invalid</c> names the parameter, never the value it carried.
/// </summary>
internal static class MemoryQueryParser
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const int MaxCursorChars = 200;

    private static readonly string[] Kinds = [MemoryForms.Decision, MemoryForms.Preference, MemoryForms.Summary];

    public static bool TryParse(IQueryCollection query, out MemoryQuery parsed, out string? invalid)
    {
        parsed = new MemoryQuery(null, null, MemoryStates.Active, DefaultLimit, null);
        invalid = null;

        foreach (var name in new[] { "area", "kind", "state", "limit", "cursor" })
        {
            if (query.TryGetValue(name, out var values) && values.Count > 1)
            {
                invalid = $"Il parametro {name} può comparire una sola volta.";
                return false;
            }
        }

        var area = Single(query, "area");
        if (area is not null && !MemoryAreas.All.Contains(area))
        {
            invalid = "Area non valida.";
            return false;
        }

        var kind = Single(query, "kind");
        if (kind is not null && !Kinds.Contains(kind))
        {
            invalid = "Tipo non valido: usa decision, preference o summary.";
            return false;
        }

        var state = Single(query, "state") ?? MemoryStates.Active;
        if (state == MemoryStates.Archived)
        {
            invalid = "use /memories/archive";
            return false;
        }

        if (state is not (MemoryStates.Active or MemoryStates.Dormant))
        {
            invalid = "Stato non valido: usa active o dormant.";
            return false;
        }

        var limit = DefaultLimit;
        if (Single(query, "limit") is { } rawLimit
            && (!int.TryParse(rawLimit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out limit) || limit is < 1 or > MaxLimit))
        {
            invalid = "Limite non valido.";
            return false;
        }

        var cursor = Single(query, "cursor");
        if (cursor is not null && (cursor.Length > MaxCursorChars || !MemoryCursor.TryDecode(cursor, out _, out _)))
        {
            invalid = "Cursore non valido.";
            return false;
        }

        parsed = new MemoryQuery(area, kind, state, limit, cursor);
        return true;
    }

    /// <summary>
    /// MEMARCH1D: the query of <c>GET /memories/archive</c>. Only <c>limit</c> (1..200, default 50) and <c>cursor</c>, with the rules of
    /// <see cref="TryParse"/>; any other parameter (an <c>area</c>, a <c>state</c>) is ignored: the archive is always every archived item.
    /// </summary>
    public static bool TryParseArchive(IQueryCollection query, out MemoryArchiveQuery parsed, out string? invalid)
    {
        parsed = new MemoryArchiveQuery(DefaultLimit, null);
        invalid = null;

        foreach (var name in new[] { "limit", "cursor" })
        {
            if (query.TryGetValue(name, out var values) && values.Count > 1)
            {
                invalid = $"Il parametro {name} può comparire una sola volta.";
                return false;
            }
        }

        var limit = DefaultLimit;
        if (Single(query, "limit") is { } rawLimit
            && (!int.TryParse(rawLimit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out limit) || limit is < 1 or > MaxLimit))
        {
            invalid = "Limite non valido.";
            return false;
        }

        var cursor = Single(query, "cursor");
        if (cursor is not null && (cursor.Length > MaxCursorChars || !MemoryCursor.TryDecode(cursor, out _, out _)))
        {
            invalid = "Cursore non valido.";
            return false;
        }

        parsed = new MemoryArchiveQuery(limit, cursor);
        return true;
    }

    // An empty value counts as absent (the optional-field rule): "?area=" is the same as no area.
    private static string? Single(IQueryCollection query, string name) =>
        query.TryGetValue(name, out var values) && values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;
}
