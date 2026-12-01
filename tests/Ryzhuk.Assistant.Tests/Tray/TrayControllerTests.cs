using System.Net;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

public sealed class TrayControllerTests
{
    private static readonly Uri Base = new("http://127.0.0.1:8802/v1/assistant");

    private static (TrayController Controller, FakeApiHandler Handler, FixedTokenSource Tokens) Create(string? token = Canary.Token, TimeProvider? time = null)
    {
        var handler = new FakeApiHandler();
        var tokens = new FixedTokenSource(token);
        return (new TrayController(new HttpClient(handler), Base, tokens, FakeHostListenerVerifier.Ours(), time), handler, tokens);
    }

    [Theory]
    [InlineData(null, 8802)]
    [InlineData("", 8802)]
    [InlineData("abc", 8802)]
    [InlineData("-5", 8802)]
    [InlineData("0", 8802)]
    [InlineData("65536", 8802)]
    [InlineData("99999999999", 8802)]
    [InlineData("8 80", 8802)]
    [InlineData("1", 1)]
    [InlineData("9000", 9000)]
    [InlineData(" 9001 ", 9001)]
    [InlineData("65535", 65535)]
    public void ResolvePort_FallsBackToDefaultWhenInvalid(string? raw, int expected)
    {
        Assert.Equal(expected, TrayEndpoint.ResolvePort(raw));
        Assert.Equal($"http://127.0.0.1:{expected}/v1/assistant", TrayEndpoint.BuildBaseUri(raw).AbsoluteUri);
    }

    [Fact]
    public async Task MissingToken_ReportsTokenUnavailable_WithoutAnyHttpCall()
    {
        var (controller, handler, _) = Create(token: null);

        var state = await controller.RefreshAsync();

        Assert.Equal(TrayHealth.TokenUnavailable, state.Health);
        Assert.Equal("token_unavailable", TrayHealthLabels.Label(state.Health));
        Assert.Contains("Token non disponibile", state.Tooltip);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task EmptyToken_IsTreatedAsMissing()
    {
        var (controller, handler, _) = Create(token: "");

        Assert.Equal(TrayHealth.TokenUnavailable, (await controller.RefreshAsync()).Health);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("online", "supervised", TrayHealth.Ok, "ok")]
    [InlineData("online", "manual", TrayHealth.Ok, "ok")]
    [InlineData("online", "locked", TrayHealth.Ok, "ok")]
    [InlineData("online", "mission", TrayHealth.Ok, "ok")]
    [InlineData("online", "sandbox", TrayHealth.Ok, "ok")]
    [InlineData("online", "safe_mode", TrayHealth.Ok, "ok")]
    [InlineData("online", "emergency_stop", TrayHealth.Stopped, "stopped")]
    [InlineData("offline", "supervised", TrayHealth.Stopped, "stopped")]
    [InlineData("error", "supervised", TrayHealth.Stopped, "stopped")]
    [InlineData("paused", "supervised", TrayHealth.Paused, "paused")]
    [InlineData("starting", "supervised", TrayHealth.Paused, "paused")]
    public async Task Status_MapsToHealth(string state, string autonomy, TrayHealth expected, string label)
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status(state, autonomy))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        var view = await controller.RefreshAsync();

