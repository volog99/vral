using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Voice;

/// <summary>One captured utterance: raw samples and their sample rate. Engines own the encoding; the session never inspects it.</summary>
public sealed record VoiceAudio(byte[] Samples, int SampleRateHz);

/// <summary>A transcript and the engine's confidence in it, in [0,1].</summary>
public sealed record AsrResult(string Text, double Confidence);

/// <summary>Push-to-talk microphone capture. Replaceable (offline engines); the session starts it only while the owner switch is on.</summary>
public interface IAudioCapture
{
    /// <summary>Begins capturing. Cancellation aborts the start.</summary>
    Task StartAsync(CancellationToken ct);

    /// <summary>Stops capturing and returns what was captured.</summary>
    Task<VoiceAudio> StopAsync(CancellationToken ct);
}

/// <summary>Speech to text, offline and replaceable.</summary>
public interface IAsrEngine
{
    Task<AsrResult> TranscribeAsync(VoiceAudio audio, CancellationToken ct);
}

/// <summary>Text to speech with a built-in voice, offline and replaceable (never a cloned voice).</summary>
public interface ITtsEngine
{
    /// <summary>Completes when playback ends; cancelling <paramref name="ct"/> stops playback.</summary>
    Task SpeakAsync(string text, CancellationToken ct);
}

/// <summary>The chat the voice turn is handed to (the host adapts <c>ChatService.HandleMessageAsync</c>).</summary>
public interface IVoiceChatBridge
{
    /// <summary>Asks the assistant and returns the reply text to speak, or null/empty for nothing to say.</summary>
    Task<string?> AskAsync(string text, ActionOrigin origin, string correlationId, CancellationToken ct);
}
