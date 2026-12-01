using System.Text.Json;
using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Voice;
using Ryzhuk.Assistant.Core.Voice.Fakes;

namespace Ryzhuk.Assistant.Tests.Voice;

/// <summary>A chat bridge that answers a scripted reply (optionally after a gate, or with a failure) and records what it was asked.</summary>
internal sealed class FakeVoiceChatBridge : IVoiceChatBridge
{
    private readonly List<(string Text, ActionOrigin Origin, string CorrelationId)> _calls = [];
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string? Reply { get; set; } = string.Empty;

    public Task? Gate { get; set; }

    public Exception? Failure { get; set; }

    public Task Asked => _asked.Task;

    public IReadOnlyList<(string Text, ActionOrigin Origin, string CorrelationId)> Calls
    {
        get
        {
            lock (_calls) return _calls.ToArray();
        }
    }

    public async Task<string?> AskAsync(string text, ActionOrigin origin, string correlationId, CancellationToken ct)
    {
        lock (_calls) _calls.Add((text, origin, correlationId));
        _asked.TrySetResult();
        if (Gate is { } gate)
            await gate.WaitAsync(ct);
        return Failure is { } failure ? throw failure : Reply;
    }
}

/// <summary>A voice session over the real switch, ledger and bus with fake engines; events are collected from a bus subscription.</summary>
internal sealed class VoiceHarness : IDisposable
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(60);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-voice-" + Guid.NewGuid().ToString("N"));
    private readonly IDisposable _subscription;
    private readonly ChannelReader<EventEnvelope> _reader;
    private readonly List<EventEnvelope> _events = [];

    public VoiceHarness(VoiceOptions? options = null, Func<double>? asrMinConfidence = null)
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        Approvals = new FileCapabilityApprovalStore(paths);
        Audit = new AuditLedger(paths);
        Microphone = new VoiceMicrophoneSwitch(Approvals, EmergencyStop, Audit);
        Bus = new AssistantEventBus();
        _subscription = Bus.Subscribe(out _reader);
        Session = new VoiceSession(Capture, Asr, Tts, Bridge, Microphone, EmergencyStop, Bus, Audit, options ?? new VoiceOptions(), asrMinConfidence ?? (() => 0.85));
    }

    public FileCapabilityApprovalStore Approvals { get; }

    public CapabilityEmergencyStop EmergencyStop { get; } = new();

    public AuditLedger Audit { get; }

    public AssistantEventBus Bus { get; }

    public VoiceMicrophoneSwitch Microphone { get; }

    public FakeAudioCapture Capture { get; } = new();

    public FakeAsrEngine Asr { get; } = new();

    public FakeTtsEngine Tts { get; } = new();

    public FakeVoiceChatBridge Bridge { get; } = new();

    public VoiceSession Session { get; }

    public void Dispose()
    {
        Session.Dispose();
        _subscription.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>Only <c>voice.</c> audit rows and the switch rows: the ledger also carries unrelated periodic entries.</summary>
    public AuditRecord[] VoiceAudit() => Audit.ReadAll()
        .Where(r => r.Action.StartsWith("voice.", StringComparison.Ordinal) || r.Action.StartsWith("capability.voice_microphone", StringComparison.Ordinal))
        .ToArray();

    public IReadOnlyList<EventEnvelope> Events()
    {
        Drain();
        return _events.ToArray();
    }

    public string[] StateSequence() => Events().Where(e => e.Type == "voice.state_changed").Select(e => Field(e, "to")).ToArray();

    public static string Field(EventEnvelope e, string name) => JsonSerializer.SerializeToElement(e.Data).GetProperty(name).ToString();

    public Task<EventEnvelope> WaitForStateAsync(string to) => WaitForAsync(e => e.Type == "voice.state_changed" && Field(e, "to") == to);

    public Task<EventEnvelope> WaitForCompletedAsync() => WaitForAsync(e => e.Type == "voice.turn_completed");

    public async Task WaitForCountAsync(string type, int count)
    {
        using var cts = new CancellationTokenSource(WaitLimit);
        while (Events().Count(e => e.Type == type) < count)
            await _reader.WaitToReadAsync(cts.Token);
    }

    /// <summary>Waits (no sleeping) until an event matching <paramref name="match"/> has been published, then returns it.</summary>
    public async Task<EventEnvelope> WaitForAsync(Func<EventEnvelope, bool> match)
    {
        using var cts = new CancellationTokenSource(WaitLimit);
        while (true)
        {
            Drain();
            if (_events.FirstOrDefault(match) is { } found)
                return found;
            await _reader.WaitToReadAsync(cts.Token);
        }
    }

    private void Drain()
    {
        while (_reader.TryRead(out var envelope))
            _events.Add(envelope);
    }

    /// <summary>The whole observable surface as one string: every event and every audit row.</summary>
    public string Everything() => JsonSerializer.Serialize(Events()) + JsonSerializer.Serialize(Audit.ReadAll());

    public void EnableMicrophone() => Assert.Equal(VoiceMicrophoneOutcome.Enabled, Microphone.Set(enabled: true).Outcome);

    public async Task PressAndReleaseAsync()
    {
        Assert.True((await Session.PressAsync()).Accepted);
        Assert.True((await Session.ReleaseAsync()).Accepted);
    }
}
