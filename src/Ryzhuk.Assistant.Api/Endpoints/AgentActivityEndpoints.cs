using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.AgentActivity;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Owner-authenticated, read-only view of the agent activity collected from Claude Code transcripts (TASK-006), plus the owner-triggered scan.
/// Nothing scans at startup and the endpoints record nothing themselves: the collector persists its own issues and status.
/// Run ids contain "/" (<c>&lt;sessionId&gt;/&lt;agentId&gt;</c>), so no route takes a run id.
/// </summary>
public static class AgentActivityEndpoints
{
    private const string StoreUnavailable = "activity_store_unavailable";
    private const string InvalidRange = "invalid_range";

    public static void Map(RouteGroupBuilder group)
    {
        // The price list is read on every request so an edit of the owner's file shows up without a restart. A broken file is not a
        // server error: the report is built from the default list and carries a generic, path-free message in sources.price_list_error.
        group.MapGet("/agent-activity/tasks", (AgentActivityOptions options, IAgentActivityStore store, ILoggerFactory loggers) =>
        {
            var prices = AgentPriceList.Load(options.PriceListPath, out var error);
            return GuardStore(loggers, () => store.GetTaskActivity(prices, error));
        });

        // Per-model costs and run durations from the stored calls (TASK-030). Optional ISO-8601 from/to bound the calls (inclusive);
        // anything unparsable, or from after to, is a stable 400. The price list only supplies the version shown with the estimates.
        group.MapGet("/agent-activity/models", ([FromQuery(Name = "from")] string? fromText, [FromQuery(Name = "to")] string? toText, AgentActivityOptions options, IAgentActivityStore store, ILoggerFactory loggers) =>
        {
            if (!TryParseInstant(fromText, out var fromAt) || !TryParseInstant(toText, out var toAt) || fromAt > toAt)
            {
                return Results.Json(new { error = InvalidRange }, statusCode: StatusCodes.Status400BadRequest);
            }

            var prices = AgentPriceList.Load(options.PriceListPath, out var error);
            return GuardStore(loggers, () =>
            {
                var report = store.GetModelActivity(fromAt, toAt);
                return new ModelActivityResponse(fromAt, toAt, prices.Version, error, report.Models, report.Totals);
            });
        });

        // Current reads the last persisted status from the store unless a scan is in flight, so it is guarded like the report.
        group.MapGet("/agent-activity/scan", (AgentActivityScanCoordinator coordinator, ILoggerFactory loggers) =>
            GuardStore(loggers, () => coordinator.Current));

        // Single-flight: a scan already running is joined, never doubled. 202 either way: the work continues in the background.
        // Starting a scan does not touch the store on the request thread (the coordinator persists its own failures).
        group.MapPost("/agent-activity/scan", (AgentActivityScanCoordinator coordinator) =>
            Results.Json(coordinator.StartOrGetRunning(), statusCode: StatusCodes.Status202Accepted));
    }

    /// <summary>Absent or empty is "no bound" (true, null). A value without an offset is read as UTC.</summary>
    private static bool TryParseInstant(string? text, out DateTimeOffset? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>
    /// A store that cannot be opened or is newer than this build is a stable 500 code, never the exception text (it can carry paths).
    /// The exception goes to the local log only.
    /// </summary>
    private static IResult GuardStore<T>(ILoggerFactory loggers, Func<T> read)
    {
        try
        {
            return Results.Ok(read());
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger("Ryzhuk.Assistant.Api.AgentActivity").LogError(ex, "The agent activity store could not be read.");
            return Results.Json(new { error = StoreUnavailable }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}

/// <summary>
/// Body of <c>GET /v1/assistant/agent-activity/models</c>. <see cref="From"/>/<see cref="To"/> echo the range applied (null: unbounded).
/// The estimates come from the price list <see cref="PriceListVersion"/>; <see cref="PriceListError"/> is the generic, path-free message
/// of a broken list file (the default list is then used).
/// </summary>
public sealed record ModelActivityResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? To,
    string PriceListVersion,
    string? PriceListError,
    IReadOnlyList<ModelActivity> Models,
    ModelActivity Totals);
