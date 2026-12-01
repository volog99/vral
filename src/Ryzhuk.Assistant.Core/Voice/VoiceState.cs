namespace Ryzhuk.Assistant.Core.Voice;

public enum VoiceState
{
    Idle,
    Listening,
    Transcribing,
    Thinking,
    Speaking,
}

/// <summary>Where the session is: the state, the code of the last failed or refused-to-finish turn, and the current (or last) turn id.</summary>
public sealed record VoiceSnapshot(VoiceState State, string? LastErrorCode, string? TurnId);

/// <summary>Result of a Press/Release: whether the command took effect, a stable code, and the state afterwards.</summary>
public sealed record VoiceCommandResult(bool Accepted, string Code, VoiceState State);

/// <summary>Stable codes of voice commands, turn outcomes and errors (events and audit carry these, never text).</summary>
public static class VoiceCodes
{
    public const string Listening = "listening";
    public const string AlreadyListening = "already_listening";
    public const string BargeIn = "barge_in";
    public const string Transcribing = "transcribing";
    public const string NotListening = "not_listening";

    public const string MicrophoneOff = "microphone_off";
    public const string EmergencyStop = "emergency_stop";
    public const string Busy = "busy";

    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string BargedIn = "barged_in";
    public const string EmptyTranscript = "empty_transcript";
    public const string EmptyReply = "empty_reply";

    public const string AuditFailed = "audit_failed";
    public const string CaptureFailed = "capture_failed";
    public const string AsrTimeout = "asr_timeout";
    public const string AsrFailed = "asr_failed";
    public const string ThinkTimeout = "think_timeout";
    public const string ThinkFailed = "think_failed";
    public const string TtsTimeout = "tts_timeout";
    public const string TtsFailed = "tts_failed";
    public const string TurnFailed = "turn_failed";
}
