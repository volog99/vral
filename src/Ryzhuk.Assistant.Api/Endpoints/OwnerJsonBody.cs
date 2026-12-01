using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// The owner-route body reader shared by <see cref="GoalsEndpoints"/> and <see cref="CoordinatorRunEndpoints"/>: the owner check first (a refused
/// caller costs nothing), then the 64 KiB cap (declared length and streamed), the JSON content type and a total parse. Every failure is a fixed
/// Italian message, never the request text.
/// </summary>
internal static class OwnerJsonBody
{
    internal const int MaxBodyBytes = 64 * 1024;

    /// <summary>Runs <paramref name="requireOwner"/> (null = owner), reads the body as <typeparamref name="T"/> (with <paramref name="options"/>, default <see cref="RyzhukJson.Options"/>), then the asynchronous action that maps its own errors.</summary>
    internal static async Task<IResult> RunAsync<T>(HttpRequest request, Func<IResult?> requireOwner, CancellationToken ct, Func<T, Task<IResult>> action, System.Text.Json.JsonSerializerOptions? options = null)
        where T : class
    {
        if (requireOwner() is { } rejected)
        {
            return rejected;
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return TooLarge();
        }

        // Fixed text, never the Content-Type: a text/plain body or an unknown charset is a bad request, not a server fault.
        if (!request.HasJsonContentType())
        {
            return ApiHelpers.BadRequest("corpo JSON non valido (Content-Type application/json richiesto)");
        }

        // A chunked body has no Content-Length: cap what the server will read for this request too.
        if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
        {
            return TooLarge();
        }

        T? body;
        try
        {
            body = await request.ReadFromJsonAsync<T>(options ?? RyzhukJson.Options, ct);
        }
        catch (BadHttpRequestException)
        {
            return TooLarge();
        }
        // InvalidOperationException: a Content-Type charset the framework does not know ("charset=bogus") is a bad body.
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return ApiHelpers.BadRequest("corpo JSON non valido (numeri come numeri, date come AAAA-MM-GGThh:mm:ssZ)");
        }

        return body is null ? ApiHelpers.BadRequest("corpo JSON mancante") : await action(body);
    }

    internal static IResult TooLarge() =>
        Results.Json(new { error = "payload_too_large", message = "Richiesta troppo lunga." }, statusCode: StatusCodes.Status413PayloadTooLarge);
}
