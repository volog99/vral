using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// QUALFIX1-S4 (audit R13): starts the tray's two background loops under <see cref="SupervisedLoop"/> and returns the task, so the
/// shell holds and observes it instead of <c>_ = Task.Run(...)</c>. The returned task never faults: an exception that escapes a
/// loop is reported to <c>onError</c> and the loop restarts after a capped backoff (1 s to 30 s); only cancellation ends it.
/// </summary>
public static class TrayBackgroundLoops
{
    public static Task StartController(TrayController controller, Action<string, Exception>? onError, CancellationToken ct) =>
        Task.Run(() => SupervisedLoop.RunAsync("tray.controller", token => controller.RunAsync(token, onError), onError, ct), CancellationToken.None);

    public static Task StartEvents(TrayEventStream events, Action<SseEvent> onEvent, Action<string, Exception>? onError, CancellationToken ct) =>
        Task.Run(() => SupervisedLoop.RunAsync("tray.events", token => events.RunAsync(onEvent, token, onError), onError, ct), CancellationToken.None);

    /// <summary>Hands an unexpected loop exception to the shell's reporter; a throwing reporter is ignored (it must not end the loop).</summary>
    internal static void Report(Action<string, Exception>? onError, string name, Exception ex)
    {
        try
        {
            onError?.Invoke(name, ex);
        }
        catch (Exception)
        {
            // A broken reporter must not end the loop it reports on.
        }
    }
}
