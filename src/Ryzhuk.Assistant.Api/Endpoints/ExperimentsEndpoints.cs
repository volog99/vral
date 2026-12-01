using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.SelfImprovement;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Self-improvement experiments (TASK-017) under <c>/v1/assistant/experiments</c>. Every route is owner-only: the origin is checked
/// FIRST and anything but <c>owner_command</c> is a 403. <c>POST /experiments</c> {coding_task_id} creates the experiment of a coding
/// task on the assistant's own repository (201), <c>POST /experiments/{id}/measure</c> starts the before/after measurement in the
/// background (202), <c>GET /experiments</c> (limit 1-200, default 50, newest first) and <c>GET /experiments/{id}</c> read them.
/// Refusals are fixed codes and never echo anything from the request. The verdict is information: nothing is promoted by it.
/// TASK-018: <c>POST /experiments/{id}/promote</c> {target_branch} (a measured, promotion-eligible experiment) and
/// <c>POST /experiments/{id}/rollback</c> (a promoted one) only compute the local merge / revert and, when it is clean, answer 202
/// with <c>approval_id</c> of the owner's approval; the refs move only when that approval is approved. A conflict is a 409 with
/// <c>conflict_paths</c> (relative names, at most 50) and no approval. Nothing is ever pushed.
/// </summary>
public static class ExperimentsEndpoints
{
    private const string Root = "/experiments";
    private const int DefaultLimit = 50;
    private const int MaxBodyBytes = 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost(Root, async (HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            var body = await ReadBodyAsync(request, "coding_task_id", ct);
            if (body.Error is not null)
            {
                return Error(body.Error);
            }

            return Guard(loggers, () =>
            {
                var created = service.Create(body.Value);
                return created.Experiment is { } experiment
                    ? Results.Json(new { experiment = Dto(experiment) }, statusCode: StatusCodes.Status201Created)
                    : Error(created.ErrorCode);
            });
        });

        group.MapPost(Root + "/{id}/measure", (string id, HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            return Guard(loggers, () =>
            {
                var started = service.StartMeasure(id);
                return started.Experiment is { } experiment
                    ? Results.Json(new { experiment = Dto(experiment) }, statusCode: StatusCodes.Status202Accepted)
                    : Error(started.ErrorCode);
            });
        });

        group.MapPost(Root + "/{id}/promote", async (string id, HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            var body = await ReadBodyAsync(request, "target_branch", ct);
            if (body.Error is not null)
            {
                return Error(body.Error);
            }

            // A missing or wrongly typed branch is a vetted-and-refused target, like the coding-task merge.
            return await GuardAsync(loggers, async () => Accepted(await service.RequestPromoteAsync(id, body.Value, ct)));
        });

        group.MapPost(Root + "/{id}/rollback", async (string id, HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            return await GuardAsync(loggers, async () => Accepted(await service.RequestRollbackAsync(id, ct)));
        });

        group.MapGet(Root, (HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            if (!TryReadLimit(request, out var limit))
            {
                return Results.Json(new { error = "invalid_parameter", parameter = "limit" }, statusCode: StatusCodes.Status400BadRequest);
            }

            return Guard(loggers, () => Results.Ok(new { experiments = service.List(limit).Select(Dto).ToList() }));
        });

