using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-046c: <c>GET /orchestrator/overview</c>, the owner's read-only view of every goal with its delegated steps (executor, run
/// status, cost, certainty). Behind the owner bearer middleware, and every origin but <c>owner_command</c> gets 403 before anything is
/// read. Capped by <see cref="OrchestratorOverview.MaxGoals"/> goals and <see cref="OrchestratorOverview.MaxStepsPerGoal"/> steps per
/// goal (<c>truncated</c> says so). There is no write route: pause and resume use the existing <c>PATCH /goals/{id}</c>.
/// </summary>
public static class OrchestratorEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/orchestrator/overview", (HttpRequest request, AssistantService assistant, OrchestratorOverview overview) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            return Results.Json(overview.Build());
        });

        // COORD7A: the coordinator's create, list and get routes.
        CoordinatorRunEndpoints.Map(group);

        // COORD12A: the costs aggregates.
        CoordinatorCostEndpoints.Map(group);
        // COORD12B: the coordinator limits (GET/PUT /orchestrator/settings).
        CoordinatorSettingsEndpoints.Map(group);

        // COORD8: the owner verdict on a coordinator node (POST /orchestrator/nodes/{id}/verdict).
        CoordinatorVerdictEndpoints.Map(group);
    }
}
