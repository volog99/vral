using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Owner-approved Claude Code tasks (TASK-003c spec §6): <c>/coding-tasks</c> under <c>/v1/assistant</c>. This layer only
/// translates HTTP to <see cref="CodingTaskService"/>: it never runs an agent, applies a patch or approves anything. The
/// run and promotion approvals are resolved through the existing <c>/approvals/{id}/approve|deny</c> routes.
/// <para>
/// Every mutating route checks the action origin FIRST (same helper and rule as <see cref="ApprovalsEndpoints"/>): anything
/// but <c>owner_command</c> is a 403 before the body is read or the id is looked up. Error codes become HTTP outcomes in one
/// place, <see cref="CodingTaskHttpErrors"/>.
/// </para>
/// </summary>
public static class CodingTasksEndpoints
{
    private const string Root = "/coding-tasks";
    private const string DatasetInvalidQuery = "dataset_invalid_query";
    private const string DatasetAuditUnavailable = "dataset_audit_unavailable";
    private const int ListLimit = 50;
    private const int MaxBodyBytes = 512 * 1024;
    private const int MaxMergeBodyBytes = 4 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost(Root, async (HttpRequest request, AssistantService assistant, CodingTaskService service, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out var origin) is { } rejected)
            {
                return rejected;
            }

            var parsed = await ReadSubmitBodyAsync(request, ct);
            if (parsed.ErrorCode is not null)
            {
                return CodingTaskHttpErrors.ToResult(parsed.ErrorCode);
            }

