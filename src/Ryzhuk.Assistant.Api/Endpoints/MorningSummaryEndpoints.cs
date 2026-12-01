using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Summary;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-049a: the deterministic Italian morning summary. <c>GET /summary/morning</c> is a preview with no side effect;
/// <c>POST /summary/morning</c> builds the same summary and appends ONE <c>summary.morning.sent</c> audit entry (counts only),
/// whose time becomes the start of the next summary. Both sit behind the owner bearer middleware and refuse every origin but
/// <c>owner_command</c> (403). The response carries counts, action names, short ids and timestamps, plus the action cards: a card
/// may carry a cut goal title (<c>goal_title</c>), only in this authenticated JSON and never in its <c>text</c>. No conversation, approval
/// or audit text. Sending it to the owner on a schedule is TASK-049b (tg-panel).
/// </summary>
public static class MorningSummaryEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/summary/morning", async (HttpRequest request, AssistantService assistant, MorningSummaryService summary, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            return Results.Ok(ToJson(await summary.PreviewAsync(ct)));
        });

        group.MapPost("/summary/morning", async (HttpRequest request, AssistantService assistant, MorningSummaryService summary, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, out var origin) is { } rejected)
            {
                return rejected;
            }

            return Results.Ok(ToJson(await summary.SendAsync(AssistantService.ActorLabelFor(origin), ApiHelpers.CorrelationId(request), ct)));
        });

        MapCardFeedback(group);
    }

    /// <summary>
    /// FEATP1B: the owner feedback per card type. Same owner gate as the summary, but a refusal writes <c>summary.cards.denied</c>. The audit
    /// is written BEFORE the effect: if it fails nothing is saved (fixed 500); if the store fails an error record follows (fixed 500).
    /// The audit carries only the type and the value (or the removed count), never received text.
    /// </summary>
    private static void MapCardFeedback(RouteGroupBuilder group)
    {
        group.MapPost("/summary/cards/feedback", (HttpRequest request, AssistantService assistant, CardFeedbackStore store, AuditLedger audit, TimeProvider time, CancellationToken ct) =>
        {
            var actor = "api";
            IResult? Owner()
            {
                var rejected = RequireCardOwner(request, assistant, audit, "/summary/cards/feedback", out var origin);
                actor = AssistantService.ActorLabelFor(origin);
                return rejected;
            }

            return OwnerJsonBody.RunAsync<FeedbackBody>(request, Owner, ct, body =>
            {
                if (!ActionCardTypeNames.TryParse(body.Type, out var type) || !CardFeedbackValues.IsKnown(body.Value))
                {
                    // Fixed text, never the received type or value.
                    return Task.FromResult(TryAudit(audit, actor, FeedbackAction, "deny", "invalid feedback") is { } auditFailed
                        ? auditFailed
                        : ApiHelpers.BadRequest("tipo di carta o valore non riconosciuto"));
                }

                var wire = ActionCardTypeNames.ToWire(type);
                return Task.FromResult(AuditThenApply(audit, actor, FeedbackAction, "type=" + wire + " value=" + body.Value, () =>
                {
                    var entry = store.Set(type, body.Value!, time.GetUtcNow());
                    return Results.Ok(new { type = wire, value = entry.Value, updated_at = entry.UpdatedAt });
                }));
            });
        });

        group.MapGet("/summary/cards/preferences", (HttpRequest request, AssistantService assistant, CardFeedbackStore store, AuditLedger audit) =>
        {
            if (RequireCardOwner(request, assistant, audit, "/summary/cards/preferences", out _) is { } rejected)
            {
                return rejected;
            }

            return Results.Ok(new
            {
                preferences = store.List().Select(f => new { type = ActionCardTypeNames.ToWire(f.Type), value = f.Value, updated_at = f.UpdatedAt }).ToArray(),
            });
        });

        group.MapPost("/summary/cards/preferences/reset", (HttpRequest request, AssistantService assistant, CardFeedbackStore store, AuditLedger audit) =>
        {
            if (RequireCardOwner(request, assistant, audit, "/summary/cards/preferences/reset", out var origin) is { } rejected)
            {
                return rejected;
            }

            var actor = AssistantService.ActorLabelFor(origin);
            int count;
            try
            {
                count = store.Count();
            }
            catch (Exception ex)
            {
                return StoreFailed(audit, actor, ResetAction, ex);
            }

            return AuditThenApply(audit, actor, ResetAction, "removed=" + count.ToString(CultureInfo.InvariantCulture), () => Results.Ok(new { removed = store.Reset() }));
        });
    }

    private const string AuditFailedMessage = "Operazione non salvata: il registro di audit non è scrivibile. Riprova più tardi.";
    private const string StoreFailedMessage = "Operazione non salvata: l'archivio delle preferenze non risponde. Riprova tra poco.";

    /// <summary>Writes the audit first; only if it succeeded runs <paramref name="apply"/>. An audit failure is a fixed 500 with nothing applied; an apply failure is audited as an error (type name only) and answered with a fixed 500.</summary>
    private static IResult AuditThenApply(AuditLedger audit, string actor, string action, string detail, Func<IResult> apply)
    {
        if (TryAudit(audit, actor, action, "ok", reason: "", detail) is { } auditFailed)
        {
            return auditFailed;
        }

        try
        {
            return apply();
        }
        catch (Exception ex)
        {
            return StoreFailed(audit, actor, action, ex);
        }
    }

    /// <summary>Writes one audit record; returns the fixed 500 when the ledger throws, else null.</summary>
    private static IResult? TryAudit(AuditLedger audit, string actor, string action, string outcome, string reason, string detail = "")
    {
        try
        {
            audit.Write(actor: actor, action: action, outcome: outcome, reason: reason, detail: detail);
            return null;
        }
        catch (Exception)
        {
            return Results.Json(new { error = "audit_unavailable", message = AuditFailedMessage }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult StoreFailed(AuditLedger audit, string actor, string action, Exception ex)
    {
        // The exception type only, never its message; a failing ledger must not turn the fixed answer into an unhandled one.
        _ = TryAudit(audit, actor, action, "error", "store failed", "error=" + ex.GetType().Name);
        return Results.Json(new { error = "store_unavailable", message = StoreFailedMessage }, statusCode: StatusCodes.Status500InternalServerError);
    }

    /// <summary>The owner gate of the card routes: a refusal writes <c>summary.cards.denied</c> (the fixed route, never the body).</summary>
    private static IResult? RequireCardOwner(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, out ActionOrigin origin)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out origin, out var error))
        {
            return error!;
        }

        if (Core.Chat.ChatTurnOrigin.IsOwner(origin))
        {
            return null;
        }

        _ = TryAudit(audit, "api", DeniedAction, "deny", "origin is not owner_command", "route=" + route);
        return ForbiddenResult();
    }

    internal const string FeedbackAction = "summary.cards.feedback";
    internal const string ResetAction = "summary.cards.preferences.reset";
    internal const string DeniedAction = "summary.cards.denied";

    /// <summary>The feedback body: both fields stay nullable so a missing one is a 400 of ours, not a framework error.</summary>
    internal sealed record FeedbackBody(string? Type, string? Value);

    internal static IResult? RequireOwner(HttpRequest request, AssistantService assistant, out ActionOrigin origin)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out origin, out var error))
        {
            return error!;
        }

        // ChatTurnOrigin.IsOwner: an owner command below the ASR confidence threshold is not the owner.
        return Core.Chat.ChatTurnOrigin.IsOwner(origin)
            ? null
            : ForbiddenResult();
    }

    private static IResult ForbiddenResult() =>
        Results.Json(new { error = "forbidden", message = "solo il proprietario può leggere il riepilogo (owner_command)" }, statusCode: StatusCodes.Status403Forbidden);

    internal static MorningSummaryJson ToJson(MorningSummary summary) => new(
        Text: summary.Text,
        Since: Iso(summary.Since),
        GeneratedAt: Iso(summary.GeneratedAt),
        Done: DoneJson(summary.Done),
        Pending: ToPendingJson(summary.Pending),
        Opportunities: summary.Opportunities?.Select(o => new
        {
            id = o.Id,
            short_id = o.ShortId,
            category = o.Category,
            score = o.Score,
            status = o.Status,
            evidence_domains = o.EvidenceDomains,
            created_at = Iso(o.CreatedAt),
        }).ToArray(),
        OpportunitiesTotal: summary.OpportunitiesTotal,
        OpportunitiesNew: summary.OpportunitiesNew,
        Orchestrator: summary.Orchestrator is { } o
            ? new OrchestratorJson(o.ActiveGoals, o.Verified, o.Waiting, o.Failed, o.DaySpentCents, o.DayLimitCents, o.MonthSpentCents, o.MonthLimitCents, o.Partial)
            : null,
        Cards: summary.Cards?.Select(c => new CardJson(c.Id, ActionCardTypeNames.ToWire(c.Type), c.Priority, c.Text, c.GoalTitle, new CardActionJson(c.ActionMethod, c.ActionPath))).ToArray(),
        Altre: summary.CardsOther,
        Fatigue: summary.Fatigue);

    internal static object DoneJson(MorningSummaryDone done) => new
    {
        chat_messages = done.ChatMessages,
        missions_completed = done.MissionsCompleted,
        missions_failed = done.MissionsFailed,
        approvals_decided = done.ApprovalsDecided,
        budget_movements = done.BudgetMovements,
        mission_actions = done.MissionActions,
        other_actions = done.OtherActions,
    };

    internal static PendingJson ToPendingJson(MorningSummaryPending pending) => new(pending.ApprovalCount, pending.Proposals, pending.ModelProposals);

    /// <summary>The response body. <c>opportunities</c> is an explicit null when the source cannot answer (the host omits other nulls).</summary>
    internal sealed record MorningSummaryJson(
        string Text,
        string Since,
        string GeneratedAt,
        object Done,
        PendingJson Pending,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] object[]? Opportunities,
        int OpportunitiesTotal,
        int OpportunitiesNew,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OrchestratorJson? Orchestrator,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] CardJson[]? Cards,
        int Altre,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Ryzhuk.Assistant.Core.Autonomy.DecisionFatigue? Fatigue);


    /// <summary>FEATP1A: one action card. <c>goal_title</c> is an explicit null for the cards that are not about one goal; the action is always a GET route.</summary>
    internal sealed record CardJson(
        string Id,
        string Type,
        int Priority,
        string Text,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? GoalTitle,
        CardActionJson Action);

    internal sealed record CardActionJson(string Method, string Path);

    /// <summary>TASK046C3: counts and amounts only; an absent limit is an explicit null ("no limit"), never a missing key.</summary>
    internal sealed record OrchestratorJson(
        int ActiveGoals,
        int Verified,
        int Waiting,
        int Failed,
        long DaySpentCents,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? DayLimitCents,
        long MonthSpentCents,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? MonthLimitCents,
        bool Partial);

    /// <summary>The host omits null properties globally; an unknown model-proposal count must stay an explicit null, never a missing key a consumer could read as 0.</summary>
    internal sealed record PendingJson(
        int Approvals,
        int Proposals,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? ModelProposals);

    internal static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);
}
