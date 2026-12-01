using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// EXEC1a: <c>GET /executors</c>, the owner's read-only list of the executors the assistant can hand work to: id, kind, capabilities, cost
/// model, availability with its reason ("chiave mancante"), runs and cost to date. It sits behind the owner bearer middleware and refuses
/// every origin but <c>owner_command</c> before reading anything. It has no write route: running an executor goes through
/// <see cref="ExecutionService"/>, never through the panel. The DTO carries no key and nothing derived from one.
/// </summary>
public static class ExecutorsEndpoints
{
    private const int MaxRulesBodyBytes = 8 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/executors", async (HttpRequest request, AssistantService assistant, ExecutorRegistry registry, ExecutionStore store, CancellationToken ct) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            var statuses = await registry.ListAsync(ct);
            var stats = store.Stats().Select(s => new StatDto(CapabilityName(s.Capability), s.ExecutorId, s.Attempts, s.VerifiedSuccesses, s.CostEur, s.Attempts == 0 ? 0 : s.LatencyMs / s.Attempts)).ToArray();
            var pinned = Capabilities.ToDictionary(c => c.Name, c => store.PinnedOrder(c.Flag).ToArray());
            return Results.Json(new ExecutorsResponse([.. statuses.Select(ToDto)], stats, new RulesDto([.. store.ExcludedExecutors().Order(StringComparer.Ordinal)], pinned)));
        });

        // EXEC2a: the owner pins an order for one task type or excludes an executor. Owner origin only, ids checked against the registry, audited.
        group.MapPut("/executors/rules", async (HttpRequest request, AssistantService assistant, ExecutorRegistry registry, ExecutionStore store, AuditLedger audit, CancellationToken ct) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out var origin) is { } rejected)
            {
                return rejected;
            }

            RulesRequest? body;
            try
            {
                if (request.ContentLength > MaxRulesBodyBytes || !request.HasJsonContentType())
                {
                    return Results.Json(new { error = "invalid_body" }, statusCode: StatusCodes.Status400BadRequest);
                }

                body = await request.ReadFromJsonAsync<RulesRequest>(RyzhukJson.Options, ct);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return Results.Json(new { error = "invalid_body" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var capability = body?.Capability is { } name ? Capabilities.FirstOrDefault(c => c.Name == name).Flag : ExecutorCapabilities.None;
            var pinOk = body?.Order is null || (capability != ExecutorCapabilities.None && body.Order.Length <= registry.All.Count && body.Order.All(id => registry.Find(id) is not null));
            var excludeOk = body?.Exclude is null || (registry.Find(body.Exclude.Id) is not null);
            if (body is null || (body.Order is null && body.Exclude is null) || !pinOk || !excludeOk)
            {
                return Results.Json(new { error = "invalid_rules" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var actor = AssistantService.ActorLabelFor(origin);
            if (body.Order is not null)
            {
                store.SetPinnedOrder(capability, body.Order);
                audit.Write(actor: actor, action: "executor.rules", outcome: "ok", detail: $"pin capability={body.Capability} order={string.Join(',', body.Order)}");
            }

            if (body.Exclude is not null)
            {
                store.SetExcluded(body.Exclude.Id, body.Exclude.Excluded);
                audit.Write(actor: actor, action: "executor.rules", outcome: "ok", detail: $"exclude executor={body.Exclude.Id} excluded={body.Exclude.Excluded}");
            }

            return Results.NoContent();
        });
    }

    private static readonly (string Name, ExecutorCapabilities Flag)[] Capabilities =
    [
        ("code", ExecutorCapabilities.Code),
        ("research", ExecutorCapabilities.Research),
        ("writing", ExecutorCapabilities.Writing),
        ("planning", ExecutorCapabilities.Planning),
        ("review", ExecutorCapabilities.Review),
    ];

    private static string CapabilityName(ExecutorCapabilities capability) => Capabilities.FirstOrDefault(c => c.Flag == capability).Name ?? "";

    private static ExecutorDto ToDto(ExecutorStatus status) => new(
        status.Id,
        status.DisplayName,
        status.Kind switch
        {
            ExecutorKind.Gateway => "gateway",
            ExecutorKind.CodingCli => "coding_cli",
            _ => "api",
        },
        CapabilityNames(status.Capabilities),
        status.CostModel == ExecutorCostModel.Subscription ? "subscription" : "per_use",
        status.IsAvailable,
        status.Reason,
        status.RunCount,
        status.CostToDateEur);

    private static string[] CapabilityNames(ExecutorCapabilities capabilities)
    {
        var names = new List<string>();
        foreach (var (flag, name) in new[]
        {
            (ExecutorCapabilities.Code, "code"),
            (ExecutorCapabilities.Research, "research"),
            (ExecutorCapabilities.Writing, "writing"),
            (ExecutorCapabilities.Planning, "planning"),
            (ExecutorCapabilities.Review, "review"),
        })
        {
            if ((capabilities & flag) == flag)
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    private sealed record ExecutorsResponse(ExecutorDto[] Executors, StatDto[] Stats, RulesDto Rules);

    private sealed record StatDto(string Capability, string ExecutorId, int Attempts, int VerifiedSuccesses, decimal CostEur, long AvgLatencyMs);

    private sealed record RulesDto(string[] Excluded, Dictionary<string, string[]> Pinned);

    private sealed record ExcludeRule(string Id, bool Excluded);

    private sealed record RulesRequest(string? Capability, string[]? Order, ExcludeRule? Exclude);

    private sealed record ExecutorDto(
        string Id,
        string DisplayName,
        string Kind,
        string[] Capabilities,
        string CostModel,
        bool IsAvailable,
        string? Reason,
        int RunCount,
        decimal CostToDateEur);
}
