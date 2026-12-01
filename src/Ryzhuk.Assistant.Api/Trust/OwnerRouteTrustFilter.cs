using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// The trust check of the <c>/v1/assistant</c> group (TRUST11B2), fail closed. The rule comes from the endpoint (<c>RoutePattern.RawText</c> and the
/// <see cref="HttpMethodMetadata"/> it declares), never from the raw URL; a method the endpoint does not declare gets the strongest rule.
/// <c>Exempt</c> and <c>SelfAuthorized</c> routes go on (an exempt one never touches the engine, the rules or the trust DB); a <c>Zone</c> route is
/// decided on a text that binds route, query and body. Any fault before <c>next</c> is a 503 and never a pass; what <c>next</c> throws is not caught here.
/// A stream route that passes also gets its <see cref="StreamGrant"/>, kept in <c>HttpContext.Items</c> for <see cref="TrustStreamWatch"/>, which re-checks it while the handler runs. The proof is requested with the
/// <c>operation</c> coverage, so a route that gates itself again later shows its own text; only the vetted <see cref="TrustRouteMap.GateCovered"/>
/// routes (gate text built from the request alone) ask the <c>request</c> coverage, so one proof serves the filter and the gate.
/// </summary>
public sealed class OwnerRouteTrustFilter : IEndpointFilter
{
    public const string ProofHeader = "X-Ryzhuk-Trust-Challenge";
    public const int MaxBodyBytes = 1024 * 1024;
    private const int MaxChallengeIdLength = 256;
    private const string UnknownMethod = "OTHER";
    public const string DuplicateKeyCode = "trust_body_duplicate_key";
    public const string CharsetCode = "trust_body_charset";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        IResult? refusal;
        try
        {
            refusal = await CheckAsync(context.HttpContext);
        }
        catch (Exception)
        {
            // Never next: an unreadable rule, a broken service or an aborted body read leaves the handler unexecuted.
            refusal = Unavailable();
        }

        if (refusal is not null)
        {
            return refusal;
        }

