using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Opportunities;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>Plain-text Italian rendering of a <see cref="MorningSummary"/>: fixed wording, at most about 25 lines, same input = same bytes.</summary>
internal static class MorningSummaryRenderer
{
    public static string Render(
        DateTimeOffset since,
        MorningSummaryDone done,
        MorningSummaryPending pending,
        OpportunityWindow? opportunities,
        TimeZoneInfo zone,
        MorningSummaryOrchestrator? orchestrator = null)
    {
        var text = new StringBuilder();
        var local = TimeZoneInfo.ConvertTime(since, zone);
        text.Append("Buongiorno. Riepilogo dal ").Append(local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)).Append('\n');

        if (done.Total == 0)
        {
            text.Append("Fatto: nulla di nuovo\n");
        }
        else
        {
            text.Append("Fatto:\n");
            Line(text, "messaggi in chat", done.ChatMessages);
            Line(text, "missioni completate", done.MissionsCompleted);
            Line(text, "missioni fallite", done.MissionsFailed);
            Line(text, "approvazioni decise", done.ApprovalsDecided);
            Line(text, "movimenti di budget", done.BudgetMovements);
            Line(text, "azioni di missione", done.MissionActions);
            Line(text, "altre azioni", done.OtherActions);
        }

        if (pending.ApprovalCount + pending.Proposals == 0 && pending.ModelProposals == 0)
        {
            text.Append("Aspetta te: niente\n");
        }
        else
        {
            text.Append("Aspetta te:\n");
            if (pending.ApprovalCount > 0)
            {
                text.Append("- ").Append(pending.ApprovalCount.ToString(CultureInfo.InvariantCulture)).Append(" approvazioni in attesa\n");
                foreach (var approval in pending.Approvals)
                {
                    text.Append("  - ").Append(approval.Kind).Append(' ').Append(approval.ShortId).Append('\n');
                }

                if (pending.ApprovalCount > pending.Approvals.Count)
                {
                    text.Append("  - e altre ").Append((pending.ApprovalCount - pending.Approvals.Count).ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
            }

            if (pending.Proposals > 0)
            {
                text.Append("- ").Append(pending.Proposals.ToString(CultureInfo.InvariantCulture)).Append(" proposte da confermare\n");
            }

            if (pending.ModelProposals is null)
            {
                text.Append("- proposte modello: non disponibile\n");
            }
            else if (pending.ModelProposals > 0)
            {
                text.Append("- ").Append(pending.ModelProposals.Value.ToString(CultureInfo.InvariantCulture)).Append(" proposte modello\n");
            }
        }

        AppendOrchestrator(text, orchestrator);
        AppendOpportunities(text, opportunities);
        return text.ToString();
    }

    private static void AppendOrchestrator(StringBuilder text, MorningSummaryOrchestrator? orchestrator)
    {
        if (orchestrator is null)
        {
            text.Append("Orchestratore: non disponibile\n");
            return;
        }

        text.Append("Orchestratore: ").Append(orchestrator.ActiveGoals.ToString(CultureInfo.InvariantCulture)).Append(" obiettivi attivi, ")
            .Append(orchestrator.Verified.ToString(CultureInfo.InvariantCulture)).Append(" passi verificati, ")
            .Append(orchestrator.Waiting.ToString(CultureInfo.InvariantCulture)).Append(" in attesa di te, ")
            .Append(orchestrator.Failed.ToString(CultureInfo.InvariantCulture)).Append(" falliti")
            .Append(orchestrator.Partial ? " (parziale: almeno)\n" : "\n");
        Spend(text, "- spesa di oggi: ", orchestrator.DaySpentCents, orchestrator.DayLimitCents);
        Spend(text, "- spesa del mese: ", orchestrator.MonthSpentCents, orchestrator.MonthLimitCents);
    }

    private static void Spend(StringBuilder text, string label, long spent, long? limit)
    {
        text.Append(label).Append(BudgetMoney.Format(spent));
        text.Append(limit is { } cents ? " su un tetto di " + BudgetMoney.Format(cents) : " (nessun tetto)").Append('\n');
    }

    private static void AppendOpportunities(StringBuilder text, OpportunityWindow? opportunities)
    {
        if (opportunities is null)
        {
            text.Append("Opportunità: non disponibile");
            return;
        }

        if (opportunities.Total == 0 && opportunities.New == 0)
        {
            text.Append("Opportunità: nessuna");
            return;
        }

        text.Append("Opportunità (").Append(opportunities.New.ToString(CultureInfo.InvariantCulture)).Append(" nuove dall'ultimo riepilogo, ")
            .Append(opportunities.Total.ToString(CultureInfo.InvariantCulture)).Append(" aperte):\n");
        foreach (var opportunity in opportunities.Items.Take(MorningSummaryService.MaxListedOpportunities))
        {
            text.Append("- ").Append(opportunity.ShortId).Append(" [").Append(opportunity.Category).Append("] punteggio ")
                .Append(opportunity.Score.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ','))
                .Append(opportunity.Status == OpportunityStatuses.Shortlisted ? " (in lista), " : " (candidata), ")
                .Append(opportunity.EvidenceDomains.ToString(CultureInfo.InvariantCulture)).Append(opportunity.EvidenceDomains == 1 ? " dominio" : " domini")
                .Append('\n');
        }

        var more = opportunities.Total - Math.Min(opportunities.Items.Count, MorningSummaryService.MaxListedOpportunities);
        if (more > 0)
        {
            text.Append("- e altre ").Append(more.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }

    private static void Line(StringBuilder text, string label, int count)
    {
        if (count > 0)
        {
            text.Append("- ").Append(label).Append(": ").Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }
}
