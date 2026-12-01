using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Budget;

/// <summary>TASK046C3: what was spent today and this month next to the owner's day and month limits (null = no limit); amounts only.</summary>
public sealed record BudgetSpendAgainstLimits(long DaySpentCents, long? PerDayCents, long MonthSpentCents, long? PerMonthCents);

/// <summary>WEEKLY1: the expenses summed over a window that ends on <paramref name="Today"/> (the local day of the read).</summary>
public sealed record BudgetWindowSpend(DateOnly Today, long SpentCents);

/// <summary>
/// Budget and accounting (TASK-042a): the owner's capital, expenses (one-off or recurring), revenue (collected is kept apart from
/// invoiced), reserve, the Mac Studio savings target and the owner-configured spend limits with their evaluator. It records and
/// decides only: no payment provider exists, and the assistant has no way to change a limit. Settings and entries change only
/// through owner-origin calls (anything else is refused and audited); every change and every evaluation goes to the audit ledger
/// without the free-text descriptions. Day and month windows are local calendar days of the injected <see cref="TimeProvider"/>.
/// </summary>
public sealed class BudgetService
{
    public const int LastEntriesInSummary = 50;
    public const int MaxTextLength = 60;
    public const int MaxDescriptionLength = 200;
    public const int MaxProjectLimits = 100;

    private const int MinYear = 2000;
    private const int MaxYear = 2100;
    private const string Actor = "assistant";

    private readonly BudgetStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    private readonly UsageGuard? _usage;

    /// <param name="usage">OBS1b: the per-mission and per-day usage caps; null (tests) leaves the spend decision to the owner's limits alone.</param>
    public BudgetService(BudgetStore store, AuditLedger audit, TimeProvider time, UsageGuard? usage = null)
    {
        _store = store;
        _audit = audit;
        _time = time;
        _usage = usage;
    }

    /// <summary>Refuses (and audits) every origin but the owner's (an owner command below the ASR confidence threshold is not the owner).</summary>
    public void RequireOwner(string action, ActionOrigin origin, string correlationId)
    {
        if (ChatTurnOrigin.IsOwner(origin))
        {
            return;
        }

        _audit.Write(
            actor: AssistantService.ActorLabelFor(origin),
            action: action,
            outcome: "deny",
            reason: "origine non proprietario",
            detail: $"correlation={correlationId} origin={OriginName(origin)}");
        throw new BudgetForbiddenException("Solo il titolare può usare il budget.");
    }

    public BudgetSummary GetSummary(ActionOrigin origin, string correlationId)
    {
        RequireOwner("budget.read", origin, correlationId);
        return Summarize(Today());
    }

    /// <summary>
    /// Read-only (no write, no audit): the same day and month sums <see cref="EvaluateSpend"/> compares with
    /// <see cref="BudgetLimits.PerDayCents"/> and <see cref="BudgetLimits.PerMonthCents"/>. Not owner-gated: it carries amounts only
    /// and serves the morning summary, which is itself served to the owner only.
    /// </summary>
    public BudgetSpendAgainstLimits GetSpendAgainstLimits()
    {
        var today = Today();
        var limits = _store.GetSettings().Limits;
        var entries = _store.List();
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return new BudgetSpendAgainstLimits(Spent(entries, today, today, null), limits.PerDayCents, Spent(entries, monthStart, monthEnd, null), limits.PerMonthCents);
    }

    /// <summary>
    /// WEEKLY1, read-only (no write, no audit): the expenses of the seven local calendar days D-6..D (D = today in the local zone),
    /// whatever the time of day. An entry carries a day, not a time, so the budget window is whole days; the weekly counts keep
    /// their exact instants window (now - 7 days, now] (recurring occurrences count like everywhere else).
    /// </summary>
    public BudgetWindowSpend GetSpendSince()
    {
        var today = Today();
        return new BudgetWindowSpend(today, Spent(_store.List(), today.AddDays(-6), today, null));
    }

