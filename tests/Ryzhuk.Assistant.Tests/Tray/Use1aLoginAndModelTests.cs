using System.Net;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

/// <summary>USE1a: login-link builder, model check parsing and the "Apri pannello" HTTP flow of Tray.Core.</summary>
public sealed class Use1aLoginAndModelTests
{
    private const string CanaryCode = "CANARY-login-code-abcdef0123456789";
    private const string CodePath = "/v1/assistant/panel/login-code";
    private static readonly Uri Base = new("http://127.0.0.1:8802/v1/assistant");

    // ---- LoginLinkBuilder ----

    [Fact]
    public void Use1a_login_link_has_loopback_port_and_urlencoded_code()
    {
        var url = LoginLinkBuilder.TryBuild("127.0.0.1", 8802, "abc-DEF_123");

        Assert.NotNull(url);
        Assert.Equal("http://127.0.0.1:8802/assistant/login?code=abc-DEF_123", url.AbsoluteUri);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    public void Use1a_login_link_accepts_loopback_hosts_and_always_points_to_ipv4_loopback(string host)
    {
        var url = LoginLinkBuilder.TryBuild(host, 9000, "c");

        Assert.NotNull(url);
        Assert.Equal("127.0.0.1", url.Host);
        Assert.Equal(9000, url.Port);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("192.168.1.5")]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.1.evil.com")]
    [InlineData("127.0.0.1@evil.com")]
    [InlineData("evil.com#127.0.0.1")]
    [InlineData("127.0.0.1:80")]
    [InlineData(" 127.0.0.1")]
    [InlineData("")]
    [InlineData(null)]
    public void Use1a_login_link_refuses_non_loopback_hosts(string? host)
    {
        Assert.Null(LoginLinkBuilder.TryBuild(host, 8802, "code"));
    }

    [Theory]
    [InlineData(0, "code")]
    [InlineData(-1, "code")]
    [InlineData(65536, "code")]
    [InlineData(8802, "")]
    [InlineData(8802, "  ")]
    [InlineData(8802, null)]
    [InlineData(8802, "bad\r\ncode")]
    [InlineData(8802, "nul\0code")]
    public void Use1a_login_link_refuses_bad_port_or_code(int port, string? code)
    {
        Assert.Null(LoginLinkBuilder.TryBuild("127.0.0.1", port, code));
    }

    [Theory]
    [InlineData("a&admin=1#frag")]
    [InlineData("a/b?c=d%20e+f")]
    [InlineData("codice-è-€-日本")]
    public void Use1a_login_link_encodes_hostile_code_into_one_query_value(string code)
    {
        var url = LoginLinkBuilder.TryBuild("127.0.0.1", 8802, code);

        Assert.NotNull(url);
        Assert.Equal("/assistant/login", url.AbsolutePath);
        Assert.Equal(string.Empty, url.Fragment);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Single(query.AllKeys);
        Assert.Equal(code, query["code"]);
    }

    [Fact]
    public void Use1a_login_link_refuses_a_code_longer_than_the_cap()
    {
        Assert.Null(LoginLinkBuilder.TryBuild("127.0.0.1", 8802, new string('a', 1025)));
    }

    // ---- ModelCheck ----

    private const string ListOutput =
        "NAME                       ID              SIZE      MODIFIED\n"
        + "qwen3.5:4b                 abc123def456    3.4 GB    2 days ago\n"
        + "nomic-embed-text:latest    0a109f422b47    274 MB    3 weeks ago\n"
        + "qwen3-embedding:0.6b       a1b2c3d4e5f6    639 MB    1 week ago\n";

    [Fact]
    public void Use1a_model_missing_from_list_gives_exact_pull_line()
    {
        var result = ModelCheck.Check("qwen3:8b", ListOutput);

        Assert.Equal(ModelCheckStatus.Missing, result.Status);
        Assert.Equal("ollama pull qwen3:8b", result.PullCommand);
    }

    [Fact]
    public void Use1a_model_present_gives_no_pull_line()
    {
        var result = ModelCheck.Check("qwen3.5:4b", ListOutput);

        Assert.Equal(ModelCheckStatus.Present, result.Status);
        Assert.Null(result.PullCommand);
    }

    [Theory]
    [InlineData("nomic-embed-text")]
    [InlineData("nomic-embed-text:latest")]
    [InlineData("NOMIC-EMBED-TEXT:Latest")]
    public void Use1a_model_latest_tag_matches_bare_name(string model)
    {
        Assert.Equal(ModelCheckStatus.Present, ModelCheck.Check(model, ListOutput).Status);
    }

    [Theory]
    [InlineData("qwen3.5:8b")]
    [InlineData("qwen3.5:4b-q4")]
    [InlineData("qwen3.5")]
    [InlineData("qwen3.5:4")]
    [InlineData("embed-text")]
    public void Use1a_model_other_tag_or_partial_name_is_missing(string model)
    {
        var result = ModelCheck.Check(model, ListOutput);

        Assert.Equal(ModelCheckStatus.Missing, result.Status);
        Assert.Equal($"ollama pull {model}", result.PullCommand);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NAME   ID   SIZE   MODIFIED\n")]
    public void Use1a_model_empty_or_header_only_list_means_missing(string? output)
    {
        Assert.Equal(ModelCheckStatus.Missing, ModelCheck.Check("qwen3.5:4b", output).Status);
    }

    [Fact]
    public void Use1a_model_list_with_bom_and_crlf_still_matches()
    {
        var output = "﻿NAME ID SIZE MODIFIED\r\nqwen3.5:4b abc 3 GB now\r\n";

        Assert.Equal(ModelCheckStatus.Present, ModelCheck.Check("qwen3.5:4b", output).Status);
    }

    [Fact]
    public void Use1a_model_only_the_first_column_counts()
    {
        // A model name appearing in another column (e.g. a modified-date text) must not count as installed.
        var output = "NAME ID SIZE MODIFIED\nother:1b qwen3.5:4b 1 GB now\n";

        Assert.Equal(ModelCheckStatus.Missing, ModelCheck.Check("qwen3.5:4b", output).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("qwen3 8b")]
    [InlineData("qwen3;calc")]
    [InlineData("qwen3&calc")]
    [InlineData("qwen3|calc")]
    [InlineData("qwen3$(calc)")]
    [InlineData("qwen3\r\nevil")]
    [InlineData("qwen3\0")]
    [InlineData("`calc`")]
    [InlineData("\"qwen3\"")]
    [InlineData("-rf")]
    public void Use1a_model_hostile_name_never_produces_a_pull_line(string? model)
    {
        var result = ModelCheck.Check(model, ListOutput);

        Assert.Equal(ModelCheckStatus.InvalidName, result.Status);
        Assert.Null(result.PullCommand);
    }

    [Fact]
    public void Use1a_model_very_long_name_is_invalid()
    {
        Assert.Equal(ModelCheckStatus.InvalidName, ModelCheck.Check(new string('a', 300), ListOutput).Status);
    }

    // ---- PanelLoginClient ----

    private static (PanelLoginClient Client, FakeApiHandler Handler, FixedTokenSource Tokens) Create(string? token = Canary.Token, Uri? baseUri = null)
    {
        var handler = new FakeApiHandler();
        var tokens = new FixedTokenSource(token);
        // Production defaults: the control client of the shell (5 s timeout, no proxy, no redirects) and the default endpoint.
        var client = new PanelLoginClient(new HttpClient(handler), baseUri ?? TrayEndpoint.BuildBaseUri(null), tokens, FakeHostListenerVerifier.Ours());
        return (client, handler, tokens);
    }

    private static string CodeJson(string code) => $$"""{"code":"{{code}}"}""";

    [Fact]
    public async Task Use1a_login_flow_success_returns_the_link_with_bearer_post_and_no_secret_in_message()
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, CodeJson(CanaryCode));

        var result = await client.RequestLoginLinkAsync();

        Assert.True(result.Success);
        Assert.Equal($"http://127.0.0.1:8802/assistant/login?code={CanaryCode}", result.Url!.AbsoluteUri);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(CodePath, request.Path);
        Assert.Equal($"Bearer {Canary.Token}", request.Authorization);
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task Use1a_login_flow_host_down_gives_italian_message_without_exception_or_secret()
    {
        var (client, handler, _) = Create();
        // The inner message deliberately carries both secrets: it must never be surfaced.
        handler.ThrowOnSend = new HttpRequestException($"connection refused http://127.0.0.1:8802/?code={CanaryCode} Bearer {Canary.Token}");

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Null(result.Url);
        Assert.Contains("non raggiungibile", result.Message);
        AssertNoSecrets(result);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Use1a_login_flow_rejected_token_gives_clear_message(HttpStatusCode status)
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", status, $$"""{"error":"{{Canary.Token}}"}""");

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Contains("Token non accettato", result.Message);
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task Use1a_login_flow_server_error_gives_status_message()
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.InternalServerError, "boom");

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Contains("HTTP 500", result.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"code":42}""")]
    [InlineData("""{"code":""}""")]
    [InlineData("""{"code":null}""")]
    [InlineData("""{"code":"bad\r\nline"}""")]
    [InlineData("""{"code":"a b"}""")]
    [InlineData("{\"code\":")]
    public async Task Use1a_login_flow_malformed_answer_gives_clear_message_without_exception(string body)
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, body);

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Null(result.Url);
        Assert.Contains("Risposta dell'assistente non valida", result.Message);
    }

    [Fact]
    public async Task Use1a_login_flow_oversized_answer_is_rejected()
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, "{\"code\":\"" + new string('a', 200_000) + "\"}");

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Contains("Risposta dell'assistente non valida", result.Message);
    }

    [Fact]
    public async Task Use1a_login_flow_without_token_sends_nothing()
    {
        var (client, handler, _) = Create(token: null);

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Contains("Token non disponibile", result.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("http://example.com:8802/v1/assistant")]
    [InlineData("http://192.168.1.5:8802/v1/assistant")]
    [InlineData("https://127.0.0.1:8802/v1/assistant")]
    public async Task Use1a_login_flow_never_sends_the_token_to_a_non_loopback_or_non_http_base(string baseUri)
    {
        var (client, handler, tokens) = Create(baseUri: new Uri(baseUri));

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
        Assert.Equal(0, tokens.Reads);
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task Use1a_login_flow_cancellation_propagates()
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, CodeJson(CanaryCode));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RequestLoginLinkAsync(cts.Token));
    }

    [Fact]
    public async Task Use1a_login_flow_stalled_host_hits_the_deadline_and_reports_a_message()
    {
        var handler = new FakeApiHandler();
        handler.Route($"POST {CodePath}", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StallingContent() });
        var client = new PanelLoginClient(new HttpClient(handler), Base, new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours(), requestTimeout: TimeSpan.FromMilliseconds(150));

        var result = await client.RequestLoginLinkAsync();

        Assert.False(result.Success);
        Assert.Contains("tempo scaduto", result.Message);
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task Use1a_login_flow_second_call_asks_a_new_code()
    {
        var (client, handler, tokens) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, CodeJson(CanaryCode));

        await client.RequestLoginLinkAsync();
        await client.RequestLoginLinkAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(2, tokens.Reads);
    }

    [Fact]
    public async Task Use1a_login_result_text_never_prints_the_link_or_code()
    {
        var (client, handler, _) = Create();
        handler.Route($"POST {CodePath}", HttpStatusCode.OK, CodeJson(CanaryCode));

        var result = await client.RequestLoginLinkAsync();

        Assert.DoesNotContain(CanaryCode, result.ToString());
        Assert.DoesNotContain(CanaryCode, result.Message);
    }

    private static void AssertNoSecrets(PanelLoginResult result)
    {
        foreach (var text in new[] { result.Message, result.ToString() })
        {
            Assert.DoesNotContain(Canary.Token, text);
            Assert.DoesNotContain(CanaryCode, text);
        }
    }

    private sealed class StallingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.CompletedTask;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new StallingStream());
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
