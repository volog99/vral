using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Decisions;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// PANEL-P3a: <c>GET /v1/assistant/decisions</c>, the owner's read-only «Da decidere» list (pending approvals and open owner requests,
/// normalized by <see cref="DecisionQueue"/>). Owner only (<c>owner_command</c>); other origins get 403, audited as <c>decisions.denied</c>.
/// Query parameters are ignored. A source that cannot be read gives 503 with a fixed message and a <c>decisions.unavailable</c> audit record:
/// never a partial list presented as complete. There is no write route here.
/// </summary>
public static class DecisionsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/decisions", (HttpRequest request, AssistantService assistant, AuditLedger audit, DecisionQueue queue) =>
        {
            if (OwnerRouteKit.Authorize(request, assistant, audit, "decisions.denied", "GET /decisions", false, out _) is { } refused)
            {
                return refused;
            }

            try
            {
                return Results.Ok(queue.Read());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try
                {
                    audit.Write(actor: "api", action: "decisions.unavailable", outcome: "error", reason: "a decision source could not be read", detail: $"error={ex.GetType().Name}");
                }
                catch (Exception auditEx) when (auditEx is not OperationCanceledException)
                {
                    // The 503 below is already the fail-closed answer; a failed audit write must not turn it into a 500.
                }

                return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Elenco delle decisioni non disponibile: riprova più tardi.");
            }
        });
    }
}
