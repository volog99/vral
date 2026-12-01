using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Voice;

namespace Ryzhuk.Assistant.Tests.Voice;

/// <summary>TASK-024 slice a: the push-to-talk state machine over fake engines, the real owner switch, ledger and event bus.</summary>
public sealed class VoiceSessionTests
{
    private static VoiceOptions Quick(double listen = 30, double asr = 15, double think = 120, double speak = 120) =>
        new() { MaxListenSeconds = listen, AsrTimeoutSeconds = asr, ThinkTimeoutSeconds = think, SpeakTimeoutSeconds = speak };

    [Fact]
    public async Task Press_WhenMicrophoneOff_IsRefused()
    {
        using var h = new VoiceHarness();

        var result = await h.Session.PressAsync();

        Assert.False(result.Accepted);
        Assert.Equal("microphone_off", result.Code);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(0, h.Capture.StartCount);
        var row = Assert.Single(h.VoiceAudit());
        Assert.Equal("voice.refused", row.Action);
        Assert.Equal("microphone_off", row.Reason);
        Assert.Empty(h.StateSequence());
    }

    [Fact]
    public async Task Press_UnderEmergencyStop_IsRefused()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.EmergencyStop.Engage();

        var result = await h.Session.PressAsync();

        Assert.False(result.Accepted);
        Assert.Equal("emergency_stop", result.Code);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(0, h.Capture.StartCount);
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.refused" && r.Reason == "emergency_stop");
    }

    [Fact]
    public async Task FullTurn_GoesThroughAllStates()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Asr.Confidence = 0.9;
        h.Bridge.Reply = "salve";

        await h.PressAndReleaseAsync();
        var done = await h.WaitForCompletedAsync();

        Assert.Equal(["listening", "transcribing", "thinking", "speaking", "idle"], h.StateSequence());
        Assert.Equal("completed", VoiceHarness.Field(done, "outcome"));
        var call = Assert.Single(h.Bridge.Calls);
        Assert.Equal("ciao", call.Text);
        Assert.Equal(ActionOriginType.OwnerCommand, call.Origin.Type);
        Assert.Equal(OriginChannel.Voice, call.Origin.Channel);
        Assert.Equal(0.9, call.Origin.AsrConfidence);
        Assert.False(call.Origin.BelowConfidenceThreshold);
        Assert.True(ChatTurnOrigin.IsOwner(call.Origin));
        Assert.Equal(["salve"], h.Tts.Spoken);
        Assert.Equal(1, h.Capture.StartCount);
        Assert.Equal(1, h.Capture.StopCount);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.turn_started");
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.turn_completed" && r.Outcome == "ok");
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(double.NaN)]
    public async Task LowConfidence_MarksOriginBelowThreshold(double confidence)
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Asr.Confidence = confidence;
        h.Bridge.Reply = "salve";

        await h.PressAndReleaseAsync();
        var transcribed = await h.WaitForAsync(e => e.Type == "voice.transcribed");
        await h.WaitForCompletedAsync();

        var origin = Assert.Single(h.Bridge.Calls).Origin;
        Assert.True(origin.BelowConfidenceThreshold);
        Assert.False(ChatTurnOrigin.IsOwner(origin));
        Assert.Equal("True", VoiceHarness.Field(transcribed, "below_threshold"));
    }

    [Fact]
    public async Task EmptyTranscriptOrReply_EndsIdleWithoutSpeaking()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();

        await h.PressAndReleaseAsync();
        var first = await h.WaitForCompletedAsync();

        Assert.Equal("empty_transcript", VoiceHarness.Field(first, "outcome"));
        Assert.Empty(h.Bridge.Calls);

        h.Asr.Text = "ciao";
        h.Bridge.Reply = null;
        await h.PressAndReleaseAsync();
        var second = await h.WaitForAsync(e => e.Type == "voice.turn_completed" && VoiceHarness.Field(e, "outcome") == "empty_reply");

        Assert.NotNull(second);
        Assert.Empty(h.Tts.Spoken);
        Assert.Equal(VoiceState.Idle, h.Session.State);
    }

    [Fact]
    public async Task PressWhileListening_AndReleaseWhenIdle_AreNoOps()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();

        var idleRelease = await h.Session.ReleaseAsync();
        Assert.False(idleRelease.Accepted);
        Assert.Equal(VoiceState.Idle, h.Session.State);

        await h.Session.PressAsync();
        var again = await h.Session.PressAsync();

        Assert.True(again.Accepted);
        Assert.Equal("already_listening", again.Code);
        Assert.Equal(1, h.Capture.StartCount);
        Assert.Equal(VoiceState.Listening, h.Session.State);
    }

    [Fact]
    public async Task BargeIn_StopsTtsAndListens()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var playback = new TaskCompletionSource();
        h.Tts.Gate = playback.Task;
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        await h.PressAndReleaseAsync();
        await h.Tts.Started;
        await h.WaitForStateAsync("speaking");

        var result = await h.Session.PressAsync();
        playback.SetResult();
        // The stale turn pipeline (reported by VoiceSession itself) must have fully ended, so a regressed stale-turn guard
        // would already have published its conclusion before the "it stays silent" assertions below. The deadline is a ceiling.
        Assert.True(
            SpinWait.SpinUntil(() => h.Session.FinishedTurnPipelines >= 1, TimeSpan.FromSeconds(60)),
            $"stale turn pipeline did not end: finished={h.Session.FinishedTurnPipelines}, state={h.Session.State}, tts stopped={h.Tts.StoppedCount}");

        Assert.True(result.Accepted);
        Assert.Equal("barge_in", result.Code);
        Assert.Equal(1, h.Tts.StoppedCount);
        Assert.Equal(VoiceState.Listening, h.Session.State);
        Assert.Contains(h.Events(), e => e.Type == "voice.barge_in");
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.barge_in");
        Assert.Equal(["listening", "transcribing", "thinking", "speaking", "listening"], h.StateSequence());
        var completed = h.Events().Where(e => e.Type == "voice.turn_completed").Select(e => VoiceHarness.Field(e, "outcome"));
        Assert.Equal(["barged_in"], completed);
        Assert.Equal(2, h.Capture.StartCount);
    }

    [Theory]
    [InlineData("transcribing")]
    [InlineData("thinking")]
    public async Task Press_WhileBusy_IsRefused(string phase)
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var hold = new TaskCompletionSource();
        h.Asr.Text = "ciao";
        if (phase == "transcribing")
            h.Asr.Gate = hold.Task;
        else
            h.Bridge.Gate = hold.Task;
        await h.PressAndReleaseAsync();
        await h.WaitForStateAsync(phase);

        var result = await h.Session.PressAsync();

        Assert.False(result.Accepted);
        Assert.Equal("busy", result.Code);
        Assert.Equal(Enum.Parse<VoiceState>(phase, ignoreCase: true), h.Session.State);
        Assert.Equal(1, h.Capture.StartCount);

        await h.Session.CancelAsync();
        Assert.Equal(VoiceState.Idle, h.Session.State);
    }

    [Fact]
    public async Task ListeningLongerThanMaxListen_ProceedsAsRelease()
    {
        using var h = new VoiceHarness(Quick(listen: 0.05));
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";

        await h.Session.PressAsync();
        await h.WaitForCompletedAsync();

        Assert.Equal(["listening", "transcribing", "thinking", "speaking", "idle"], h.StateSequence());
        Assert.Equal(1, h.Capture.StopCount);
        Assert.Equal(["salve"], h.Tts.Spoken);
    }

    [Theory]
    [InlineData("asr", "asr_timeout")]
    [InlineData("think", "think_timeout")]
    [InlineData("speak", "tts_timeout")]
    public async Task Timeouts_ReturnToIdle(string phase, string code)
    {
        using var h = new VoiceHarness(Quick(asr: phase == "asr" ? 0.05 : 15, think: phase == "think" ? 0.05 : 120, speak: phase == "speak" ? 0.05 : 120));
        h.EnableMicrophone();
        var never = new TaskCompletionSource().Task;
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        h.Asr.Gate = phase == "asr" ? never : null;
        h.Bridge.Gate = phase == "think" ? never : null;
        h.Tts.Gate = phase == "speak" ? never : null;

        await h.PressAndReleaseAsync();
        var error = await h.WaitForAsync(e => e.Type == "voice.error");
        await h.WaitForStateAsync("idle");

        Assert.Equal(code, VoiceHarness.Field(error, "code"));
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(code, h.Session.GetSnapshot().LastErrorCode);
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.turn_completed" && r.Outcome == "error" && r.Reason == code);
    }

    [Theory]
    [InlineData("asr", "asr_failed")]
    [InlineData("think", "think_failed")]
    [InlineData("speak", "tts_failed")]
    public async Task EngineFailure_ReturnsToIdleWithCode(string phase, string code)
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var failure = new InvalidOperationException("ENGINE-SECRET-MESSAGE");
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        h.Asr.Failure = phase == "asr" ? failure : null;
        h.Bridge.Failure = phase == "think" ? failure : null;
        h.Tts.Failure = phase == "speak" ? failure : null;

        await h.PressAndReleaseAsync();
        var error = await h.WaitForAsync(e => e.Type == "voice.error");
        await h.WaitForStateAsync("idle");

        Assert.Equal(code, VoiceHarness.Field(error, "code"));
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.DoesNotContain("ENGINE-SECRET-MESSAGE", h.Everything());
    }

    [Fact]
    public async Task CaptureStartFailure_RefusesWithoutThrowing()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Capture.StartFailure = new IOException("no device");

        var result = await h.Session.PressAsync();

        Assert.False(result.Accepted);
        Assert.Equal("capture_failed", result.Code);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal("capture_failed", h.Session.GetSnapshot().LastErrorCode);
    }

    [Theory]
    [InlineData("listening")]
    [InlineData("speaking")]
    public async Task EmergencyStop_ForcesIdle(string phase)
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        h.Tts.Gate = new TaskCompletionSource().Task;
        if (phase == "listening")
        {
            await h.Session.PressAsync();
        }
        else
        {
            await h.PressAndReleaseAsync();
            await h.Tts.Started;
            await h.WaitForStateAsync("speaking");
        }

        h.EmergencyStop.Engage();
        await h.WaitForStateAsync("idle");

        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(1, h.Capture.StopCount); // the force-idle stop while listening, or the release before speaking
        Assert.Equal(phase == "speaking" ? 1 : 0, h.Tts.StoppedCount);
        Assert.Single(h.VoiceAudit(), r => r.Action == "voice.emergency_stop");
        Assert.Equal("emergency_stop", VoiceHarness.Field(await h.WaitForCompletedAsync(), "outcome"));
    }

    [Fact]
    public async Task MicrophoneOffDuringListen_DiscardsAudio()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        var stopInFlight = new TaskCompletionSource();
        h.Capture.StopGate = stopInFlight.Task;
        await h.Session.PressAsync();
        var release = h.Session.ReleaseAsync();
        await h.Capture.StopEntered;

        // Switched off while the release holds the gate and the device is being stopped (the force-idle waits behind it).
        h.Microphone.Set(enabled: false);
        stopInFlight.SetResult();
        var result = await release;

        Assert.False(result.Accepted);
        Assert.Equal("microphone_off", result.Code);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(0, h.Asr.Calls);
        Assert.Equal("microphone_off", VoiceHarness.Field(await h.WaitForCompletedAsync(), "outcome"));
    }

    /// <summary>Lets any stale task that a bug would have left running reach its (wrongly) late state change.</summary>
    private static Task SettleAsync() => Task.Delay(150);

    [Fact]
    public async Task MicrophoneOff_WhileListening_StopsCaptureAndGoesIdle()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        Assert.True((await h.Session.PressAsync()).Accepted);

        h.Microphone.Set(enabled: false); // the client died after Press: there will be no Release
        await h.WaitForStateAsync("idle");

        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(1, h.Capture.StopCount);
        Assert.Equal(0, h.Asr.Calls);
        Assert.Equal("microphone_off", VoiceHarness.Field(await h.WaitForCompletedAsync(), "outcome"));
        Assert.Contains(h.VoiceAudit(), r => r.Action == "voice.turn_completed" && r.Reason == "microphone_off");
        Assert.Equal(["listening", "idle"], h.StateSequence());
    }

    [Fact]
    public async Task MicrophoneOff_AfterDispose_DoesNothing()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        await h.Session.PressAsync();
        h.Session.Dispose();

        h.Microphone.Set(enabled: false);
        await SettleAsync();

        Assert.Equal(0, h.Capture.StopCount);
        Assert.Equal(VoiceState.Listening, h.Session.State);
        Assert.Equal(["listening"], h.StateSequence());
    }

    [Theory]
    [InlineData("transcribing")]
    [InlineData("thinking")]
    public async Task EmergencyStop_DuringBusyPhase_EndsIdleAndStaysSilent(string phase)
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var hold = new TaskCompletionSource();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        if (phase == "transcribing")
            h.Asr.Gate = hold.Task;
        else
            h.Bridge.Gate = hold.Task;
        await h.PressAndReleaseAsync();
        await h.WaitForStateAsync(phase);
        await (phase == "transcribing" ? Task.CompletedTask : h.Bridge.Asked);

        h.EmergencyStop.Engage();
        await h.WaitForStateAsync("idle");
        hold.SetResult(); // the engine finally answers: the turn is stale and must stay silent
        await SettleAsync();

        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Empty(h.Tts.Spoken);
        Assert.Equal(phase == "transcribing" ? 0 : 1, h.Bridge.Calls.Count);
        Assert.Equal(phase == "transcribing" ? ["listening", "transcribing", "idle"] : ["listening", "transcribing", "thinking", "idle"], h.StateSequence());
        Assert.Single(h.VoiceAudit(), r => r.Action == "voice.emergency_stop");
        Assert.Equal("emergency_stop", VoiceHarness.Field(await h.WaitForCompletedAsync(), "outcome"));
        Assert.Single(h.Events(), e => e.Type == "voice.turn_completed");
    }

    [Fact]
    public async Task EmergencyStop_DuringCaptureStart_EndsIdle()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var startInFlight = new TaskCompletionSource();
        h.Capture.StartGate = startInFlight.Task;
        var press = h.Session.PressAsync();
        await h.Capture.StartEntered;

        h.EmergencyStop.Engage(); // the press holds the gate: the force-idle waits behind it
        startInFlight.SetResult();
        await press;
        await h.WaitForStateAsync("idle");
        await SettleAsync();

        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(1, h.Capture.StopCount); // the device that was just started is stopped again
        Assert.Equal(0, h.Asr.Calls);
        Assert.Empty(h.Tts.Spoken);
        Assert.Equal(["listening", "idle"], h.StateSequence());
        Assert.Equal("emergency_stop", VoiceHarness.Field(await h.WaitForCompletedAsync(), "outcome"));
    }

    [Fact]
    public async Task EmergencyStop_DuringReleaseCaptureStop_DiscardsAudio()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        var stopInFlight = new TaskCompletionSource();
        h.Capture.StopGate = stopInFlight.Task;
        await h.Session.PressAsync();
        var release = h.Session.ReleaseAsync();
        await h.Capture.StopEntered;

        h.EmergencyStop.Engage(); // the release holds the gate and sees the stop when the device returns the audio
        stopInFlight.SetResult();
        var result = await release;
        await SettleAsync();

        Assert.False(result.Accepted);
        Assert.Equal("emergency_stop", result.Code);
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Equal(0, h.Asr.Calls);
        Assert.Empty(h.Tts.Spoken);
        Assert.Equal(["listening", "idle"], h.StateSequence());
        Assert.Single(h.VoiceAudit(), r => r.Action == "voice.emergency_stop");
        Assert.Single(h.Events(), e => e.Type == "voice.turn_completed");
    }

    [Fact]
    public async Task EmergencyStop_BetweenAsrAndThinking_EndsIdleWithoutAskingTheBridge()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        var hold = new TaskCompletionSource();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        h.Asr.Gate = hold.Task;
        await h.PressAndReleaseAsync();
        await h.WaitForStateAsync("transcribing");

        // Simulates the stop being engaged before its fan-out handler ran: only the Advance re-check can catch it.
        DetachChangedHandlers(h.EmergencyStop);
        h.EmergencyStop.Engage();
        hold.SetResult();
        var done = await h.WaitForCompletedAsync();
        await SettleAsync();

        Assert.Equal("emergency_stop", VoiceHarness.Field(done, "outcome"));
        Assert.Equal(VoiceState.Idle, h.Session.State);
        Assert.Empty(h.Bridge.Calls);
        Assert.Empty(h.Tts.Spoken);
        Assert.Equal(["listening", "transcribing", "idle"], h.StateSequence());
        Assert.Single(h.VoiceAudit(), r => r.Action == "voice.emergency_stop");
    }

    private static void DetachChangedHandlers(CapabilityEmergencyStop stop) =>
        typeof(CapabilityEmergencyStop)
            .GetField(nameof(CapabilityEmergencyStop.Changed), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(stop, null);

    [Fact]
    public async Task Events_And_Audit_NeverContainText()
    {
        using var h = new VoiceHarness();
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";

        await h.PressAndReleaseAsync();
        await h.WaitForCompletedAsync();
        h.Asr.Failure = new InvalidOperationException("ciao salve");
        await h.PressAndReleaseAsync();
        await h.WaitForAsync(e => e.Type == "voice.error");

        var everything = h.Everything();
        Assert.Contains("voice.transcribed", everything);
        Assert.DoesNotContain("ciao", everything);
        Assert.DoesNotContain("salve", everything);
        var transcribed = h.Events().First(e => e.Type == "voice.transcribed");
        Assert.Equal("4", VoiceHarness.Field(transcribed, "chars"));
    }

    [Fact]
    public async Task ProductionDefaults_AreThirtyFifteenTwelveTwelve_AndThresholdIsTheAuthorityDefault()
    {
        var options = new VoiceOptions();
        Assert.Equal([30d, 15d, 120d, 120d], [options.MaxListenSeconds, options.AsrTimeoutSeconds, options.ThinkTimeoutSeconds, options.SpeakTimeoutSeconds]);
        Assert.Equal("Voice", VoiceOptions.SectionName);
        var threshold = AuthorityConfig.Default.AsrMinConfidence;
        Assert.Equal(0.85, threshold);

        using var h = new VoiceHarness(options, () => threshold);
        h.EnableMicrophone();
        h.Asr.Text = "ciao";
        h.Bridge.Reply = "salve";
        h.Asr.Confidence = threshold;
        await h.PressAndReleaseAsync();
        await h.WaitForCompletedAsync();
        h.Asr.Confidence = threshold - 0.01;
        await h.PressAndReleaseAsync();
        await h.WaitForCountAsync("voice.turn_completed", 2);

        Assert.False(h.Bridge.Calls[0].Origin.BelowConfidenceThreshold);
        Assert.True(h.Bridge.Calls[1].Origin.BelowConfidenceThreshold);
    }
}
