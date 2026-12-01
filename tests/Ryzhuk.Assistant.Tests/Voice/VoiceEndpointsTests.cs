using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Voice;
using Ryzhuk.Assistant.Core.Voice.Fakes;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Voice;

/// <summary>
/// TASK-024 slice b: the owner's push-to-talk routes on an in-process Kestrel host (ephemeral port, temp data root) with the real
/// switch, session, chat service and audit ledger. The engines are the host's fakes and the chat model is a scripted fake: no device,
/// no Ollama, no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class VoiceEndpointsTests : IDisposable
{
    private const string Api = "/v1/assistant";
    private const string MicRoute = Api + "/capabilities/voice-microphone";
    private const string TranscriptSentinel = "SENTINEL-VOICE-TRANSCRIPT-5e21";
    private const string ReplySentinel = "SENTINEL-VOICE-REPLY-8b07";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-voice-api-" + Guid.NewGuid().ToString("n"));

    public VoiceEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    // ------------------------------------------------------------------ defaults and owner-only

    [Fact]
    public async Task Press_DefaultHost_MicrophoneOff()
    {
        await using var host = await StartAsync();

        var mic = await ReadAsync(await host.SendAsync(HttpMethod.Get, MicRoute));
        var press = await host.SendAsync(HttpMethod.Post, Api + "/voice/press");
        var pressed = await ReadAsync(press);
        var state = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/voice/state"));

        Assert.False(mic.GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, press.StatusCode);
        Assert.False(pressed.GetProperty("accepted").GetBoolean());
        Assert.Equal(VoiceCodes.MicrophoneOff, pressed.GetProperty("code").GetString());
        Assert.Equal("idle", pressed.GetProperty("state").GetString());
        Assert.Equal("idle", state.GetProperty("state").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<FakeAudioCapture>().StartCount);

        // The shipped appsettings.json defaults (no override of the Voice section).
        var options = host.Services.GetRequiredService<VoiceOptions>();
        Assert.Equal((30d, 15d, 120d, 120d), (options.MaxListenSeconds, options.AsrTimeoutSeconds, options.ThinkTimeoutSeconds, options.SpeakTimeoutSeconds));
    }

    public static TheoryData<string, string, string, string> NonOwnerOrigins() => new()
    {
        { "self_initiative", "local_cli", "GET", "/capabilities/voice-microphone" },
        { "self_initiative", "local_cli", "PUT", "/capabilities/voice-microphone" },
        { "self_initiative", "local_cli", "POST", "/voice/press" },
        { "self_initiative", "local_cli", "POST", "/voice/release" },
        { "self_initiative", "local_cli", "POST", "/voice/cancel" },
        { "self_initiative", "local_cli", "GET", "/voice/state" },
        { "self_initiative", "local_cli", "GET", "/voice/events" },
        { "owner_command", "voice", "GET", "/capabilities/voice-microphone" },
        { "owner_command", "voice", "PUT", "/capabilities/voice-microphone" },
        { "owner_command", "voice", "POST", "/voice/press" },
        { "owner_command", "voice", "POST", "/voice/release" },
        { "owner_command", "voice", "POST", "/voice/cancel" },
        { "owner_command", "voice", "GET", "/voice/state" },
        { "owner_command", "voice", "GET", "/voice/events" },
    };

    [Theory]
    [MemberData(nameof(NonOwnerOrigins))]
    public async Task Endpoints_RequireOwner(string origin, string channel, string method, string route)
    {
        await using var host = await StartAsync();

        // A voice command below the (default 0.85) ASR threshold is not the owner; nothing may change.
        using var request = host.Request(new HttpMethod(method), Api + route, origin, channel, asr: channel == "voice" ? "0.10" : null);
        if (method == "PUT")
        {
            request.Content = Json("""{"enabled":true}""");
        }

        using var response = await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(host.Services.GetRequiredService<VoiceMicrophoneSwitch>().GetState().Enabled);
        Assert.Equal(0, host.Services.GetRequiredService<FakeAudioCapture>().StartCount);
        Assert.DoesNotContain(host.Audit, a => a.Action.StartsWith("voice.", StringComparison.Ordinal) || a.Action.StartsWith("capability.voice_microphone.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Endpoints_WithoutABearer_AreUnauthorized()
    {
        await using var host = await StartAsync();

        foreach (var (method, route) in new[] { (HttpMethod.Get, MicRoute), (HttpMethod.Post, Api + "/voice/press"), (HttpMethod.Get, Api + "/voice/events") })
        {
            using var request = host.Request(method, route, bearer: false);
            using var response = await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Switch_Put_TurnsTheMicrophoneOnAndOff_AndRefusesABadBody()
    {
        await using var host = await StartAsync();

        var on = await ReadAsync(await host.SendAsync(HttpMethod.Put, MicRoute, Json("""{"enabled":true}""")));
        var off = await ReadAsync(await host.SendAsync(HttpMethod.Put, MicRoute, Json("""{"enabled":false}""")));
        using var bad = await host.SendAsync(HttpMethod.Put, MicRoute, Json("""{"enabled":"yes"}"""));

        Assert.True(on.GetProperty("enabled").GetBoolean());
        Assert.False(off.GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    // ------------------------------------------------------------------ the chat path

    [Fact]
    public async Task PressRelease_RunsChatTurnOverVoiceChannel()
    {
        await using var host = await StartAsync();
        host.Model.Answer = ReplySentinel;
        await EnableMicrophoneAsync(host);
        host.Services.GetRequiredService<FakeAsrEngine>().Text = "ciao";
        host.Services.GetRequiredService<FakeAsrEngine>().Confidence = 0.9;

        await TalkAsync(host);

        var chat = host.Audit.Single(a => a.Action == "chat.message");
        Assert.Contains("channel=voice", chat.Detail, StringComparison.Ordinal);
        Assert.Contains(ReplySentinel, host.Services.GetRequiredService<FakeTtsEngine>().Spoken);
        var state = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/voice/state"));
        Assert.Equal("idle", state.GetProperty("state").GetString());
        Assert.False(state.TryGetProperty("last_error", out var error) && error.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task SecondTurn_ReusesTheVoiceConversation()
    {
        await using var host = await StartAsync();
        await EnableMicrophoneAsync(host);
        host.Services.GetRequiredService<FakeAsrEngine>().Text = "ciao";

        await TalkAsync(host);
        await TalkAsync(host, completedTurns: 2);

        var conversations = host.Audit
            .Where(a => a.Action == "chat.message")
            .Select(a => a.Detail.Split(' ').Single(p => p.StartsWith("conversation=", StringComparison.Ordinal)))
            .ToList();
        Assert.Equal(2, conversations.Count);
        Assert.Single(conversations.Distinct());
    }

    [Fact]
    public async Task EmergencyStop_EndpointForcesVoiceIdle()
    {
        await using var host = await StartAsync();
        var playback = new TaskCompletionSource();
        var tts = host.Services.GetRequiredService<FakeTtsEngine>();
        tts.Gate = playback.Task;
        await EnableMicrophoneAsync(host);
        host.Services.GetRequiredService<FakeAsrEngine>().Text = "ciao";
        await host.SendAsync(HttpMethod.Post, Api + "/voice/press");
        await host.SendAsync(HttpMethod.Post, Api + "/voice/release");
        await tts.Started.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal("speaking", (await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/voice/state"))).GetProperty("state").GetString());

        using var stop = await host.SendAsync(HttpMethod.Post, Api + "/emergency-stop");

        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        await PollAsync(async () => (await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/voice/state"))).GetProperty("state").GetString() == "idle");
        Assert.Equal(1, tts.StoppedCount);
        var press = await ReadAsync(await host.SendAsync(HttpMethod.Post, Api + "/voice/press"));
        Assert.Equal(VoiceCodes.EmergencyStop, press.GetProperty("code").GetString());
        playback.TrySetResult();
    }

    // ------------------------------------------------------------------ the event stream

    [Fact]
    public async Task Events_StreamVoiceOnly_NoText()
    {
        await using var host = await StartAsync();
        host.Model.Answer = ReplySentinel;
        await EnableMicrophoneAsync(host);
        host.Services.GetRequiredService<FakeAsrEngine>().Text = TranscriptSentinel;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var request = host.Request(HttpMethod.Get, Api + "/voice/events");
        using var response = await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        // An event of another family on the shared bus must not leave through this stream.
        var bus = host.Services.GetRequiredService<AssistantEventBus>();
        bus.Publish(bus.BuildEnvelope("rz.assistant.other_event", "other", new { note = "not voice" }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "other"));
        await host.SendAsync(HttpMethod.Post, Api + "/voice/press");
        await host.SendAsync(HttpMethod.Post, Api + "/voice/release");

        var received = new StringBuilder();
        while (!received.ToString().Contains("event: voice.turn_completed", StringComparison.Ordinal))
        {
            received.AppendLine(await reader.ReadLineAsync(cts.Token) ?? throw new EndOfStreamException("the stream ended early"));
        }

        var text = received.ToString();
        var types = text.Split('\n').Where(l => l.StartsWith("event: ", StringComparison.Ordinal)).Select(l => l[7..].Trim()).ToList();
        Assert.StartsWith(": connected", text, StringComparison.Ordinal);
        Assert.Equal("voice.state_changed", types[0]); // the current state, sent first
        Assert.All(types, t => Assert.StartsWith("voice.", t, StringComparison.Ordinal));
        Assert.Contains("voice.transcribed", types);
        Assert.DoesNotContain("rz.assistant.other_event", text, StringComparison.Ordinal);
        Assert.DoesNotContain(TranscriptSentinel, text, StringComparison.Ordinal);
        Assert.DoesNotContain(ReplySentinel, text, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ startup

    [Fact]
    public void Host_RefusesToStart_OnAnUnknownVoiceEngine()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AssistantApiHost.Build(["--Voice:Engine=whisper"], _dataRoot, portOverride: 0));

        Assert.Contains("Voice:Engine", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_RefusesToStart_OnANonPositiveVoiceBudget()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AssistantApiHost.Build(["--Voice:MaxListenSeconds=0"], _dataRoot, portOverride: 0));

        Assert.Contains("Voice:MaxListenSeconds", ex.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ host

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }
    }

    private static async Task EnableMicrophoneAsync(VoiceHost host)
    {
        using var response = await host.SendAsync(HttpMethod.Put, MicRoute, Json("""{"enabled":true}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Press, release, then waits (polling, no fixed sleep) until the nth voice turn has been recorded as completed.</summary>
    private static async Task TalkAsync(VoiceHost host, int completedTurns = 1)
    {
        var press = await ReadAsync(await host.SendAsync(HttpMethod.Post, Api + "/voice/press"));
        Assert.True(press.GetProperty("accepted").GetBoolean());
        var release = await ReadAsync(await host.SendAsync(HttpMethod.Post, Api + "/voice/release"));
        Assert.True(release.GetProperty("accepted").GetBoolean());
        await PollAsync(() => Task.FromResult(host.Audit.Count(a => a.Action == VoiceSession.TurnCompletedAction) >= completedTurns));
        // The completion row is written before the session goes Idle (so whoever sees Idle also sees the row): wait for Idle too,
        // otherwise a slow machine reads "speaking" here and a following Press would barge in instead of starting a new turn.
        await PollAsync(async () => (await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/voice/state"))).GetProperty("state").GetString() == "idle");
    }

    private static async Task PollAsync(Func<Task<bool>> condition)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!await condition())
        {
            await Task.Delay(20, cts.Token);
        }
    }

    private async Task<VoiceHost> StartAsync()
    {
        var model = new FakeChatClient();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.AddSingleton<IChatClient>(model));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new VoiceHost(app, new Uri(address), model);
    }

    private sealed class VoiceHost(WebApplication app, Uri baseAddress, FakeChatClient model) : IAsyncDisposable
    {
        public HttpClient Client { get; } = new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };

        public FakeChatClient Model { get; } = model;

        public IServiceProvider Services => app.Services;

        public IReadOnlyList<AuditRecord> Audit => app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public HttpRequestMessage Request(HttpMethod method, string path, string origin = "owner_command", string channel = "local_cli", string? asr = null, bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
            }

            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, channel);
            if (asr is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.AsrConfidenceHeader, asr);
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null)
        {
            using var request = Request(method, path);
            request.Content = content;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await Client.SendAsync(request, cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
