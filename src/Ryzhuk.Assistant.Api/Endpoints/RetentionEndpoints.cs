using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Retention centre (TASK-031): GET and PUT <c>/retention</c>, POST <c>/retention/{category}/purge</c>. Same owner-authenticated
/// group as <c>/config</c>. A change and a real purge are Control Plane operations of the existing capability
/// <c>config_change</c> (never off by default, owner always allowed, a self-initiated change needs an approval, like the
/// snapshot rollback): a configuration that deletes more than the current one, and every real purge, is destructive for the
/// gate (automatic snapshot, approval per policy). A dry run only counts and changes nothing. The audit ledger, policy
/// versions, approvals and decisions are not categories: asking to purge one is refused.
/// <para>
/// An update approval is bound (strict hash, <see cref="RetentionCenter.UpdateResourceType"/>) to the configuration it was planned
/// against: if the configuration changed meanwhile the approval fails as stale. When the gate allows an operation but the centre
/// still refuses it inside the action (emergency stop engaged, invalid input), the centre writes a separate <c>retention.refused</c>
/// ledger line, so a refusal after an "allow" is never silent.
/// </para>
/// </summary>
public static class RetentionEndpoints
{
    private const string Root = "/retention";

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root, (RetentionCenter center) => Results.Ok(center.Describe()));

        group.MapPut(Root, async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate, RetentionCenter center) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            JsonElement body;
            try
            {
                body = await request.ReadFromJsonAsync<JsonElement>(RyzhukJson.Options);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, RetentionErrors.Invalid, "body");
            }

            if (!RetentionPatch.TryParse(body, out var patch, out var invalidField))
            {
                return Error(StatusCodes.Status400BadRequest, RetentionErrors.Invalid, invalidField);
            }

            var plan = center.PlanUpdate(patch);
            if (plan.Next is not { } next)
            {
                return Error(StatusCodes.Status400BadRequest, RetentionErrors.Invalid, plan.InvalidField);
            }

            if (plan.MoreAggressive && center.IsEmergency)
            {
                return Error(StatusCodes.Status409Conflict, RetentionErrors.Emergency, null);
            }

            RetentionUpdateResult? outcome = null;
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "config_change",
                RiskClass = plan.MoreAggressive ? RiskClass.G3ControlledChange : RiskClass.G1SafeOptimization,
                Destructive = plan.MoreAggressive,
                ActionName = RetentionCenter.UpdateActionKind,
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = RetentionCenter.UpdateResourceRef,
                ResourceHash = plan.BasedOn,
                PendingActionKind = RetentionCenter.UpdateActionKind,
                PayloadJson = JsonSerializer.Serialize(next, RyzhukJson.Options),
            }, () =>
            {
                outcome = center.Update(next);
                return Task.FromResult<object?>(new { changed_ids = outcome.ChangedIds });
            });

            return outcome is { ErrorCode: { } code } failed
                ? Error(StatusFor(code), code, failed.Field)
                : ApiHelpers.ToHttpResult(result);
        });

        group.MapPost(Root + "/{category}/purge", async (string category, HttpRequest request, AssistantService assistant, ControlPlaneGate gate, RetentionCenter center) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            PurgeBody? body;
            try
            {
                body = await request.ReadFromJsonAsync<PurgeBody>(RyzhukJson.Options);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, RetentionErrors.Invalid, "body");
            }

            var dryRun = body?.DryRun ?? true;
            if (center.CheckPurge(category, dryRun) is { } refused)
            {
                // The category is a route value; it is never echoed back.
                return Error(StatusFor(refused), refused, null);
            }

            if (body?.OlderThan is null || !center.TryParseCutoff(body.OlderThan, out var olderThan))
            {
                return Error(StatusCodes.Status400BadRequest, RetentionErrors.Invalid, "older_than");
            }

            if (dryRun)
            {
                return Purged(center.Purge(category, olderThan, dryRun: true));
            }

            RetentionPurgeResult? outcome = null;
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "config_change",
                RiskClass = RiskClass.G3ControlledChange,
                Destructive = true,
                ActionName = RetentionCenter.PurgeActionKind,
                CorrelationId = ApiHelpers.CorrelationId(request),
                ResourceRef = $"retention:{category}",
                PendingActionKind = RetentionCenter.PurgeActionKind,
                PayloadJson = JsonSerializer.Serialize(new RetentionCenter.PurgePayload(category, olderThan), RyzhukJson.Options),
            }, () =>
            {
                outcome = center.Purge(category, olderThan, dryRun: false);
                return Task.FromResult<object?>(Shape(outcome));
            });

            return outcome is { ErrorCode: { } code } failed
                ? Error(StatusFor(code), code, failed.Field)
                : ApiHelpers.ToHttpResult(result);
        });
    }

    private sealed record PurgeBody(string? OlderThan, bool? DryRun);

    private static IResult Purged(RetentionPurgeResult result) => Results.Ok(Shape(result));

    private static object Shape(RetentionPurgeResult result) => new
    {
        category = result.Category,
        older_than = result.OlderThan.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        dry_run = result.DryRun,
        matched_count = result.MatchedCount,
        deleted_count = result.DeletedCount,
        skipped_count = result.SkippedCount,
    };

    private static int StatusFor(string code) => code switch
    {
        RetentionErrors.CategoryUnknown => StatusCodes.Status404NotFound,
        RetentionErrors.CategoryProtected => StatusCodes.Status403Forbidden,
        RetentionErrors.Emergency => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };

    private static IResult Error(int status, string code, string? field) =>
        Results.Json(new { error = code, field }, statusCode: status);
}
