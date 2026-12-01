using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// OBS1d: the weekly failure review. <c>GET /failures/review</c> lists the reviews, <c>POST /failures/review</c> ("Rivedi fallimenti") runs one
/// now, <c>POST /failures/review/{id}/drafts/{draftId}/accept</c> and <c>/reject</c> decide on a draft. Owner only (anything else is a 403, audited,
/// before any work). A review only WRITES DRAFTS to the review folder; a case becomes a proposed case file (data dir) only by the owner's accept, which answers 200 with the case, 422 for an invalid draft, 404 when unknown or already decided. The run does not
/// stop when the client disconnects (its own time limit). Answers carry ids, counts and redacted short texts, never a prompt or a secret.
/// </summary>
public static class FailureReviewEndpoints
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromMinutes(5);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/failures/review", (HttpRequest request, AssistantService assistant, AuditLedger audit, FailureReviewService review) =>
            OwnerRouteKit.Authorize(request, assistant, audit, "evals.review_denied", "GET /failures/review", false, out _)
                ?? Results.Json(new { reviews = review.List(10) }));

        group.MapPost("/failures/review", async (HttpRequest request, AssistantService assistant, AuditLedger audit, FailureReviewService review) =>
        {
            if (OwnerRouteKit.Authorize(request, assistant, audit, "evals.review_denied", "POST /failures/review", false, out _) is { } rejected)
            {
                return rejected;
            }

            using var limit = new CancellationTokenSource(RunLimit);
            return Results.Json(new { review = await review.RunAsync(limit.Token) });
        });

        group.MapPost("/failures/review/{id}/drafts/{draftId}/accept", (string id, string draftId, HttpRequest request, AssistantService assistant, AuditLedger audit, FailureReviewService review) =>
            Decide(request, assistant, audit, "POST /failures/review/{id}/drafts/{draftId}/accept", (origin, correlation) => review.Accept(id, draftId, origin, correlation)));

        group.MapPost("/failures/review/{id}/drafts/{draftId}/reject", (string id, string draftId, HttpRequest request, AssistantService assistant, AuditLedger audit, FailureReviewService review) =>
            Decide(request, assistant, audit, "POST /failures/review/{id}/drafts/{draftId}/reject", (origin, correlation) => review.Reject(id, draftId, origin, correlation)));
    }

    private static IResult Decide(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<Contracts.ActionOrigin, string, DraftDecision> action)
    {
        if (OwnerRouteKit.Authorize(request, assistant, audit, "evals.review_denied", route, false, out _) is { } rejected)
        {
            return rejected;
        }

        ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out _);
        var decision = action(origin, ApiHelpers.CorrelationId(request));
        return decision.Outcome switch
        {
            "accepted" => Results.Json(new
            {
                status = "proposed",
                @case = new { id = decision.Case!.Id, category = decision.Case.Category, input = decision.Case.Input, expect = decision.Case.Expect },
            }),
            "rejected" => Results.NoContent(),
            "invalid" => OwnerRouteKit.Error(StatusCodes.Status422UnprocessableEntity, "invalid_draft", $"Bozza non valida: {decision.Reason}. Non ho aggiunto nulla."),
            _ => OwnerRouteKit.Error(StatusCodes.Status404NotFound, "not_found", "Bozza non trovata o già decisa."),
        };
    }
}