    public BudgetEntry AddEntry(NewBudgetEntry request, ActionOrigin origin, string correlationId)
    {
        const string action = "budget.entry.add";
        RequireOwner(action, origin, correlationId);

        var kind = request.Kind;
        if (kind is null || !BudgetEntryKinds.All.Contains(kind))
        {
            throw new BudgetValidationException("Tipo di voce sconosciuto: usa spesa, incasso, fattura emessa o accantonamento.");
        }

        var recurrence = request.Recurrence ?? BudgetRecurrences.None;
        if (!BudgetRecurrences.All.Contains(recurrence))
        {
            throw new BudgetValidationException("Ricorrenza sconosciuta: usa nessuna, mensile o annuale.");
        }

        if (recurrence != BudgetRecurrences.None && kind != BudgetEntryKinds.Expense)
        {
            throw new BudgetValidationException("Solo una spesa può essere ricorrente.");
        }

        var cents = BudgetMoney.ToCents(request.AmountEur, "Importo", allowZero: false);
        var date = request.Date ?? Today();
        if (date.Year is < MinYear or > MaxYear)
        {
            throw new BudgetValidationException($"Data non valida: l'anno deve essere fra {MinYear} e {MaxYear}.");
        }

        var entry = new BudgetEntry(
            BudgetStore.NewEntryId(),
            kind,
            cents,
            recurrence,
            date,
            Clean(request.Description, "Descrizione", MaxDescriptionLength, required: true)!,
            Clean(request.Project, "Progetto", MaxTextLength, required: false),
            Clean(request.Category, "Categoria", MaxTextLength, required: false),
            _time.GetUtcNow());

        lock (_gate)
        {
            // The allow audit runs inside the store transaction: when it fails nothing is stored and the caller sees the failure.
            // Ids, kind, amount, date and project only: never the description.
            _store.Insert(entry, () => _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: action,
                outcome: "ok",
                detail: $"correlation={correlationId} origin={OriginName(origin)} id={entry.Id} kind={kind} amount={BudgetMoney.Plain(cents)} recurrence={recurrence} date={date:yyyy-MM-dd}"
                    + (entry.Project is not null ? $" project={entry.Project}" : "")));
        }

