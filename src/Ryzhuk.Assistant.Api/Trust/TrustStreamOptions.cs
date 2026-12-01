namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>How an open stream stays allowed (TRUST11C1): the interval of the re-check. <see cref="CheckStarted"/> and <see cref="CheckCompleted"/> are test hooks, called at the start and end of every round.</summary>
public sealed class TrustStreamOptions
{
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    internal Action? CheckStarted { get; init; }

    internal Action? CheckCompleted { get; init; }
}
