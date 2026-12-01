using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// MEMLOCAL1B1: the owner's memories. <c>GET /memories</c> lists one page (filters <c>area</c>, <c>kind</c>, <c>state</c>, keyset
/// <c>cursor</c>) and <c>GET /memories/status</c> counts them by state. Both sit behind the owner bearer middleware, refuse every
/// origin but <c>owner_command</c> in <see cref="MemoryService"/> (403, audited, nothing changes) and are always local: no model,
/// no embedder, no network, so they answer 200 with Ryzhuk OS down. Not <c>/memory</c>: that is the shared memory of Ryzhuk OS.
/// </summary>
internal static class MemoriesEndpoints
{
    private const string ConfirmHeader = "X-Confirm-Id";

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/memories", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            // Owner only: a non-owner origin is refused and audited whatever the query holds, so a deny never depends on the input.
            if (!MemoryQueryParser.TryParse(request.Query, out var query, out var invalid))
            {
                return ChatTurnOrigin.IsOwner(origin)
                    ? Results.Json(new { error = "validation_error", message = invalid }, statusCode: StatusCodes.Status422UnprocessableEntity)
                    : ToHttp(memory.ListRecords(new MemoryQuery(null, null, MemoryStates.Active, 1, null), origin, ApiHelpers.CorrelationId(request)).Outcome, null);
            }

            var result = memory.ListRecords(query, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { items = result.Items, next_cursor = result.NextCursor }) : ToHttp(result.Outcome, result.Message);
        });

        // Registered before the /memories/{id} routes below: a literal segment wins over the parameter anyway, but the order documents it.
        group.MapGet("/memories/status", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.Status(origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Status) : ToHttp(result.Outcome, result.Message);
        });

        // MEMLOCAL1C1: text search. The parameters are handed to the service raw (a repeated or unparseable one becomes an invalid value), so
        // the owner check there runs first and a non-owner gets the same 403 whatever the query holds.
        group.MapGet("/memories/search", async (HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var q = SearchParam(request.Query, "q", out var qRepeated);
            var mode = SearchParam(request.Query, "mode", out var modeRepeated);
            var rawLimit = SearchParam(request.Query, "limit", out var limitRepeated);
            int? limit = null;
            if (limitRepeated)
            {
                limit = -1;
            }
            else if (rawLimit is not null)
            {
                limit = int.TryParse(rawLimit, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
            }

            var result = await memory.SearchRecordsAsync(qRepeated ? null : q, modeRepeated ? "?" : mode, limit, origin, ApiHelpers.CorrelationId(request), ct);
            return result.Outcome == MemoryOutcome.Ok
                ? Results.Ok(new { items = result.Hits!.Select(h => new { record = h.Record, rank = h.Rank }), mode = result.Mode, embedder = result.Embedder, fell_back = result.FellBack })
                : ToHttp(result.Outcome, result.Message);
        });

        // MEMLOCAL1C2: the dots of the galaxy (active memories only, capped). No parameters; always local.
        group.MapGet("/memories/galaxy", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.Galaxy(origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { areas = result.Areas, nodes = result.Nodes, truncated = result.Truncated }) : ToHttp(result.Outcome, result.Message);
        });

        // MEMARCH1D: the archived memories. Registered before the /memories/{id} routes (a literal segment wins anyway); owner only, always local.
        group.MapGet("/memories/archive", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            // Owner only: a non-owner is refused and audited whatever the query holds, like GET /memories.
            if (!MemoryQueryParser.TryParseArchive(request.Query, out var query, out var invalid))
            {
                return ChatTurnOrigin.IsOwner(origin)
                    ? Results.Json(new { error = "validation_error", message = invalid }, statusCode: StatusCodes.Status422UnprocessableEntity)
                    : ToHttp(memory.ListArchived(new MemoryArchiveQuery(1, null), origin, ApiHelpers.CorrelationId(request)).Outcome, null);
            }

            var result = memory.ListArchived(query, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { items = result.Items, next_cursor = result.NextCursor }) : ToHttp(result.Outcome, result.Message);
        });

        // MEMARCH1D (D6): forget = archive. The header X-Confirm-Id must repeat the id exactly once. There is no body: one is never read,
        // but a declared one above the owner-route cap is refused (after the owner check, so a non-owner still gets 403).
        group.MapPost("/memories/{id}/archive", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            if (ChatTurnOrigin.IsOwner(origin) && request.ContentLength > OwnerJsonBody.MaxBodyBytes)
            {
                return OwnerJsonBody.TooLarge();
            }

            var confirm = request.Headers[ConfirmHeader].Select(v => v ?? "").ToList();
            var result = memory.ArchiveConfirmed(id, confirm, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok
                ? Results.Ok(new { id = result.Item!.Id, state = MemoryStates.Archived, snapshot_id = result.SnapshotId })
                : ToHttp(result.Outcome, result.Message);
        });

        // MEMARCH1D: the way back from the archive: the state it had before (active when unknown). No body is read.
        group.MapPost("/memories/{id}/restore", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.RestoreArchived(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(MemoryRecordView.From(result.Item!)) : ToHttp(result.Outcome, result.Message);
        });

        // MEMLOCAL1B2: the card and the previous values of one not-archived memory. Template is `{id}` only; the id check lives in the service.
        group.MapGet("/memories/{id}", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.GetRecord(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Record) : ToHttp(result.Outcome, result.Message);
        });

        group.MapGet("/memories/{id}/versions", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.Versions(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { entries = result.Entries }) : ToHttp(result.Outcome, result.Message);
        });
    }

    // An empty value counts as absent (the optional-field rule); a repeated parameter is reported so the service can refuse it as invalid.
    private static string? SearchParam(IQueryCollection query, string name, out bool repeated)
    {
        repeated = false;
        if (!query.TryGetValue(name, out var values))
        {
            return null;
        }

        repeated = values.Count > 1;
        return values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;
    }

    // A read has no 503: anything but Ok, Denied, NotFound or Invalid cannot happen and is a server fault (500), never a model outage.
    private static IResult ToHttp(MemoryOutcome outcome, string? message) => outcome switch
    {
        MemoryOutcome.Denied => Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden),
        MemoryOutcome.NotFound => Results.Json(new { error = "not_found", message }, statusCode: StatusCodes.Status404NotFound),
        MemoryOutcome.Invalid => Results.Json(new { error = "validation_error", message }, statusCode: StatusCodes.Status422UnprocessableEntity),
        MemoryOutcome.AuditUnavailable => Results.Json(new { error = "audit_unavailable", message }, statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Results.Json(new { error = "server_error" }, statusCode: StatusCodes.Status500InternalServerError),
    };
}