            var submitted = service.Submit(
                parsed.Prompt, parsed.AllowBuildTest, $"owner ({origin.Channel})", parsed.AllowedPaths, parsed.ForbiddenPaths, parsed.RequiredChecks, parsed.WorkOrderId);
            return submitted.Task is { } task
                ? Results.Json(new { task = CodingTaskDtos.Detail(task), approval_id = submitted.Approval?.Id }, statusCode: StatusCodes.Status202Accepted)
                : CodingTaskHttpErrors.ToResult(submitted.ErrorCode);
        });

        group.MapGet(Root, (ICodingTaskStore store) =>
            Results.Ok(store.List(ListLimit).Select(CodingTaskDtos.Summary).ToList()));

        // TASK-029: JSONL export of the owner-decided tasks. A literal route (two segments) never reaches /{id}. Read-only, so it
        // stays available during an emergency stop; owner_command only, because the body carries the owner's prompts.
        group.MapGet(Root + "/dataset/export", async (HttpContext http, HttpRequest request, AssistantService assistant, CodingTaskDatasetExporter exporter, TimeProvider time, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (!CodingTaskDatasetQuery.TryParse(request.Query["label"], request.Query["since"], request.Query["until"], request.Query["limit"], out var query))
            {
                return Results.Json(
                    new { error = "bad_request", code = DatasetInvalidQuery, message = "Parametri non validi: label (approved|rejected), since/until (ISO-8601, since < until), limit (1-10000)." },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            // The headers are set only once the audit record of the start is written: without the ledger nothing is streamed.
            var response = http.Response;
            try
            {
                await exporter.WriteAsync(
                    () =>
                    {
                        response.ContentType = "application/x-ndjson; charset=utf-8";
                        response.Headers.ContentDisposition = $"attachment; filename=\"coding-tasks-dataset-{time.GetUtcNow():yyyyMMdd'T'HHmmss'Z'}.jsonl\"";
                        response.Headers.XContentTypeOptions = "nosniff";
                        response.Headers.CacheControl = "no-store";
                        return response.Body;
                    },
                    query,
                    ct);
            }
            catch (CodingTaskDatasetAuditUnavailableException)
            {
                return Results.Json(
                    new { error = "service_unavailable", code = DatasetAuditUnavailable, message = "Registro di audit non disponibile: nessun dato esportato." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Empty;
        });

        group.MapGet(Root + "/{id}", (string id, ICodingTaskStore store) =>
            Find(id, store) is { } task
                ? Results.Ok(new { task = CodingTaskDtos.Detail(task) })
                : CodingTaskHttpErrors.ToResult("task_not_found"));

        // The patch is untrusted agent output: served as inert plain text, re-hashed against the recorded SHA-256 first.
        group.MapGet(Root + "/{id}/patch", (string id, ICodingTaskStore store, CodingTaskPaths paths) =>
        {
            if (Find(id, store) is not { } task)
            {
                return CodingTaskHttpErrors.ToResult("task_not_found");
            }

            var patch = CodingTaskPatchReader.Read(task, paths);
            if (patch.Bytes is null)
            {
                return CodingTaskHttpErrors.ToResult(patch.ErrorCode);
            }

            return Results.Bytes(patch.Bytes, "text/plain; charset=utf-8");
        });

        group.MapPost(Root + "/{id}/cancel", (string id, HttpRequest request, AssistantService assistant, CodingTaskService service, ICodingTaskStore store) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (Find(id, store) is null)
            {
                return CodingTaskHttpErrors.ToResult("task_not_found");
            }

            return service.Cancel(id)
                ? Results.Ok(new { task = Current(id, store) })
                : CodingTaskHttpErrors.ToResult(CodingTaskHttpErrors.NotCancellable);
        });

        group.MapPost(Root + "/{id}/promote", (string id, HttpRequest request, AssistantService assistant, CodingTaskService service) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (!CodingTaskIds.IsValid(id))
            {
                return CodingTaskHttpErrors.ToResult("task_not_found");
            }

            var promotion = service.RequestPromotion(id);
            return promotion.Task is { } task && promotion.ErrorCode is null
                ? Results.Json(
                    new { task = CodingTaskDtos.Detail(task), approval_id = task.PromotionApprovalId },
                    statusCode: StatusCodes.Status202Accepted)
                : CodingTaskHttpErrors.ToResult(promotion.ErrorCode);
        });

        // TASK-011b: a local merge of the adopted branch into an owner-chosen branch. This only computes the merge and creates the
        // SEPARATE merge approval; the ref moves only when the owner approves it through /approvals/{id}/approve.
        group.MapPost(Root + "/{id}/merge", async (string id, HttpRequest request, AssistantService assistant, CodingTaskService service, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (!CodingTaskIds.IsValid(id))
            {
                return CodingTaskHttpErrors.ToResult("task_not_found");
            }

            var body = await ReadMergeBodyAsync(request, ct);
            if (body.ErrorCode is not null)
            {
                return CodingTaskHttpErrors.ToResult(body.ErrorCode);
            }

            var merge = await service.RequestMergeAsync(id, body.TargetBranch, ct);
            return merge.Task is { } task && merge.ErrorCode is null
                ? Results.Json(
                    new { task = CodingTaskDtos.Detail(task), approval_id = task.Merge?.ApprovalId },
                    statusCode: StatusCodes.Status202Accepted)
                : CodingTaskHttpErrors.ToResult(merge.ErrorCode);
        });

        group.MapPost(Root + "/{id}/discard", (string id, HttpRequest request, AssistantService assistant, CodingTaskService service, ICodingTaskStore store) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (Find(id, store) is null)
            {
                return CodingTaskHttpErrors.ToResult("task_not_found");
            }

            return service.Discard(id)
                ? Results.Ok(new { task = Current(id, store) })
                : CodingTaskHttpErrors.ToResult("not_quarantined");
        });
    }

    /// <summary>
    /// Null when the caller is the owner (<c>owner_command</c>); otherwise the 400 (missing/invalid origin headers) or 403
    /// (any other origin) response. Same rule and helper as the approve/deny routes.
    /// </summary>
    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant, out ActionOrigin origin)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out origin, out var error))
        {
            return error!;
        }

        return origin.Type == ActionOriginType.OwnerCommand
            ? null
            : Results.Json(
                new { error = "forbidden", message = "solo il proprietario puo' gestire i compiti di programmazione (owner_command)" },
                statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>A malformed id never reaches the store or the file system: it is simply an unknown task.</summary>
    private static CodingTaskRecord? Find(string id, ICodingTaskStore store) =>
        CodingTaskIds.IsValid(id) ? store.Get(id) : null;

    private static CodingTaskDetailDto? Current(string id, ICodingTaskStore store) =>
        store.Get(id) is { } task ? CodingTaskDtos.Detail(task) : null;

    private readonly record struct MergeBody(string? TargetBranch, string? ErrorCode);

    /// <summary>
    /// Strict, bounded parse of <c>{ "target_branch": string }</c>. A missing, null or wrongly typed branch is
    /// <c>merge_target_invalid</c> (the name itself is vetted by the service and never echoed); anything that is not a JSON object is
    /// <c>invalid_json</c>.
    /// </summary>
    private static async Task<MergeBody> ReadMergeBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is > MaxMergeBodyBytes)
        {
            return new MergeBody(null, CodingTaskHttpErrors.PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxMergeBodyBytes)
            {
                return new MergeBody(null, CodingTaskHttpErrors.PayloadTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new MergeBody(null, CodingTaskHttpErrors.InvalidJson);
            }

            if (!document.RootElement.TryGetProperty("target_branch", out var element) || element.ValueKind != JsonValueKind.String)
            {
                return new MergeBody(null, "merge_target_invalid");
            }

            try
            {
                return new MergeBody(element.GetString(), null);
            }
            catch (InvalidOperationException)
            {
                // A lone surrogate escape cannot be decoded to text.
                return new MergeBody(null, "merge_target_invalid");
            }
        }
        catch (JsonException)
        {
            return new MergeBody(null, CodingTaskHttpErrors.InvalidJson);
        }
    }

    private readonly record struct SubmitBody(
        string Prompt,
        bool AllowBuildTest,
        string? ErrorCode,
        IReadOnlyList<string>? AllowedPaths = null,
        IReadOnlyList<string>? ForbiddenPaths = null,
        IReadOnlyList<string>? RequiredChecks = null,
        string? WorkOrderId = null);

    /// <summary>
    /// Strict, bounded parse of <c>{ "prompt": string, "allow_build_test": bool, "allowed_paths": string[], "forbidden_paths": string[],
    /// "required_checks": string[], "work_order_id": string }</c> (the last four optional, TASK-008/TASK-009/TASK-012). A missing prompt is passed on as empty so the
    /// service's validator answers (one source of truth for prompt rules); a wrongly typed field is <c>invalid_json</c>. The lists
    /// are only read here, the service validates them (<c>paths_invalid</c>, <c>required_checks_invalid</c>, <c>check_*</c>,
    /// <c>work_order_id_invalid</c> for the id), so
    /// the grammar lives in one place.
    /// </summary>
    /// <summary>Absent or null = not set (null list). Anything but an array of strings is <c>invalid_json</c>; an undecodable string is <paramref name="undecodableCode"/>.</summary>
    private static bool TryReadStringList(JsonElement root, string name, string undecodableCode, out IReadOnlyList<string>? paths, out string? errorCode)
    {
        paths = null;
        errorCode = null;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            errorCode = CodingTaskHttpErrors.InvalidJson;
            return false;
        }

        var list = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                errorCode = CodingTaskHttpErrors.InvalidJson;
                return false;
            }

            try
            {
                list.Add(item.GetString() ?? "");
            }
            catch (InvalidOperationException)
            {
                // A lone surrogate escape cannot be decoded to text.
                errorCode = undecodableCode;
                return false;
            }
        }

        paths = list;
        return true;
    }

    private static async Task<SubmitBody> ReadSubmitBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is > MaxBodyBytes)
        {
            return new SubmitBody("", false, CodingTaskHttpErrors.PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return new SubmitBody("", false, CodingTaskHttpErrors.PayloadTooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SubmitBody("", false, CodingTaskHttpErrors.InvalidJson);
            }

            var prompt = "";
            if (root.TryGetProperty("prompt", out var promptElement) && promptElement.ValueKind != JsonValueKind.Null)
            {
                if (promptElement.ValueKind != JsonValueKind.String)
                {
                    return new SubmitBody("", false, CodingTaskHttpErrors.InvalidJson);
                }

                try
                {
                    prompt = promptElement.GetString() ?? "";
                }
                catch (InvalidOperationException)
                {
                    // A lone surrogate escape cannot be decoded to text.
                    return new SubmitBody("", false, "prompt_invalid_text");
                }
            }

            var allowBuildTest = false;
            if (root.TryGetProperty("allow_build_test", out var allowElement) && allowElement.ValueKind != JsonValueKind.Null)
            {
                if (allowElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return new SubmitBody("", false, CodingTaskHttpErrors.InvalidJson);
                }

                allowBuildTest = allowElement.GetBoolean();
            }

            if (!TryReadStringList(root, "allowed_paths", "paths_invalid", out var allowedPaths, out var listError)
                || !TryReadStringList(root, "forbidden_paths", "paths_invalid", out var forbiddenPaths, out listError)
                || !TryReadStringList(root, "required_checks", "required_checks_invalid", out var requiredChecks, out listError))
            {
                return new SubmitBody("", false, listError);
            }

            string? workOrderId = null;
            if (root.TryGetProperty("work_order_id", out var workOrderElement) && workOrderElement.ValueKind != JsonValueKind.Null)
            {
                if (workOrderElement.ValueKind != JsonValueKind.String)
                {
                    return new SubmitBody("", false, CodingTaskHttpErrors.InvalidJson);
                }

                try
                {
                    workOrderId = workOrderElement.GetString();
                }
                catch (InvalidOperationException)
                {
                    // A lone surrogate escape cannot be decoded to text.
                    return new SubmitBody("", false, "work_order_id_invalid");
                }
            }

            return new SubmitBody(prompt, allowBuildTest, null, allowedPaths, forbiddenPaths, requiredChecks, workOrderId);
        }
        catch (JsonException)
        {
            return new SubmitBody("", false, CodingTaskHttpErrors.InvalidJson);
        }
    }
}
