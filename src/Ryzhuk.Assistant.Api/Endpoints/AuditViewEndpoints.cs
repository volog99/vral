using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// AUDITVIEW1: <c>GET /v1/assistant/audit</c>, the owner's read-only, paged view of the audit ledger (newest first; <c>from</c>/<c>to</c>, <c>action_prefix</c>,
/// cursor <c>before_n</c>, <c>limit</c> 1..200, default 50). One verified read: a broken chain answers 200 with <c>ledger_verified=false</c>, <c>broken_at_line</c>
/// and no entries. <c>actor</c>/<c>action</c>/<c>reason</c>/<c>detail</c> go through <see cref="SecretRedactor"/>, cut to 500 characters; hashes and signatures never leave.
/// Every <c>trust.*</c> record is hidden (DEC-047, fail closed) and the visible records carry their own number <c>n</c> (1-based position among the visible records of the whole ledger), never the ledger <c>seq</c>, so neither the records nor the gaps between them reveal duress state. One verification at a time: a concurrent request answers 429 <c>busy</c>.
/// Refusals are audited as <c>audit_view.denied</c>, a failed read or unverified chain best effort as <c>audit_view.unavailable</c> (reason code only); a good read writes nothing.
/// </summary>
public static partial class AuditViewEndpoints
{
    internal const int DefaultLimit = 50;
    internal const int MaxLimit = 200;
    internal const int MaxText = 500;

    private static readonly SemaphoreSlim SingleFlight = new(1, 1);

    internal sealed record AuditQuery(DateTimeOffset? From, DateTimeOffset? To, string? ActionPrefix, long? BeforeN, int Limit);

