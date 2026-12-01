using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// USE1b: lets the owner open the panel without typing the token. <c>POST /v1/assistant/panel/login-code</c> (owner bearer only,
/// <see cref="OwnerBearerAuthMiddleware"/> never lets a cookie reach it) returns a one-time code; <c>GET /assistant/login?code=</c>
/// (unauthenticated, but it only exchanges a valid code) sets the <c>ryzhuk_panel</c> cookie and redirects to <c>/assistant</c> so
/// the code never stays in the address bar; <c>POST /v1/assistant/panel/logout</c> revokes the session. The audit carries a short
/// hash of the session id at most: never the code, the cookie value or the token.
/// </summary>
public static class PanelLoginEndpoints
{
    private const string DashboardPath = "/assistant";
    private const string RejectedPage =
        "<!doctype html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>Accesso non riuscito</title></head>"
        + "<body><h1>Accesso non riuscito</h1>"
        + "<p>Il collegamento &egrave; scaduto o gi&agrave; stato usato. Apri di nuovo il pannello dal programma Ryzhuk.</p></body></html>";

    public static void Map(WebApplication app)
    {
        app.MapPost("/v1/assistant/panel/login-code", (PanelSessionStore sessions) => Results.Ok(new { code = sessions.IssueLoginCode() }));

        app.MapGet("/assistant/login", (HttpContext context, PanelSessionStore sessions, AuditLedger audit) =>
        {
            var codes = context.Request.Query["code"];
            var session = codes.Count == 1 ? sessions.TryRedeemCode(codes[0]) : null;
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (session is null)
            {
                if (sessions.ShouldAuditRejection("invalid_code", out var suppressed))
                {
                    audit.Write(actor: "api", action: "panel.session_rejected", outcome: "deny", reason: "invalid_code", detail: $"route=/assistant/login suppressed={suppressed}");
                }

                context.Response.Headers.ContentSecurityPolicy = "default-src 'none'";
                return Results.Content(RejectedPage, "text/html; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }

            audit.Write(actor: "api", action: "panel.session_created", outcome: "allow", detail: $"session={PanelSessionStore.ShortId(session)}");
            context.Response.Cookies.Append(PanelSessionStore.CookieName, session, CookieOptions());
            return Results.Redirect(DashboardPath);
        });

        app.MapPost("/v1/assistant/panel/logout", (HttpContext context, PanelSessionStore sessions, AuditLedger audit) =>
        {
            var cookie = context.Request.Cookies[PanelSessionStore.CookieName];
            var revoked = sessions.Revoke(cookie);
            if (revoked)
            {
                audit.Write(actor: "api", action: "panel.session_revoked", outcome: "allow", detail: $"session={PanelSessionStore.ShortId(cookie!)}");
            }

            context.Response.Cookies.Delete(PanelSessionStore.CookieName, CookieOptions());
            return Results.Ok(new { revoked });
        });
    }

    // Loopback http: Secure would make the browser drop the cookie. Strict: never sent on a cross-site navigation.
    private static CookieOptions CookieOptions() => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = PanelSessionStore.SessionLifetime,
        Secure = false,
        IsEssential = true,
    };
}
