using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>The epochs a stream route reads before it asks for the decision, so a change in between is seen at the first round.</summary>
internal readonly record struct StreamStart(long Epoch, long DuressEpoch)
{
    public static StreamStart Read(IServiceProvider services)
    {
        var engine = services.GetRequiredService<ITrustEngine>();
        return new StreamStart(engine.SecurityEpoch, engine.DuressEpoch);
    }
}

/// <summary>
/// The re-check of an open stream (TRUST11C1). One <see cref="PeriodicTimer"/> loop per stream, so rounds never overlap; it runs beside <c>next</c>
/// and is always awaited before the filter returns, whether <c>next</c> ends or throws. In Enforce a round that finds the grant gone aborts the connection
/// (the handlers watch <c>RequestAborted</c>) and then audits the reason; a fault inside a round closes the stream too (<c>check_failed</c>).
/// Shadow never closes: a round that would have closed audits <c>trust.shadow</c> once per reason, from a set only the loop of that stream reads and writes.
/// </summary>
internal static class TrustStreamWatch
{
    public static readonly TimeSpan MaxLife = TimeSpan.FromMinutes(15);

    /// <summary>The grant of a stream the filter lets through; <paramref name="authorization"/> is null when there was no decision (a Shadow pass), which can never keep an Enforce stream open.</summary>
    public static StreamGrant GrantFor(IServiceProvider services, StreamStart start, ZoneAuthorization? authorization, bool proofUsed)
    {
        var context = services.GetRequiredService<ITrustRequestContext>();
        var limit = services.GetRequiredService<TimeProvider>().GetUtcNow() + MaxLife;
        if (authorization is not ZoneAuthorization.Decided decided)
        {
            return new StreamGrant(context.SessionKey, StreamBasis.Proof, 0, limit, start.Epoch, start.DuressEpoch, Enforced: false);
        }

        var session = decided.Session;
        var byProof = proofUsed || context.IsEphemeral || session.FreshProofRequired || session.Lockdown != LockdownKind.None;
        var enforced = decided.Decision is ZoneDecision.Allowed && decided.Mode == TrustEnforcement.Enforce;
        var deadline = byProof || session.ExpiresAt is not { } expires || expires > limit ? limit : expires;
        return new StreamGrant(session.SessionKey, byProof ? StreamBasis.Proof : StreamBasis.Session, (int)session.Level, deadline, start.Epoch, start.DuressEpoch, enforced);
    }

    public static async ValueTask<object?> RunAsync(HttpContext http, StreamGrant grant, Func<ValueTask<object?>> next)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        var loop = LoopAsync(http, grant, stop.Token);
        try
        {
            return await next();
        }
        finally
        {
            await stop.CancelAsync();
            await loop;
        }
    }

    private static async Task LoopAsync(HttpContext http, StreamGrant grant, CancellationToken token)
    {
        try
        {
            var services = http.RequestServices;
            var options = services.GetRequiredService<TrustStreamOptions>();
            var time = services.GetRequiredService<TimeProvider>();
            using var timer = new PeriodicTimer(options.CheckInterval, time);
            var shadowed = new HashSet<string>(StringComparer.Ordinal);
            while (await timer.WaitForNextTickAsync(token))
            {
                if (Round(http, services, options, time, grant, shadowed))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The request ended or the handler returned: the normal exit, nothing to close or audit.
        }
        catch (Exception)
        {
            Close(http, grant, "check_failed");
        }
    }

    /// <summary>One round; true when the stream was closed. Never throws.</summary>
    private static bool Round(HttpContext http, IServiceProvider services, TrustStreamOptions options, TimeProvider time, StreamGrant grant, HashSet<string> shadowed)
    {
        var shadow = OwnerRouteTrustFilter.ReadMode(services) != TrustEnforcement.Enforce;
        string? reason;
        try
        {
            options.CheckStarted?.Invoke();
            reason = ReasonToClose(services, time, grant, shadow);
        }
        catch (Exception)
        {
            reason = "check_failed";
        }

        var closed = reason is not null && !shadow;
        if (closed)
        {
            Close(http, grant, reason!);
        }
        else if (reason is not null && shadowed.Add(reason))
        {
            AuditShadow(http, grant, reason);
        }

        try
        {
            options.CheckCompleted?.Invoke();
        }
        catch (Exception)
        {
            // A test hook never changes the outcome of a round.
        }

        return closed;
    }

    /// <summary>Why an Enforce stream would close now; in Shadow a grant that was never enforced is not a reason (the mode is why), the rest is what Enforce would have said.</summary>
    private static string? ReasonToClose(IServiceProvider services, TimeProvider time, StreamGrant grant, bool shadow)
    {
        var engine = services.GetRequiredService<ITrustEngine>();
        if (!grant.Enforced && !shadow)
        {
            return "not_enforced";
        }

        if (time.GetUtcNow() >= grant.Deadline)
        {
            return "expired";
        }

        if (engine.SecurityEpoch != grant.Epoch)
        {
            return "security_epoch";
        }

        if (engine.DuressEpoch != grant.DuressEpoch)
        {
            return "duress";
        }

        if (grant.Basis == StreamBasis.Session && (engine.Peek(grant.SessionKey) is not { } session || (int)session.Level < grant.MinLevel))
        {
            return "session_level";
        }

        return null;
    }

    /// <summary>Abort first, then the audit record; a broken audit never keeps the stream open and never throws.</summary>
    private static void Close(HttpContext http, StreamGrant grant, string reason)
    {
        try
        {
            http.Abort();
        }
        catch (Exception)
        {
            // Nothing more can be done for a connection that cannot be aborted.
        }

        Audit(http, "trust.stream.closed", "denied", Detail(http, grant, reason));
    }

    /// <summary>Shadow only records what Enforce would have done; a broken audit changes nothing.</summary>
    private static void AuditShadow(HttpContext http, StreamGrant grant, string reason) =>
        Audit(http, "trust.shadow", "shadow", Detail(http, grant, reason) + ";phase=recheck");

    private static string Detail(HttpContext http, StreamGrant grant, string reason)
    {
        var pattern = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;
        return $"method=GET;pattern={pattern};basis={grant.Basis};reason={reason}";
    }

    private static void Audit(HttpContext http, string action, string outcome, string detail)
    {
        try
        {
            http.RequestServices.GetRequiredService<AuditLedger>().Write("trust", action, outcome, detail: detail);
        }
        catch (Exception)
        {
            // An audit that cannot be written never changes the closing.
        }
    }
}
