namespace Ryzhuk.Assistant.Tray;

/// <summary>Delay driven by a <see cref="TimeProvider"/> so that polling and reconnect backoff are testable with a fake clock.</summary>
internal static class TimeProviderDelay
{
    /// <exception cref="OperationCanceledException">When <paramref name="ct"/> is cancelled first.</exception>
    public static async Task WaitAsync(TimeProvider time, TimeSpan delay, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var timer = time.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(), completion, delay, Timeout.InfiniteTimeSpan);
        await using var registration = ct.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), completion);
        await completion.Task.ConfigureAwait(false);
    }
}
