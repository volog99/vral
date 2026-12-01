using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Per-role local model parameter proposals from the hardware profile (TASK-021, RFC-020 §5 AutoSet) under
/// <c>/v1/assistant/model-proposals</c>, behind the owner bearer like the rest of the API.
/// <c>GET</c> is a pure read: the proposal of every role next to what its profile holds now; quantization and threads are advisory.
/// <c>POST /{role}/apply</c> (owner_command only) recomputes the proposal and answers 202 with <c>approval_id</c>; the profile is
/// written only when the owner approves that approval (pre-image first, then one write of <c>generation.num_ctx</c>). A role that has
/// nothing to change is <c>409 model_proposal_not_applicable</c>; an engaged emergency stop (or a closed gate) is a 409 with its
/// code. Nothing is applied automatically and there is no rollback route yet.
/// </summary>
public static class ModelProposalsEndpoints
{
    private const string Root = "/model-proposals";

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root, async (ModelProposalService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(ct)));

        group.MapPost(Root + "/{role}/apply", async (string role, HttpRequest request, AssistantService assistant, ModelProposalService service, CancellationToken ct) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            if (origin.Type != ActionOriginType.OwnerCommand)
            {
                return Results.Json(
                    new { error = "forbidden", message = "solo il proprietario puo' applicare una proposta (owner_command)" },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            if (!ModelParameterProposer.TryParseRole(role, out var parsed))
            {
                return Results.Json(new { error = ModelProposalErrors.RoleUnknown }, statusCode: StatusCodes.Status404NotFound);
            }

            var result = await service.RequestApplyAsync(parsed, ct);
            return result.ErrorCode is null
                ? Results.Json(new { approval_id = result.ApprovalId }, statusCode: StatusCodes.Status202Accepted)
                : Results.Json(new { error = result.ErrorCode }, statusCode: StatusCodes.Status409Conflict);
        });
    }
}
