using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10 M3: the HTTP trust context on its own: per-request ids and keys, and the bearer-versus-cookie rule.</summary>
public sealed class HttpTrustRequestContextTests : IDisposable
{
    private readonly PanelSessionStore _panel = new();

    public void Dispose() => _panel.Dispose();

    private static (HttpTrustRequestContext Context, FixedAccessor Accessor) Make(PanelSessionStore panel, params IPlaceEvidenceProvider[] evidence)
    {
        var accessor = new FixedAccessor { HttpContext = new DefaultHttpContext() };
        return (new HttpTrustRequestContext(accessor, panel, evidence), accessor);
    }

    private string Cookie() => _panel.TryRedeemCode(_panel.IssueLoginCode())!;

    private static void SetCookie(HttpContext http, string cookie) => http.Request.Headers.Cookie = PanelSessionStore.CookieName + "=" + cookie;

    [Fact]
    public void TwoRequests_GetDifferentRequestIds_AndOneRequestKeepsItsId()
    {
        var (one, _) = Make(_panel);
        var (two, _) = Make(_panel);

        var first = one.RequestId;
        Assert.NotNull(first);
        Assert.Equal(32, first.Length);
        Assert.NotEqual(first, two.RequestId);
        Assert.Equal(first, one.RequestId);
        Assert.Equal(one.SessionKey, one.SessionKey);
    }

    [Fact]
    public void BearerRequest_IsEphemeral_WithANewKeyEachRequest()
    {
        var (one, _) = Make(_panel);
        var (two, _) = Make(_panel);

        Assert.True(one.IsEphemeral);
        Assert.StartsWith("bearer:", one.SessionKey, StringComparison.Ordinal);
        Assert.NotEqual(one.SessionKey, two.SessionKey);
    }

    [Fact]
    public void BearerPlusValidCookie_IsEphemeral_NotTheCookieSession()
    {
        var cookie = Cookie();
        var (withBearer, accessor) = Make(_panel);
        SetCookie(accessor.HttpContext!, cookie);
        accessor.HttpContext!.Request.Headers.Authorization = "Bearer something";
        var (other, otherAccessor) = Make(_panel);
        SetCookie(otherAccessor.HttpContext!, cookie);
        otherAccessor.HttpContext!.Request.Headers.Authorization = "Bearer something";

        Assert.True(withBearer.IsEphemeral);
        Assert.StartsWith("bearer:", withBearer.SessionKey, StringComparison.Ordinal);
        Assert.NotEqual(withBearer.SessionKey, other.SessionKey);
    }

    [Fact]
    public void ValidCookieWithoutBearer_IsAStablePanelSession_AndAnUnknownCookieIsNot()
    {
        var cookie = Cookie();
        var (one, oneAccessor) = Make(_panel);
        SetCookie(oneAccessor.HttpContext!, cookie);
        var (two, twoAccessor) = Make(_panel);
        SetCookie(twoAccessor.HttpContext!, cookie);
        var (bogus, bogusAccessor) = Make(_panel);
        SetCookie(bogusAccessor.HttpContext!, "not-a-session");

        Assert.False(one.IsEphemeral);
        Assert.StartsWith("panel:", one.SessionKey, StringComparison.Ordinal);
        Assert.DoesNotContain(cookie, one.SessionKey, StringComparison.Ordinal);
        Assert.Equal(one.SessionKey, two.SessionKey);
        Assert.NotEqual(one.RequestId, two.RequestId);
        Assert.True(bogus.IsEphemeral);
    }

    [Fact]
    public void WithoutHttpContext_IsUnknownAndEphemeral_AndAFailingProviderAttestsNothing()
    {
        var none = new HttpTrustRequestContext(new FixedAccessor(), _panel, []);
        var (failing, _) = Make(_panel, new Evidence(PlaceSignal.ConsoleSession | PlaceSignal.PcDeviceKeyVerified | PlaceSignal.HomeNetworkMatched, throws: true));
        var (home, _) = Make(_panel, new Evidence(PlaceSignal.ConsoleSession | PlaceSignal.PcDeviceKeyVerified | PlaceSignal.HomeNetworkMatched, throws: false));

        Assert.Equal(Place.Sconosciuto, none.Place);
        Assert.True(none.IsEphemeral);
        Assert.Null(none.RequestId);
        Assert.Equal(Place.Sconosciuto, failing.Place);
        Assert.Equal(Place.Casa, home.Place);
    }

    // HttpContextAccessor keeps its context in one shared AsyncLocal, so two of them would see the same request.
    private sealed class FixedAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class Evidence(PlaceSignal signal, bool throws) : IPlaceEvidenceProvider
    {
        public PlaceSignal Signal { get; } = signal;

        public bool Attests(HttpContext http) => throws ? throw new InvalidOperationException("no") : true;
    }
}