        Assert.Equal(expected, view.Health);
        Assert.Equal(label, TrayHealthLabels.Label(view.Health));
        Assert.Equal(autonomy, view.AutonomyMode);
        Assert.Equal("qwen2.5-coder:7b", view.ActiveModel);
    }

    [Fact]
    public async Task EmergencyStop_ReportsEmergencyPresence_EvenWhenConfigSaysOtherwise()
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "emergency_stop"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("emergency"));

        Assert.Equal("emergency", (await controller.RefreshAsync()).PresenceMode);

        handler.Route("GET /v1/assistant/config", HttpStatusCode.InternalServerError, "{}");
        Assert.Equal("emergency", (await controller.RefreshAsync()).PresenceMode);
    }

    [Theory]
    [InlineData("focus", "focus")]
    [InlineData("private", "private")]
    [InlineData("bogus", null)]
    public async Task Presence_ComesFromConfig_AndUnknownLabelsAreDropped(string wire, string? expected)
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config(wire));

        Assert.Equal(expected, (await controller.RefreshAsync()).PresenceMode);
    }

    [Fact]
    public async Task MissingModel_ShowsSconosciuto()
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised", model: null))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        Assert.Equal("sconosciuto", (await controller.RefreshAsync()).ActiveModel);
    }

    [Fact]
    public async Task Requests_CarryBearerToken_AndNoOriginHeadersForReads()
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        await controller.RefreshAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal($"Bearer {Canary.Token}", r.Authorization);
            Assert.Null(r.OriginType);
        });
    }

    [Fact]
    public async Task UnreachableHost_ReportsUnreachable_WithoutThrowing()
    {
        var (controller, handler, _) = Create();
        handler.ThrowOnSend = new HttpRequestException($"connection refused for {Canary.Token}");

        var view = await controller.RefreshAsync();

        Assert.Equal(TrayHealth.Unreachable, view.Health);
        Assert.DoesNotContain(Canary.Token, view.Tooltip);
    }

    [Fact]
    public async Task HttpTimeout_ReportsUnreachable()
    {
        var (controller, handler, _) = Create();
        handler.ThrowOnSend = new TaskCanceledException("timeout");

        Assert.Equal(TrayHealth.Unreachable, (await controller.RefreshAsync()).Health);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RefusedToken_ReportsTokenUnavailable(HttpStatusCode status)
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", status, "{}");

        Assert.Equal(TrayHealth.TokenUnavailable, (await controller.RefreshAsync()).Health);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"state\":\"nonsense\",\"autonomy_mode\":\"supervised\"}")]
    public async Task GarbageStatusBody_ReportsUnreachable(string body)
    {
        var (controller, handler, _) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, body);

        Assert.Equal(TrayHealth.Unreachable, (await controller.RefreshAsync()).Health);
    }

    [Fact]
    public async Task Tooltip_IsAtMost127Chars_AndHasNoControlCharacters()
    {
        var (controller, handler, _) = Create();
        var hostile = "evil\\u0007model\\r\\nname\\u202E" + new string('x', 400);
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised", hostile))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        var view = await controller.RefreshAsync();

        Assert.True(view.Tooltip.Length <= 127, $"tooltip is {view.Tooltip.Length} chars");
        Assert.DoesNotContain(view.Tooltip, char.IsControl);
        Assert.DoesNotContain('‮', view.Tooltip);
        Assert.StartsWith("Ryzhuk Assistant", view.Tooltip);
        Assert.DoesNotContain(view.ActiveModel, char.IsControl);
        Assert.True(view.ActiveModel.Length <= 60);
    }

    [Fact]
    public async Task Stop_SendsOwnerCommandWithBearer_AndNeedsNoConfirmation()
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/emergency-stop", HttpStatusCode.OK, """{"active":true}""")
               .Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "emergency_stop"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("emergency"));

        var result = await controller.StopAsync();

        Assert.True(result.Success);
        var stop = Assert.Single(handler.Requests, r => r.Method.Method == "POST");
        Assert.Equal("/v1/assistant/emergency-stop", stop.Path);
        Assert.Equal($"Bearer {Canary.Token}", stop.Authorization);
        Assert.Equal("owner_command", stop.OriginType);
        Assert.Equal("assistant_owner_session", stop.OriginChannel);
        Assert.Null(stop.Body);
        // The state is refreshed right after the action.
        Assert.Equal(TrayHealth.Stopped, controller.State.Health);
    }

    [Fact]
    public async Task Resume_RequiresConfirmation_AndSendsNothingWithout()
    {
        var (controller, handler, _) = Create();

        Assert.True(controller.ResumeRequiresConfirmation);
        var result = await controller.ResumeAsync(confirmed: false);

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Resume_Confirmed_PostsResumeAsOwnerCommand()
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/resume", HttpStatusCode.OK, """{"decision":{"decision":"allow"}}""")
               .Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        var result = await controller.ResumeAsync(confirmed: true);

        Assert.True(result.Success);
        var resume = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal("/v1/assistant/resume", resume.Path);
        Assert.Equal("owner_command", resume.OriginType);
        Assert.Equal($"Bearer {Canary.Token}", resume.Authorization);
        Assert.Equal(TrayHealth.Ok, controller.State.Health);
    }

    [Theory]
    [InlineData("""{"applied":true,"reason":"applied","version":"1.4.2"}""", true, "Aggiornamento applicato: versione 1.4.2.")]
    [InlineData("""{"applied":false,"reason":"up-to-date","version":null}""", true, "Nessun aggiornamento da applicare.")]
    [InlineData("""{"applied":false,"reason":"verify-failed <i>x</i>","version":"1.4.2"}""", true, "Aggiornamento non applicato: dettagli nel registro di audit.")]
    [InlineData("""{"applied":false,"reason":"check-in-progress","version":null}""", true, "Controllo aggiornamenti già in corso.")]
    [InlineData("""{"applied":true,"reason":"applied","version":"<b>evil</b>"}""", true, "Aggiornamento applicato.")]
    [InlineData("not json", false, "Esito del controllo aggiornamenti non leggibile.")]
    public async Task CheckUpdates_PostsAsOwnerCommandWithBearer_AndShowsTheOutcome(string body, bool success, string expected)
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/install/update/check", HttpStatusCode.OK, body);

        var result = await controller.CheckUpdatesAsync();

        Assert.Equal(success, result.Success);
        Assert.Equal(expected, result.Message);
        var check = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, check.Method);
        Assert.Equal("/v1/assistant/install/update/check", check.Path);
        Assert.Equal($"Bearer {Canary.Token}", check.Authorization);
        Assert.Equal("owner_command", check.OriginType);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Token non accettato")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    public async Task CheckUpdates_HttpErrorBecomesAMessage(HttpStatusCode status, string expectedFragment)
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/install/update/check", status, "{}");

        var result = await controller.CheckUpdatesAsync();

        Assert.False(result.Success);
        Assert.Contains(expectedFragment, result.Message);
    }

    [Fact]
    public async Task CheckUpdates_HostDown_IsReported_AndNeverLeaksTheToken()
    {
        var (controller, handler, _) = Create();
        handler.ThrowOnSend = new HttpRequestException($"Bearer {Canary.Token} refused");

        var result = await controller.CheckUpdatesAsync();

        Assert.False(result.Success);
        Assert.DoesNotContain(Canary.Token, result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "non applicabile")]
    [InlineData(HttpStatusCode.Accepted, "approvazione")]
    [InlineData(HttpStatusCode.Unauthorized, "Token non accettato")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    public async Task ActionFailures_AreReportedNotThrown(HttpStatusCode status, string expectedFragment)
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/emergency-stop", status, "{}");

        var result = await controller.StopAsync();

        Assert.False(result.Success);
        Assert.Contains(expectedFragment, result.Message);
    }

    [Theory]
    [InlineData("deny")]
    [InlineData("require_approval")]
    [InlineData("sandbox_only")]
    public async Task ActionWithNonAllowDecision_IsNotReportedAsSuccess(string decision)
    {
        var (controller, handler, _) = Create();
        handler.Route("POST /v1/assistant/emergency-stop", HttpStatusCode.OK, $$$"""{"decision":{"decision":"{{{decision}}}"}}""");

        Assert.False((await controller.StopAsync()).Success);
    }

    [Fact]
    public async Task ActionWithoutToken_IsReported_AndSendsNothing()
    {
        var (controller, handler, _) = Create(token: null);

        var result = await controller.StopAsync();

        Assert.False(result.Success);
        Assert.Contains("Token non disponibile", result.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ActionWhenHostIsDown_IsReported_AndNeverLeaksTheToken()
    {
        var (controller, handler, _) = Create();
        handler.ThrowOnSend = new HttpRequestException($"Bearer {Canary.Token} refused");

        var stop = await controller.StopAsync();
        var resume = await controller.ResumeAsync(confirmed: true);

        Assert.False(stop.Success);
        Assert.False(resume.Success);
        Assert.DoesNotContain(Canary.Token, stop.Message);
        Assert.DoesNotContain(Canary.Token, resume.Message);
        Assert.DoesNotContain(Canary.Token, controller.State.Tooltip);
    }

    [Fact]
    public async Task RunAsync_PollsEveryFiveSeconds_UntilCancelled()
    {
        var time = new ImmediateTimeProvider();
        var (controller, handler, _) = Create(time: time);
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));
        using var cts = new CancellationTokenSource();
        var refreshes = 0;
        controller.StateChanged += _ =>
        {
            if (++refreshes == 3)
            {
                cts.Cancel();
            }
        };

        await controller.RunAsync(cts.Token);

        Assert.Equal(3, refreshes);
        Assert.All(time.Delays, d => Assert.Equal(TimeSpan.FromSeconds(5), d));
    }
}

public sealed class TrayControllerTimeoutTests
{
    private static readonly Uri Base = new("http://127.0.0.1:8802/v1/assistant");
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan TestGuard = TimeSpan.FromSeconds(30);

    /// <summary>Headers arrive at once, then the body never completes (until the read is cancelled).</summary>
    private sealed class StalledBodyStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static HttpResponseMessage Stalled() => new(HttpStatusCode.OK) { Content = new StreamContent(new StalledBodyStream()) };

    private static (TrayController Controller, FakeApiHandler Handler) Create() => Create(ShortTimeout);

    private static (TrayController Controller, FakeApiHandler Handler) Create(TimeSpan requestTimeout)
    {
        var handler = new FakeApiHandler();
        return (new TrayController(new HttpClient(handler), Base, new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours(), requestTimeout: requestTimeout), handler);
    }

    [Fact]
    public async Task HostStallingMidBody_TimesOutAsUnreachable_AndReleasesTheRefreshGate()
    {
        var (controller, handler) = Create();
        handler.Route("GET /v1/assistant/status", Stalled);

        var first = await controller.RefreshAsync().WaitAsync(TestGuard);
        // A second refresh would block forever if the first one still held the gate.
        var second = await controller.RefreshAsync().WaitAsync(TestGuard);

        Assert.Equal(TrayHealth.Unreachable, first.Health);
        Assert.Equal(TrayHealth.Unreachable, second.Health);
    }

    [Fact]
    public async Task HostStallingOnConfigBody_StillTimesOut()
    {
        var (controller, handler) = Create();
        handler.Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", Stalled);

        var state = await controller.RefreshAsync().WaitAsync(TestGuard);

        Assert.Equal(TrayHealth.Unreachable, state.Health);
    }

    [Fact]
    public async Task StopResult_IsDelivered_BeforeAStalledFollowUpRefresh()
    {
        var (controller, handler) = Create();
        handler.Route("POST /v1/assistant/emergency-stop", HttpStatusCode.OK, """{"active":true}""")
               .Route("GET /v1/assistant/status", Stalled);
        TrayActionResult? seen = null;
        var statusCallsWhenResultArrived = -1;

        var result = await controller.StopAsync(r =>
        {
            seen = r;
            statusCallsWhenResultArrived = handler.Requests.Count(q => q.Path.EndsWith("/status", StringComparison.Ordinal));
        }).WaitAsync(TestGuard);

        Assert.True(result.Success);
        Assert.Same(result, seen);
        Assert.Equal(0, statusCallsWhenResultArrived);
        Assert.Equal(TrayHealth.Unreachable, controller.State.Health);
    }

    [Fact]
    public async Task ActionWhoseBodyStalls_FailsWithAnUnreachableMessage_InsteadOfHanging()
    {
        var (controller, handler) = Create();
        handler.Route("POST /v1/assistant/resume", Stalled)
               .Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
               .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

        var result = await controller.ResumeAsync(confirmed: true).WaitAsync(TestGuard);

        Assert.False(result.Success);
        Assert.Contains("Esito sconosciuto", result.Message);
        Assert.DoesNotContain("non eseguito", result.Message);
    }

    [Fact]
    public async Task CallerCancellation_StillPropagatesInsteadOfBeingReportedAsTimeout()
    {
        // Race this removes: the caller was cancelled by a 30 ms timer against a 200 ms request timeout, so on a loaded machine the request
        // timeout could fire first (reported as Unreachable, no exception). Now the request timeout is far away and the caller is
        // cancelled only once the request is provably in flight.
        var (controller, handler) = Create(TimeSpan.FromSeconds(30));
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Route("GET /v1/assistant/status", () =>
        {
            inFlight.TrySetResult();
            return Stalled();
        });
        using var cts = new CancellationTokenSource();

        var refresh = controller.RefreshAsync(cts.Token);
        await inFlight.Task.WaitAsync(TestGuard);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.WaitAsync(TestGuard));
    }
}
