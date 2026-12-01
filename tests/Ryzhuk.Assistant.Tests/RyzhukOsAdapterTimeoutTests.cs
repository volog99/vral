using System.Net;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Collaudo reale su PC (28/09): la prima missione falliva perche' POST /models/chat
/// usava il timeout di 5 s delle chiamate di controllo, mentre un modello locale deve
/// prima caricarsi in VRAM. Il timeout ora e' per richiesta: 5 s per il controllo,
/// DefaultChatTimeout (configurabile) per la chat; una chat scaduta non abbassa lo stato
/// di raggiungibilita' di Ryzhuk OS.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsAdapterTimeoutTests
{
    private const string ChatJson = """{"message":{"role":"assistant","content":"ok"},"usage":{"prompt_tokens":1,"completion_tokens":1},"cost_eur":0,"model":"qwen3.5:9b"}""";

    [Fact]
    public async Task Chat_lenta_oltre_i_5_secondi_di_controllo_riesce()
    {
        using var env = new AdapterEnv(delay: TimeSpan.FromSeconds(7));
        var result = await env.Client.ChatAsync(ChatRequest(), "cmd-1", CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Ok, result.Outcome);
        Assert.Equal("ok", result.Value!.Message.Content);
        Assert.True(env.Reachability.IsReachable);
    }

    [Fact]
    public async Task Chiamata_di_controllo_lenta_scade_a_5_secondi_e_abbassa_la_raggiungibilita()
    {
        using var env = new AdapterEnv(delay: TimeSpan.FromSeconds(30));
        env.Reachability.Update(true);
        var started = DateTime.UtcNow;

        var result = await env.Client.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, result.Outcome);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
        Assert.False(env.Reachability.IsReachable);
    }

    [Fact]
    public async Task Chat_scaduta_non_abbassa_la_raggiungibilita_e_spiega_il_motivo()
    {
        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS");
        Environment.SetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS", "5");
        try
        {
            using var env = new AdapterEnv(delay: TimeSpan.FromSeconds(30));
            env.Reachability.Update(true);

            var result = await env.Client.ChatAsync(ChatRequest(), "cmd-2", CancellationToken.None);

            Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, result.Outcome);
            Assert.Contains("entro 5 s", result.Error);
            Assert.True(env.Reachability.IsReachable);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS", original);
        }
    }

    [Theory]
    [InlineData(null, 330)]
    [InlineData("abc", 330)]
    [InlineData("2", 330)]
    [InlineData("4000", 330)]
    [InlineData("600", 600)]
    public void ResolveChatTimeout_usa_il_valore_valido_o_il_predefinito(string? value, int expectedSeconds)
    {
        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS");
        Environment.SetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS", value);
        try
        {
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), RyzhukOsAdapterClient.ResolveChatTimeout());
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS", original);
        }
    }

    [Fact]
    public async Task Risposta_200_senza_corpo_diventa_errore_esplicito_non_eccezione()
    {
        using var env = new AdapterEnv(delay: TimeSpan.Zero, emptyBody: true);
        var result = await env.Client.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.ClientError, result.Outcome);
        Assert.Contains("vuota", result.Error);
    }

    [Fact]
    public async Task Errore_500_riporta_il_motivo_scritto_da_Ryzhuk_OS()
    {
        using var env = new AdapterEnv(delay: TimeSpan.Zero, status: HttpStatusCode.InternalServerError,
            body: """{"error":"TypeError: 'NoneType' object is not iterable"}""");
        var result = await env.Client.ChatAsync(ChatRequest(), "cmd-3", CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, result.Outcome);
        Assert.Equal("Ryzhuk OS ha risposto 500: TypeError: 'NoneType' object is not iterable", result.Error);
    }

    private static RyzhukOsChatRequest ChatRequest() => new()
    {
        Messages = [new RyzhukOsChatMessage { Role = "user", Content = "ciao" }],
        Role = "executor",
        MissionId = "mission-timeout",
    };

    private sealed class AdapterEnv : IDisposable
    {
        private readonly string _dataRoot;
        private readonly HttpClient _http;

        public AdapterEnv(TimeSpan delay, bool emptyBody = false, HttpStatusCode status = HttpStatusCode.OK, string? body = null)
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-timeout-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(_dataRoot);
            TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-timeout");
            // Come il costruttore di produzione: nessun timeout sull'HttpClient, decide SendAsync.
            _http = new HttpClient(new DelayedHandler(delay, emptyBody, status, body)) { Timeout = Timeout.InfiniteTimeSpan };
            Reachability = new RyzhukOsReachabilityTracker(new AssistantEventBus());
            Client = new RyzhukOsAdapterClient(new RyzhukOsPeerTokenStore(new AssistantDataPaths(_dataRoot)), Reachability, _http);
        }

        public RyzhukOsReachabilityTracker Reachability { get; }

        public RyzhukOsAdapterClient Client { get; }

        public void Dispose()
        {
            Client.Dispose();
            _http.Dispose();
            if (Directory.Exists(_dataRoot))
            {
                TestDirectories.DeleteRecursive(_dataRoot);
            }
        }
    }

    private sealed class DelayedHandler(TimeSpan delay, bool emptyBody, HttpStatusCode status, string? body) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            var path = request.RequestUri!.AbsolutePath;
            var json = body ?? (path.EndsWith("/models/chat", StringComparison.Ordinal)
                ? ChatJson
                : """{"protocol":"rz.assistant-adapter","protocol_version":"1","ryzhuk_os_version":"test"}""");
            return new HttpResponseMessage(status)
            {
                Content = emptyBody ? new ByteArrayContent([]) : new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
