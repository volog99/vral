using System.Net;
using System.Text;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

public sealed class SseParserTests
{
    private static List<SseEvent> FeedAll(SseParser parser, params string[] chunks) =>
        chunks.SelectMany(c => parser.Feed(Encoding.UTF8.GetBytes(c))).ToList();

    [Fact]
    public void ParsesEventSplitAcrossArbitraryChunks()
    {
        var events = FeedAll(new SseParser(), "eve", "nt: a.b\nda", "ta: {\"x\"", ":1}\n", "\n");

        var evt = Assert.Single(events);
        Assert.Equal("a.b", evt.Type);
        Assert.Equal("{\"x\":1}", evt.Data);
    }

    [Fact]
    public void ParsesByteByByte_IncludingMultiByteCharacters()
    {
        var parser = new SseParser();
        var bytes = Encoding.UTF8.GetBytes("event: t\ndata: perché\n\n");
        var events = new List<SseEvent>();
        foreach (var b in bytes)
        {
            events.AddRange(parser.Feed([b]));
        }

        Assert.Equal("perché", Assert.Single(events).Data);
    }

    [Fact]
    public void HandlesCrLfAndLoneCr()
    {
        var events = FeedAll(new SseParser(), "event: a\r\ndata: 1\r\n\r\nevent: b\rdata: 2\r\r");

        Assert.Equal(["a", "b"], events.Select(e => e.Type));
        Assert.Equal(["1", "2"], events.Select(e => e.Data));
    }

    [Fact]
    public void IgnoresCommentsAndUnknownFields_AndJoinsMultilineData()
    {
        var events = FeedAll(new SseParser(), ": connected\n\n: keepalive\nid: 7\nretry: 100\nevent: t\ndata: a\ndata: b\n\n");

        var evt = Assert.Single(events);
        Assert.Equal("t", evt.Type);
        Assert.Equal("a\nb", evt.Data);
    }

    [Fact]
    public void EventWithoutData_IsNotDispatched_AndDefaultTypeIsMessage()
    {
        var events = FeedAll(new SseParser(), "event: lonely\n\ndata: x\n\n");

        var evt = Assert.Single(events);
        Assert.Equal("message", evt.Type);
    }

    [Fact]
    public void OversizedEvent_IsDropped_AndTheNextOneStillParses()
    {
        var parser = new SseParser();
        var big = new string('a', 1000);
        var sb = new StringBuilder("event: huge\n");
        for (var i = 0; i < 80; i++)
        {
            sb.Append("data: ").Append(big).Append('\n');
        }

        sb.Append("\nevent: small\ndata: ok\n\n");

        var events = FeedAll(parser, sb.ToString());

        var evt = Assert.Single(events);
        Assert.Equal("small", evt.Type);
        Assert.Equal(1, parser.DroppedEvents);
    }

    [Fact]
    public void OversizedSingleLine_IsDropped_WithBoundedMemory_AndResynchronises()
    {
        var parser = new SseParser();
        var line = "data: " + new string('b', SseParser.MaxEventBytes * 3) + "\n\n";

        var events = FeedAll(parser, line, "event: after\ndata: 1\n\n");

        Assert.Equal("after", Assert.Single(events).Type);
        Assert.Equal(1, parser.DroppedEvents);
    }

    [Fact]
    public void DataLinesAfterADroppedEvent_DoNotGrowTheBuffer_AndTheNextEventParses()
    {
        var parser = new SseParser();
        var buffer = (StringBuilder)typeof(SseParser)
            .GetField("_data", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(parser)!;

        // Over the cap, still without the blank line that ends the event.
        FeedAll(parser, "data: " + new string('a', SseParser.MaxEventBytes + 1) + "\n");
        Assert.Equal(1, parser.DroppedEvents);
        Assert.Equal(0, buffer.Length);

        var flood = string.Concat(Enumerable.Repeat("data:x\n", 100_000));
        Assert.Empty(FeedAll(parser, flood));
        Assert.Equal(0, buffer.Length);
        Assert.Equal(1, parser.DroppedEvents);

        var events = FeedAll(parser, "\nevent: next\ndata: ok\n\n");

        var evt = Assert.Single(events);
        Assert.Equal("next", evt.Type);
        Assert.Equal("ok", evt.Data);
    }

    [Fact]
    public void EventExactlyAtLimit_IsKept()
    {
        var parser = new SseParser();
        var data = new string('c', SseParser.MaxEventBytes - 1); // plus the 1-byte data separator = exactly the cap
        var events = FeedAll(parser, "data: " + data + "\n\n");

        Assert.Single(events);
        Assert.Equal(0, parser.DroppedEvents);
    }
}

public sealed class ReconnectBackoffTests
{
    [Fact]
    public void Sequence_Is_1_2_5_10_30_ThenStaysAt30_AndResets()
    {
        var backoff = new ReconnectBackoff();
        var seen = Enumerable.Range(0, 8).Select(_ => backoff.Next().TotalSeconds).ToArray();

        Assert.Equal([1d, 2, 5, 10, 30, 30, 30, 30], seen);

        backoff.Reset();
        Assert.Equal(1, backoff.Next().TotalSeconds);
    }
}

public sealed class TrayEventStreamTests
{
    private static readonly Uri Base = new("http://127.0.0.1:8802/v1/assistant");

