using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// "Tutti gli endpoint richiedono Authorization: Bearer" (contratto T-013). Token del
/// proprietario, confronto a tempo costante (OwnerTokenStore). 401 su token
/// assente/malformato/errato, JSON conforme allo schema Error dell'OpenAPI.
/// USE1b: when no Authorization header is sent, a valid panel session cookie (<see cref="PanelSessionStore"/>) is accepted as
/// the same owner, with three guards: the Host header must be the loopback host and the real listening port (DNS rebinding),
/// a non-GET/HEAD request must prove same-origin (CSRF), and the login-code, peer and adapter routes never accept a cookie.
/// An Authorization header always decides alone: a wrong bearer is not rescued by a cookie.
/// </summary>
public sealed class OwnerBearerAuthMiddleware(RequestDelegate next)
{
    private const string LoginCodePath = "/v1/assistant/panel/login-code";
    private const string LoginPath = "/assistant/login";
    private static readonly string[] CookieDeniedPrefixes = [LoginCodePath, "/v1/assistant/peer", "/v1/assistant/ryzhuk-os", "/v1/assistant/adapter"];
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "localhost", "[::1]"];

    public async Task InvokeAsync(HttpContext context, OwnerTokenStore tokenStore, PanelSessionStore sessions, AuditLedger audit)
    {
        // The static dashboard contains no owner data or privileged action. It must be
        // reachable without a token so the owner can open the page and enter the token;
        // every /v1/assistant API route remains protected by the bearer check below.
        // The login route is unauthenticated by design but only exchanges a valid one-time code (PanelLoginEndpoints).
        if (HttpMethods.IsGet(context.Request.Method)
            && (PathIs(context, "/assistant") || PathIs(context, LoginPath)))
        {
            await next(context);
            return;
        }

        var header = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        var token = header.StartsWith(prefix, StringComparison.Ordinal) ? header[prefix.Length..].Trim() : null;

        if (header.Length == 0 && TryAuthorizeWithCookie(context, sessions, audit))
        {
            await next(context);
            return;
        }

        if (string.IsNullOrEmpty(token) || !tokenStore.Matches(token))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "unauthorized", message = "token del proprietario assente, scaduto o non valido" });
            return;
        }

        await next(context);
    }

    private static bool PathIs(HttpContext context, string path) =>
        string.Equals(context.Request.Path.Value, path, StringComparison.OrdinalIgnoreCase);

    private static bool TryAuthorizeWithCookie(HttpContext context, PanelSessionStore sessions, AuditLedger audit)
    {
        if (!context.Request.Cookies.TryGetValue(PanelSessionStore.CookieName, out var cookie))
        {
            return false;
        }

        var rejection = Evaluate(context, sessions, cookie, out var sessionEnded);
        if (rejection is null)
        {
            // SECFIX-USE1: a long-lived stream (SSE) authorized by this cookie ends with the session (logout, revoke-all, rotation,
            // idle timeout, 12 h cap): the request's abort token is linked to the session's. Endpoints read RequestAborted after this.
            var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, sessionEnded);
            context.Response.RegisterForDispose(linked);
            context.RequestAborted = linked.Token;
            return true;
        }

        // Ids only: the reason is a fixed word, never the cookie value; throttled so a flood cannot grow the audit log.
        if (sessions.ShouldAuditRejection(rejection, out var suppressed))
        {
            audit.Write(actor: "api", action: "panel.session_rejected", outcome: "deny", reason: rejection, detail: $"path={AuditPath(context)} suppressed={suppressed}");
        }

        return false;
    }

    /// <summary>Null when the cookie authorizes this request, otherwise the fixed reason word.</summary>
    private static string? Evaluate(HttpContext context, PanelSessionStore sessions, string? cookie, out CancellationToken sessionEnded)
    {
        sessionEnded = CancellationToken.None;
        var path = context.Request.Path.Value ?? "";
        if (CookieDeniedPrefixes.Any(p => IsUnder(path, p)))
        {
            return "route_not_cookie_enabled";
        }

        if (!IsLoopbackHostAndPort(context))
        {
            return "host";
        }

        // Any method: a page on another local port is same-site (so the Strict cookie is sent) and a GET can have side effects.
        // A browser always sends Sec-Fetch-Site; absent (curl, old client) is not blocked here, "none" is a typed URL.
        var secFetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (secFetchSite.Length > 0
            && !string.Equals(secFetchSite, "same-origin", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(secFetchSite, "none", StringComparison.OrdinalIgnoreCase))
        {
            return "site";
        }

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !IsSameOrigin(context))
        {
            return "origin";
        }

        return sessions.TryAuthorize(cookie, out sessionEnded) ? null : "session";
    }

    private static bool IsUnder(string path, string prefix) =>
        path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (path.Length == prefix.Length || path[prefix.Length] == '/');

    // DNS-rebinding guard: a page on evil.example resolving to 127.0.0.1 still sends Host: evil.example.
    private static bool IsLoopbackHostAndPort(HttpContext context)
    {
        var host = context.Request.Host;
        return host.HasValue
            && host.Port is { } port
            && port == context.Connection.LocalPort
            && LoopbackHosts.Contains(host.Host, StringComparer.OrdinalIgnoreCase);
    }

    // CSRF guard. Sec-Fetch-Site is set by the browser and cannot be forged by page script; when present it must say same-origin.
    // Origin, when present, must be exactly this loopback origin ("null" and foreign origins fail). Neither header = not proven.
    private static bool IsSameOrigin(HttpContext context)
    {
        var headers = context.Request.Headers;
        var secFetchSite = headers["Sec-Fetch-Site"].ToString();
        if (secFetchSite.Length > 0 && !string.Equals(secFetchSite, "same-origin", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var origin = headers.Origin.ToString();
        if (origin.Length > 0)
        {
            return string.Equals(origin, "http://" + context.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
        }

        return secFetchSite.Length > 0;
    }

    private static string AuditPath(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        return path.Length <= 120 ? path : path[..120];
    }
}
