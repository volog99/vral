using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// QA1d: <c>GET /quality</c>, the owner's read-only view of the last eval run, its trend, the recorded baseline and the separate proposed-case group (FEATE1). It sits behind the owner
/// bearer middleware and refuses every origin but <c>owner_command</c> BEFORE any file is read, like <c>/executors</c>. The data comes from
/// <c>&lt;data&gt;/evals</c> (published by <c>scripts/eval.ps1 -Publish</c>) through <see cref="EvalHistory"/>, which fails closed to
/// null/empty and returns counts, rates and sanitised ids only: no report detail, no free text, no secret. There is no write route.
/// </summary>
public static class QualityEndpoints
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/quality", (HttpRequest request, AssistantService assistant, AssistantDataPaths paths, SecretRedactor redactor, CancellationToken ct) =>
        {
            if (ResearchEndpoints.RequireOwner(request, assistant, out _) is { } rejected)
            {
                return rejected;
            }

            var snapshot = EvalHistory.Read(paths.RootDirectory, redactor.Redact, ct);
            return Results.Json(new QualityResponse(snapshot.Last, snapshot.Trend, snapshot.Baseline, snapshot.Proposed));
        });

    // The keys stay present as null (the global options omit nulls): the panel and the contract tell "no data" from "old server".
    private sealed record QualityResponse(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] QualityLast? Last,
        IReadOnlyList<QualityTrendPoint> Trend,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] QualityBaseline? Baseline,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] QualityProposed? Proposed);
}
