using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>What the trust subsystem attested about the request (sub-plans 2 and 3 register providers; none is registered yet, so the place is Sconosciuto).</summary>
public interface IPlaceEvidenceProvider
{
    PlaceSignal Signal { get; }

    /// <summary>True only when the server itself verified the evidence; never read from a header or a body field of the client.</summary>
    bool Attests(HttpContext http);
}

/// <summary>
/// The only production <see cref="ITrustRequestContext"/> (TRUST10). Place and level come only from server-side evidence:
/// the place from the attesting providers, the session from the panel cookie the session store accepts (key = SHA-256 of the cookie, never the cookie).
/// A bearer-only request is ephemeral with 128 fresh random bits as key, so two bearer clients never share a level. The values are fixed
/// at the first read of a request. <c>X-Ryzhuk-Origin-*</c> and any <c>place</c> field are never read.
/// </summary>
public sealed class HttpTrustRequestContext(IHttpContextAccessor http, PanelSessionStore panel, IEnumerable<IPlaceEvidenceProvider> evidence) : ITrustRequestContext
{
    private static readonly object ItemsKey = new();

    private sealed record Resolved(string SessionKey, bool Ephemeral, Place Place, string RequestId);

    public string SessionKey => Read()?.SessionKey ?? "no-request";

    public Place Place => Read()?.Place ?? Place.Sconosciuto;

    public bool IsEphemeral => Read()?.Ephemeral ?? true;

    public string? RequestId => Read()?.RequestId;

    private Resolved? Read()
    {
        var context = http.HttpContext;
        if (context is null)
        {
            return null;
        }

        if (context.Items.TryGetValue(ItemsKey, out var cached) && cached is Resolved known)
        {
            return known;
        }

        var resolved = Resolve(context);
        context.Items[ItemsKey] = resolved;
        return resolved;
    }

    private Resolved Resolve(HttpContext context)
    {
        var requestId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var place = PlaceOf(context);
        // The middleware let a cookie in only without an Authorization header and with a live session: the same rule here, without refreshing the idle window.
        if (context.Request.Headers.Authorization.Count == 0
            && context.Request.Cookies.TryGetValue(PanelSessionStore.CookieName, out var cookie)
            && panel.PeekSessionValid(cookie))
        {
            return new Resolved("panel:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cookie))), false, place, requestId);
        }

        return new Resolved("bearer:" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), true, place, requestId);
    }

    private Place PlaceOf(HttpContext context)
    {
        var signals = PlaceSignal.None;
        foreach (var provider in evidence)
        {
            try
            {
                if (provider.Attests(context))
                {
                    signals |= provider.Signal;
                }
            }
            catch (Exception)
            {
                // A provider that cannot decide attests nothing.
            }
        }

        return PlaceResolver.Resolve(signals);
    }
}
