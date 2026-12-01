using System.Net;
using System.Text;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class HttpExecutorHttpTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Last = request;
            return Task.FromResult(respond(request));
        }
    }

    private static ExecutorHttpRequest Request(string url) =>
        new(new Uri(url), new Dictionary<string, string> { ["x-api-key"] = "k" }, "{}");

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("http://api.anthropic.com/v1/messages")]
    [InlineData("https://evil.example/v1/messages")]
    [InlineData("https://api.anthropic.com.evil.example/v1/messages")]
    [InlineData("https://user:pw@api.anthropic.com/v1/messages")]
    [InlineData("https://127.0.0.1/v1/messages")]
    [InlineData("https://api.anthropic.com:8443/v1/messages")]
    [InlineData("file:///c:/windows/win.ini")]
    public async Task Only_the_two_provider_hosts_over_https_on_the_default_port_are_ever_contacted(string url)
    {
        var handler = new StubHandler(_ => Json("{}"));
        using var http = new HttpExecutorHttp(handler, maxResponseBytes: 1024, timeout: TimeSpan.FromSeconds(5));

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => http.PostJsonAsync(Request(url), CancellationToken.None));

        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("https://api.anthropic.com/v1/messages")]
    [InlineData("https://api.openai.com/v1/chat/completions")]
    public async Task The_provider_hosts_are_reached_with_the_headers_and_json_body(string url)
    {
        var handler = new StubHandler(_ => Json("{\"ok\":true}"));
        using var http = new HttpExecutorHttp(handler, 1024, TimeSpan.FromSeconds(5));

        var response = await http.PostJsonAsync(Request(url), CancellationToken.None);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("{\"ok\":true}", response.Body);
        Assert.Equal("k", handler.Last!.Headers.GetValues("x-api-key").Single());
        Assert.Equal(HttpMethod.Post, handler.Last.Method);
    }

    [Fact]
    public async Task A_redirect_is_returned_as_is_and_never_followed_so_the_key_cannot_follow_it()
    {
        var handler = new StubHandler(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://evil.example/steal");
            return redirect;
        });
        using var http = new HttpExecutorHttp(handler, 1024, TimeSpan.FromSeconds(5));

        var response = await http.PostJsonAsync(Request("https://api.anthropic.com/v1/messages"), CancellationToken.None);

        Assert.Equal(302, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void The_production_handler_does_not_follow_redirects_or_use_cookies()
    {
        var handler = HttpExecutorHttp.CreateProductionHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    [Fact]
    public async Task A_response_larger_than_the_cap_is_cut_not_buffered_whole()
    {
        var handler = new StubHandler(_ => Json(new string('a', 100_000)));
        using var http = new HttpExecutorHttp(handler, maxResponseBytes: 4096, timeout: TimeSpan.FromSeconds(5));

        var response = await http.PostJsonAsync(Request("https://api.openai.com/v1/chat/completions"), CancellationToken.None);

        Assert.Equal(200, response.StatusCode);
        Assert.True(response.Body.Length <= 4096);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        var handler = new StubHandler(_ => Json("{}"));
        using var http = new HttpExecutorHttp(handler, 1024, TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.PostJsonAsync(Request("https://api.openai.com/v1/chat/completions"), cts.Token));
    }
}
