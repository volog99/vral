using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Summary;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// WEEKLY1: <c>GET /summary/week</c>, the owner's weekly summary with the spend forecast. Read-only: no audit write and no state
/// change; same owner gate as <c>GET /summary/morning</c>. The body carries counts, amounts in cents, dates and one Italian
/// paragraph: never an entry description, a path or a token.
/// </summary>
public static class WeeklySummaryEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/summary/week", async (HttpRequest request, AssistantService assistant, WeeklySummaryService weekly, CancellationToken ct) =>
        {
            if (MorningSummaryEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            return Results.Ok(ToJson(await weekly.BuildAsync(ct)));
        });
    }

    internal static WeeklySummaryJson ToJson(WeeklySummary summary) => new(
        Since: MorningSummaryEndpoints.Iso(summary.Since),
        Until: MorningSummaryEndpoints.Iso(summary.Until),
        Done: MorningSummaryEndpoints.DoneJson(summary.Done),
        Pending: MorningSummaryEndpoints.ToPendingJson(summary.Pending),
        Budget: new BudgetJson(
            summary.Budget.Spent7dCents,
            summary.Budget.AvgPerDayCents,
            summary.Budget.PerDayCents,
            summary.Budget.PerMonthCents,
            summary.Budget.MonthSpentCents,
            summary.Budget.CapReachedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            summary.Budget.Status),
        TextIt: summary.TextIt,
        Routing: summary.Routing is { } week ? ToRoutingJson(week) : null);

    internal static RoutingJson ToRoutingJson(RoutingWeek week) => new(
        [.. week.Reasons.Select(r => new RoutingReasonJson(r.Reason, r.Answers, r.Redone, Rate(r.Redone, r.Answers)))],
        week.Answers,
        week.Redone,
        Rate(week.Redone, week.Answers));

    /// <summary>Share of redone answers, two decimals; 0 when there is no answer.</summary>
    private static double Rate(int redone, int answers) =>
        answers <= 0 ? 0 : Math.Round((double)redone / answers, 2, MidpointRounding.AwayFromZero);

    internal sealed record WeeklySummaryJson(
        string Since,
        string Until,
        object Done,
        MorningSummaryEndpoints.PendingJson Pending,
        BudgetJson Budget,
        [property: JsonPropertyName("text_it")] string TextIt,
        [property: JsonPropertyName("routing")] RoutingJson? Routing = null);

    /// <summary>FEATR3: the redone-answer trend per router reason; counts and a rate, never a message.</summary>
    internal sealed record RoutingJson(IReadOnlyList<RoutingReasonJson> Reasons, int Answers, int Redone, double Rate);

    internal sealed record RoutingReasonJson(string Reason, int Answers, int Redone, double Rate);

    /// <summary>Amounts in integer cents; an absent cap or an unreached date is an explicit null (the host omits other nulls), never a missing key.</summary>
    internal sealed record BudgetJson(
        [property: JsonPropertyName("spent_7d_cents")] long Spent7dCents,
        [property: JsonPropertyName("avg_per_day_cents")] long AvgPerDayCents,
        [property: JsonPropertyName("per_day_cents"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? PerDayCents,
        [property: JsonPropertyName("per_month_cents"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? PerMonthCents,
        [property: JsonPropertyName("month_spent_cents")] long MonthSpentCents,
        [property: JsonPropertyName("cap_reached_on"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? CapReachedOn,
        [property: JsonPropertyName("status")] string Status);
}
