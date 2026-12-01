using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Budget;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>
/// WEEKLY1: the weekly summary as one plain-Italian paragraph (short sentences, amounts like "12,50 €"). Fixed wording, same input
/// = same bytes, no current culture involved, and only counts, amounts and dates: never an entry description, a path or a token.
/// </summary>
internal static class WeeklySummaryRenderer
{
    public static string Render(
        DateTimeOffset since,
        DateTimeOffset until,
        TimeZoneInfo zone,
        MorningSummaryDone done,
        MorningSummaryPending pending,
        WeeklySummaryBudget budget)
    {
        var text = new StringBuilder();
        text.Append("Questa è la tua settimana, dal ").Append(Day(since, zone)).Append(" al ").Append(Day(until, zone)).Append(". ");

        if (done.MissionsCompleted + done.MissionsFailed + done.ApprovalsDecided == 0)
        {
            text.Append("Nessuna missione o approvazione conclusa. ");
        }
        else
        {
            text.Append("Missioni completate: ").Append(Number(done.MissionsCompleted))
                .Append(". Missioni fallite: ").Append(Number(done.MissionsFailed))
                .Append(". Approvazioni decise: ").Append(Number(done.ApprovalsDecided)).Append(". ");
        }

        var waiting = pending.ApprovalCount + pending.Proposals;
        text.Append(waiting switch
        {
            0 => "Non c'è niente che aspetta te. ",
            1 => "Aspetta te: 1 cosa da decidere. ",
            _ => "Aspettano te: " + Number(waiting) + " cose da decidere. ",
        });

        text.Append("Negli ultimi 7 giorni hai speso ").Append(BudgetMoney.Format(budget.Spent7dCents))
            .Append(", circa ").Append(BudgetMoney.Format(budget.AvgPerDayCents)).Append(" al giorno. ");

        switch (budget.Status)
        {
            case SpendForecast.Exceeded:
                text.Append("Hai superato il tetto del mese: hai speso ").Append(BudgetMoney.Format(budget.MonthSpentCents))
                    .Append(" su un tetto di ").Append(BudgetMoney.Format(budget.PerMonthCents ?? 0)).Append('.');
                break;
            case SpendForecast.AtRisk:
                text.Append("Questo mese hai speso ").Append(BudgetMoney.Format(budget.MonthSpentCents))
                    .Append(" su un tetto di ").Append(BudgetMoney.Format(budget.PerMonthCents ?? 0))
                    .Append(". Al ritmo di questa settimana il tetto finisce il ").Append(budget.CapReachedOn is { } on ? Day(on) : "-").Append('.');
                break;
            case SpendForecast.UnderControl:
                text.Append("Questo mese hai speso ").Append(BudgetMoney.Format(budget.MonthSpentCents))
                    .Append(" su un tetto di ").Append(BudgetMoney.Format(budget.PerMonthCents ?? 0))
                    .Append(". Al ritmo di questa settimana resti dentro il tetto.");
                break;
            default:
                text.Append("Questo mese hai speso ").Append(BudgetMoney.Format(budget.MonthSpentCents)).Append(". Non hai fissato un tetto mensile.");
                break;
        }

        return text.ToString();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset value, TimeZoneInfo zone) => Day(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, zone).DateTime));

    private static string Day(DateOnly value) => value.ToString("dd/MM", CultureInfo.InvariantCulture);
}
