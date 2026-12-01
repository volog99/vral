using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Health;

namespace Ryzhuk.Assistant.Api.Endpoints;

public static class HealthEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // Read-only diagnostics behind the owner bearer middleware. The report is cached for 30 seconds; ?refresh=1 re-runs
        // the probes, but at most once per 10 seconds (429 with Retry-After otherwise).
        group.MapGet("/health", async (HttpRequest request, HttpResponse response, HealthReportCache cache, CancellationToken cancellationToken) =>
        {
            var refresh = string.Equals(request.Query["refresh"], "1", StringComparison.Ordinal);
            var result = await cache.GetAsync(refresh, cancellationToken);
            if (result.Report is null)
            {
                response.Headers.RetryAfter = result.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Json(
                    new
                    {
                        error = "rate_limited",
                        message = $"Controllo appena eseguito: riprova tra {result.RetryAfterSeconds} secondi.",
                        retry_after_seconds = result.RetryAfterSeconds,
                    },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            return Results.Ok(result.Report);
        });
    }
}
