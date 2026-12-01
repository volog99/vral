using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class SearxNgSearchProviderTests
{
    private const string Question = "domanda riservata & speciale?";

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        public HttpRequestMessage? First { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            First ??= request;
            return respond(request, cancellationToken);
        }
    }

    private sealed class CapturingLogger : ILogger<SearxNgSearchProvider>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + exception);
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'x', offset, count);
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static HttpResponseMessage Json(string body, string contentType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    private static SearxNgSearchProvider NewProvider(FakeHandler handler, CapturingLogger? logger = null, SearchProviderOptions? options = null) =>
        new(options ?? new SearchProviderOptions { Provider = "searxng" }, logger ?? new CapturingLogger(), handler);

    private static string Results(params string[] urls) =>
        "{\"query\":\"x\",\"results\":[" + string.Join(',', urls.Select(u => "{\"title\":\"T\",\"content\":\"C\",\"url\":" + JsonSerializer.Serialize(u) + "}")) + "]}";

    [Fact]
    public async Task OnlyValidDeduplicatedHttpUrlsAreReturnedInOrderAndCapped()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(Results(
            "https://one.test/a",
            "javascript:alert(1)",
            "file:///etc/passwd",
            "/relative/path",
            "https://one.test/a",
            "https://user:pw@evil.test/x",
            "https://long.test/" + new string('a', 2048),
            "http://two.test/b",
            "https://three.test/c"))));
        using var provider = NewProvider(handler);

        var found = await provider.SearchAsync(Question, 2, CancellationToken.None);

        Assert.Equal(["https://one.test/a", "http://two.test/b"], found.Select(u => u.AbsoluteUri));
        Assert.Equal("http://127.0.0.1:8888/search?q=" + Uri.EscapeDataString(Question) + "&format=json", Assert.Single(handler.Requests).AbsoluteUri);
        Assert.Contains(handler.First!.Headers.Accept, h => h.MediaType == "application/json");
    }

    [Fact]
    public async Task ResultCountIsCappedByTheConfiguredMaximum()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(Results(Enumerable.Range(0, 8).Select(i => $"https://h{i}.test/").ToArray()))));
        using var provider = NewProvider(handler, options: new SearchProviderOptions { Provider = "searxng", MaxResults = 3, BaseUrl = "http://localhost:9000/" });

        var found = await provider.SearchAsync("q", 50, CancellationToken.None);

        Assert.Equal(3, found.Count);
        Assert.Equal("http://localhost:9000/search?q=q&format=json", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task ResultUrlsWithControlCharactersAreDropped()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Json(Results(
            "https://ok.test/a\u0007b",
            "https://ok.test/line\nbreak",
            "https://ok.test/nul\u0000x",
            "https://ok.test/del\u007fx",
            "https://good.test/fine"))));
        using var provider = NewProvider(handler);

        var found = await provider.SearchAsync(Question, 10, CancellationToken.None);

        Assert.Equal(["https://good.test/fine"], found.Select(u => u.AbsoluteUri));
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("fe80::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("0.0.0.0")]
    public void ResolvedAddressesInRefusedRangesAreNeverConnectedTo(string address) =>
        Assert.True(SearchProviderOptions.IsNeverAllowedAddress(System.Net.IPAddress.Parse(address)));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("10.0.0.5")]
    public void OrdinaryAddressesAreNotRefusedByTheConnectionCheck(string address) =>
        Assert.False(SearchProviderOptions.IsNeverAllowedAddress(System.Net.IPAddress.Parse(address)));

    [Fact]
    public async Task EmptyResultsGiveAnEmptyList()
    {
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(Json("{\"results\":[]}"))));

        Assert.Empty(await provider.SearchAsync("q", 5, CancellationToken.None));
    }

    [Fact]
    public async Task RedirectsAreNeverFollowed()
    {
        var handler = new FakeHandler((_, _) =>
        {
            var redirect = Status(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://169.254.169.254/latest");
            return Task.FromResult(redirect);
        });
        using var provider = NewProvider(handler);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => provider.SearchAsync("q", 5, CancellationToken.None));

        Assert.IsNotType<SearchProviderUnavailableException>(ex);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void ProductionHandlerDoesNotFollowRedirectsOrUseAProxyOrCookies()
    {
        var create = typeof(SearxNgSearchProvider).GetMethod("CreateHandler", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        using var handler = (SocketsHttpHandler)create.Invoke(null, [new SearchProviderOptions { Provider = "searxng", TimeoutSeconds = 7 }])!;

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.Equal(TimeSpan.FromSeconds(7), handler.ConnectTimeout);
    }

    private static SocketsHttpHandler NewProductionHandler()
    {
        var create = typeof(SearxNgSearchProvider).GetMethod("CreateHandler", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        return (SocketsHttpHandler)create.Invoke(null, [new SearchProviderOptions { Provider = "searxng", TimeoutSeconds = 5 }])!;
    }

    [Fact]
    public void ProductionHandlerChecksEveryConnectionWithAConnectCallback()
    {
        using var handler = NewProductionHandler();

        Assert.NotNull(handler.ConnectCallback);
    }

    [Theory]
    [InlineData("http://169.254.169.254/")]
    [InlineData("http://[fe80::1]/")]
    public async Task ProductionHandlerRefusesRefusedAddressesAtConnectTimeOffline(string url)
    {
        using var handler = NewProductionHandler();
        using var client = new HttpClient(handler);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));

        Assert.Contains("resolves to a refused address", ex.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ServerErrorsMeanTheProviderIsUnavailable(HttpStatusCode status)
    {
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(Status(status))));

        await Assert.ThrowsAsync<SearchProviderUnavailableException>(() => provider.SearchAsync("q", 5, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task OtherClientErrorsAreAPlainFailure(HttpStatusCode status)
    {
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(Status(status))));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => provider.SearchAsync("q", 5, CancellationToken.None));

        Assert.IsNotType<SearchProviderUnavailableException>(ex);
    }

    [Fact]
    public async Task ConnectionFailureMeansTheProviderIsUnavailable()
    {
        using var provider = NewProvider(new FakeHandler((_, _) => throw new HttpRequestException("connection refused")));

        await Assert.ThrowsAsync<SearchProviderUnavailableException>(() => provider.SearchAsync("q", 5, CancellationToken.None));
    }

    [Fact]
    public async Task ATimeoutNotCausedByTheCallerMeansTheProviderIsUnavailable()
    {
        using var provider = NewProvider(new FakeHandler((_, _) => throw new TaskCanceledException("timed out", new TimeoutException())));

        await Assert.ThrowsAsync<SearchProviderUnavailableException>(() => provider.SearchAsync("q", 5, CancellationToken.None));
    }

    [Fact]
    public async Task ASlowProviderIsCutAtTheConfiguredTimeout()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Status(HttpStatusCode.OK);
        });
        using var provider = NewProvider(handler, options: new SearchProviderOptions { Provider = "searxng", TimeoutSeconds = 1 });

        await Assert.ThrowsAsync<SearchProviderUnavailableException>(() => provider.SearchAsync("q", 5, CancellationToken.None));
    }

    [Fact]
    public async Task CallerCancellationPropagatesAsCancellation()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Status(HttpStatusCode.OK);
        });
        using var provider = NewProvider(handler);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.SearchAsync("q", 5, cts.Token));
    }

    [Fact]
    public async Task AnAnswerOverTheByteCapIsAFailureNeverATruncatedParse()
    {
        var options = new SearchProviderOptions { Provider = "searxng", MaxResponseBytes = 1024 };
        var big = "{\"results\":[{\"url\":\"https://ok.test/\"}],\"pad\":\"" + new string('x', 4096) + "\"}";
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(Json(big))), options: options);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => provider.SearchAsync("q", 5, CancellationToken.None));

        Assert.IsNotType<SearchProviderUnavailableException>(ex);
    }

    [Fact]
    public async Task TheByteCapIsEnforcedWhileStreamingWithoutAContentLength()
    {
        var options = new SearchProviderOptions { Provider = "searxng", MaxResponseBytes = 1024 };
        var handler = new FakeHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessStream()) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(response);
        });
        using var provider = NewProvider(handler, options: options);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => provider.SearchAsync("q", 5, CancellationToken.None));

        Assert.IsNotType<SearchProviderUnavailableException>(ex);
        Assert.IsNotType<OperationCanceledException>(ex);
    }

    [Theory]
    [InlineData("<html></html>", "text/html")]
    [InlineData("{\"results\":[]}", "text/plain")]
    [InlineData("not json", "application/json")]
    [InlineData("{\"results\":", "application/json")]
    [InlineData("{\"nope\":[]}", "application/json")]
    [InlineData("{\"results\":\"x\"}", "application/json")]
    [InlineData("[]", "application/json")]
    public async Task AWrongTypeOrBodyIsAPlainFailure(string body, string contentType)
    {
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(Json(body, contentType))));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => provider.SearchAsync("q", 5, CancellationToken.None));

        Assert.IsNotType<SearchProviderUnavailableException>(ex);
        Assert.IsNotType<OperationCanceledException>(ex);
    }

    [Fact]
    public async Task TheQuestionIsNeverLoggedOnAnyPath()
    {
        var logger = new CapturingLogger();
        var responses = new Queue<Func<HttpResponseMessage>>(
        [
            () => Json(Results("https://one.test/a")),
            () => Status(HttpStatusCode.ServiceUnavailable),
            () => Status(HttpStatusCode.NotFound),
            () => throw new HttpRequestException("refused"),
            () => Json("not json"),
        ]);
        using var provider = NewProvider(new FakeHandler((_, _) => Task.FromResult(responses.Dequeue()())), logger);

        for (var i = 0; i < 5; i++)
        {
            try
            {
                await provider.SearchAsync(Question, 5, CancellationToken.None);
            }
            catch (Exception)
            {
                // Every failure path is exercised for its log output only.
            }
        }

        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("riservata", StringComparison.Ordinal) || m.Contains("one.test", StringComparison.Ordinal) || m.Contains("speciale", StringComparison.Ordinal));
    }
}