        group.MapGet(Root + "/{id}", (string id, HttpRequest request, AssistantService assistant, ExperimentService service, ILoggerFactory loggers) =>
        {
            if (RequireOwner(request, assistant) is { } rejected)
            {
                return rejected;
            }

            return Guard(loggers, () =>
                service.Get(id) is { } experiment
                    ? Results.Ok(new { experiment = Dto(experiment) })
                    : Error(ExperimentErrors.NotFound));
        });
    }

    /// <summary>
    /// The wire shape. <c>measuring</c> tells that a measurement is running now (the internal marker is not an error code);
    /// <c>error_code</c> is the last failed attempt. The measurement carries ids, statuses and numbers only.
    /// </summary>
    private static object Dto(ExperimentRecord experiment)
    {
        var measuring = string.Equals(experiment.ErrorCode, ExperimentErrors.Measuring, StringComparison.Ordinal);
        return new
        {
            id = experiment.Id,
            coding_task_id = experiment.CodingTaskId,
            repository_id = experiment.RepositoryId,
            base_commit = experiment.BaseCommit,
            candidate_commit = experiment.CandidateCommit,
            status = ExperimentStatuses.ToWire(experiment.Status),
            created_at = experiment.CreatedAt,
            measured_at = experiment.MeasuredAt,
            measuring,
            error_code = measuring ? null : experiment.ErrorCode,
            measurement = experiment.Measurement,
            verdict = experiment.Verdict,
            // Where the numbers come from: the candidate's own tree, so they can be forged by it. Advisory only.
            benchmarks_trust = ExperimentVerdict.TrustCandidateTree,
            promotion_state = experiment.Promotion.State,
            promotion_approval_id = ExperimentPromotionStates.IsPending(experiment.Promotion.State) ? experiment.Promotion.ApprovalId : null,
            target_branch = experiment.Promotion.Target,
            promoted_commit = experiment.Promotion.PromotedCommit,
            rollback_commit = experiment.Promotion.RollbackCommit,
            promotion_error_code = experiment.Promotion.ErrorCode,
        };
    }

    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(
                new { error = "forbidden", message = "solo il proprietario puo' gestire gli esperimenti (owner_command)" },
                statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>A store failure is a 500 with a fixed code; the exception text can carry a path and goes to the local log only.</summary>
    private static IResult Guard(ILoggerFactory loggers, Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger("Ryzhuk.Assistant.Api.Experiments").LogError(ex, "The experiment store could not be used.");
            return Results.Json(new { error = "experiment_store_unavailable" }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> GuardAsync(ILoggerFactory loggers, Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger("Ryzhuk.Assistant.Api.Experiments").LogError(ex, "The experiment store could not be used.");
            return Results.Json(new { error = "experiment_store_unavailable" }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    /// <summary>202 with the experiment now awaiting the owner's approval and that approval's id; a refusal carries only its fixed code (and the conflicted file names).</summary>
    private static IResult Accepted(ExperimentPromotionResult result) =>
        result.Experiment is { } experiment && result.ErrorCode is null
            ? Results.Json(new { experiment = Dto(experiment), approval_id = result.ApprovalId }, statusCode: StatusCodes.Status202Accepted)
            : Error(result.ErrorCode, result.ConflictPaths);

    private static IResult Error(string? code, IReadOnlyList<string>? conflictPaths = null)
    {
        var status = code switch
        {
            ExperimentErrors.TaskNotFound or ExperimentErrors.NotFound => StatusCodes.Status404NotFound,
            ExperimentErrors.NotOwnRepository or ExperimentErrors.TaskNotReady or ExperimentErrors.Exists
                or ExperimentErrors.TransitionInvalid or ExperimentErrors.Busy or ExperimentErrors.NotEligible
                or ExperimentErrors.RollbackConflict or ExperimentErrors.RollbackFailed or ExperimentErrors.PromoteFailed
                or ExperimentErrors.PromoteUnrecorded or ExperimentErrors.RollbackUnrecorded
                or "merge_conflict" or "merge_target_checked_out" or "merge_source_moved"
                or "merge_driver_configured" or "merge_failed" => StatusCodes.Status409Conflict,
            "merge_target_invalid" => StatusCodes.Status400BadRequest,
            // The coding-task gate: the host cannot take work right now. The service only ever reports a code of this fixed set.
            { } gate when ExperimentErrors.GateCodes.Contains(gate) => StatusCodes.Status409Conflict,
            InvalidJson => StatusCodes.Status400BadRequest,
            PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
            _ => StatusCodes.Status500InternalServerError,
        };
        var known = status != StatusCodes.Status500InternalServerError;
        return conflictPaths is { Count: > 0 }
            ? Results.Json(new { error = code, conflict_paths = conflictPaths }, statusCode: status)
            : Results.Json(new { error = known ? code : "internal_error" }, statusCode: status);
    }

    private const string InvalidJson = "invalid_json";
    private const string PayloadTooLarge = "payload_too_large";

    private readonly record struct Body(string? Value, string? Error);

    /// <summary>
    /// Strict, bounded parse of <c>{ "&lt;property&gt;": string }</c> (<c>coding_task_id</c>, <c>target_branch</c>). A missing or wrongly
    /// typed value is simply no value (it is vetted by the service and never echoed); anything that is not a JSON object is
    /// <c>invalid_json</c>.
    /// </summary>
    private static async Task<Body> ReadBodyAsync(HttpRequest request, string property, CancellationToken ct)
    {
        if (request.ContentLength is > MaxBodyBytes)
        {
            return new Body(null, PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[256];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return new Body(null, PayloadTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Body(null, InvalidJson);
            }

            if (!document.RootElement.TryGetProperty(property, out var element) || element.ValueKind != JsonValueKind.String)
            {
                return new Body(null, null);
            }

            try
            {
                return new Body(element.GetString(), null);
            }
            catch (InvalidOperationException)
            {
                // A lone surrogate escape cannot be decoded to text.
                return new Body(null, null);
            }
        }
        catch (JsonException)
        {
            return new Body(null, InvalidJson);
        }
    }

    private static bool TryReadLimit(HttpRequest request, out int limit)
    {
        limit = DefaultLimit;
        if (!request.Query.TryGetValue("limit", out var values))
        {
            return true;
        }

        return values.Count == 1
            && values[0] is { Length: > 0 and <= 8 } text
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
            && limit is >= 1 and <= SqliteExperimentStore.MaxLimit;
    }
}
