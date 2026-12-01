using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// COORD12A: <c>GET /orchestrator/costs?run=&amp;day=&amp;group=&amp;days=</c>, the owner's read-only cost aggregates of the coordinator (measure only).
/// Behind the owner bearer middleware; every origin but <c>owner_command</c> gets 403 (audited) before any parameter is looked at. Parameters are
/// validated against closed forms (<c>group</c> one of the five codes, <c>days</c> exactly 7 or 30, <c>run</c> a run id, <c>day</c> a yyyy-MM-dd
/// date, each given at most once; an empty optional field is absent) and a bad one gives 400 without echo. A store failure gives 503 <c>costs_unavailable</c> (audited). Money leaves as euro decimals, cents / 100.
/// </summary>
public static class CoordinatorCostEndpoints
{
    private const string NonDisponibile = "non disponibile";
    private static readonly string[] Groups = [CostGroups.Run, CostGroups.Executor, CostGroups.Category, CostGroups.Node, CostGroups.Day];

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/orchestrator/costs", (HttpRequest request, AssistantService assistant, AuditLedger audit, CoordinatorCostLedger ledger, ILoggerFactory loggers) =>
        {
            if (CoordinatorRunEndpoints.RequireOwner(request, assistant, audit, "GET /orchestrator/costs", out _) is { } rejected)
            {
                return rejected;
            }

            if (!TryParse(request.Query, out var query))
            {
                return Results.Json(new { error = "invalid_query" }, statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                var rows = ledger.Aggregate(query).Select(a => new
                {
                    key = a.Key,
                    eur = a.Cents / 100m,
                    steps = a.Steps,
                    p50_eur = a.P50Cents / 100m,
                    p90_eur = a.P90Cents / 100m,
                    estimate_error_eur = a.EstimateErrorCents / 100m,
                    waste_eur = a.WasteCents / 100m,
                }).ToList();
                return Results.Json(new { status = rows.Count == 0 ? NonDisponibile : "ok", rows });
            }
            catch (SqliteException ex)
            {
                // The exception text can carry a path or SQL: it goes to the local log only, the audit row and the body carry a code.
                loggers.CreateLogger("Ryzhuk.Assistant.Api.CoordinatorCosts").LogError(ex, "The coordinator costs could not be read.");
                try
                {
                    audit.Write(actor: "api", action: "coordinator.costs_unavailable", outcome: "error", reason: "cost store unavailable", detail: "route=GET /orchestrator/costs");
                }
                catch (Exception auditEx) when (auditEx is not OperationCanceledException)
                {
                    // The 503 stands without its audit row.
                }

                return Results.Json(new { error = "costs_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    private static bool TryParse(IQueryCollection source, out CostQuery query)
    {
        query = null!;
        if (!TryOne(source, "group", out var groupText)
            || !TryOne(source, "days", out var daysText)
            || !TryOne(source, "run", out var runText)
            || !TryOne(source, "day", out var dayText))
        {
            return false;
        }

        var groupCode = groupText ?? CostGroups.Run;
        if (!Groups.Contains(groupCode, StringComparer.Ordinal))
        {
            return false;
        }

        // Exactly the two panel windows, in canonical form (no sign, no leading zeros).
        var days = daysText switch
        {
            null or "7" => 7,
            "30" => 30,
            _ => 0,
        };
        if (days == 0)
        {
            return false;
        }

        if (runText is not null && !CoordinatorIds.IsRunId(runText))
        {
            return false;
        }

        DateOnly? day = null;
        if (dayText is not null)
        {
            if (!DateOnly.TryParseExact(dayText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return false;
            }

            day = parsed;
        }

        query = new CostQuery(runText, day, groupCode, days);
        return true;
    }

    /// <summary>False when the parameter is given more than once; null value when it is absent or empty (an optional field left empty takes its default).</summary>
    private static bool TryOne(IQueryCollection source, string name, out string? value)
    {
        value = null;
        if (!source.TryGetValue(name, out StringValues values))
        {
            return true;
        }

        if (values.Count != 1)
        {
            return false;
        }

        value = string.IsNullOrEmpty(values[0]) ? null : values[0];
        return true;
    }
}
