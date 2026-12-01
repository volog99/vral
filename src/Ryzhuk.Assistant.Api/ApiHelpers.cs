using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api;

/// <summary>Helper condivisi dagli endpoint di registro aggiunti in T-016 (models/tools/mcp/permissions/policies/approvals/snapshots/nodes).</summary>
internal static class ApiHelpers
{
    public static string CorrelationId(HttpRequest request) =>
        request.Headers[ActionOriginHeaderParser.CommandIdHeader].FirstOrDefault() is { Length: > 0 } commandId
            ? commandId
            : Guid.NewGuid().ToString("n");

    /// <summary>Converte l'esito del Control Plane Gate (T-016 requisito 2) nella stessa forma di risposta gia' usata da /start,/stop,/config: 200 allow, 202 require_approval, 403 deny, 409 sandbox_only.</summary>
    public static IResult ToHttpResult(GateResult result) => result.Status switch
    {
        GateStatus.Executed => Results.Ok(new { decision = result.Decision, result = result.Value }),
        GateStatus.Pending => Results.Json(new { decision = result.Decision, approval_id = result.ApprovalId }, statusCode: StatusCodes.Status202Accepted),
        GateStatus.Denied => Results.Json(new { decision = result.Decision }, statusCode: StatusCodes.Status403Forbidden),
        GateStatus.SandboxOnly => Results.Json(new { decision = result.Decision }, statusCode: StatusCodes.Status409Conflict),
        GateStatus.ProofRequired => ProofRequiredResult(result),
        GateStatus.TrustUnavailable => Results.Json(new { error = "trust_unavailable", component = result.Value as string ?? "engine" }, statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Results.Json(new { decision = result.Decision }, statusCode: StatusCodes.Status500InternalServerError),
    };

    /// <summary>428 with neutral fields only (what the owner must do and the text to sign); never the session, place or lockdown of the decision.</summary>
    private static IResult ProofRequiredResult(GateResult result)
    {
        var trust = result.Trust switch
        {
            ZoneDecision.NeedsProof n => new { kind = "proof", any_of = n.AnyOf.Select(f => f.ToString()).ToArray(), min_level = n.MinLevel.ToString(), transaction_text = n.TransactionText, notify = n.Notify },
            ZoneDecision.PhoneApproval p => new { kind = "phone_approval", any_of = Array.Empty<string>(), min_level = "L0", transaction_text = p.TransactionText, notify = p.Notify },
            ZoneDecision.Delayed d => new { kind = "delayed", any_of = Array.Empty<string>(), min_level = "L0", transaction_text = string.Empty, notify = d.Notify },
            _ => new { kind = "proof", any_of = Array.Empty<string>(), min_level = "L0", transaction_text = string.Empty, notify = false },
        };
        return Results.Json(new { decision = result.Decision, trust }, statusCode: StatusCodes.Status428PreconditionRequired);
    }

    public static IResult ValidationError(string message) =>
        Results.Json(new { error = "validation_error", message }, statusCode: StatusCodes.Status422UnprocessableEntity);

    /// <summary>QUALFIX1 S6 (R12): parses <c>limit</c>/<c>before</c> of a list route; a bad value is 400 validation_error (like /events/history), never echoed.</summary>
    public static bool TryParsePage(HttpRequest request, out Ryzhuk.Assistant.Core.Storage.PageRequest page, out IResult? errorResult)
    {
        if (Ryzhuk.Assistant.Core.Storage.PageRequest.TryParse(request.Query["limit"], request.Query["before"], out var parsed, out var error))
        {
            page = parsed;
            errorResult = null;
            return true;
        }

        page = null!;
        errorResult = Results.Json(new { error = "validation_error", message = error }, statusCode: StatusCodes.Status400BadRequest);
        return false;
    }

    /// <summary>The body stays a plain JSON array; the cursor of the next page, when there is one, travels in <c>X-Next-Cursor</c>.</summary>
    public static IResult PagedOk<T>(HttpResponse response, Ryzhuk.Assistant.Core.Storage.Page<T> page)
    {
        if (page.NextCursor is { } cursor)
        {
            response.Headers["X-Next-Cursor"] = cursor;
        }

        return Results.Ok(page.Items);
    }

    public static IResult NotFound(string message) =>
        Results.Json(new { error = "not_found", message }, statusCode: StatusCodes.Status404NotFound);

    public static IResult BadRequest(string message) =>
        Results.Json(new { error = "bad_request", message }, statusCode: StatusCodes.Status400BadRequest);

    /// <summary>409 when what the owner authorized is no longer what is stored (TRUST10B2); nothing ran. The body never echoes the content.</summary>
    public static IResult ContentChanged() =>
        Results.Json(new { error = "content_changed", message = "il contenuto e' cambiato dopo l'autorizzazione: nulla e' stato eseguito" }, statusCode: StatusCodes.Status409Conflict);

    public static IResult Conflict(string message) =>
        Results.Json(new { error = "conflict", message }, statusCode: StatusCodes.Status409Conflict);

    public static bool TryParseOrigin(HttpRequest request, double asrMinConfidence, out Ryzhuk.Assistant.Contracts.ActionOrigin origin, out IResult? errorResult)
    {
        if (ActionOriginHeaderParser.TryParse(request.Headers, asrMinConfidence, out origin, out var error))
        {
            errorResult = null;
            return true;
        }

        errorResult = BadRequest(error);
        return false;
    }
}