    private static HttpResponseMessage Sse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
    };

    [Fact]
    public async Task ReconnectsWithBackoff_ResetsAfterConnect_AndForwardsEvents()
    {
        var handler = new FakeApiHandler();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        handler.Route("GET /v1/assistant/events", () =>
        {
            calls++;
            // 1-2: refused, 3: a stream with one event (ends), 4-5: refused again, then stop.
            if (calls == 3)
            {
                return Sse("event: rz.assistant.mission_failed\ndata: {}\n\n");
            }

            if (calls >= 6)
            {
                cts.Cancel();
            }

            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });
        var time = new ImmediateTimeProvider();
        var stream = new TrayEventStream(new HttpClient(handler), Base, new FixedTokenSource(Canary.Token), FakeHostListenerVerifier.Ours(), time);
        var received = new List<SseEvent>();

        await stream.RunAsync(received.Add, cts.Token);

        Assert.Equal("rz.assistant.mission_failed", Assert.Single(received).Type);
        Assert.All(handler.Requests, r => Assert.Equal($"Bearer {Canary.Token}", r.Authorization));
        // Failures back off 1s, 2s; the successful connect resets, so after it the sequence restarts: 1s, then 2s, 5s.
        Assert.Equal([1d, 2, 1, 2, 5], time.Delays.Select(d => d.TotalSeconds));
    }

    [Fact]
    public async Task WithoutToken_DoesNotCallTheHost_AndKeepsBackingOff()
    {
        var handler = new FakeApiHandler();
        using var cts = new CancellationTokenSource();
        var time = new ImmediateTimeProvider();
        var tokens = new FixedTokenSource(null) { OnRead = reads => { if (reads == 7) { cts.Cancel(); } } };
        var stream = new TrayEventStream(new HttpClient(handler), Base, tokens, FakeHostListenerVerifier.Ours(), time);

        await stream.RunAsync(_ => { }, cts.Token);

        Assert.Empty(handler.Requests);
        Assert.Equal([1d, 2, 5, 10, 30, 30], time.Delays.Take(6).Select(d => d.TotalSeconds));
    }
}

public sealed class TrayNotificationTests
{
    private sealed class CapturingSink : ITrayNotificationSink
    {
        public List<string> Shown { get; } = [];

        public void Show(string text) => Shown.Add(text);
    }

    private static SseEvent Evt(string type, string data) => new(type, Json.Envelope(data));

    private static SseEvent Status(string state, string autonomy, string type = "rz.assistant.status_changed") =>
        Evt(type, $$"""{"state":"{{state}}","autonomy_mode":"{{autonomy}}"}""");

    private static SseEvent ApprovalPending() => Evt("rz.assistant.approval_changed", """{"id":"a1","state":"pending","reason":"SECRET free text"}""");

    private static SseEvent Failed() => Evt("rz.assistant.mission_failed", """{"id":"m1","title":"SECRET free text"}""");

    private static SseEvent Presence(string current) => Evt("rz.assistant.presence_changed", $$"""{"previous":"work","current":"{{current}}"}""");

