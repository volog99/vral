using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Shared plumbing of the TASK-047a owner routes (rules, requests, experiments): origin gate, capped JSON body, fixed-text errors.
/// Every route sits behind the owner bearer middleware; on top of that only an <c>owner_command</c> above the ASR threshold passes
/// (<c>self_initiative</c> too on the few routes that opt in, which can only create proposals). A refused caller is audited with the route pattern
/// only, before any body is read. An error is <c>{error: code, message: fixed text}</c>, never request text or exception text.
/// </summary>
internal static class OwnerRouteKit
{
    public const int MaxBodyBytes = 64 * 1024;
    public const string OwnerActor = "owner";
    public const string AssistantActor = "assistant";

    public static IResult Error(int status, string code, string message) => Results.Json(new { error = code, message }, statusCode: status);

    public static IResult NotFound(string code, string message) => Error(StatusCodes.Status404NotFound, code, message);

    /// <summary>Null when the caller may proceed (with <paramref name="actor"/> set); otherwise the 400/403 result.</summary>
    public static IResult? Authorize(HttpRequest request, AssistantService assistant, AuditLedger audit, string deniedAction, string route, bool allowSelfInitiative, out string actor)
    {
        actor = string.Empty;
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        if (ChatTurnOrigin.IsOwner(origin))
        {
            actor = OwnerActor;
            return null;
        }

        if (allowSelfInitiative && origin.Type == ActionOriginType.SelfInitiative)
        {
            actor = AssistantActor;
            return null;
        }

        audit.Write(actor: "api", action: deniedAction, outcome: "deny", reason: "origin is not allowed", detail: $"route={route}");
        return Error(StatusCodes.Status403Forbidden, "forbidden", allowSelfInitiative
            ? "Solo il proprietario o l'assistente (come proposta) possono usare questa rotta."
            : "Solo il proprietario puo usare questa rotta (owner_command).");
    }

    public static IResult Guard(Func<IResult> action, Func<Exception, IResult?> map)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (map(ex) is { } mapped)
        {
            return mapped;
        }
        // Fail closed: the audit write sits inside the store transaction, so nothing was stored when it failed.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
        }
    }

    /// <summary><see cref="Guard"/> for an action that awaits (same mapping, same fail-closed 503).</summary>
    public static async Task<IResult> GuardAsync(Func<Task<IResult>> action, Func<Exception, IResult?> map)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (map(ex) is { } mapped)
        {
            return mapped;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
        }
    }

    internal static readonly System.Text.Json.JsonSerializerOptions StrictOptions = new(RyzhukJson.Options) { AllowDuplicateProperties = false };

    /// <summary>
    /// Reads the JSON body only after the caller was authorised; 413 over the cap (declared or streamed), 400 on anything unparsable
    /// (a repeated key too, when <paramref name="rejectDuplicateKeys"/> is set: last-one-wins would let two readers see two values).
    /// </summary>
    public static Task<IResult> ReadAsync<T>(HttpRequest request, CancellationToken ct, Func<T, IResult> action, Func<T>? emptyBody = null, Func<Exception, IResult?>? map = null, bool rejectDuplicateKeys = false, int maxBytes = MaxBodyBytes)
        where T : class =>
        ReadAndRunAsync<T>(request, ct, body => Task.FromResult(action(body)), emptyBody, map, rejectDuplicateKeys, maxBytes);

    /// <summary><see cref="ReadAsync{T}"/> for an action that awaits (same body checks, same exception mapping).</summary>
    public static async Task<IResult> ReadAndRunAsync<T>(HttpRequest request, CancellationToken ct, Func<T, Task<IResult>> action, Func<T>? emptyBody = null, Func<Exception, IResult?>? map = null, bool rejectDuplicateKeys = false, int maxBytes = MaxBodyBytes)
        where T : class
    {
        map ??= _ => null;
        if (request.ContentLength > maxBytes)
        {
            return TooLarge();
        }

        if (emptyBody is not null && request.ContentLength == 0)
        {
            return await GuardAsync(() => action(emptyBody()), map);
        }

        if (!request.HasJsonContentType())
        {
            return InvalidBody();
        }

        if (ApplyBodyCap(request, maxBytes))
        {
            return TooLarge();
        }

        T? body;
        try
        {
            body = await request.ReadFromJsonAsync<T>(rejectDuplicateKeys ? StrictOptions : RyzhukJson.Options, ct);
        }
        catch (BadHttpRequestException)
        {
            return TooLarge();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return InvalidBody();
        }

        return body is null ? InvalidBody() : await GuardAsync(() => action(body), map);
    }

    /// <summary>
    /// The one place a route lowers its body cap, for a body with no Content-Length (chunked). While the server limit is still writable it is set to
    /// <paramref name="max"/> (an over-long stream then fails while it is read). The trust filter buffers the body before the handler runs, and from then on
    /// the limit is read-only and setting it is silently impossible: the buffered copy is complete (the filter refuses anything past its own cap) and seekable,
    /// so its length is compared with <paramref name="max"/> instead. True when the body is too large for the route.
    /// </summary>
    public static bool ApplyBodyCap(HttpRequest request, long max)
    {
        if (request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = max;
            return false;
        }

        return request.Body.CanSeek && request.Body.Length > max;
    }

    public static IResult InvalidBody() => Error(StatusCodes.Status400BadRequest, "invalid_body", "Corpo JSON non valido (oggetto con tutti i campi richiesti, Content-Type application/json).");

    public static IResult TooLarge() => Error(StatusCodes.Status413PayloadTooLarge, "payload_too_large", "Richiesta troppo lunga.");

    public static bool TryParseLimit(string? text, out int limit)
    {
        limit = 50;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
        {
            return false;
        }

        limit = Math.Min(parsed, 200);
        return true;
    }
}
