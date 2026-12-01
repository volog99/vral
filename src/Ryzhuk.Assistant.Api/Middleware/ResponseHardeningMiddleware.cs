using Microsoft.AspNetCore.Http;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// TASK-013b: every response of the service (JSON, errors including 401 and 404, the dashboard page) carries
/// <c>X-Content-Type-Options: nosniff</c> and <c>Cache-Control: no-store</c>. Registered before the bearer middleware so
/// that its 401 is covered too. The headers are applied when the response starts, after the endpoint ran, and overwrite
/// whatever the endpoint set: the only exception is an <c>text/event-stream</c> response, which keeps its own
/// <c>no-cache</c> (a stream is never cached anyway).
/// </summary>
public sealed class ResponseHardeningMiddleware(RequestDelegate next)
{
    private const string NoSniff = "nosniff";
    private const string NoStore = "no-store";
    private const string EventStream = "text/event-stream";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var response = ((HttpContext)state).Response;
            response.Headers.XContentTypeOptions = NoSniff;
            if (response.ContentType?.StartsWith(EventStream, StringComparison.OrdinalIgnoreCase) != true)
            {
                response.Headers.CacheControl = NoStore;
            }

            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}
