using System.Collections.Concurrent;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Maps a running coding task to a cancellation token the owner stop paths can trip: the capability
/// emergency stop (via <see cref="CapabilityEmergencyStop.Changed"/>) and the assistant /stop or
/// emergency_stop mode (via AssistantService). The first recorded reason wins and stays readable
/// until <see cref="Unregister"/>, so the worker can classify a cancellation as owner-driven.
/// <para>
/// Token callbacks run synchronously on the cancelling thread (the emergency-stop caller, or
/// AssistantService.Stop under its lock), so they must be non-blocking: no process kill/wait and no
/// I/O inside a callback. Complete a <c>TaskCompletionSource</c> created with
/// <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/> and do the real work elsewhere.
/// </para>
/// </summary>
public sealed class CodingTaskCancellationRegistry
{
    public const string EmergencyStopReason = "emergency_stop";

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly CapabilityEmergencyStop _emergencyStop;

    public CodingTaskCancellationRegistry(CapabilityEmergencyStop emergencyStop)
    {
        _emergencyStop = emergencyStop;
        _emergencyStop.Changed += OnEmergencyStopChanged;
    }

    /// <summary>
    /// Registers a task and returns its token. If the emergency stop is already active, or engages while
    /// the task registers, the returned token is cancelled with reason <c>emergency_stop</c>:
    /// the entry is published first and the flag read after, so either <see cref="CancelAll"/> sees the
    /// entry or this method sees the flag.
    /// </summary>
    public CancellationToken Register(string taskId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        var entry = new Entry();
        if (!_entries.TryAdd(taskId, entry))
        {
            entry.Dispose();
            throw new InvalidOperationException($"Coding task '{taskId}' is already registered.");
        }

        var token = entry.Source.Token;
        if (_emergencyStop.IsActive)
            entry.TryCancel(EmergencyStopReason);

        return token;
    }

    /// <summary>True only when this call cancelled the task (false: unknown task or already cancelled).</summary>
    public bool Cancel(string taskId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return taskId is not null && _entries.TryGetValue(taskId, out var entry) && entry.TryCancel(reason);
    }

    /// <summary>Cancels every registered task; returns how many this call newly cancelled. Never throws.</summary>
    public int CancelAll(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var cancelled = 0;
        // Do not replace .Values with lock-free enumeration (GetEnumerator/ToArray over the dictionary):
        // the Register/CancelAll race proof relies on .Values taking all bucket locks for a consistent
        // snapshot, so an entry added before the emergency flag was set is always seen here.
        foreach (var entry in _entries.Values)
        {
            if (entry.TryCancel(reason))
                cancelled++;
        }

        return cancelled;
    }

    public string? GetReason(string taskId) =>
        taskId is not null && _entries.TryGetValue(taskId, out var entry) ? entry.Reason : null;

    /// <summary>Forgets the task and disposes its source; idempotent. Call after reading <see cref="GetReason"/>.</summary>
    public void Unregister(string taskId)
    {
        if (taskId is not null && _entries.TryRemove(taskId, out var entry))
            entry.Dispose();
    }

    private void OnEmergencyStopChanged(bool engaged)
    {
        // Re-read the live flag: the notification can be stale if the stop was already reset by the time
        // this handler runs, and cancelling then would over-cancel. Tasks registering around the same
        // moment stay covered: Register re-checks IsActive after publishing its entry, and a Reset only
        // lowers the flag after the owner explicitly cleared the stop.
        if (engaged && _emergencyStop.IsActive)
            CancelAll(EmergencyStopReason);
    }

    private sealed class Entry : IDisposable
    {
        private string? _reason;
        private int _disposed;

        public CancellationTokenSource Source { get; } = new();

        public string? Reason => Volatile.Read(ref _reason);

        public bool TryCancel(string reason)
        {
            // First reason wins; it is recorded before the token trips so any callback sees it.
            if (Interlocked.CompareExchange(ref _reason, reason, null) is not null)
                return false;

            try
            {
                Source.Cancel();
            }
            catch (AggregateException)
            {
                // A registered callback threw. Cancel() still ran every callback and the token is
                // cancelled; the stop path must not fail because of a faulty consumer.
            }
            catch (ObjectDisposedException)
            {
                // Unregistered concurrently: the task is already finished, nothing left to cancel.
                return false;
            }

            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Source.Dispose();
        }
    }
}