        return entry;
    }

    /// <summary>Deletes an entry (which also releases a reserve); false when it does not exist.</summary>
    public bool DeleteEntry(string id, ActionOrigin origin, string correlationId)
    {
        const string action = "budget.entry.delete";
        RequireOwner(action, origin, correlationId);

        lock (_gate)
        {
            var entry = _store.Get(id);
            // The allow audit runs inside the store transaction: when it fails the entry stays and the caller sees the failure.
            return entry is not null && _store.Delete(id, () => _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: action,
                outcome: "ok",
                detail: $"correlation={correlationId} origin={OriginName(origin)} id={entry.Id} kind={entry.Kind} amount={BudgetMoney.Plain(entry.AmountCents)} recurrence={entry.Recurrence} date={entry.Date:yyyy-MM-dd}"
                    + (entry.Project is not null ? $" project={entry.Project}" : "")));
        }
    }

    /// <summary>Replaces the settings as a whole and audits the old and new values of every field that changed.</summary>
    public BudgetSettings UpdateSettings(BudgetSettingsUpdate update, ActionOrigin origin, string correlationId)
    {
        const string action = "budget.settings.update";
        RequireOwner(action, origin, correlationId);

        if (!BudgetMoney.TryParseMode(update.Mode, out var mode))
        {
            throw new BudgetValidationException("Modalità sconosciuta: usa chiedi sempre, entro i limiti, senza conferma o vietata.");
        }

        var projects = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, euros) in update.PerProjectMonthEur ?? new Dictionary<string, decimal>())
        {
            var project = Clean(name, "Progetto", MaxTextLength, required: true)!;
            if (projects.Count >= MaxProjectLimits)
            {
                throw new BudgetValidationException($"Troppi limiti per progetto: al massimo {MaxProjectLimits}.");
            }

            if (!projects.TryAdd(project, BudgetMoney.ToCents(euros, $"Limite del progetto {project}", allowZero: true)))
            {
                throw new BudgetValidationException($"Il progetto {project} compare più volte.");
            }
        }

        var updated = new BudgetSettings(
            BudgetMoney.ToCents(update.CapitalEur, "Capitale", allowZero: true),
            mode,
            new BudgetLimits(
                OptionalCents(update.PerOperationEur, "Limite per operazione"),
                OptionalCents(update.PerDayEur, "Limite giornaliero"),
                OptionalCents(update.PerMonthEur, "Limite mensile"),
                projects),
            Clean(update.TargetName, "Nome dell'obiettivo", MaxTextLength, required: true)!,
            BudgetMoney.ToCents(update.TargetEur, "Obiettivo", allowZero: true));

        lock (_gate)
        {
            var old = _store.GetSettings();
            // The allow audit runs inside the store transaction: when it fails the old settings stay and the caller sees the failure.
            _store.SaveSettings(updated, _time.GetUtcNow(), () => _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: action,
                outcome: "ok",
                detail: $"correlation={correlationId} origin={OriginName(origin)} {Diff(old, updated)}"));
        }

        return updated;
    }

    /// <summary>
    /// Decides a spend against the owner's mode and limits and audits the decision (<c>budget.spend_check</c>). It is read-only and
    /// pays nothing. Forbidden denies; ask-always requires approval; no-confirm allows whatever the limits; within-limit allows only
    /// when the amount fits every configured limit (a null limit is skipped) and otherwise requires approval, never denies.
    /// </summary>
    /// <param name="now">Moment of the spend, converted to the local time zone for the day and month windows (default: the clock).</param>
    public SpendEvaluation EvaluateSpend(decimal amountEur, string? project, DateTimeOffset? now = null, ActionOrigin? origin = null, string? correlationId = null, long estimateTokens = 0, string? model = null)
    {
        var cents = BudgetMoney.ToCents(amountEur, "Importo", allowZero: false);
        var projectName = Clean(project, "Progetto", MaxTextLength, required: false);
        var today = now is { } at ? Day(TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone)) : Today();

        var evaluation = Evaluate(cents, projectName, today);
        if (evaluation.Decision == SpendDecision.Allowed && _usage is not null)
        {
            // OBS1b: the owner's mission/day usage caps; an unreadable cap store fails closed (ask), never allows.
            try
            {
                evaluation = _usage.Check(cents, estimateTokens, today, UsageScope.Current, _store.GetSettings().Mode == SpendMode.WithinLimit, model) ?? evaluation;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                evaluation = Ask("I tetti di utilizzo non sono leggibili.", cents, "usage_unavailable");
            }
        }

        _audit.Write(
            actor: origin is null ? Actor : AssistantService.ActorLabelFor(origin),
            action: "budget.spend_check",
            outcome: evaluation.Decision switch
            {
                SpendDecision.Allowed => "allow",
                SpendDecision.RequiresApproval => "require_approval",
                _ => "deny",
            },
            reason: evaluation.Reason,
            detail: $"correlation={correlationId ?? "-"} origin={(origin is null ? "internal" : OriginName(origin))} amount={BudgetMoney.Plain(cents)}"
                + (projectName is not null ? $" project={projectName}" : "")
                + (evaluation.Limit is not null ? $" limit={evaluation.Limit}" : ""));
        return evaluation;
    }

    /// <summary>
    /// TASK-042b: books what a paid model call cost, as an expense under <paramref name="project"/> and <paramref name="category"/>.
    /// An internal system recording, deliberately NOT owner-gated (the money is already spent, refusing to write it down would hide
    /// it) and exposed by no endpoint: only code of this assembly that just made a paid call reaches it. The amount is rounded UP to
    /// the cent and is never below one cent. The audit gets the model, amount and correlation, never any prompt or answer text.
    /// </summary>
    /// <param name="model">The configured model id (validated by <c>ModelRoutingSettings</c>: no spaces or control characters).</param>
    /// <param name="entryId">When set, the booking is idempotent: an entry with this id already in the ledger is returned and nothing is booked again (a retried deferred booking).</param>
    internal BudgetEntry RecordModelSpend(string model, decimal amountEur, string project, string category, string correlationId, string? missionId = null, long inputTokens = 0, long outputTokens = 0, string? entryId = null)
    {
        const decimal MaxEur = BudgetMoney.MaxCents / 100m;
        var cents = amountEur >= MaxEur
            ? BudgetMoney.MaxCents
            : amountEur > 0 ? Math.Max(1L, decimal.ToInt64(Math.Ceiling(amountEur * 100m))) : 1L;
        var entry = new BudgetEntry(
            entryId ?? BudgetStore.NewEntryId(),
            BudgetEntryKinds.Expense,
            cents,
            BudgetRecurrences.None,
            Today(),
            $"Chiamata modello {model}",
            Clean(project, "Progetto", MaxTextLength, required: false),
            Clean(category, "Categoria", MaxTextLength, required: false),
            _time.GetUtcNow());

        lock (_gate)
        {
            if (entryId is not null && _store.Get(entryId) is { } booked)
            {
                // A retried deferred booking (BUDGETALERT1): when the first pass inserted the row but its audit never landed, write it now (ids only).
                if (!HasModelSpendRecord(booked.Id))
                {
                    WriteModelSpend(correlationId, model, booked);
                }

                return booked;
            }

            _store.Insert(entry);
        }

        RecordUsage(model, entry, missionId ?? UsageScope.Current, inputTokens, outputTokens);
        WriteModelSpend(correlationId, model, entry);
        return entry;
    }

    private void WriteModelSpend(string correlationId, string model, BudgetEntry entry) =>
        _audit.Write(
            actor: Actor,
            action: "budget.model_spend",
            outcome: "ok",
            detail: $"correlation={correlationId} model={model} id={entry.Id} amount={BudgetMoney.Plain(entry.AmountCents)}"
                + (entry.Project is not null ? $" project={entry.Project}" : ""));

    /// <summary>How many of the newest ledger records a retried deferred booking looks through for its own model_spend record.</summary>
    private const int ModelSpendWindow = 5000;

    /// <summary>
    /// Whether the model_spend audit of <paramref name="entryId"/> is already in the recent ledger. When the ledger cannot be read (one unparsable
    /// line in the window) the answer is "no": a duplicate line beats a deferred marker that retries for ever.
    /// </summary>
    private bool HasModelSpendRecord(string entryId)
    {
        try
        {
            return _audit.ReadRecent(ModelSpendWindow).Any(r => r.Action == "budget.model_spend" && r.Outcome == "ok"
                && r.Detail.Split(' ').Contains($"id={entryId}", StringComparer.Ordinal));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>OBS1 follow-up: tokens of a run that costs nothing per use (a subscription executor); no ledger entry. Never throws.</summary>
    internal void RecordTokenUsage(string source, long inputTokens, long outputTokens)
    {
        if (_usage is null)
        {
            return;
        }

        try
        {
            _usage.RecordTokens(source, inputTokens, outputTokens);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: Actor, action: "budget.usage_unknown", outcome: "error", detail: $"source={source} cause={ex.GetType().Name}");
        }
    }

    /// <summary>OBS1b: books the actual tokens and cost against the mission and the day and raises the 80% alert. Never throws: the spend itself is already booked.</summary>
    private void RecordUsage(string source, BudgetEntry entry, string? missionId, long inputTokens, long outputTokens)
    {
        if (_usage is null)
        {
            return;
        }

        try
        {
            var today = Today();
            var daySpent = Spent(_store.List(), today, today, null);
            _usage.Record(source, inputTokens, outputTokens, entry.AmountCents, today, missionId, daySpent, _store.GetSettings().Limits.PerDayCents ?? 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: Actor, action: "budget.usage_unknown", outcome: "error", detail: $"source={source} cause={ex.GetType().Name}");
        }
    }

    private SpendEvaluation Evaluate(long cents, string? project, DateOnly today)
    {
        var settings = _store.GetSettings();
        switch (settings.Mode)
        {
            case SpendMode.Forbidden:
                return new SpendEvaluation(SpendDecision.Denied, "Le spese sono vietate dalle impostazioni del titolare.", cents, "mode");
            case SpendMode.AskAlways:
                return new SpendEvaluation(SpendDecision.RequiresApproval, "Le impostazioni richiedono l'approvazione del titolare per ogni spesa.", cents, "mode");
            case SpendMode.NoConfirm:
                return new SpendEvaluation(SpendDecision.Allowed, "Nessuna conferma richiesta dalle impostazioni del titolare.", cents, null);
        }

        var limits = settings.Limits;
        if (limits.PerOperationCents is { } perOperation && cents > perOperation)
        {
            return Ask($"L'importo {BudgetMoney.Format(cents)} supera il limite per operazione di {BudgetMoney.Format(perOperation)}.", cents, "per_operation");
        }

        var entries = _store.List();
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (limits.PerDayCents is { } perDay)
        {
            var spent = Spent(entries, today, today, null);
            if (checked(spent + cents) > perDay)
            {
                return Ask($"Con {BudgetMoney.Format(spent)} già spesi oggi, {BudgetMoney.Format(cents)} superano il limite giornaliero di {BudgetMoney.Format(perDay)}.", cents, "per_day");
            }
        }

        if (limits.PerMonthCents is { } perMonth)
        {
            var spent = Spent(entries, monthStart, monthEnd, null);
            if (checked(spent + cents) > perMonth)
            {
                return Ask($"Con {BudgetMoney.Format(spent)} già spesi questo mese, {BudgetMoney.Format(cents)} superano il limite mensile di {BudgetMoney.Format(perMonth)}.", cents, "per_month");
            }
        }

        if (project is not null && limits.PerProjectMonthCents.TryGetValue(project, out var perProject))
        {
            var spent = Spent(entries, monthStart, monthEnd, project);
            if (checked(spent + cents) > perProject)
            {
                return Ask($"Con {BudgetMoney.Format(spent)} già spesi questo mese per il progetto {project}, {BudgetMoney.Format(cents)} superano il limite di {BudgetMoney.Format(perProject)}.", cents, "per_project");
            }
        }

        return new SpendEvaluation(SpendDecision.Allowed, "L'importo rientra nei limiti fissati dal titolare.", cents, null);
    }

    private static SpendEvaluation Ask(string reason, long cents, string limit) =>
        new(SpendDecision.RequiresApproval, reason + " Serve l'approvazione del titolare.", cents, limit);

    private BudgetSummary Summarize(DateOnly today)
    {
        var settings = _store.GetSettings();
        var entries = _store.List();

        long collected = 0, invoicedOpen = 0, oneOff = 0, recurringToDate = 0, reserved = 0, recurringMonthlyTwelfths = 0;
        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case BudgetEntryKinds.RevenueInvoiced:
                    // Never in the balance: it only becomes money when a "collected" entry is recorded.
                    invoicedOpen = checked(invoicedOpen + entry.AmountCents);
                    break;
                case BudgetEntryKinds.RevenueCollected when entry.Date <= today:
                    collected = checked(collected + entry.AmountCents);
                    break;
                case BudgetEntryKinds.Reserve when entry.Date <= today:
                    reserved = checked(reserved + entry.AmountCents);
                    break;
                case BudgetEntryKinds.Expense when entry.Date <= today:
                    if (entry.Recurrence == BudgetRecurrences.None)
                    {
                        oneOff = checked(oneOff + entry.AmountCents);
                    }
                    else
                    {
                        recurringToDate = checked(recurringToDate + (Occurrences(entry, today).Count() * entry.AmountCents));
                        // Monthly-equivalent in twelfths of a cent: a yearly expense counts for one twelfth, rounded once at the end.
                        recurringMonthlyTwelfths = checked(recurringMonthlyTwelfths + (entry.AmountCents * (entry.Recurrence == BudgetRecurrences.Monthly ? 12 : 1)));
                    }

                    break;
            }
        }

        var balance = checked(settings.CapitalCents + collected - oneOff - recurringToDate);
        var available = checked(balance - reserved);
        return new BudgetSummary(
            settings.CapitalCents,
            balance,
            collected,
            invoicedOpen,
            oneOff,
            recurringToDate,
            (recurringMonthlyTwelfths + 6) / 12,
            reserved,
            available,
            Target(settings, available),
            settings,
            entries.Take(LastEntriesInSummary).ToList());
    }

    private static BudgetTarget Target(BudgetSettings settings, long available)
    {
        if (settings.TargetCents <= 0)
        {
            return new BudgetTarget(settings.TargetName, 0, false, 0, 0);
        }

        var distance = Math.Max(0, settings.TargetCents - available);
        var progress = Math.Clamp((double)Math.Round(available * 100m / settings.TargetCents, 1), 0, 100);
        return new BudgetTarget(settings.TargetName, settings.TargetCents, true, distance, progress);
    }

    /// <summary>Total of the expenses (recurring occurrences included) dated within <paramref name="from"/>..<paramref name="to"/>.</summary>
    private static long Spent(IReadOnlyList<BudgetEntry> entries, DateOnly from, DateOnly to, string? project)
    {
        long total = 0;
        foreach (var entry in entries)
        {
            if (entry.Kind != BudgetEntryKinds.Expense
                || (project is not null && !string.Equals(entry.Project, project, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var inWindow = Occurrences(entry, to).Count(date => date >= from);
            total = checked(total + (inWindow * entry.AmountCents));
        }

        return total;
    }

    /// <summary>
    /// The dates an expense falls due, from its start date up to and including <paramref name="through"/>. A recurring one counts the
    /// start month itself and then every month (or year) after it, each date computed from the start so a 31st never drifts.
    /// </summary>
    private static IEnumerable<DateOnly> Occurrences(BudgetEntry entry, DateOnly through)
    {
        var step = BudgetRecurrences.MonthsBetween(entry.Recurrence);
        if (step == 0)
        {
            if (entry.Date <= through)
            {
                yield return entry.Date;
            }

            yield break;
        }

        for (var n = 0; ; n++)
        {
            var due = entry.Date.AddMonths(n * step);
            if (due > through)
            {
                yield break;
            }

            yield return due;
        }
    }

    private DateOnly Today() => Day(_time.GetLocalNow());

    private static DateOnly Day(DateTimeOffset local) => DateOnly.FromDateTime(local.DateTime);

    private static long? OptionalCents(decimal? euros, string field) =>
        euros is { } value ? BudgetMoney.ToCents(value, field, allowZero: true) : null;

    private static string? Clean(string? value, string field, int maxLength, bool required)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return required ? throw new BudgetValidationException($"{field}: valore obbligatorio.") : null;
        }

        if (text.Length > maxLength || text.Any(char.IsControl))
        {
            throw new BudgetValidationException($"{field}: al massimo {maxLength} caratteri, senza caratteri di controllo.");
        }

        return text;
    }

    private static string Diff(BudgetSettings old, BudgetSettings updated)
    {
        var changes = new StringBuilder();
        void Add(string name, string before, string after)
        {
            if (before != after)
            {
                changes.Append(CultureInfo.InvariantCulture, $"{name}={before}->{after} ");
            }
        }

        static string Limit(long? cents) => cents is { } value ? BudgetMoney.Plain(value) : "unlimited";
        Add("capital", BudgetMoney.Plain(old.CapitalCents), BudgetMoney.Plain(updated.CapitalCents));
        Add("mode", BudgetMoney.ModeName(old.Mode), BudgetMoney.ModeName(updated.Mode));
        Add("per_operation", Limit(old.Limits.PerOperationCents), Limit(updated.Limits.PerOperationCents));
        Add("per_day", Limit(old.Limits.PerDayCents), Limit(updated.Limits.PerDayCents));
        Add("per_month", Limit(old.Limits.PerMonthCents), Limit(updated.Limits.PerMonthCents));
        foreach (var project in old.Limits.PerProjectMonthCents.Keys.Union(updated.Limits.PerProjectMonthCents.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            Add(
                $"project[{project}]",
                old.Limits.PerProjectMonthCents.TryGetValue(project, out var before) ? BudgetMoney.Plain(before) : "none",
                updated.Limits.PerProjectMonthCents.TryGetValue(project, out var after) ? BudgetMoney.Plain(after) : "none");
        }

        Add("target_name", old.TargetName, updated.TargetName);
        Add("target", BudgetMoney.Plain(old.TargetCents), BudgetMoney.Plain(updated.TargetCents));
        return changes.Length == 0 ? "unchanged" : changes.ToString().TrimEnd();
    }

    private static string OriginName(ActionOrigin origin) => JsonSerializer.Serialize(origin.Type, RyzhukJson.Options).Trim('"');
}
