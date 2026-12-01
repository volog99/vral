using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Voice;

/// <summary>
/// The owner's single push-to-talk voice session (TASK-024, RFC-021 §3): Idle, Listening, Transcribing, Thinking, Speaking, with
/// barge-in (a press while speaking stops the speech and listens again). The microphone is checked on Press and again on Release, the
/// emergency stop refuses a Press and forces Idle, and a low-confidence transcript yields an origin that is never the owner's.
/// Every transition is serialized by one gate; ASR, chat and TTS run on a per-turn task whose results are dropped by turn id once a
/// barge-in or cancel replaced the turn. Nothing throws out of the session, and neither events nor audit ever carry the transcript,
/// the reply or an engine's exception message: only ids, lengths and codes.
/// </summary>
public sealed class VoiceSession : IDisposable
{
    public const string Actor = "owner";

    public const string TurnStartedAction = "voice.turn_started";
    public const string TurnCompletedAction = "voice.turn_completed";
    public const string BargeInAction = "voice.barge_in";
    public const string RefusedAction = "voice.refused";
    public const string EmergencyStopAction = "voice.emergency_stop";

    /// <summary>Bound on starting/stopping the capture device, which is awaited while holding the gate.</summary>
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(5);

    private readonly IAudioCapture _capture;
    private readonly IAsrEngine _asr;
    private readonly ITtsEngine _tts;
    private readonly IVoiceChatBridge _bridge;
    private readonly VoiceMicrophoneSwitch _microphone;
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly AssistantEventBus _events;
    private readonly AuditLedger _audit;
    private readonly Func<double> _asrMinConfidence;
    private readonly TimeSpan _maxListen;
    private readonly TimeSpan _asrTimeout;
    private readonly TimeSpan _thinkTimeout;
    private readonly TimeSpan _speakTimeout;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile VoiceSnapshot _snapshot = new(VoiceState.Idle, null, null);

    // Guarded by _gate.
    private long _turn;
    private string? _lastError;
    private CancellationTokenSource? _turnCts;
    private CancellationTokenSource? _listenCts;

    // Updated with Interlocked, not under _gate (test seam FinishedTurnPipelines).
    private int _finishedTurnPipelines;

    /// <param name="asrMinConfidence">Reads the current <c>Authority.AsrMinConfidence</c> (it can change at runtime).</param>
    public VoiceSession(
        IAudioCapture capture,
        IAsrEngine asr,
        ITtsEngine tts,
        IVoiceChatBridge bridge,
        VoiceMicrophoneSwitch microphone,
        CapabilityEmergencyStop emergencyStop,
        AssistantEventBus events,
        AuditLedger audit,
        VoiceOptions options,
        Func<double> asrMinConfidence)
    {
        _capture = capture;
        _asr = asr;
        _tts = tts;
        _bridge = bridge;
        _microphone = microphone;
        _emergencyStop = emergencyStop;
        _events = events;
        _audit = audit;
        _asrMinConfidence = asrMinConfidence;
        _maxListen = Positive(options.MaxListenSeconds, nameof(options.MaxListenSeconds));
        _asrTimeout = Positive(options.AsrTimeoutSeconds, nameof(options.AsrTimeoutSeconds));
        _thinkTimeout = Positive(options.ThinkTimeoutSeconds, nameof(options.ThinkTimeoutSeconds));
        _speakTimeout = Positive(options.SpeakTimeoutSeconds, nameof(options.SpeakTimeoutSeconds));
        _microphone.Changed += OnMicrophoneChanged;
        _emergencyStop.Changed += OnEmergencyStopChanged;
        // Closes the race with an engage that happened before the subscription.
        if (_emergencyStop.IsActive)
            OnEmergencyStopChanged(engaged: true);
    }

    public VoiceState State => _snapshot.State;

    /// <summary>Test seam (InternalsVisibleTo): turn pipelines that have fully ended, stale ones included; read-only, no production caller.</summary>
    internal int FinishedTurnPipelines => Volatile.Read(ref _finishedTurnPipelines);

    public VoiceSnapshot GetSnapshot() => _snapshot;

    /// <summary>Push-to-talk pressed: starts listening, or barges in on speech. Refused (state unchanged) with a stable code otherwise.</summary>
    public async Task<VoiceCommandResult> PressAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            switch (State)
            {
                case VoiceState.Listening:
                    return Result(true, VoiceCodes.AlreadyListening);
                case VoiceState.Transcribing or VoiceState.Thinking:
                    return Refuse(VoiceCodes.Busy);
            }

