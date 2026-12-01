namespace Ryzhuk.Assistant.Core.Voice;

/// <summary>Time budgets of one voice turn (config section <c>Voice</c>). Every value must be positive and finite.</summary>
public sealed class VoiceOptions
{
    public const string SectionName = "Voice";

    /// <summary>Longest push-to-talk hold: past it capture is stopped and the turn proceeds as if the owner had released.</summary>
    public double MaxListenSeconds { get; init; } = 30;

    public double AsrTimeoutSeconds { get; init; } = 15;

    public double ThinkTimeoutSeconds { get; init; } = 120;

    public double SpeakTimeoutSeconds { get; init; } = 120;
}
