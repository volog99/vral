using Microsoft.AspNetCore.Builder;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-042a: the owner's budget. <c>GET /budget</c> is the summary, <c>POST /budget/entries</c> and
/// <c>DELETE /budget/entries/{id}</c> record and remove entries, <c>PUT /budget/settings</c> replaces capital, spend mode, limits
/// and the savings target, <c>POST /budget/spend-check</c> evaluates a spend against them (read-only, audited). Amounts are decimal
/// euros with at most two decimals. All of them sit behind the owner bearer middleware and refuse every origin but
/// <c>owner_command</c> in <see cref="BudgetService"/> (403, audited): the assistant has no route, tool or chat action that
/// changes a limit. Invalid input is a 400 and nothing is stored.
/// </summary>
public static class BudgetEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/budget", (HttpRequest request, AssistantService assistant, BudgetService budget) =>
            Run(request, assistant, (origin, correlation) => Results.Ok(ToJson(budget.GetSummary(origin, correlation)))));

        group.MapPost("/budget/entries", async (HttpRequest request, AssistantService assistant, BudgetService budget, CancellationToken ct) =>
        {
            var (body, rejected) = await ReadAsync<EntryRequest>(request, ct);
            return rejected ?? Run(request, assistant, (origin, correlation) =>
            {
                var entry = budget.AddEntry(
                    new NewBudgetEntry(body!.Kind, body.AmountEur ?? 0m, body.Date, body.Description, body.Project, body.Category, body.Recurrence),
                    origin,
                    correlation);
                return Results.Json(ToJson(entry), statusCode: StatusCodes.Status201Created);
            });
        });

        group.MapDelete("/budget/entries/{id}", (string id, HttpRequest request, AssistantService assistant, BudgetService budget) =>
            Run(request, assistant, (origin, correlation) =>
                budget.DeleteEntry(id, origin, correlation) ? Results.NoContent() : ApiHelpers.NotFound("Voce non trovata.")));

        group.MapPut("/budget/settings", async (HttpRequest request, AssistantService assistant, BudgetService budget, CancellationToken ct) =>
        {
            var (body, rejected) = await ReadAsync<SettingsRequest>(request, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            if (body!.Capital is null || body.Mode is null || body.Limits is null || body.Target is null || body.Target.AmountEur is null)
            {
                return ApiHelpers.BadRequest("Servono capital, mode, limits e target (name, amount_eur): le impostazioni si sostituiscono per intero.");
            }

            return Run(request, assistant, (origin, correlation) =>
            {
                var saved = budget.UpdateSettings(
                    new BudgetSettingsUpdate(
                        body.Capital.Value,
                        body.Mode,
                        body.Limits.PerOperation,
                        body.Limits.PerDay,
                        body.Limits.PerMonth,
                        body.Limits.PerProject,
                        body.Target.Name,
                        body.Target.AmountEur.Value),
                    origin,
                    correlation);
                return Results.Ok(ToJson(saved));
            });
        });

        // OBS1b: the owner's usage caps (per mission EUR/tokens, per day tokens; null = not set) and the 80% alerts raised so far.
        group.MapGet("/budget/usage", (HttpRequest request, AssistantService assistant, BudgetService budget, UsageGuard usage, TimeProvider time) =>
            Run(request, assistant, (origin, correlation) =>
            {
                budget.RequireOwner("budget.usage", origin, correlation);
                var local = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
                if (!TryParseDay(request.Query["from"], new DateOnly(local.Year, local.Month, 1), out var from)
                    || !TryParseDay(request.Query["to"], new DateOnly(local.Year, local.Month, DateTime.DaysInMonth(local.Year, local.Month)), out var to)
                    || from > to)
                {
                    return ApiHelpers.BadRequest("Date non valide: usa from e to come AAAA-MM-GG, con from non dopo to.");
                }

                var caps = usage.GetCaps();
                return Results.Ok(new
                {
                    caps = new { mission_eur = Euros(caps.MissionCents), mission_tokens = caps.MissionTokens, day_tokens = caps.DayTokens },
                    by_model = usage.ByModel(from, to)
                        .Select(m => new { source = m.Source, calls = m.Calls, tokens_in = m.TokensIn, tokens_out = m.TokensOut, cost_eur = BudgetMoney.ToEuros(m.Cents) })
                        .ToList(),
                    alerts = usage.Alerts(50).Select(a => new { scope = a.Scope, subject = a.Subject, metric = a.Metric, used = a.Used, cap = a.Cap, at = a.At }).ToList(),
                });
            }));

        group.MapPut("/budget/usage-caps", async (HttpRequest request, AssistantService assistant, UsageGuard usage, CancellationToken ct) =>
        {
            var (body, rejected) = await ReadAsync<UsageCapsRequest>(request, ct);
            return rejected ?? Run(request, assistant, (origin, correlation) =>
            {
                usage.SetCaps(
                    new UsageCaps(
                        body!.MissionEur is { } eur ? BudgetMoney.ToCents(eur, "Tetto per missione", allowZero: true) : null,
                        body.MissionTokens,
                        body.DayTokens),
                    origin,
                    correlation);
                return Results.NoContent();
            });
        });

        // SERVIZI1B: the owner's daily EUR cap per model id and what each capped model spent today.
        group.MapGet("/budget/model-caps", (HttpRequest request, AssistantService assistant, BudgetService budget, UsageGuard usage, TimeProvider time) =>
            Run(request, assistant, (origin, correlation) =>
            {
                budget.RequireOwner("budget.model_caps", origin, correlation);
                var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
                return Results.Ok(new
                {
                    items = usage.GetModelCaps()
                        .Select(cap => new { model_id = cap.Key, day_eur = BudgetMoney.ToEuros(cap.Value), spent_today_eur = BudgetMoney.ToEuros(usage.ModelDayCents(cap.Key, today)) })
                        .ToList(),
                });
            }));

        group.MapPut("/budget/model-caps", async (HttpRequest request, AssistantService assistant, UsageGuard usage, CancellationToken ct) =>
        {
            var (body, rejected) = await ReadAsync<ModelCapRequest>(request, ct);
            return rejected ?? Run(request, assistant, (origin, correlation) =>
            {
                usage.SetModelCap(
                    body!.ModelId ?? "",
                    body.DayEur is { } eur ? BudgetMoney.ToCents(eur, "Tetto giornaliero del modello", allowZero: true) : null,
                    origin,
                    correlation);
                return Results.NoContent();
            });
        });

        group.MapPost("/budget/spend-check", async (HttpRequest request, AssistantService assistant, BudgetService budget, CancellationToken ct) =>
        {
            var (body, rejected) = await ReadAsync<SpendCheckRequest>(request, ct);
            if (rejected is not null)
            {
                return rejected;
            }

            if (body!.AmountEur is null)
            {
                return ApiHelpers.BadRequest("Serve amount_eur.");
            }

            return Run(request, assistant, (origin, correlation) =>
            {
                budget.RequireOwner("budget.spend_check", origin, correlation);
                var evaluation = budget.EvaluateSpend(body.AmountEur.Value, body.Project, now: null, origin, correlation);
                return Results.Ok(new
                {
                    decision = DecisionName(evaluation.Decision),
                    reason = evaluation.Reason,
                    limit = evaluation.Limit,
                    amount_eur = BudgetMoney.ToEuros(evaluation.AmountCents),
                });
            });
        });
    }

    /// <summary>Parses the origin, runs the action and maps the budget exceptions to 400 / 403.</summary>
    private static IResult Run(HttpRequest request, AssistantService assistant, Func<ActionOrigin, string, IResult> action)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        try
        {
            return action(origin, ApiHelpers.CorrelationId(request));
        }
        catch (BudgetValidationException ex)
        {
            return ApiHelpers.BadRequest(ex.Message);
        }
        catch (BudgetForbiddenException ex)
        {
            return Results.Json(new { error = "forbidden", message = ex.Message }, statusCode: StatusCodes.Status403Forbidden);
        }
        // Fail closed: the allow audit sits inside the store transaction, so nothing was stored; fixed text, no path or exception text.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            return Results.Json(new { error = "unavailable", message = "Registro non disponibile: operazione non eseguita." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<(T? Body, IResult? Rejected)> ReadAsync<T>(HttpRequest request, CancellationToken ct)
        where T : class
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return (null, Results.Json(new { error = "payload_too_large", message = "Richiesta troppo lunga." }, statusCode: StatusCodes.Status413PayloadTooLarge));
        }

        try
        {
            var body = await request.ReadFromJsonAsync<T>(RyzhukJson.Options, ct);
            return body is null ? (null, ApiHelpers.BadRequest("corpo JSON mancante")) : (body, null);
        }
        // InvalidOperationException: a Content-Type charset the framework does not know (utf-7, bogus) is a bad body, not a server fault.
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return (null, ApiHelpers.BadRequest("corpo JSON non valido (importi come numeri con al massimo due decimali, date come AAAA-MM-GG)"));
        }
    }

    private static string DecisionName(SpendDecision decision) => decision switch
    {
        SpendDecision.Allowed => "allowed",
        SpendDecision.RequiresApproval => "requires_approval",
        _ => "denied",
    };

    private static object ToJson(BudgetSummary summary) => new
    {
        capital = BudgetMoney.ToEuros(summary.CapitalCents),
        balance = BudgetMoney.ToEuros(summary.BalanceCents),
        collected = BudgetMoney.ToEuros(summary.CollectedCents),
        invoiced_open = BudgetMoney.ToEuros(summary.InvoicedOpenCents),
        expenses_one_off = BudgetMoney.ToEuros(summary.ExpensesOneOffCents),
        expenses_recurring_to_date = BudgetMoney.ToEuros(summary.ExpensesRecurringToDateCents),
        recurring_monthly = BudgetMoney.ToEuros(summary.RecurringMonthlyCents),
        reserved = BudgetMoney.ToEuros(summary.ReservedCents),
        available = BudgetMoney.ToEuros(summary.AvailableCents),
        target = new
        {
            name = summary.Target.Name,
            amount_eur = BudgetMoney.ToEuros(summary.Target.AmountCents),
            is_set = summary.Target.IsSet,
            distance_eur = BudgetMoney.ToEuros(summary.Target.DistanceCents),
            progress_pct = summary.Target.ProgressPercent,
        },
        settings = ToJson(summary.Settings),
        entries = summary.Entries.Select(ToJson).ToList(),
    };

    private static object ToJson(BudgetSettings settings) => new
    {
        capital = BudgetMoney.ToEuros(settings.CapitalCents),
        mode = BudgetMoney.ModeName(settings.Mode),
        limits = new
        {
            per_operation = Euros(settings.Limits.PerOperationCents),
            per_day = Euros(settings.Limits.PerDayCents),
            per_month = Euros(settings.Limits.PerMonthCents),
            per_project = settings.Limits.PerProjectMonthCents.ToDictionary(pair => pair.Key, pair => BudgetMoney.ToEuros(pair.Value)),
        },
        target = new { name = settings.TargetName, amount_eur = BudgetMoney.ToEuros(settings.TargetCents) },
    };

    private static object ToJson(BudgetEntry entry) => new
    {
        id = entry.Id,
        kind = entry.Kind,
        amount_eur = BudgetMoney.ToEuros(entry.AmountCents),
        recurrence = entry.Recurrence,
        date = entry.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        description = entry.Description,
        project = entry.Project,
        category = entry.Category,
        created_at = entry.CreatedAt,
    };

    /// <summary>An absent or empty query value takes the default; otherwise it must be an exact ISO <c>yyyy-MM-dd</c> day.</summary>
    private static bool TryParseDay(string? raw, DateOnly fallback, out DateOnly day)
    {
        if (string.IsNullOrEmpty(raw))
        {
            day = fallback;
            return true;
        }

        return DateOnly.TryParseExact(raw, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day);
    }

    private static decimal? Euros(long? cents) => cents is { } value ? BudgetMoney.ToEuros(value) : null;

    private sealed record EntryRequest(string? Kind, decimal? AmountEur, DateOnly? Date, string? Description, string? Project, string? Category, string? Recurrence);

    // Every key is required (explicit null = not set): an omitted key must never silently lift a cap.
    private sealed record UsageCapsRequest(
        [property: JsonRequired] decimal? MissionEur,
        [property: JsonRequired] long? MissionTokens,
        [property: JsonRequired] long? DayTokens);

    // Both keys are required (explicit null day_eur = remove the cap): an omitted key must never silently lift a cap.
    private sealed record ModelCapRequest(
        [property: JsonRequired] string? ModelId,
        [property: JsonRequired] decimal? DayEur);

    private sealed record SpendCheckRequest(decimal? AmountEur, string? Project);

    private sealed record SettingsRequest(decimal? Capital, string? Mode, LimitsRequest? Limits, TargetRequest? Target);

    // Every key is required (explicit null = unlimited): an omitted key must never silently lift a limit.
    private sealed record LimitsRequest(
        [property: JsonRequired] decimal? PerOperation,
        [property: JsonRequired] decimal? PerDay,
        [property: JsonRequired] decimal? PerMonth,
        [property: JsonRequired] Dictionary<string, decimal>? PerProject);

    private sealed record TargetRequest(string? Name, decimal? AmountEur);
}
