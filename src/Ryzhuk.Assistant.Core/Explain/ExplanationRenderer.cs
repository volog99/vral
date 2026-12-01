using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Explain;

/// <summary>What the template needs about the explained item; every text is already cut and free of control characters.</summary>
internal sealed record ExplanationFacts
{
    public required bool IsMission { get; init; }

    public required string Title { get; init; }

    public required string StateIt { get; init; }

    public required bool Pending { get; init; }

    public string CreatedAt { get; init; } = "";

    public required bool LedgerVerified { get; init; }

    public required int RecordCount { get; init; }

    public ExplanationStep? Last { get; init; }

    public ExplanationDecision? Decision { get; init; }
}

/// <summary>The last approval or refusal found in the verified records.</summary>
internal sealed record ExplanationDecision(bool Approved, string By, string Reason, string Capability, string RiskClass);

/// <summary>Deterministic Italian summary of 2 to 4 short sentences: what it is, what happened, who decided and on which rule, what is pending. No model call; same facts = same bytes.</summary>
internal static class ExplanationRenderer
{
    public static string Render(ExplanationFacts facts)
    {
        var text = new StringBuilder();
        text.Append(facts.IsMission ? "La missione «" : "La richiesta di approvazione «").Append(facts.Title).Append("» è ").Append(facts.StateIt);
        if (facts.CreatedAt.Length > 0)
        {
            text.Append(" (creata il ").Append(facts.CreatedAt).Append(')');
        }

        text.Append('.');

        if (!facts.LedgerVerified)
        {
            text.Append(" Il registro di audit non risulta integro: la storia non è affidabile e non viene mostrata.");
        }
        else if (facts.RecordCount == 0 || facts.Last is null)
        {
            text.Append(facts.IsMission ? " Nel registro non risultano azioni per questa missione." : " Nel registro non risultano azioni per questa richiesta.");
        }
        else
        {
            text.Append(" Nel registro ").Append(facts.RecordCount == 1 ? "risulta 1 azione" : $"risultano {facts.RecordCount.ToString(CultureInfo.InvariantCulture)} azioni")
                .Append("; l'ultima è «").Append(facts.Last.Action).Append("» (esito ").Append(facts.Last.Outcome).Append(") il ").Append(facts.Last.At).Append('.');
        }

        if (facts.LedgerVerified && facts.Decision is { } decision)
        {
            text.Append(decision.Approved ? " È stata approvata " : " È stata rifiutata ").Append(Who(decision.By));
            var rule = Rule(decision);
            if (rule.Length > 0)
            {
                text.Append(" (").Append(rule).Append(')');
            }

            if (!decision.Approved && decision.Reason.Length > 0)
            {
                text.Append(": ").Append(decision.Reason);
            }

            text.Append('.');
        }

        if (facts.Pending)
        {
            text.Append(" Resta in attesa della decisione del proprietario.");
        }

        return text.ToString();
    }

    /// <summary>FEATS4b: fixed sentences around ids and closed labels only; the reason is a router label or absent, the counts are numbers.</summary>
    public static string RenderChatTurn(string model, string? reason, int memoryCount, int shown)
    {
        var count = memoryCount.ToString(CultureInfo.InvariantCulture);
        var visible = shown.ToString(CultureInfo.InvariantCulture);
        var why = reason is null ? "Motivo della scelta del modello non registrato." : "Modello scelto perché: " + reason + ".";
        return $"Risposta del modello {model}. {why} Ricordi usati: {count} (mostrati {visible}). Fonte: traccia locale, non il registro firmato.";
    }

    private static string Who(string by) => by is "owner" or "" ? "dal proprietario" : "da " + by;

    private static string Rule(ExplanationDecision decision)
    {
        var parts = new List<string>(3);
        if (decision.Capability.Length > 0)
        {
            parts.Add("regola " + decision.Capability);
        }

        if (decision.RiskClass.Length > 0)
        {
            parts.Add("rischio " + decision.RiskClass);
        }

        if (decision.Approved && decision.Reason.Length > 0)
        {
            parts.Add("motivo: " + decision.Reason);
        }

        return string.Join("; ", parts);
    }
}
