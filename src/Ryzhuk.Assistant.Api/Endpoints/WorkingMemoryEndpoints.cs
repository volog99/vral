using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-043a: the owner's working memory (decisions, session summaries with a resume point, classed preferences).
/// <c>GET /working-memory?kind=</c> lists, <c>POST /working-memory</c> adds a decision or a preference,
/// <c>PATCH /working-memory/{id}</c> corrects an item (this is how an ipotesi becomes a preferenza or a regola),
/// <c>POST /working-memory/{id}/promote</c> (SEC1-S5) is how an item of untrusted origin becomes a preferenza or regola,
/// <c>GET /working-memory/{id}/history</c> and <c>POST /working-memory/{id}/invalidate</c> (MEMTEMP1B) show the past and mark an item no longer true,
/// <c>DELETE /working-memory/{id}</c> deletes it (MEMFORGET1A: a delete or a change first keeps a restorable snapshot, listed by
/// <c>GET /working-memory/snapshots</c> and put back by <c>POST /working-memory/snapshots/{snapshotId}/restore</c>), <c>POST /working-memory/summaries</c> summarizes a conversation and
/// <c>GET /working-memory/search?q=&amp;limit=</c> (TASK-043b) ranks the items by semantic similarity (Ollama embeddings, deterministic fallback).
/// <c>GET /working-memory/usage?limit=</c> (FEATM3A) lists which items really entered the prompt block (ids and times, owner only; a bad limit is 400).
/// All of them sit behind the owner bearer middleware, parse the action origin and refuse every origin but
/// <c>owner_command</c> in <see cref="MemoryService"/> (403, audited, nothing changes).
/// The prefix is not <c>/memory</c>: that namespace is the shared memory of Ryzhuk OS (T-018b3a, see <see cref="MemoryEndpoints"/>).
/// </summary>
public static class WorkingMemoryEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/working-memory", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.List(request.Query["kind"].FirstOrDefault(), origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { items = result.Items }) : ToHttp(result);
        });

        // Registered before /working-memory/{id}: a literal segment wins over the parameter anyway, but the order documents it.
        group.MapGet("/working-memory/search", async (HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            int? limit = null;
            if (request.Query["limit"].FirstOrDefault() is { Length: > 0 } rawLimit)
            {
                if (!int.TryParse(rawLimit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    return ApiHelpers.ValidationError("limit deve essere un numero intero");
                }

                limit = parsed;
            }

            var result = await memory.SearchAsync(request.Query["q"].FirstOrDefault(), limit, origin, ApiHelpers.CorrelationId(request), ct);
            return result.Outcome == MemoryOutcome.Ok
                ? Results.Ok(new { items = result.Hits, embedder = result.Embedder, fellBack = result.FellBack })
                : ToHttp(result.Outcome, result.Message);
        });

        // FEATM3A: which items really entered the prompt (ids and times, never text) and how many active ones were not used for 90 days.
        group.MapGet("/working-memory/usage", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            int? limit = null;
            if (request.Query["limit"].FirstOrDefault() is { Length: > 0 } rawLimit)
            {
                if (!int.TryParse(rawLimit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    return Results.Json(new { error = "validation_error", message = "limit deve essere un numero intero" }, statusCode: StatusCodes.Status400BadRequest);
                }

                limit = parsed;
            }

            var result = memory.Usage(limit, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome switch
            {
                MemoryOutcome.Ok => Results.Ok(new { items = result.Entries, never_used_90d = result.NeverUsed90Days }),
                MemoryOutcome.Invalid => Results.Json(new { error = "validation_error", message = result.Message }, statusCode: StatusCodes.Status400BadRequest),
                _ => ToHttp(result.Outcome, result.Message),
            };
        });

        // FEATM3B: the monthly "at rest" proposal, read only: unpinned items unused for 90 days or more. Nothing is archived here; the owner uses the listed route.
        group.MapGet("/memory/rest-proposal", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            // A dictionary (not an anonymous object) keeps last_used_at in the JSON as null for an item never used.
            var result = memory.RestProposal(origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok
                ? Results.Ok(new { items = result.Items!.Select(i => new Dictionary<string, string?> { ["id"] = i.Id, ["text"] = i.Text, ["last_used_at"] = i.LastUsedAt, ["archive_route"] = i.ArchiveRoute }) })
                : ToHttp(result.Outcome, result.Message);
        });

        group.MapPost("/working-memory", async (HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            var (origin, body, rejected) = await ReadAsync<MemoryCreateRequest>(request, assistant, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            var result = memory.Create(body, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Json(result.Item, statusCode: StatusCodes.Status201Created) : ToHttp(result);
        });

        group.MapPatch("/working-memory/{id}", async (string id, HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            var (origin, body, rejected) = await ReadAsync<MemoryPatchRequest>(request, assistant, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            var result = memory.Update(id, body, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Item) : ToHttp(result);
        });

        // SEC1-S5 (C4): the only way an item of untrusted origin becomes a preferenza or regola; owner origin only, audited (id and class).
        group.MapPost("/working-memory/{id}/promote", async (string id, HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            var (origin, body, rejected) = await ReadAsync<MemoryPromoteRequest>(request, assistant, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            var result = memory.Promote(id, body?.PreferenceClass ?? "", origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Item) : ToHttp(result);
        });

        // MEMTEMP1B: the previous values of one item, oldest first (readable after an invalidation too); owner origin only.
        group.MapGet("/working-memory/{id}/history", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.History(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { entries = result.Entries }) : ToHttp(result.Outcome, result.Message);
        });

        // MEMTEMP1B: "non più vero": the item leaves lists, prompt and search but keeps its history. No body is read.
        group.MapPost("/working-memory/{id}/invalidate", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.Invalidate(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Item) : ToHttp(result);
        });

        group.MapDelete("/working-memory/{id}", (string id, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            // MEMARCH1A2 (D6): compatible facade that archives (nothing is deleted); the body says so.
            var result = memory.Archive(id, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { id = result.Item!.Id, archived = true, snapshot_id = result.SnapshotId }) : ToHttp(result);
        });

        // MEMFORGET1A: the restorable copies kept before a delete, change or restore (owner only; never in lists, prompt or search).
        group.MapGet("/working-memory/snapshots", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.ListSnapshots(origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { snapshots = result.Snapshots }) : ToHttp(result.Outcome, result.Message);
        });

        // MEMFORGET1A: puts one snapshot back (item + history, identical) and consumes it. No body is read.
        group.MapPost("/working-memory/snapshots/{snapshotId}/restore", (string snapshotId, HttpRequest request, AssistantService assistant, MemoryService memory) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var result = memory.RestoreSnapshot(snapshotId, origin, ApiHelpers.CorrelationId(request));
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Item) : ToHttp(result);
        });

        group.MapPost("/working-memory/summaries", async (HttpRequest request, AssistantService assistant, MemoryService memory, CancellationToken ct) =>
        {
            var (origin, body, rejected) = await ReadAsync<SummaryRequest>(request, assistant, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            var result = await memory.SummarizeAsync(body?.ConversationId, origin, ApiHelpers.CorrelationId(request), ct);
            return result.Outcome == MemoryOutcome.Ok ? Results.Ok(result.Item) : ToHttp(result);
        });
    }

    private static async Task<(ActionOrigin Origin, T? Body, IResult? Rejected)> ReadAsync<T>(HttpRequest request, AssistantService assistant, CancellationToken ct)
        where T : class
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return (origin, null, error);
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return (origin, null, Results.Json(new { error = "payload_too_large", message = "Richiesta troppo lunga." }, statusCode: StatusCodes.Status413PayloadTooLarge));
        }

        try
        {
            var body = await request.ReadFromJsonAsync<T>(RyzhukJson.Options, ct);
            return body is null ? (origin, null, ApiHelpers.ValidationError("corpo JSON mancante")) : (origin, body, null);
        }
        catch (System.Text.Json.JsonException)
        {
            return (origin, null, ApiHelpers.ValidationError("corpo JSON non valido"));
        }
    }

    private static IResult ToHttp(MemoryResult result) => ToHttp(result.Outcome, result.Message);

    private static IResult ToHttp(MemoryOutcome outcome, string? message)
    {
        var (status, code) = outcome switch
        {
            MemoryOutcome.Denied => (StatusCodes.Status403Forbidden, "forbidden"),
            MemoryOutcome.NotFound => (StatusCodes.Status404NotFound, "not_found"),
            MemoryOutcome.Invalid => (StatusCodes.Status422UnprocessableEntity, "validation_error"),
            MemoryOutcome.AuditUnavailable => (StatusCodes.Status503ServiceUnavailable, "audit_unavailable"),
            _ => (StatusCodes.Status503ServiceUnavailable, "model_unavailable"),
        };
        return Results.Json(new { error = code, message }, statusCode: status);
    }

    private sealed record SummaryRequest(string? ConversationId);
}
