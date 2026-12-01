using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// OBS1a: the owner's read-only view of the local traces. <c>GET /traces</c> lists the latest traces with tokens and cost,
/// <c>GET /traces/{id}</c> returns one span tree. Behind the owner bearer middleware; every origin but <c>owner_command</c> is refused
/// before the store is read. The store holds only allowlisted attributes (ids, model, tokens, cost, outcome): never a prompt, an answer,
/// an argument or a secret. There is no write route.
/// </summary>
public static partial class TracesEndpoints
{
    private const int DefaultLimit = 50;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/traces", (HttpRequest request, AssistantService assistant, SpanStore store) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            var limit = DefaultLimit;
            if (request.Query.TryGetValue("limit", out var text) && (!int.TryParse(text.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > SpanStore.MaxTraces))
            {
                return Results.Json(new { error = "invalid_parameter", parameter = "limit" }, statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Json(new { traces = store.ListTraces(limit) });
        });

        group.MapGet("/traces/{id}", (string id, HttpRequest request, AssistantService assistant, SpanStore store) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            if (!TraceId().IsMatch(id))
            {
                return Results.Json(new { error = "invalid_parameter", parameter = "id" }, statusCode: StatusCodes.Status400BadRequest);
            }

            return store.GetTree(id) is { } tree
                ? Results.Json(new { trace = tree })
                : Results.Json(new { error = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        });
    }

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex TraceId();
}