    [Theory]
    [InlineData("""{"version":"1.4.2"}""", "Aggiornamento applicato: versione 1.4.2.")]
    [InlineData("""{"version":"1.4.2","note":"SECRET free text"}""", "Aggiornamento applicato: versione 1.4.2.")]
    [InlineData("""{"version":"1.4.2 SECRET free text"}""", "Aggiornamento applicato.")]
    [InlineData("""{"version":"<b>9</b>"}""", "Aggiornamento applicato.")]
    [InlineData("""{"note":"SECRET free text"}""", "Aggiornamento applicato.")]
    public void UpdateApplied_GivesFixedTextWithOnlyTheValidatedVersion(string data, string expected)
    {
        var notification = new TrayEventInterpreter().Interpret(Evt("rz.assistant.update_applied", data));

        Assert.NotNull(notification);
        Assert.Equal(NotificationCategory.UpdateApplied, notification.Category);
        Assert.Equal(expected, notification.Text);
        Assert.DoesNotContain("SECRET", notification.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Interpreter_MapsAllowlistedEvents_AndIgnoresTheRest()
    {
        var interpreter = new TrayEventInterpreter();

        Assert.Equal(NotificationCategory.ApprovalRequested, interpreter.Interpret(ApprovalPending())!.Category);
        Assert.Equal(NotificationCategory.Failure, interpreter.Interpret(Failed())!.Category);
        Assert.Equal(NotificationCategory.Failure, interpreter.Interpret(Evt("rz.assistant.coding_task_changed", """{"id":"t","status":"failed"}"""))!.Category);
        Assert.Equal(NotificationCategory.Failure, interpreter.Interpret(Evt("rz.assistant.coding_task_changed", """{"id":"t","status":"timed_out"}"""))!.Category);
        Assert.Equal(NotificationCategory.PresenceChanged, interpreter.Interpret(Presence("focus"))!.Category);

        Assert.Null(interpreter.Interpret(Evt("rz.assistant.approval_changed", """{"state":"approved"}""")));
        Assert.Null(interpreter.Interpret(Evt("rz.assistant.coding_task_changed", """{"status":"running"}""")));
        Assert.Null(interpreter.Interpret(Evt("rz.assistant.processes_killed", """{"killed_count":2}""")));
        Assert.Null(interpreter.Interpret(Evt("totally.unknown", "{}")));
        Assert.Null(interpreter.Interpret(new SseEvent("rz.assistant.mission_step", "not json")));
        Assert.Null(interpreter.Interpret(Presence("emergency")));
        Assert.Null(interpreter.Interpret(Presence("bogus")));
    }

    [Fact]
    public void Interpreter_NeverCopiesPayloadFreeText()
    {
        var interpreter = new TrayEventInterpreter();

        var texts = new[] { ApprovalPending(), Failed() }.Select(e => interpreter.Interpret(e)!.Text);

        Assert.All(texts, t => Assert.DoesNotContain("SECRET", t));
    }

    [Fact]
    public void Interpreter_DetectsEmergencyAndResume_FromStatusTransitions()
    {
        var interpreter = new TrayEventInterpreter();

        Assert.Null(interpreter.Interpret(Status("online", "supervised")));
        var emergency = interpreter.Interpret(Status("online", "emergency_stop", "rz.assistant.config_changed"));
        Assert.Equal(NotificationCategory.EmergencyStop, emergency!.Category);
        Assert.Equal("emergency", emergency.PresenceAfter);
        Assert.Null(interpreter.Interpret(Status("online", "emergency_stop")));
        Assert.Equal(NotificationCategory.Resumed, interpreter.Interpret(Status("online", "supervised"))!.Category);
        Assert.Null(interpreter.Interpret(Status("online", "supervised")));

        Assert.Null(interpreter.Interpret(Status("paused", "supervised")));
        Assert.Equal(NotificationCategory.Resumed, interpreter.Interpret(Status("online", "supervised"))!.Category);
    }

    [Fact]
    public void Interpreter_FirstEventAlreadyInEmergency_Notifies()
    {
        var interpreter = new TrayEventInterpreter();

        Assert.Equal(NotificationCategory.EmergencyStop, interpreter.Interpret(Status("online", "emergency_stop"))!.Category);
    }

    [Theory]
    // category, work, silent, private, focus, emergency, unknown(null)
    [InlineData(NotificationCategory.ApprovalRequested, true, true, true, true, false, true)]
    [InlineData(NotificationCategory.EmergencyStop, true, true, true, true, true, true)]
    [InlineData(NotificationCategory.Resumed, true, true, true, false, true, false)]
    [InlineData(NotificationCategory.Failure, true, true, true, false, false, false)]
    [InlineData(NotificationCategory.PresenceChanged, true, true, true, false, false, false)]
    [InlineData(NotificationCategory.UpdateApplied, true, true, true, false, false, false)]
    public void PresenceFilter_Matrix(NotificationCategory category, bool work, bool silent, bool priv, bool focus, bool emergency, bool unknown)
    {
        Assert.Equal(work, TrayNotificationFilter.Allows(category, "work"));
        Assert.Equal(silent, TrayNotificationFilter.Allows(category, "silent"));
        Assert.Equal(priv, TrayNotificationFilter.Allows(category, "private"));
        Assert.Equal(focus, TrayNotificationFilter.Allows(category, "focus"));
        Assert.Equal(emergency, TrayNotificationFilter.Allows(category, "emergency"));
        Assert.Equal(unknown, TrayNotificationFilter.Allows(category, null));
        Assert.Equal(unknown, TrayNotificationFilter.Allows(category, "bogus"));
    }

    [Fact]
    public void Service_AppliesPresenceFilter()
    {
        var sink = new CapturingSink();
        var presence = "focus";
        var service = new TrayNotificationService(sink, () => presence, new ManualTimeProvider());

        service.OnEvent(Failed());
        Assert.Empty(sink.Shown);

        service.OnEvent(ApprovalPending());
        Assert.Single(sink.Shown);
    }

    [Fact]
    public void Service_PresenceChangeEvent_UsesItsOwnNewPresence()
    {
        var sink = new CapturingSink();
        var service = new TrayNotificationService(sink, () => "work", new ManualTimeProvider());

        // Switching to focus: the change itself is already filtered by the new mode.
        service.OnEvent(Presence("focus"));
        Assert.Empty(sink.Shown);

        service.OnEvent(Presence("silent"));
        Assert.Single(sink.Shown);
    }

    [Fact]
    public void RateLimiter_AllowsOnePerWindow_AndCoalescesTheRest()
    {
        var time = new ManualTimeProvider();
        var limiter = new NotificationRateLimiter(time);
        var failure = new TrayNotification(NotificationCategory.Failure, "Una missione è fallita.");

        Assert.Equal("Una missione è fallita.", limiter.Offer(failure));
        Assert.Null(limiter.Offer(failure));
        Assert.Null(limiter.Offer(failure));
        Assert.Null(limiter.Flush()); // still inside the window

        time.Advance(TimeSpan.FromSeconds(9));
        Assert.Null(limiter.Offer(failure));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("3 altre notifiche dall'assistente.", limiter.Flush());
        Assert.Null(limiter.Flush());
    }

    [Fact]
    public void RateLimiter_ReportsPendingCountWithTheNextAllowedBalloon()
    {
        var time = new ManualTimeProvider();
        var limiter = new NotificationRateLimiter(time);
        var failure = new TrayNotification(NotificationCategory.Failure, "Una missione è fallita.");

        limiter.Offer(failure);
        limiter.Offer(failure);
        limiter.Offer(failure);
        time.Advance(NotificationRateLimiter.Window);

        Assert.Equal("Una missione è fallita. (+2 altre)", limiter.Offer(failure));
    }

    [Fact]
    public void RateLimiter_NeverHoldsBackEmergencyStop()
    {
        var limiter = new NotificationRateLimiter(new ManualTimeProvider());

        limiter.Offer(new TrayNotification(NotificationCategory.Failure, "x"));

        Assert.NotNull(limiter.Offer(new TrayNotification(NotificationCategory.EmergencyStop, "Stop di emergenza attivato.")));
    }

    [Fact]
    public void RateLimiter_TextIsSanitizedAndBoundedTo200()
    {
        var limiter = new NotificationRateLimiter(new ManualTimeProvider());

        var text = limiter.Offer(new TrayNotification(NotificationCategory.Failure, "a\u0007b\r\n" + new string('z', 500)));

        Assert.NotNull(text);
        Assert.True(text!.Length <= 200);
        Assert.DoesNotContain(text, char.IsControl);
    }

    [Fact]
    public void Service_FlushShowsSummaryAfterWindow()
    {
        var time = new ManualTimeProvider();
        var sink = new CapturingSink();
        var service = new TrayNotificationService(sink, () => "work", time);

        service.OnEvent(Failed());
        service.OnEvent(Failed());
        Assert.Single(sink.Shown);

        time.Advance(TimeSpan.FromSeconds(10));
        service.Flush();

        Assert.Equal(["Una missione è fallita.", "1 altra notifica dall'assistente."], sink.Shown);
    }
}
