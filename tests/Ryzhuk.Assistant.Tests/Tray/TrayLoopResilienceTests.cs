using System.Net;
using System.Text;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

/// <summary>QUALFIX1-S4 (audit R13): an unexpected exception in a tray background loop is reported and the loop recovers on the next tick.</summary>
public sealed class TrayLoopResilienceTests
{
    private static readonly Uri Base = new("http://127.0.0.1:8802/v1/assistant");

    private sealed class ThrowingOnceTokenSource : ITrayTokenSource
    {
        private int _reads;

        public string? TryGetToken() =>
            Interlocked.Increment(ref _reads) == 1 ? throw new InvalidOperationException("token store exploded " + Canary.Token) : Canary.Token;
    }

    private static FakeApiHandler OnlineHost() =>
        new FakeApiHandler()
            .Route("GET /v1/assistant/status", HttpStatusCode.OK, Json.Status("online", "supervised"))
            .Route("GET /v1/assistant/config", HttpStatusCode.OK, Json.Config("work"));

    [Fact]
    public async Task Controller_ThrowingTokenSource_IsReported_AndTheNextTickRecovers()
    {
        var time = new ImmediateTimeProvider();
        var controller = new TrayController(new HttpClient(OnlineHost()), Base, new ThrowingOnceTokenSource(), FakeHostListenerVerifier.Ours(), time);
        using var cts = new CancellationTokenSource();
        var refreshes = 0;
        controller.StateChanged += _ =>
        {
            if (++refreshes == 2)
            {
                cts.Cancel();
            }
        };
        var errors = new List<(string Name, Type Type)>();

        await controller.RunAsync(cts.Token, (name, ex) => errors.Add((name, ex.GetType())));

        Assert.Equal(2, refreshes);
        Assert.Equal(("tray.controller", typeof(InvalidOperationException)), Assert.Single(errors));
        Assert.All(time.Delays, d => Assert.Equal(TrayController.PollInterval, d));
    }

    [Fact]
    public async Task Controller_ThrowingStateHandler_DoesNotEndThePollingLoop()
    {
        var controller = new TrayController(new HttpClient(OnlineHost()), Base, new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours(), new ImmediateTimeProvider());
        using var cts = new CancellationTokenSource();
        var calls = 0;
        controller.StateChanged += _ =>
        {
            if (++calls == 3)
            {
                cts.Cancel();
            }

            if (calls == 1)
            {
                throw new InvalidOperationException("UI handler bug");
            }
        };
        var errors = 0;

        await controller.RunAsync(cts.Token, (_, _) => errors++);

        Assert.Equal(3, calls);
        Assert.Equal(1, errors);
    }

    [Fact]
    public async Task Controller_WithoutErrorCallback_StillSurvives()
    {
        var controller = new TrayController(new HttpClient(OnlineHost()), Base, new ThrowingOnceTokenSource(), FakeHostListenerVerifier.Ours(), new ImmediateTimeProvider());
        using var cts = new CancellationTokenSource();
        controller.StateChanged += _ => cts.Cancel();

        await controller.RunAsync(cts.Token);

        Assert.NotEqual(TrayViewState.Initial, controller.State);
    }

    [Fact]
    public async Task EventStream_ThrowingEventHandler_IsReported_AndTheStreamReconnects()
    {
        var handler = new FakeApiHandler();
        using var cts = new CancellationTokenSource();
        handler.Route("GET /v1/assistant/events", () =>
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("event: rz.assistant.mission_failed\ndata: {}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        var time = new ImmediateTimeProvider();
        var stream = new TrayEventStream(new HttpClient(handler), Base, new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours(), time);
        var delivered = 0;
        var errors = new List<(string Name, Type Type)>();

        await stream.RunAsync(
            _ =>
            {
                if (++delivered == 3)
                {
                    cts.Cancel();
                }

                if (delivered == 1)
                {
                    throw new InvalidOperationException("notification bug");
                }
            },
            cts.Token,
            (name, ex) => errors.Add((name, ex.GetType())));

        Assert.Equal(3, delivered); // reconnected after the throwing handler and kept forwarding
        Assert.Equal(("tray.events", typeof(InvalidOperationException)), Assert.Single(errors));
        Assert.Equal(1d, time.Delays[0].TotalSeconds); // production reconnect backoff starts at 1 s
    }

    [Fact]
    public async Task EventStream_ThrowingTokenSource_IsReported_NotSwallowed()
    {
        var handler = OnlineHost();
        using var cts = new CancellationTokenSource();
        var stream = new TrayEventStream(new HttpClient(handler), Base, new ThrowingOnceTokenSource(), FakeHostListenerVerifier.Ours(), new ImmediateTimeProvider());
        var errors = new List<Exception>();

        await stream.RunAsync(_ => { }, cts.Token, (_, ex) =>
        {
            errors.Add(ex);
            cts.Cancel();
        });

        Assert.IsType<InvalidOperationException>(Assert.Single(errors));
    }

    [Fact]
    public async Task BackgroundLoopWiring_ReturnsAnObservedTask_ThatEndsCleanlyOnCancel()
    {
        var controller = new TrayController(new HttpClient(OnlineHost()), Base, new ThrowingOnceTokenSource(), FakeHostListenerVerifier.Ours(), new ImmediateTimeProvider());
        using var cts = new CancellationTokenSource();
        var errors = new List<string>();
        controller.StateChanged += _ => cts.Cancel();

        var task = TrayBackgroundLoops.StartController(controller, (name, _) => errors.Add(name), cts.Token);
        await task.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(["tray.controller"], errors);
    }
}
