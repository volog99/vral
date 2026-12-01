using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Ryzhuk.Assistant.Api.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST11A: the canonical request text the route filter binds to a proof (method, pattern, route values, query, body).</summary>
public sealed class TrustRequestTextTests
{
    private const string Pattern = "/v1/assistant/memory";

    private static IQueryCollection Query(string raw) => new QueryCollection(QueryHelpers.ParseQuery(raw));

    private static string Text(string query, RouteValueDictionary? route = null, string? body = null, string method = "GET", string pattern = Pattern) =>
        TrustRequestText.Build(method, pattern, route ?? [], Query(query), body);

    [Fact]
    public void QueryOrder_DoesNotChangeText() =>
        Assert.Equal(Text("?a=1&b=2"), Text("?b=2&a=1"));

    [Theory]
    [InlineData("?q=a+b", "?q=a%20b", true)]
    [InlineData("?Q=a", "?q=a", true)]
    [InlineData("?q=", "", false)]
    [InlineData("?a=1&a=2", "?a=1,2", false)]
    [InlineData("?q=%2541", "?q=A", false)]
    [InlineData("?limit%3D5%26q=foo", "?limit=5&q=foo", false)]
    [InlineData("?a=x%26b%3Dy", "?a=x&b=y", false)]
    [InlineData("?a=1&a=2", "?a=2&a=1", false)]
    [InlineData("?a=%3Fb", "?a=%3Fb&c=", false)]
    public void QueryCanonical_Variants(string left, string right, bool equal)
    {
        var a = Text(left);
        var b = Text(right);
        Assert.Equal(equal, a == b);
    }

    [Fact]
    public void QueryCanonical_EncodedPercentStaysVisible() =>
        Assert.Contains("q=%2541", Text("?q=%2541"), StringComparison.Ordinal);

    [Fact]
    public void QuestionMarkEscape_KeepsRouteAndQueryApart()
    {
        // Without the "?" escape both would read "id=1?b?c=": the route part would run into the query part.
        Assert.NotEqual(
            Text("c", new RouteValueDictionary { ["id"] = "1?b" }),
            Text("b%3Fc", new RouteValueDictionary { ["id"] = "1" }));
        Assert.NotEqual(
            Text("", new RouteValueDictionary { ["id"] = "x?q=1" }),
            Text("q=1", new RouteValueDictionary { ["id"] = "x" }));
    }

    [Fact]
    public void RouteValues_WithSeparators_DoNotMerge()
    {
        var merged = Text("", new RouteValueDictionary { ["a"] = "x&b=y" });
        var split = Text("", new RouteValueDictionary { ["a"] = "x", ["b"] = "y" });
        Assert.NotEqual(merged, split);
    }

    [Fact]
    public void MethodPatternAndBody_AreBound()
    {
        var baseline = Text("?q=a", body: "{\"a\":1}", method: "POST");
        Assert.NotEqual(baseline, Text("?q=a", body: "{\"a\":2}", method: "POST"));
        Assert.NotEqual(baseline, Text("?q=a", body: "{\"a\":1}", method: "PUT"));
        Assert.NotEqual(baseline, Text("?q=a", body: "{\"a\":1}", method: "POST", pattern: "/v1/assistant/working-memory"));
        Assert.NotEqual(Text("", new RouteValueDictionary { ["id"] = "1" }), Text("", new RouteValueDictionary { ["id"] = "2" }));
    }

    [Theory]
    [InlineData("?%E2%84%AAind=fact")]
    [InlineData("?%C5%BF=1")]
    [InlineData("?kind=fact&%C3%A9=1")]
    public void NonAsciiQueryKey_IsRejected(string raw)
    {
        var ex = Assert.Throws<TrustRequestTextException>(() => Text(raw));
        Assert.Equal("trust_query_key_not_ascii", ex.Code);
    }

    [Fact]
    public void NonAsciiQueryValue_IsAccepted() =>
        Assert.NotEmpty(Text("?q=%C3%A9"));
}