            if (_emergencyStop.IsActive)
                return Refuse(VoiceCodes.EmergencyStop);
            if (!_microphone.GetState().Enabled)
                return Refuse(VoiceCodes.MicrophoneOff);

            var bargeIn = State == VoiceState.Speaking;
            if (bargeIn)
            {
                var interrupted = TurnId(_turn);
                Conclude(VoiceCodes.BargedIn, errorCode: null);
                Publish("voice.barge_in", new { turn_id = interrupted });
                TryAudit(BargeInAction, "ok", detail: $"turn={interrupted}");
            }

            return await BeginListeningAsync(bargeIn).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Push-to-talk released: stops capture and runs the turn. A no-op unless listening.</summary>
    public Task<VoiceCommandResult> ReleaseAsync(CancellationToken ct = default) => ReleaseCoreAsync(turn: null, ct);

    /// <summary>Back to Idle from any state: stops capture and speech, cancels a pending ASR or chat call.</summary>
    public Task CancelAsync() => ForceIdleAsync(VoiceCodes.Cancelled);

    public void Dispose()
    {
        _microphone.Changed -= OnMicrophoneChanged;
        _emergencyStop.Changed -= OnEmergencyStopChanged;
        // Cancels the running turn without the gate: a disposing host must not wait on an engine.
        _turnCts?.Cancel();
        _listenCts?.Cancel();
    }