        return context.HttpContext.Items[GrantKey] is StreamGrant grant ? await TrustStreamWatch.RunAsync(context.HttpContext, grant, () => next(context)) : await next(context);
    }

    private static readonly object GrantKey = new();

    private static IResult Unavailable() => Results.Json(new { error = "trust_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult Invalid(string code) => Results.Json(new { error = code }, statusCode: StatusCodes.Status400BadRequest);

    private static async Task<IResult?> CheckAsync(HttpContext http)
    {
        var services = http.RequestServices;
        var endpoint = http.GetEndpoint() as RouteEndpoint;
        var pattern = endpoint?.RoutePattern.RawText ?? string.Empty;
        var requestMethod = http.Request.Method.ToUpperInvariant();
        var declared = endpoint?.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
        var method = declared is not null && declared.Contains(requestMethod, StringComparer.OrdinalIgnoreCase) ? requestMethod : UnknownMethod;
        var rule = TrustRouteMap.For(method, pattern);

        switch (rule)
        {
            case TrustRouteRule.Exempt exempt:
                TryAudit(services, "trust.route.exempt", method, pattern, exempt.Reason, "ok");
                return null;
            case TrustRouteRule.SelfAuthorized:
                return null;
            case TrustRouteRule.Zone zone:
                if (!TrustRouteMap.Routes.ContainsKey((method, pattern)))
                {
                    TryAudit(services, "trust.route.unmapped", method, pattern, "strongest rule applied", "denied");
                }

                return await CheckZoneAsync(http, services, method, pattern, zone);
            default:
                return Unavailable();
        }
    }

    private static async Task<IResult?> CheckZoneAsync(HttpContext http, IServiceProvider services, string method, string pattern, TrustRouteRule.Zone zone)
    {
        var zones = services.GetRequiredService<IZoneAuthorizer>();
        // A stream's epochs are read before anything is decided: a change in between closes it at the first round.
        StreamStart? start = TrustRouteMap.Streams.Contains((method, pattern)) ? StreamStart.Read(services) : null;
        var stash = services.GetRequiredService<OperationProofStash>();
        var context = services.GetRequiredService<ITrustRequestContext>();
        var time = services.GetRequiredService<TimeProvider>();
        var request = http.Request;

        var challengeId = ChallengeIdOf(request, out var badHeader);
        if (badHeader)
        {
            return Invalid("invalid_request");
        }

        var shadow = ReadMode(services) == TrustEnforcement.Shadow;
        var (body, tooLarge, bodyCode) = await ReadBodyAsync(request, http.RequestAborted);
        if (tooLarge)
        {
            return Results.Json(new { error = "payload_too_large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        string text;
        try
        {
            if ((bodyCode is not null || body is not null) && request.HasJsonContentType() && HasNonUtf8Charset(request.ContentType))
            {
                // The handler's ReadFromJsonAsync honours the charset: the text bound here (UTF-8) would not be the document it parses.
                throw new TrustRequestTextException(CharsetCode);
            }

            if (bodyCode is not null)
            {
                throw new TrustRequestTextException(bodyCode);
            }

            if (body is not null && request.HasJsonContentType() && JsonDuplicateKeys.Has(body))
            {
                throw new TrustRequestTextException(DuplicateKeyCode);
            }

            text = TrustRequestText.Build(method, pattern, request.RouteValues, request.Query, body);
        }
        catch (TrustRequestTextException ex)
        {
            if (!shadow)
            {
                return Invalid(ex.Code);
            }

            TryAudit(services, "trust.shadow", method, pattern, ex.Code, "shadow");
            Remember(http, services, start, null, false);
            return null;
        }

        var coverage = TrustRouteMap.GateCovered.Contains((method, pattern)) ? GrantCoverage.Request : GrantCoverage.Operation;
        var (authorization, proofUsed) = ApproveRouteGuard.AuthorizeWithProof(zones, stash, context, time, (zone.ZoneId, zone.Op), text, challengeId, coverage);
        if (shadow && authorization is ZoneAuthorization.Decided { Mode: TrustEnforcement.Shadow } or ZoneAuthorization.Unavailable { Mode: TrustEnforcement.Shadow })
        {
            if (authorization is not ZoneAuthorization.Decided { Decision: ZoneDecision.Allowed })
            {
                var reason = authorization is ZoneAuthorization.Decided decided ? decided.Decision.GetType().Name : "Unavailable";
                TryAudit(services, "trust.shadow", method, pattern, reason, "shadow");
            }

            Remember(http, services, start, authorization, proofUsed);
            return null;
        }

        var refusal = ApproveRouteGuard.Refusal(authorization, shadowPasses: false);
        if (refusal is null)
        {
            Remember(http, services, start, authorization, proofUsed);
        }

        return refusal;
    }

    /// <summary>For a stream route that goes on: its grant, for the re-check that runs while the handler does.</summary>
    private static void Remember(HttpContext http, IServiceProvider services, StreamStart? start, ZoneAuthorization? authorization, bool proofUsed)
    {
        if (start is { } read)
        {
            http.Items[GrantKey] = TrustStreamWatch.GrantFor(services, read, authorization, proofUsed);
        }
    }

    /// <summary>True when the content type names a charset other than UTF-8 (case-insensitive, quotes allowed, <c>utf8</c> too); an unparsable type is not UTF-8.</summary>
    private static bool HasNonUtf8Charset(string? contentType)
    {
        if (!Microsoft.Net.Http.Headers.MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            return true;
        }

        if (!parsed.Charset.HasValue)
        {
            return false;
        }

        var charset = Microsoft.Net.Http.Headers.HeaderUtilities.RemoveQuotes(parsed.Charset);
        return !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase) && !charset.Equals("utf8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The mode of the active rules; an unreadable one is Enforce.</summary>
    internal static TrustEnforcement ReadMode(IServiceProvider services)
    {
        try
        {
            return services.GetRequiredService<ZoneRuleSetProvider>().Active.Enforcement;
        }
        catch (Exception)
        {
            return TrustEnforcement.Enforce;
        }
    }

    /// <summary>The <c>challenge_id</c> of the proof header: one value, sane length, no control characters; anything else is a bad request.</summary>
    private static string? ChallengeIdOf(HttpRequest request, out bool bad)
    {
        bad = false;
        var values = request.Headers[ProofHeader];
        if (values.Count == 0)
        {
            return null;
        }

        var value = values.Count == 1 ? values[0] : null;
        if (value is null || value.Length > MaxChallengeIdLength || value.Any(char.IsControl))
        {
            bad = true;
            return null;
        }

        return value.Length == 0 ? null : value;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The body as UTF-8, read once with buffering up to <see cref="MaxBodyBytes"/> and rewound for the handler. Bytes that are not UTF-8 give a code
    /// (the text cannot be canonical: two different bodies must never bind to the same text).
    /// </summary>
    private static async Task<(string? Body, bool TooLarge, string? Code)> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return (null, true, null);
        }

        request.EnableBuffering();
        using var collected = new MemoryStream();
        var chunk = new byte[8192];
        while (collected.Length <= MaxBodyBytes)
        {
            var wanted = (int)Math.Min(chunk.Length, MaxBodyBytes + 1 - collected.Length);
            var read = await request.Body.ReadAsync(chunk.AsMemory(0, wanted), ct);
            if (read == 0)
            {
                break;
            }

            collected.Write(chunk, 0, read);
        }

        request.Body.Position = 0;
        if (collected.Length > MaxBodyBytes)
        {
            return (null, true, null);
        }

        if (collected.Length == 0)
        {
            return (null, false, null);
        }

        try
        {
            return (StrictUtf8.GetString(collected.GetBuffer(), 0, (int)collected.Length), false, null);
        }
        catch (DecoderFallbackException)
        {
            return (null, false, "trust_body_not_utf8");
        }
    }

    /// <summary>Best effort and at most once a minute per key: a broken audit never blocks or fails the request.</summary>
    private static void TryAudit(IServiceProvider services, string action, string method, string pattern, string reason, string outcome)
    {
        try
        {
            var throttle = services.GetRequiredService<TrustAuditThrottle>();
            if (throttle.ShouldWrite($"{action}|{method}|{pattern}|{reason}", services.GetRequiredService<TimeProvider>().GetUtcNow()))
            {
                services.GetRequiredService<AuditLedger>().Write("trust", action, outcome, detail: $"method={method};pattern={pattern};reason={reason}");
            }
        }
        catch (Exception)
        {
            // An audit that cannot be written never changes the answer.
        }
    }
}
