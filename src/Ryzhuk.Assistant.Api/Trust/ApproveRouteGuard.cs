using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// The zone check of an approve route (TRUST10B2), run before anything executes. The text comes from the stored record, never from the request; the proof is
/// the one a <c>challenge_id</c> names, taken only for this exact text and this session. The refusal is the one the control plane gate gives (428 or 503),
/// so a client reads one shape. Shadow lets the route go on, as it does for the gate.
/// </summary>
internal static class ApproveRouteGuard
{
    private const long MaxBodyBytes = 16 * 1024;
    private const int MaxChallengeIdLength = 256;

    /// <summary>Null when the route may go on; otherwise the refusal to return. An authorizer fault is a refusal (fail closed), never a pass.</summary>
    public static IResult? Check(IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, (string Zone, ZoneOperation Op) cell, string text, string? challengeId, GrantCoverage coverage = GrantCoverage.Operation) =>
        Refusal(Authorize(zones, stash, context, time, cell, text, challengeId, coverage));

    /// <summary>The zone decision for <paramref name="text"/>, with the proof the challenge names (taken only for this text and session). A fault is <c>Unavailable</c> in Enforce, never an exception and never a pass.</summary>
    public static ZoneAuthorization Authorize(IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, (string Zone, ZoneOperation Op) cell, string text, string? challengeId, GrantCoverage coverage = GrantCoverage.Operation) =>
        AuthorizeWithProof(zones, stash, context, time, cell, text, challengeId, coverage).Authorization;

    /// <summary>As <see cref="Authorize"/>, and whether a proof went into the decision (a stream opened on one lives by its deadline, not by the session level).</summary>
    public static (ZoneAuthorization Authorization, bool ProofUsed) AuthorizeWithProof(IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, (string Zone, ZoneOperation Op) cell, string text, string? challengeId, GrantCoverage coverage = GrantCoverage.Operation)
    {
        try
        {
            var proof = stash.TryTake(challengeId, ContentHash.Sha256Hex(text), OperationProofStash.BindingOf(context));
            return (zones.Authorize(cell.Zone, cell.Op, new AuthorizationContext(text, time.GetUtcNow(), Proof: proof, Coverage: coverage)), proof is not null);
        }
        catch (Exception)
        {
            return (new ZoneAuthorization.Unavailable(TrustComponent.Engine, TrustEnforcement.Enforce), false);
        }
    }

    /// <summary>
    /// Null when the decision lets the route go on; otherwise the 428 or 503 the control plane gate gives. <paramref name="shadowPasses"/> false
    /// (the filter already knows the mode is Enforce) refuses whatever mode the decision carries.
    /// </summary>
    public static IResult? Refusal(ZoneAuthorization authorization, bool shadowPasses = true)
    {
        switch (authorization)
        {
            case ZoneAuthorization.Decided { Mode: TrustEnforcement.Shadow } or ZoneAuthorization.Unavailable { Mode: TrustEnforcement.Shadow } when shadowPasses:
            case ZoneAuthorization.Decided { Decision: ZoneDecision.Allowed }:
                return null;
            case ZoneAuthorization.Decided decided:
                return ApiHelpers.ToHttpResult(new GateResult(PolicyDecision.Deny(ActionOriginType.OwnerCommand, "trust: proof required"), GateStatus.ProofRequired, null, null, decided.Decision));
            default:
                var component = (authorization as ZoneAuthorization.Unavailable)?.Component.ToString().ToLowerInvariant() ?? "engine";
                return ApiHelpers.ToHttpResult(new GateResult(PolicyDecision.Deny(ActionOriginType.OwnerCommand, "trust: component unavailable"), GateStatus.TrustUnavailable, component, null));
        }
    }

    /// <summary>
    /// The optional JSON body of an approve route, read once and capped: 413 over the cap (declared or streamed), 400 for malformed JSON (422 for a chunked body, as the approve route always answered),
    /// and no body at all (nothing sent, or not JSON) is an empty result so the route goes on without a proof or a shown hash.
    /// </summary>
    public static async Task<ApproveBody> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        var chunked = request.ContentLength is null && !StringValues.IsNullOrEmpty(request.Headers.TransferEncoding);
        if (request.ContentLength is not > 0 && !chunked)
        {
            return default;
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return new ApproveBody(default, OwnerRouteKit.TooLarge());
        }

        if (!request.HasJsonContentType())
        {
            return default;
        }

        if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
        {
            return new ApproveBody(default, OwnerRouteKit.TooLarge());
        }

        try
        {
            return new ApproveBody(await request.ReadFromJsonAsync<JsonElement>(cancellationToken: ct), null);
        }
        catch (BadHttpRequestException)
        {
            return new ApproveBody(default, OwnerRouteKit.TooLarge());
        }
        catch (InvalidOperationException)
        {
            // A JSON content type whose charset the framework cannot decode (charset=bogus) makes ReadFromJsonAsync throw: a malformed request, never a 500.
            return new ApproveBody(default, OwnerRouteKit.InvalidBody());
        }
        catch (JsonException)
        {
            // A chunked body that is not valid JSON: the shown hash cannot be bound, so it is refused (422, the answer of the approvals route since A-016).
            return new ApproveBody(default, chunked
                ? Results.Json(new { error = "validation_error", message = "corpo JSON non valido" }, statusCode: StatusCodes.Status422UnprocessableEntity)
                : OwnerRouteKit.InvalidBody());
        }
    }

    /// <summary>The optional <c>challenge_id</c> of the body: a string without control characters (NUL included) and of sane length, else a 400; a missing or non-string one is simply no proof.</summary>
    public static (string? ChallengeId, IResult? Refusal) ChallengeIdOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("challenge_id", out var id) || id.ValueKind != JsonValueKind.String)
        {
            return (null, null);
        }

        var value = id.GetString();
        return value is not null && (value.Length > MaxChallengeIdLength || value.Any(char.IsControl)) ? (null, OwnerRouteKit.InvalidBody()) : (value, null);
    }
}

/// <summary>The body read by <see cref="ApproveRouteGuard.ReadBodyAsync"/>: <see cref="Root"/> is undefined when there is none, <see cref="Refusal"/> the answer when it must be refused.</summary>
internal readonly record struct ApproveBody(JsonElement Root, IResult? Refusal);
