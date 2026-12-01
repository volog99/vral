using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Budget;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// TASK-042b: the <c>Chat:Routing</c> section. With <see cref="StrongModel"/> unset (the shipped default) every answer stays on the
/// local Ollama chain, exactly as before routing existed. With it set, the owner's hard questions go to that model through Ryzhuk OS,
/// but only after the owner's spend limits allow it (or the owner approves).
/// </summary>
public sealed partial class ModelRoutingSettings
{
    public const string DefaultStrongRole = "chat";
    public const int DefaultHardMinChars = 600;
    public const decimal DefaultEstimatedCostPerCallEur = 0.05m;
    public const string DefaultBudgetName = "modelli";

    private static readonly string[] DefaultHardKeywords =
        ["analizza", "confronta", "progetta", "strategia", "architettura", "dimostra", "pianifica", "valuta i rischi"];

    private static readonly string[] DefaultStrongHints = ["modello forte", "modello potente", "usa il modello forte"];

    private static readonly string[] DefaultLocalHints = ["modello locale", "usa il locale"];

    /// <summary>The stronger (paid) model id Ryzhuk OS is asked for. Null or blank = routing off.</summary>
    public string? StrongModel { get; set; }

    /// <summary>Routing role sent to Ryzhuk OS with the strong call.</summary>
    public string StrongRole { get; set; } = DefaultStrongRole;

    /// <summary>A question of at least this many characters (trimmed) is hard.</summary>
    public int HardMinChars { get; set; } = DefaultHardMinChars;

    /// <summary>Words or phrases that make a question hard. Null = the built-in default (kept null on purpose: the binder APPENDS to a pre-filled array).</summary>
    public string[]? HardKeywords { get; set; }

    /// <summary>Owner phrases that force the strong model. Null = the built-in default.</summary>
    public string[]? StrongHints { get; set; }

    /// <summary>Owner phrases that force the local model (checked before <see cref="StrongHints"/>). Null = the built-in default.</summary>
    public string[]? LocalHints { get; set; }

    /// <summary>What one strong answer is expected to cost: the amount checked against the spend limits and the cap sent to Ryzhuk OS.</summary>
    public decimal EstimatedCostPerCallEur { get; set; } = DefaultEstimatedCostPerCallEur;

    /// <summary>Converts a price-list estimate (USD) to euro when the response carries no <c>cost_eur</c>.</summary>
    public decimal UsdToEurRate { get; set; } = 1.0m;

    /// <summary>Budget project the strong calls are checked and recorded under.</summary>
    public string BudgetProject { get; set; } = DefaultBudgetName;

    /// <summary>Budget category of the recorded expense.</summary>
    public string BudgetCategory { get; set; } = DefaultBudgetName;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(StrongModel);

    public IReadOnlyList<string> EffectiveHardKeywords => HardKeywords ?? DefaultHardKeywords;

    public IReadOnlyList<string> EffectiveStrongHints => StrongHints ?? DefaultStrongHints;

    public IReadOnlyList<string> EffectiveLocalHints => LocalHints ?? DefaultLocalHints;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/@+-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModelIdPattern();

    /// <summary>Throws <see cref="InvalidOperationException"/> naming the bad key.</summary>
    public void Validate()
    {
        if (IsEnabled && !ModelIdPattern().IsMatch(StrongModel!.Trim()))
        {
            throw new InvalidOperationException("Chat:Routing:StrongModel deve essere un identificativo di modello senza spazi (al massimo 100 caratteri).");
        }

        if (string.IsNullOrWhiteSpace(StrongRole) || StrongRole.Length > BudgetService.MaxTextLength || StrongRole.Any(char.IsControl))
        {
            throw new InvalidOperationException("Chat:Routing:StrongRole e' obbligatorio (al massimo 60 caratteri).");
        }

        if (HardMinChars < 1)
        {
            throw new InvalidOperationException("Chat:Routing:HardMinChars deve essere almeno 1.");
        }

        if (EstimatedCostPerCallEur <= 0 || decimal.Round(EstimatedCostPerCallEur, 2) != EstimatedCostPerCallEur || EstimatedCostPerCallEur > 1000m)
        {
            throw new InvalidOperationException("Chat:Routing:EstimatedCostPerCallEur deve essere positivo, con al massimo due decimali, e non oltre 1000.");
        }

        if (UsdToEurRate <= 0 || UsdToEurRate > 100m)
        {
            throw new InvalidOperationException("Chat:Routing:UsdToEurRate deve essere positivo e non oltre 100.");
        }

        ValidateName(BudgetProject, "BudgetProject");
        ValidateName(BudgetCategory, "BudgetCategory");
        ValidateList(HardKeywords, "HardKeywords");
        ValidateList(StrongHints, "StrongHints");
        ValidateList(LocalHints, "LocalHints");
    }

    private static void ValidateName(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > BudgetService.MaxTextLength || value.Any(char.IsControl))
        {
            throw new InvalidOperationException($"Chat:Routing:{key} e' obbligatorio (al massimo {BudgetService.MaxTextLength} caratteri).");
        }
    }

    private static void ValidateList(string[]? values, string key)
    {
        if (values is not null && values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 100))
        {
            throw new InvalidOperationException($"Chat:Routing:{key} non puo' contenere voci vuote o oltre 100 caratteri.");
        }
    }
}