    internal sealed record AuditEntry(
        [property: JsonPropertyName("n")] long N,
        [property: JsonPropertyName("at")] string At,
        [property: JsonPropertyName("actor")] string Actor,
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("outcome")] string Outcome,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("detail")] string Detail);

    internal sealed record AuditPage(IReadOnlyList<AuditEntry> Entries, long? NextBeforeN);

    // The cursor stays present as null at the end of the list (the global options omit nulls).
    private sealed record AuditResponse(
        [property: JsonPropertyName("ledger_verified")] bool LedgerVerified,
        [property: JsonPropertyName("broken_at_line")] long? BrokenAtLine,
        [property: JsonPropertyName("entries")] IReadOnlyList<AuditEntry> Entries,
        [property: JsonPropertyName("next_before_n")][property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? NextBeforeN);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/audit", (HttpRequest request, AssistantService assistant, AuditLedger audit, SecretRedactor redactor) =>
        {
            if (OwnerRouteKit.Authorize(request, assistant, audit, "audit_view.denied", "GET /audit", false, out _) is { } refused)
            {
                return refused;
            }

            if (!TryParse(request.Query, out var query, out var field))
            {
                return Results.Json(new { error = "invalid_query", field, message = $"Parametro non valido: {field}." }, statusCode: StatusCodes.Status400BadRequest);
            }

            if (!SingleFlight.Wait(0))
            {
                return OwnerRouteKit.Error(StatusCodes.Status429TooManyRequests, "busy", "Registro occupato: riprova tra un momento.");
            }

            try
            {
                var (result, records) = audit.ReadVerified();
                if (!result.Ok)
                {
                    AuditUnavailable(audit, "ledger_unverified");
                    return Results.Json(new AuditResponse(false, result.BrokenAtLine, [], null));
                }

                var page = Page(records, query!, redactor.Redact);
                return Results.Json(new AuditResponse(true, null, page.Entries, page.NextBeforeN));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
            {
                AuditUnavailable(audit, "store_error");
                return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
            }
            finally
            {
                SingleFlight.Release();
            }
        });
    }

    /// <summary>
    /// Pure filter and page: newest first, at most <see cref="AuditQuery.Limit"/> entries; the cursor is the last returned <c>n</c> when more remain.
    /// DEC-047: the whole <c>trust.*</c> namespace is hidden (a deny-list leaves duress derivable from twin rows, absent success records and gaps), and the
    /// number <c>n</c> counts only visible records from the start of the ledger (append-only, so stable), before any filter.
    /// </summary>
    internal static AuditPage Page(IReadOnlyList<AuditRecord> records, AuditQuery query, Func<string, string> redact)
    {
        var limit = Math.Clamp(query.Limit, 1, MaxLimit);
        if (query.ActionPrefix is { } asked && asked.StartsWith("trust", StringComparison.Ordinal))
        {
            return new AuditPage([], null);
        }

        var matching = records
            .Where(r => !r.Action.StartsWith("trust.", StringComparison.Ordinal))
            .OrderBy(r => r.Seq)
            .Select((r, i) => (Record: r, N: i + 1L))
            .Where(v => (query.BeforeN is not { } before || v.N < before)
                && (query.ActionPrefix is not { } prefix || v.Record.Action.StartsWith(prefix, StringComparison.Ordinal))
                && InWindow(v.Record.At, query.From, query.To))
            .OrderByDescending(v => v.N)
            .Take(limit + 1)
            .ToList();
        var entries = matching.Take(limit)
            .Select(v => new AuditEntry(v.N, v.Record.At, Cut(redact(v.Record.Actor)), Cut(redact(v.Record.Action)), v.Record.Outcome, Cut(redact(v.Record.Reason)), Cut(redact(v.Record.Detail))))
            .ToList();
        return new AuditPage(entries, matching.Count > limit ? entries[^1].N : null);
    }

    private static bool InWindow(string at, DateTimeOffset? from, DateTimeOffset? to) =>
        (from is null && to is null)
        || (DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) && (from is null || when >= from) && (to is null || when <= to));

    private static string Cut(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>Strict parse: each key at most once, only the documented shapes; <paramref name="field"/> names the first bad parameter.</summary>
    private static bool TryParse(IQueryCollection q, out AuditQuery? query, out string field)
    {
        query = null;
        DateTimeOffset? from = null, to = null;
        string? prefix = null;
        long? before = null, limit = null;
        string? fromText, toText, beforeText, limitText;
        if (!Single(q, "from", out fromText) || !Time(fromText, out from))
        {
            field = "from";
        }
        else if (!Single(q, "to", out toText) || !Time(toText, out to))
        {
            field = "to";
        }
        else if (from > to)
        {
            field = "from";
        }
        else if (!Single(q, "action_prefix", out prefix) || (prefix is not null && !PrefixPattern().IsMatch(prefix)))
        {
            field = "action_prefix";
        }
        else if (!Single(q, "before_n", out beforeText) || !Number(beforeText, long.MaxValue, out before))
        {
            field = "before_n";
        }
        else if (!Single(q, "limit", out limitText) || !Number(limitText, MaxLimit, out limit))
        {
            field = "limit";
        }
        else
        {
            field = string.Empty;
            query = new AuditQuery(from, to, prefix, before, (int)(limit ?? DefaultLimit));
        }

        return query is not null;
    }

    /// <summary>Absent or empty is fine (null); a repeated key is not.</summary>
    private static bool Single(IQueryCollection q, string key, out string? text)
    {
        text = null;
        if (!q.TryGetValue(key, out var values) || values.Count == 0)
        {
            return true;
        }

        text = values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;
        return values.Count == 1;
    }

    /// <summary>The zone is required: a bare local time would be read in the server's zone.</summary>
    private static bool Time(string? text, out DateTimeOffset? value)
    {
        value = null;
        if (text is null)
        {
            return true;
        }

        var ok = ZonePattern().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed);
        value = ok ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture) : null;
        return ok;
    }

    private static bool Number(string? text, long max, out long? value)
    {
        value = null;
        if (text is null)
        {
            return true;
        }

        var ok = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed >= 1 && parsed <= max;
        value = ok ? parsed : null;
        return ok;
    }

    [GeneratedRegex(@"^[a-z0-9_.]{1,64}\z")]
    private static partial Regex PrefixPattern();

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})\z")]
    private static partial Regex ZonePattern();

    /// <summary>Best effort, reason code only: a failed audit write must not turn the 503 (or the unverified answer) into a 500.</summary>
    private static void AuditUnavailable(AuditLedger audit, string reasonCode)
    {
        try
        {
            audit.Write(actor: "api", action: "audit_view.unavailable", outcome: "error", reason: reasonCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort by design.
        }
    }
}
