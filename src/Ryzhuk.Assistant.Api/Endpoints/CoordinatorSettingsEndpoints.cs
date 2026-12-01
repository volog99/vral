using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// COORD12B: the owner's coordinator limits. <c>GET /orchestrator/settings</c> reads them, <c>PUT /orchestrator/settings</c> replaces all five at once.
/// Behind the owner bearer middleware; every origin but <c>owner_command</c> gets 403 (audited as <c>coordinator.route_denied</c>, route pattern only)
/// before the body is read or validated. The body is strict JSON of at most 64 KiB with every member required (a missing member is 400 and nothing
/// changes; an explicit null money field clears that limit). The limits live in <see cref="UsageGuard"/>, which validates, stores and audits them.
/// Unreadable stored limits answer <c>readable:false</c> with null fields: the coordinator then assigns nothing. Money is EUR (cents / 100); no token, path or exception text is answered.
/// </summary>
public static class CoordinatorSettingsEndpoints
{
    private const string Route = "/orchestrator/settings";

    // The host's default JSON options drop null members: a cleared limit must still be present as null.
    private static readonly System.Text.Json.JsonSerializerOptions WithNulls = new(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Route, (HttpRequest request, AssistantService assistant, AuditLedger audit, UsageGuard usage) =>
            CoordinatorRunEndpoints.RequireOwner(request, assistant, audit, "GET " + Route, out _) is { } rejected
                ? rejected
                : Results.Json(SettingsJson(usage.GetCoordinatorLimits()), WithNulls));

        group.MapPut(Route, (HttpRequest request, AssistantService assistant, AuditLedger audit, UsageGuard usage, CancellationToken ct) =>
        {
            // Fail closed: until the owner check has run, the origin is untrusted.
            var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
            return OwnerJsonBody.RunAsync<CoordinatorSettingsBody>(
                request,
                () =>
                {
                    var rejected = CoordinatorRunEndpoints.RequireOwner(request, assistant, audit, "PUT " + Route, out var parsed);
                    origin = parsed;
                    return rejected;
                },
                ct,
                body => Task.FromResult(Apply(body, origin, usage, ApiHelpers.CorrelationId(request))),
                OwnerRouteKit.StrictOptions);
        });
    }

    private static IResult Apply(CoordinatorSettingsBody body, ActionOrigin origin, UsageGuard usage, string correlationId)
    {
        // JsonRequired guarantees presence; an explicit null is a clear only for the money fields.
        if (body.CoordExplorePct is not { } explore || body.CoordMergeRequiresOwner is not { } merge)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_body", "coord_explore_pct e coord_merge_requires_owner sono obbligatori.");
        }

        try
        {
            var limits = new CoordinatorLimits(
                Cents(body.CoordRunEur, "coord_run_eur"),
                Cents(body.CoordNodeEur, "coord_node_eur"),
                Cents(body.CoordDayEur, "coord_day_eur"),
                explore,
                merge);
            usage.SetCoordinatorLimits(limits, origin, correlationId);
            return Results.Json(SettingsJson(usage.GetCoordinatorLimits()), WithNulls);
        }
        catch (BudgetValidationException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_body", ex.Message);
        }
        catch (BudgetForbiddenException)
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "solo il proprietario può gestire il coordinatore (owner_command)");
        }
        // Fail closed: the registry or the audit ledger is not writable, answer 503 instead of a server fault.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "non disponibile: limiti non salvati con certezza, riprova.");
        }
    }

    private static long? Cents(decimal? euros, string field) => euros is { } value ? BudgetMoney.ToCents(value, field, allowZero: true) : null;

    private static object SettingsJson(CoordinatorLimitsRead read) => read is { Readable: true, Limits: { } limits }
        ? new
        {
            readable = true,
            coord_run_eur = Euros(limits.RunCents),
            coord_node_eur = Euros(limits.NodeCents),
            coord_day_eur = Euros(limits.DayCents),
            coord_explore_pct = (int?)limits.ExplorePercent,
            coord_merge_requires_owner = (bool?)limits.MergeRequiresOwner,
        }
        : new
        {
            readable = false,
            coord_run_eur = (decimal?)null,
            coord_node_eur = (decimal?)null,
            coord_day_eur = (decimal?)null,
            coord_explore_pct = (int?)null,
            coord_merge_requires_owner = (bool?)null,
        };

    private static decimal? Euros(long? cents) => cents is { } value ? BudgetMoney.ToEuros(value) : null;

    private static IResult Error(int status, string code, string message) => Results.Json(new { error = code, message }, statusCode: status);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record CoordinatorSettingsBody(
        [property: JsonRequired] decimal? CoordRunEur,
        [property: JsonRequired] decimal? CoordNodeEur,
        [property: JsonRequired] decimal? CoordDayEur,
        [property: JsonRequired] int? CoordExplorePct,
        [property: JsonRequired] bool? CoordMergeRequiresOwner);
}
