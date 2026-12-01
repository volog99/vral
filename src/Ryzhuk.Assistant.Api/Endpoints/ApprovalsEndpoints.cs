using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Owner Inbox propria dell'assistente (T-016, requisito 6): GET /approvals,
/// POST /approvals/{id}/approve|deny. "Approva o nega solo owner_command" (incarico):
/// verificato qui, non nel motore di regole (approve/deny non sono un'azione della
/// matrice D8 ne' del Control Plane, sono un privilegio del proprietario in quanto tale).
/// </summary>
public static class ApprovalsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/approvals", (HttpRequest request, HttpResponse response, ApprovalsService approvals) =>
            ApiHelpers.TryParsePage(request, out var page, out var error)
                ? ApiHelpers.PagedOk(response, approvals.ListPendingPage(page))
                : error!);

        group.MapPost("/approvals/{id}/approve", async (string id, HttpRequest request, AssistantService assistant, ApprovalsService approvals, SnapshotService snapshots, IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (origin.Type != ActionOriginType.OwnerCommand)
            {
                return Results.Json(new { error = "forbidden", message = "solo il proprietario puo' approvare (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
            }

            string? currentHash = null;
            string? challengeId = null;
            // A-016: a chunked body has no Content-Length; skipping it would silently drop the hash the approver was shown.
            var body = await ApproveRouteGuard.ReadBodyAsync(request, ct);
            if (body.Refusal is { } badBody)
            {
                return badBody;
            }

            if (body.Root.ValueKind != JsonValueKind.Undefined)
            {
                if (body.Root.ValueKind != JsonValueKind.Object)
                {
                    return Results.Json(new { error = "validation_error", message = "il corpo deve essere un oggetto JSON" }, statusCode: StatusCodes.Status422UnprocessableEntity);
                }

                if (body.Root.TryGetProperty("current_hash", out var hashElement) && hashElement.ValueKind == JsonValueKind.String)
                {
                    currentHash = hashElement.GetString();
                }

                (challengeId, var badChallenge) = ApproveRouteGuard.ChallengeIdOf(body.Root);
                if (badChallenge is not null)
                {
                    return badChallenge;
                }
            }

            // TRUST10B2: the zone check runs on the stored kind and payload before anything executes; the approve then only applies to that payload (compare-and-swap).
            string? authorizedPayloadSha256 = null;
            if (approvals.GetContent(id) is { } content)
            {
                var text = TrustTransactionText.Build("approve " + content.ActionKind, id, content.PayloadJson);
                if (ApproveRouteGuard.Check(zones, stash, context, time, GateZoneMap.ForActionKind(content.ActionKind), text, challengeId) is { } refused)
                {
                    return refused;
                }

                authorizedPayloadSha256 = ContentHash.Sha256Hex(content.PayloadJson);
            }

            var outcome = await approvals.ApproveAsync(id, currentHash, async snapshotRequired =>
            {
                if (snapshotRequired)
                {
                    await snapshots.CreateAsync("pre:approval:" + id, automatic: true);
                }
            }, ct, authorizedPayloadSha256);

            return ToResult(outcome);
        });

        group.MapPost("/approvals/{id}/deny", (string id, HttpRequest request, AssistantService assistant, ApprovalsService approvals) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            if (origin.Type != ActionOriginType.OwnerCommand)
            {
                return Results.Json(new { error = "forbidden", message = "solo il proprietario puo' negare (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);
            }

            var outcome = approvals.Deny(id);
            return ToResult(outcome);
        });
    }

    private static IResult ToResult(ApprovalActionResult outcome) => outcome.Outcome switch
    {
        ApprovalActionOutcome.Approved => Results.Ok(new { item = outcome.Item, result = outcome.ExecutedResult }),
        ApprovalActionOutcome.Denied => Results.Ok(new { item = outcome.Item }),
        ApprovalActionOutcome.NotFound => ApiHelpers.NotFound(outcome.Reason ?? "voce non trovata"),
        ApprovalActionOutcome.AlreadyResolved => ApiHelpers.Conflict(outcome.Reason ?? "voce gia' risolta"),
        ApprovalActionOutcome.Expired => ApiHelpers.Conflict(outcome.Reason ?? "voce scaduta"),
        ApprovalActionOutcome.ContentChanged => ApiHelpers.ContentChanged(),
        ApprovalActionOutcome.HashMismatch => ApiHelpers.Conflict(outcome.Reason ?? "hash della risorsa cambiato"),
        _ => ApiHelpers.Conflict(outcome.Reason ?? "operazione non riuscita"),
    };
}
