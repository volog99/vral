using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>Owner-authenticated, on-demand status for installed coding-agent CLIs.</summary>
public static class CodingAgentsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // No prompt is sent and no files are changed by this route. Each probe is
        // bounded and returns sanitized status codes, never raw CLI/auth output.
        group.MapGet("/coding-agents", async (
            CodingAgentStatusService service,
            CancellationToken cancellationToken) =>
                Results.Ok(await service.GetStatusesAsync(cancellationToken)));

        // Deterministic, read-only report of the Assistant's own source tree (NEXT.md TASK-003
        // step 8): relative paths and evidence only. A missing/invalid source root is reported
        // as a status in a 200 body, never as a server error.
        // PERMREAL1C: reading the repository needs repo_read (origin from the request, like the other endpoints); off is a 403 and
        // nothing is inspected.
        group.MapGet("/self-inspection", async (
            HttpRequest request,
            AssistantService assistant,
            IPermissionCheck permissions,
            RepositorySelfInspectionService service,
            CancellationToken cancellationToken) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
            {
                return error!;
            }

            var verdict = RepoReadGate.Check(permissions, origin, "self.inspection", ApiHelpers.CorrelationId(request));
            if (!verdict.Allowed)
            {
                return Results.Json(
                    new { error = "forbidden", message = RepoReadGate.InspectionForbiddenText(verdict) },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return Results.Ok(await service.InspectAsync(cancellationToken));
        });

        // TASK-003c: owner-approved Claude Code tasks in an isolated clone (spec §6).
        CodingTasksEndpoints.Map(group);
    }
}
