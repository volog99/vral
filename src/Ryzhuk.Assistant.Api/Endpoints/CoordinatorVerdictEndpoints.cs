using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// COORD8: <c>POST /orchestrator/nodes/{id}/verdict</c> <c>{"verdict":"pass"|"fail"}</c>, the owner's verdict on a node that waits in <c>to_verify</c>.
/// Owner bearer and origin <c>owner_command</c> (403 before the body or the id is looked at); strict JSON of at most 64 KiB; the id is validated before any
/// use and never echoed. The verdict is recorded through the unchanged TASK046D contract; the node moves on at the next coordinator tick (run once here).
/// 400 invalid input, 404 unknown node, 409 not applicable now (the code is a fixed word), 413 oversize, 503 before the startup recovery succeeded (nothing is recorded). No token, path or provider text is answered.
/// </summary>
public static class CoordinatorVerdictEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/orchestrator/nodes/{id}/verdict", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, CoordinatorVerification verification, CoordinatorStore store, CoordinatorReconciler reconciler, IHostApplicationLifetime lifetime, CancellationToken ct) =>
        {
            // Fail closed: until the owner check has run, the origin is untrusted.
            var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
            return OwnerJsonBody.RunAsync<VerdictBody>(
                request,
                () =>
                {
                    var rejected = CoordinatorRunEndpoints.RequireOwner(request, assistant, audit, "POST /orchestrator/nodes/{id}/verdict", out var parsed);
                    origin = parsed;
                    return rejected;
                },
                ct,
                async body =>
                {
                    if (!CoordinatorIds.IsNodeId(id))
                    {
                        return Error(StatusCodes.Status400BadRequest, "invalid_id");
                    }

                    // Before anything is recorded: a tick now would start no step, and the owner repeats the verdict once the coordinator is ready.
                    if (!reconciler.IsRecovered)
                    {
                        return Error(StatusCodes.Status503ServiceUnavailable, NotReady);
                    }

                    var result = await verification.SubmitAsync(id, body.Verdict ?? string.Empty, origin, ct);
                    if (result.Event.Length == 0)
                    {
                        return ToResult(result);
                    }

                    // The verdict is recorded and stays whatever happens next: the tick is not tied to the request (a closed tab must not park a paid step).
                    var tick = await TickAsync(store, reconciler, id, lifetime.ApplicationStopping);
                    return Results.Json(new { node_id = id, verdict = body.Verdict, state = store.GetNode(id)?.State, tick });
                },
                OwnerRouteKit.StrictOptions);
        });
    }

    private static async Task<string> TickAsync(CoordinatorStore store, CoordinatorReconciler reconciler, string nodeId, CancellationToken stopping)
    {
        try
        {
            return store.GetNode(nodeId) is { } node ? (await reconciler.TickAsync(node.RunId, stopping)).Code : TickCodes.NotActive;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "unavailable"; // the next period of the coordinator loop settles the recorded verdict
        }
        catch (OperationCanceledException)
        {
            return "unavailable";
        }
    }

    /// <summary>The refusal of <see cref="CoordinatorVerification.SubmitAsync"/> (never a success) as its HTTP answer.</summary>
    internal static IResult ToResult(NodeVerdict result) => result.Code switch
    {
        "invalid_verdict" or "invalid_id" => Error(StatusCodes.Status400BadRequest, result.Code),
        "node_not_found" => Error(StatusCodes.Status404NotFound, "not_found"),
        DelegationOutcomes.NotOwner => Error(StatusCodes.Status403Forbidden, "forbidden"),
        _ => Error(StatusCodes.Status409Conflict, result.Code),
    };

    private const string NotReady = "coordinatore non ancora pronto";

    private static IResult Error(int status, string code) => Results.Json(new { error = code }, statusCode: status);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record VerdictBody(string? Verdict);
}
