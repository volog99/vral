using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// TASK-013b: an unhandled exception becomes a generic <c>500 {"error":"internal_error"}</c>. Registered after
/// <see cref="ResponseHardeningMiddleware"/>, so the response still carries nosniff + no-store (Kestrel would otherwise
/// reset the headers). The exception message and stack trace are never sent and never logged (they can carry paths or
/// data): only the exception type is. A response that already started cannot be rewritten, so the exception is rethrown
/// and the server aborts the connection; a client that disconnected is not an error.
/// </summary>
public sealed class UnhandledExceptionMiddleware(RequestDelegate next, ILogger<UnhandledExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // TASK-028: fail-closed config change whose policy version could not be written: a stable code, not internal_error.
            var errorCode = ex switch
            {
                Ryzhuk.Assistant.Core.Policy.PolicyVersionWriteException => Ryzhuk.Assistant.Core.Policy.PolicyVersionWriteException.ErrorCode,
                // TASK-032b: fixed code, the owner-facing Italian text is the (path-free) exception message.
                Ryzhuk.Assistant.Core.Recovery.InvalidConfigNotPreservedException => Ryzhuk.Assistant.Core.Recovery.InvalidConfigNotPreservedException.ErrorCode,
                _ => "internal_error",
            };
            logger.LogError("Unhandled exception of type {ExceptionType} while serving {Method} {Path}", ex.GetType().FullName, context.Request.Method, context.Request.Path.Value);
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            if (ex is Ryzhuk.Assistant.Core.Recovery.InvalidConfigNotPreservedException)
            {
                await context.Response.WriteAsJsonAsync(new { error = errorCode, message = ex.Message });
                return;
            }

            await context.Response.WriteAsJsonAsync(new { error = errorCode });
        }
    }
}