    private async Task<VoiceCommandResult> BeginListeningAsync(bool bargeIn)
    {
        var turn = ++_turn;
        var turnId = TurnId(turn);
        _lastError = null;
        _turnCts = new CancellationTokenSource();

        // The audit row comes first: no audio is captured for a turn that could not be recorded.
        try
        {
            _audit.Write(Actor, TurnStartedAction, "ok", capability: CapabilityIds.VoiceMicrophone, detail: $"turn={turnId}");
        }
        catch (Exception)
        {
            return FailStart(VoiceCodes.AuditFailed);
        }

        try
        {
            await RunBoundedAsync(ct => _capture.StartAsync(ct), CaptureTimeout, _turnCts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return FailStart(VoiceCodes.CaptureFailed);
        }

        SetState(VoiceState.Listening);
        _listenCts = CancellationTokenSource.CreateLinkedTokenSource(_turnCts.Token);
        _ = ListenTimeoutAsync(turn, _listenCts.Token);
        return Result(true, bargeIn ? VoiceCodes.BargeIn : VoiceCodes.Listening);
    }

    private VoiceCommandResult FailStart(string code)
    {
        FinishTurn(code, code);
        return Result(false, code);
    }

    private async Task ListenTimeoutAsync(long turn, CancellationToken token)
    {
        try
        {
            await Task.Delay(_maxListen, token).ConfigureAwait(false);
            await ReleaseCoreAsync(turn, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Cancelled with its turn (released, cancelled, barged in): nothing to do. Never an unobserved fault.
        }
    }

    private async Task<VoiceCommandResult> ReleaseCoreAsync(long? turn, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (State != VoiceState.Listening || (turn is { } expected && expected != _turn))
                return Result(false, VoiceCodes.NotListening);

            var stopped = _turnCts!.Token;
            _listenCts?.Cancel();
            _listenCts = null;

            VoiceAudio audio;
            try
            {
                audio = await RunBoundedAsync(c => _capture.StopAsync(c), CaptureTimeout, stopped).ConfigureAwait(false);
            }
            catch (Exception)
            {
                FinishTurn(VoiceCodes.CaptureFailed, VoiceCodes.CaptureFailed);
                return Result(false, VoiceCodes.CaptureFailed);
            }

            // The switch may have been turned off, or the stop engaged, while the owner was talking: discard the audio.
            if (_emergencyStop.IsActive)
            {
                FinishTurn(VoiceCodes.EmergencyStop, errorCode: null);
                return Result(false, VoiceCodes.EmergencyStop);
            }

            if (!_microphone.GetState().Enabled)
            {
                FinishTurn(VoiceCodes.MicrophoneOff, errorCode: null);
                return Result(false, VoiceCodes.MicrophoneOff);
            }

            SetState(VoiceState.Transcribing);
            var current = _turn;
            _ = Task.Run(() => RunTurnAsync(current, audio, stopped), CancellationToken.None);
            return Result(true, VoiceCodes.Transcribing);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RunTurnAsync(long turn, VoiceAudio audio, CancellationToken token)
    {
        try
        {
            await ExecuteTurnAsync(turn, audio, token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Defensive: an unexpected fault ends the turn instead of leaving the session stuck in a busy state.
            if (!token.IsCancellationRequested)
                await TryFinishAsync(turn, VoiceCodes.TurnFailed, VoiceCodes.TurnFailed).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Increment(ref _finishedTurnPipelines);
        }
    }

    private async Task ExecuteTurnAsync(long turn, VoiceAudio audio, CancellationToken token)
    {
        AsrResult? asr;
        try
        {
            asr = await RunBoundedAsync(c => _asr.TranscribeAsync(audio, c), _asrTimeout, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await FailPhaseAsync(turn, token, ex, VoiceCodes.AsrTimeout, VoiceCodes.AsrFailed).ConfigureAwait(false);
            return;
        }

        if (asr is null)
        {
            await TryFinishAsync(turn, VoiceCodes.AsrFailed, VoiceCodes.AsrFailed).ConfigureAwait(false);
            return;
        }

        var text = asr.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            await TryFinishAsync(turn, VoiceCodes.EmptyTranscript, errorCode: null).ConfigureAwait(false);
            return;
        }

        // A NaN or out-of-range confidence is never trusted: it is clamped, and "not above the threshold" counts as below it.
        var confidence = double.IsFinite(asr.Confidence) ? Math.Clamp(asr.Confidence, 0, 1) : 0;
        var below = !(confidence >= _asrMinConfidence());
        var origin = new ActionOrigin
        {
            Type = ActionOriginType.OwnerCommand,
            Channel = OriginChannel.Voice,
            AsrConfidence = confidence,
            BelowConfidenceThreshold = below,
        };

        var turnId = TurnId(turn);
        if (!await AdvanceAsync(turn, VoiceState.Transcribing, VoiceState.Thinking,
                () => Publish("voice.transcribed", new { turn_id = turnId, chars = text.Length, confidence, below_threshold = below })).ConfigureAwait(false))
            return;

        string? reply;
        try
        {
            reply = await RunBoundedAsync(c => _bridge.AskAsync(text, origin, turnId, c), _thinkTimeout, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await FailPhaseAsync(turn, token, ex, VoiceCodes.ThinkTimeout, VoiceCodes.ThinkFailed).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(reply))
        {
            await TryFinishAsync(turn, VoiceCodes.EmptyReply, errorCode: null).ConfigureAwait(false);
            return;
        }

        if (!await AdvanceAsync(turn, VoiceState.Thinking, VoiceState.Speaking).ConfigureAwait(false))
            return;

        try
        {
            await RunBoundedAsync(async c =>
            {
                await _tts.SpeakAsync(reply, c).ConfigureAwait(false);
                return true;
            }, _speakTimeout, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await FailPhaseAsync(turn, token, ex, VoiceCodes.TtsTimeout, VoiceCodes.TtsFailed).ConfigureAwait(false);
            return;
        }

        await TryFinishAsync(turn, VoiceCodes.Completed, errorCode: null).ConfigureAwait(false);
    }

    /// <summary>Ends the turn with a timeout or failure code, unless the turn itself was cancelled (then it is stale and silent).</summary>
    private Task FailPhaseAsync(long turn, CancellationToken token, Exception ex, string timeoutCode, string failedCode)
    {
        if (token.IsCancellationRequested)
            return Task.CompletedTask;

        var code = ex is OperationCanceledException ? timeoutCode : failedCode;
        return TryFinishAsync(turn, code, code);
    }

    /// <summary>Moves a live turn from <paramref name="from"/> to <paramref name="to"/>; false when the turn was replaced or ended.</summary>
    private async Task<bool> AdvanceAsync(long turn, VoiceState from, VoiceState to, Action? whileLocked = null)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_turn != turn || State != from)
                return false;

            if (_emergencyStop.IsActive)
            {
                FinishTurn(VoiceCodes.EmergencyStop, errorCode: null);
                return false;
            }

            SetState(to);
            whileLocked?.Invoke();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task TryFinishAsync(long turn, string outcome, string? errorCode)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_turn == turn && State != VoiceState.Idle)
                FinishTurn(outcome, errorCode);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void OnEmergencyStopChanged(bool engaged)
    {
        // Never blocks the engaging thread: the gate may be held by a capture call.
        if (engaged)
            _ = Task.Run(() => ForceIdleAsync(VoiceCodes.EmergencyStop));
    }

    private void OnMicrophoneChanged(bool enabled)
    {
        // The owner turned the microphone off: a capture that is running must stop now, not at a Release that may never come
        // (the client died after Press). Never blocks the caller: the gate may be held by a capture call.
        if (!enabled)
            _ = Task.Run(() => ForceIdleAsync(VoiceCodes.MicrophoneOff));
    }

    private async Task ForceIdleAsync(string outcome)
    {
        try
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if (State == VoiceState.Idle)
                    return;

                if (State == VoiceState.Listening)
                {
                    _listenCts?.Cancel();
                    _listenCts = null;
                    try
                    {
                        await RunBoundedAsync(c => _capture.StopAsync(c), CaptureTimeout, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // The audio is discarded anyway; the turn still ends Idle.
                    }
                }

                FinishTurn(outcome, errorCode: null);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception)
        {
            // Never throws out of the session (and never out of the emergency-stop fan-out).
        }
    }

    /// <summary>Ends the live turn and goes Idle. Gate held.</summary>
    private void FinishTurn(string outcome, string? errorCode) => Conclude(outcome, errorCode, goIdle: true);

    /// <summary>
    /// Cancels everything the turn runs (TTS, ASR, chat, the listen timer) and reports its end: audit first, then the state change,
    /// then the events, so whoever sees Idle or the completion event also sees the audit row. Gate held.
    /// </summary>
    private void Conclude(string outcome, string? errorCode, bool goIdle = false)
    {
        var turnId = TurnId(_turn);
        _listenCts?.Cancel();
        _listenCts = null;
        _turnCts?.Cancel();
        _turnCts = null;
        _lastError = errorCode;
        _snapshot = new VoiceSnapshot(State, errorCode, turnId);

        TryAudit(TurnCompletedAction, errorCode is null ? "ok" : "error", reason: outcome, detail: $"turn={turnId}");
        if (outcome == VoiceCodes.EmergencyStop)
            TryAudit(EmergencyStopAction, "ok", detail: $"turn={turnId}");
        if (goIdle && State != VoiceState.Idle)
            SetState(VoiceState.Idle);
        if (errorCode is not null)
            Publish("voice.error", new { turn_id = turnId, code = errorCode });
        Publish("voice.turn_completed", new { turn_id = turnId, outcome });
    }

    private VoiceCommandResult Refuse(string code)
    {
        TryAudit(RefusedAction, "denied", reason: code);
        return Result(false, code);
    }

    private VoiceCommandResult Result(bool accepted, string code) => new(accepted, code, State);

    private void SetState(VoiceState next)
    {
        var from = State;
        var turnId = _turn == 0 ? null : TurnId(_turn);
        _snapshot = new VoiceSnapshot(next, _lastError, turnId);
        Publish("voice.state_changed", new { from = Label(from), to = Label(next), turn_id = turnId });
    }

    private void Publish(string type, object data)
    {
        try
        {
            _events.Publish(_events.BuildEnvelope(
                type,
                subject: "ryzhuk-assistant/voice",
                data,
                ActorType.System,
                "voice",
                EventVisibility.Owner,
                EventRisk.Low,
                correlationId: TurnId(_turn)));
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of a voice turn.
        }
    }

    private void TryAudit(string action, string outcome, string reason = "", string detail = "")
    {
        try
        {
            _audit.Write(Actor, action, outcome, reason, CapabilityIds.VoiceMicrophone, detail: detail);
        }
        catch (Exception)
        {
            // Best effort once the turn is underway; the turn start itself is fail-closed on its audit row.
        }
    }

    /// <summary>
    /// Runs an engine call under the turn token and a time budget. <c>WaitAsync</c> also abandons an engine that ignores its token,
    /// so a stuck engine cannot hold the session busy past its budget.
    /// </summary>
    private static async Task<T> RunBoundedAsync<T>(Func<CancellationToken, Task<T>> work, TimeSpan timeout, CancellationToken turn)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(turn);
        cts.CancelAfter(timeout);
        return await work(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
    }

    private static Task RunBoundedAsync(Func<CancellationToken, Task> work, TimeSpan timeout, CancellationToken turn) =>
        RunBoundedAsync(async ct =>
        {
            await work(ct).ConfigureAwait(false);
            return true;
        }, timeout, turn);

    private static TimeSpan Positive(double seconds, string name) =>
        double.IsFinite(seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : throw new ArgumentOutOfRangeException(name, seconds, "Voice time budgets must be positive.");

    private static string TurnId(long turn) => $"voice-{turn:D6}";

    private static string Label(VoiceState state) => state.ToString().ToLowerInvariant();
}
