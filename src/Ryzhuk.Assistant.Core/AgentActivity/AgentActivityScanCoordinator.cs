using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>
/// Single-flight wrapper around <see cref="TranscriptActivityCollector"/>: at most one scan runs at a time, a second request joins it.
/// There is no periodic scan; scans start only when the owner asks (TASK-006).
/// </summary>
public sealed class AgentActivityScanCoordinator
{
    private const string FailedMessage = "scansione non riuscita";

    private readonly TranscriptActivityCollector _collector;
    private readonly IAgentActivityStore _store;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private Task<ScanStatus>? _inFlight;
    private ScanStatus? _runningStatus;

    public AgentActivityScanCoordinator(TranscriptActivityCollector collector, IAgentActivityStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(store);
        _collector = collector;
        _store = store;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The running status while a scan is in flight, otherwise the last persisted status, or idle when no scan was ever recorded.</summary>
    public ScanStatus Current
    {
        get
        {
            lock (_gate)
            {
                if (_runningStatus is { } running)
                {
                    return running;
                }
            }

            return _store.GetLastScanStatus() ?? Idle;
        }
    }

    /// <summary>Starts a background scan unless one is already running. Always returns the running status.</summary>
    public ScanStatus StartOrGetRunning()
    {
        lock (_gate)
        {
            EnsureStartedLocked();
            return _runningStatus!;
        }
    }

    /// <summary>
    /// Runs a scan and waits for it, or joins the scan already in flight. Cancelling <paramref name="ct"/> stops the wait only:
    /// the scan is shared and bounded by its own timeout.
    /// </summary>
    public Task<ScanStatus> RunNowAsync(CancellationToken ct)
    {
        Task<ScanStatus> scan;
        lock (_gate)
        {
            scan = EnsureStartedLocked();
        }

        return scan.WaitAsync(ct);
    }

    private static ScanStatus Idle { get; } = new(ScanState.Idle, null, null, 0, 0, 0, null);

    private Task<ScanStatus> EnsureStartedLocked()
    {
        if (_inFlight is { } existing)
        {
            return existing;
        }

        _runningStatus = new ScanStatus(ScanState.Running, _time.GetUtcNow(), null, 0, 0, 0, null);
        _inFlight = RunScanAsync();
        return _inFlight;
    }

    private async Task<ScanStatus> RunScanAsync()
    {
        // Entered on the caller's thread with the gate held: hop to the pool first so the gate is released before any work.
        await Task.Yield();
        ScanStatus result;
        try
        {
            result = await _collector.ScanAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A background scan must never fault unobserved. The cause is not echoed: it can carry paths.
            result = new ScanStatus(ScanState.Failed, _runningStatus?.StartedAt, _time.GetUtcNow(), 0, 0, 0, FailedMessage);
            TryPersist(result);
        }
        finally
        {
            lock (_gate)
            {
                _inFlight = null;
                _runningStatus = null;
            }
        }

        return result;
    }

    private void TryPersist(ScanStatus status)
    {
        try
        {
            _store.SaveScanStatus(status);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The store is the very thing that failed; the in-memory result still reaches the caller.
        }
    }
}
