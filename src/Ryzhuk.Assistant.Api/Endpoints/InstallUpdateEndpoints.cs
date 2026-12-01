using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Install;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK033FIXA: <c>POST /install/update/check</c> runs one update round now (owner bearer group). No body is read: the feed and hash
/// list paths come only from <c>update.json</c>. A second call while a round runs answers <c>check-in-progress</c> without a round.
/// </summary>
internal static class InstallUpdateEndpoints
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/install/update/check", (UpdateCheckWorker worker) =>
        {
            var result = worker.RunOnce();
            return Results.Json(new { applied = result.Applied, reason = result.Reason, version = result.Version });
        });
}
