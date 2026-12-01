using System.Collections.Concurrent;

namespace Ryzhuk.Assistant.Core.Voice.Fakes;

// Scripted engines for tests and for the default host registration until a real offline engine is installed (TASK-024). They never
// touch a device, the network or a model.

/// <summary>Capture that records its calls and returns a scripted utterance.</summary>
public sealed class FakeAudioCapture : IAudioCapture
{
    private readonly TaskCompletionSource _startEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _starts;
    private int _stops;

    public int StartCount => Volatile.Read(ref _starts);

    public int StopCount => Volatile.Read(ref _stops);

    /// <summary>Returned by <see cref="StopAsync"/>.</summary>
    public VoiceAudio Audio { get; set; } = new([1, 2, 3, 4], 16000);

    /// <summary>When set, <see cref="StartAsync"/> throws it.</summary>
    public Exception? StartFailure { get; set; }

    /// <summary>When set, <see cref="StartAsync"/> stays in flight until it completes (or the call is cancelled).</summary>
    public Task? StartGate { get; set; }

    /// <summary>When set, <see cref="StopAsync"/> stays in flight until it completes (or the call is cancelled).</summary>
    public Task? StopGate { get; set; }

    /// <summary>Completes when the first <see cref="StartAsync"/> call is in flight.</summary>
    public Task StartEntered => _startEntered.Task;

    /// <summary>Completes when the first <see cref="StopAsync"/> call is in flight.</summary>
    public Task StopEntered => _stopEntered.Task;

    public async Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _starts);
        _startEntered.TrySetResult();
        if (StartGate is { } gate)
            await gate.WaitAsync(ct).ConfigureAwait(false);
        if (StartFailure is { } failure)
            throw failure;
    }

    public async Task<VoiceAudio> StopAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _stops);
        _stopEntered.TrySetResult();
        if (StopGate is { } gate)
            await gate.WaitAsync(ct).ConfigureAwait(false);
        return Audio;
    }
}

/// <summary>ASR that answers a scripted transcript, optionally after a gate, a delay or with a failure.</summary>
public sealed class FakeAsrEngine : IAsrEngine
{
    private int _calls;

    public string Text { get; set; } = string.Empty;

    public double Confidence { get; set; } = 1;

    /// <summary>When set, the call waits for it (or for cancellation) before answering.</summary>
    public Task? Gate { get; set; }

    public TimeSpan Delay { get; set; }

    public Exception? Failure { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public async Task<AsrResult> TranscribeAsync(VoiceAudio audio, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        if (Delay > TimeSpan.Zero)
            await Task.Delay(Delay, ct).ConfigureAwait(false);
        if (Gate is { } gate)
            await gate.WaitAsync(ct).ConfigureAwait(false);
        if (Failure is { } failure)
            throw failure;
        return new AsrResult(Text, Confidence);
    }
}

/// <summary>TTS that plays until a gate completes (or completes at once), and records what it started and what was stopped.</summary>
public sealed class FakeTtsEngine : ITtsEngine
{
    private readonly ConcurrentQueue<string> _spoken = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _stopped;

    /// <summary>When set, playback lasts until it completes; cancellation stops it first.</summary>
    public Task? Gate { get; set; }

    public Exception? Failure { get; set; }

    public IReadOnlyCollection<string> Spoken => _spoken.ToArray();

    /// <summary>Playbacks cut short by cancellation.</summary>
    public int StoppedCount => Volatile.Read(ref _stopped);

    /// <summary>Completes when the first playback begins.</summary>
    public Task Started => _started.Task;

    public async Task SpeakAsync(string text, CancellationToken ct)
    {
        _spoken.Enqueue(text);

        // The registration runs synchronously inside CancellationTokenSource.Cancel(), so a caller that cancelled has seen the stop.
        // It is made BEFORE Started is signalled: a test that waits for Started and then cancels must not race this thread's
        // registration (on a slow machine Cancel() would return before the callback was registered, and the stop would be counted late).
        // It is disposed only when playback ended normally: on cancellation the wait can fault before the callback has run.
        var gate = Gate;
        var failure = Failure;
        var stop = failure is null && gate is not null ? ct.Register(() => Interlocked.Increment(ref _stopped)) : default;
        _started.TrySetResult();
        if (failure is not null)
            throw failure;
        if (gate is null)
            return;

        await gate.WaitAsync(ct).ConfigureAwait(false);
        stop.Dispose();
    }
}
