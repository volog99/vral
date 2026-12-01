using System.Globalization;

namespace Ryzhuk.Assistant.Core.Budget;

/// <summary>The kinds of budget entry (TASK-042a). Wire values are the snake_case strings.</summary>
public static class BudgetEntryKinds
{
    public const string Expense = "expense";
    public const string RevenueCollected = "revenue_collected";
    public const string RevenueInvoiced = "revenue_invoiced";
    public const string Reserve = "reserve";

    public static IReadOnlyList<string> All { get; } = [Expense, RevenueCollected, RevenueInvoiced, Reserve];
}

/// <summary>How often an expense repeats. Only expenses can recur; every other kind is <see cref="None"/>.</summary>
public static class BudgetRecurrences
{
    public const string None = "none";
    public const string Monthly = "monthly";
    public const string Yearly = "yearly";

    public static IReadOnlyList<string> All { get; } = [None, Monthly, Yearly];

    /// <summary>Months between two occurrences (0 = not recurring).</summary>
    public static int MonthsBetween(string recurrence) => recurrence switch
    {
        Monthly => 1,
        Yearly => 12,
        _ => 0,
    };
}

/// <summary>The global mode of the action type "spesa": who decides about a spend. Wire values are the snake_case strings.</summary>
public enum SpendMode
{
    AskAlways,
    WithinLimit,
    NoConfirm,
    Forbidden,
}

public enum SpendDecision
{
    Allowed,
    RequiresApproval,
    Denied,
}

/// <summary>One recorded movement. Money is integer cents; <see cref="Date"/> is the local calendar day it counts from.</summary>
public sealed record BudgetEntry(
    string Id,
    string Kind,
    long AmountCents,
    string Recurrence,
    DateOnly Date,
    string Description,
    string? Project,
    string? Category,
    DateTimeOffset CreatedAt);

/// <summary>
/// The owner-configured spend limits. Every limit is optional (null = unlimited); there is no built-in cap anywhere else. A
/// project that has no entry in <see cref="PerProjectMonthCents"/> has no project limit.
/// </summary>
public sealed record BudgetLimits(
    long? PerOperationCents,
    long? PerDayCents,
    long? PerMonthCents,
    IReadOnlyDictionary<string, long> PerProjectMonthCents);

/// <summary>The settings row: capital, spend mode and limits, and the named savings target (0 = not set).</summary>
public sealed record BudgetSettings(
    long CapitalCents,
    SpendMode Mode,
    BudgetLimits Limits,
    string TargetName,
    long TargetCents)
{
    public const long DefaultCapitalCents = 10_000;
    public const string DefaultTargetName = "Mac Studio";

    /// <summary>
    /// Seeded on a fresh database: 100 EUR of capital, mode within-limit with every limit at 0, so each spend asks for approval until
    /// the owner sets limits (asking is not a block), and a "Mac Studio" target that is not set yet.
    /// </summary>
    public static BudgetSettings Default { get; } = new(
        DefaultCapitalCents,
        SpendMode.WithinLimit,
        new BudgetLimits(0, 0, 0, new Dictionary<string, long>()),
        DefaultTargetName,
        0);
}

public sealed record BudgetTarget(string Name, long AmountCents, bool IsSet, long DistanceCents, double ProgressPercent);

public sealed record BudgetSummary(
    long CapitalCents,
    long BalanceCents,
    long CollectedCents,
    long InvoicedOpenCents,
    long ExpensesOneOffCents,
    long ExpensesRecurringToDateCents,
    long RecurringMonthlyCents,
    long ReservedCents,
    long AvailableCents,
    BudgetTarget Target,
    BudgetSettings Settings,
    IReadOnlyList<BudgetEntry> Entries);

public sealed record SpendEvaluation(SpendDecision Decision, string Reason, long AmountCents, string? Limit);

/// <summary>What the owner submits to record an entry (decimal euros; validated by <see cref="BudgetService"/>).</summary>
public sealed record NewBudgetEntry(
    string? Kind,
    decimal AmountEur,
    DateOnly? Date,
    string? Description,
    string? Project,
    string? Category,
    string? Recurrence);

/// <summary>What the owner submits as the whole settings (a full replacement: an absent limit is stored as unlimited).</summary>
public sealed record BudgetSettingsUpdate(
    decimal CapitalEur,
    string? Mode,
    decimal? PerOperationEur,
    decimal? PerDayEur,
    decimal? PerMonthEur,
    IReadOnlyDictionary<string, decimal>? PerProjectMonthEur,
    string? TargetName,
    decimal TargetEur);

/// <summary>The input is not acceptable (HTTP 400, nothing stored). The message is Italian and safe to show.</summary>
public sealed class BudgetValidationException(string message) : Exception(message);

/// <summary>The caller is not the owner (HTTP 403, audited, nothing changed).</summary>
public sealed class BudgetForbiddenException(string message) : Exception(message);

/// <summary>Euro/cent conversion and the wire names of <see cref="SpendMode"/>. Money is never a floating-point number.</summary>
public static class BudgetMoney
{
    /// <summary>One billion euros: the upper bound of every amount, limit, capital and target.</summary>
    public const long MaxCents = 100_000_000_000;

    public static string ModeName(SpendMode mode) => mode switch
    {
        SpendMode.AskAlways => "ask_always",
        SpendMode.WithinLimit => "within_limit",
        SpendMode.NoConfirm => "no_confirm",
        SpendMode.Forbidden => "forbidden",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static bool TryParseMode(string? name, out SpendMode mode)
    {
        mode = name switch
        {
            "ask_always" => SpendMode.AskAlways,
            "within_limit" => SpendMode.WithinLimit,
            "no_confirm" => SpendMode.NoConfirm,
            "forbidden" => SpendMode.Forbidden,
            _ => (SpendMode)(-1),
        };
        return Enum.IsDefined(mode);
    }

    /// <summary>Euros with at most two decimals to cents; rejects negatives, zero (unless allowed) and anything above a billion.</summary>
    public static long ToCents(decimal euros, string field, bool allowZero)
    {
        if (euros < 0 || (euros == 0 && !allowZero))
        {
            throw new BudgetValidationException($"{field}: l'importo deve essere {(allowZero ? "zero o più" : "maggiore di zero")}.");
        }

        if (euros > MaxCents / 100m)
        {
            throw new BudgetValidationException($"{field}: l'importo supera il massimo consentito (1.000.000.000 €).");
        }

        if (decimal.Round(euros, 2) != euros)
        {
            throw new BudgetValidationException($"{field}: l'importo ammette al massimo due decimali.");
        }

        return decimal.ToInt64(euros * 100m);
    }

    public static decimal ToEuros(long cents) => cents / 100m;

    /// <summary>Italian decimal comma without any culture dependency, for the reasons shown to the owner: "51,00 €".</summary>
    public static string Format(long cents)
    {
        var sign = cents < 0 ? "-" : "";
        var abs = cents < 0 ? -(decimal)cents : cents;
        var euros = decimal.Truncate(abs / 100m);
        var rest = (long)(abs - (euros * 100m));
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{euros:0},{rest:00} €");
    }

    /// <summary>Plain invariant "51.00" for audit rows.</summary>
    public static string Plain(long cents) => ToEuros(cents).ToString("0.00", CultureInfo.InvariantCulture);
}
