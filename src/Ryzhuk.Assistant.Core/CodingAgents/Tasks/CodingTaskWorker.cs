using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Hosts the coding-task lifecycle: reconciles what a restart left behind, runs approved tasks ONE at a time from the bounded
/// queue, sweeps expired approvals, and settles queued tasks the moment the emergency stop engages. Running tasks are
/// cancelled by <see cref="CodingTaskCancellationRegistry"/> (it subscribes to the same stop signal), so this worker never
/// cancels a running task itself.
/// </summary>
public sealed class CodingTaskWorker : BackgroundService
{
    private static readonly TimeSpan MinGateWaitInterval = TimeSpan.FromMilliseconds(10);

    private readonly CodingTaskRunner _runner;
    private readonly CodingTaskService _service;
    private readonly CodingTaskQueue _queue;
    private readonly CapabilityEmergencyStop _stop;
    private readonly ICodingTaskGate _gate;
    private readonly CodingTaskNotifier _notifier;
    private readonly CodingTaskRuntimeOptions _options;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    // Replaced on every start: StopAsync completes it, and a restarted worker must not reuse a dead channel.
    private volatile Channel<bool> _engaged = NewEngagedChannel();

    public CodingTaskWorker(
        CodingTaskRunner runner,
        CodingTaskService service,
        CodingTaskQueue queue,
        CapabilityEmergencyStop stop,
        ICodingTaskGate gate,
        CodingTaskNotifier notifier,
        CodingTaskRuntimeOptions options,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(options);
        // A zero or tiny interval would turn the pause wait into a busy loop over the gate and the SQLite store.
        ArgumentOutOfRangeException.ThrowIfLessThan(options.GateWaitInterval, MinGateWaitInterval, nameof(options));
        _runner = runner;
        _service = service;
        _queue = queue;
        _stop = stop;
        _gate = gate;
        _notifier = notifier;
        _options = options;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Runs one task, never two at once. A duplicate registration (a programming error) propagates.</summary>
    public async Task ProcessAsync(string taskId, CancellationToken cancellationToken)
    {
        await _oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _runner.RunAsync(taskId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>
    /// Reconciles what the previous run left behind and subscribes to the emergency stop BEFORE the host considers this service
    /// started. Since .NET 10 <see cref="BackgroundService.StartAsync"/> returns before the synchronous head of
    /// <see cref="ExecuteAsync"/> has run, so a reconcile placed there races with a task approved right after the host start and
    /// wrongly fails it as <c>host_restarted</c>, and a stop engaged in that window would go unobserved. The reconcile is
    /// deliberately synchronous and runs before Kestrel binds. A reconcile failure is audited and the worker still starts, as it
    /// always did; an <see cref="OperationCanceledException"/> propagates and fails the host start (fail closed).
    /// </summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _service.ReconcileOnStartup();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifier.Audit("finish", "error", "-", "reconcile_failed", new { exception = ex.GetType().Name });
        }

        // A fresh channel before subscribing: the previous run's one was completed by its stop.
        _engaged = NewEngagedChannel();

        // Unsubscribe first: a second start must never double-subscribe the handler.
        _stop.Changed -= OnStopChanged;
        _stop.Changed += OnStopChanged;
        try
        {
            if (_stop.IsActive)
            {
                _engaged.Writer.TryWrite(true);
            }

            return base.StartAsync(cancellationToken);
        }
        catch
        {
            _stop.Changed -= OnStopChanged;
            throw;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Idempotent with the unsubscribe in ExecuteAsync: also covers a start that never reached ExecuteAsync.
            _stop.Changed -= OnStopChanged;
            _engaged.Writer.TryComplete();
        }
    }

    // The engage signal is handled off the event thread: settling tasks touches SQLite and the ledger.
    private void OnStopChanged(bool active)
    {
        if (active)
        {
            _engaged.Writer.TryWrite(true);
        }
    }

    private static Channel<bool> NewEngagedChannel() =>
        Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var engaged = _engaged;
        var engageLoop = Task.Run(() => CancelQueuedOnEngageAsync(engaged.Reader, stoppingToken), CancellationToken.None);
        var sweepLoop = Task.Run(() => SweepExpiredAsync(stoppingToken), CancellationToken.None);
        try
        {
            await foreach (var taskId in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await WaitWhileAssistantPausedAsync(taskId, stoppingToken).ConfigureAwait(false);
                    await ProcessAsync(taskId, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // One broken task must not stop the queue. The task itself was settled by the runner where it could be.
                    _notifier.Audit("finish", "error", taskId, "worker_failed", new { exception = ex.GetType().Name });
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
        finally
        {
            _stop.Changed -= OnStopChanged;
            engaged.Writer.TryComplete();
            await Task.WhenAll(engageLoop, sweepLoop).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Holds an approved task back while the assistant is PAUSED: the runner would cancel it at its first gate check, but a pause
    /// is reversible and must not cost the owner a task that was merely waiting. The task stays Queued and the loop ends when the
    /// gate opens, the task is settled by someone else (an owner cancel, an expiry) or the host stops. Nothing else is waited
    /// for: an emergency stop, a stop (offline) or an error closes the gate with another reason, the runner settles the task
    /// right away, and a later start can never launch a task the owner approved before the stop.
    /// </summary>
    private async Task WaitWhileAssistantPausedAsync(string taskId, CancellationToken stoppingToken)
    {
        while (string.Equals(_gate.ClosedReason(), CodingTaskErrors.AssistantPaused, StringComparison.Ordinal)
            && _service.IsQueued(taskId))
        {
            await Task.Delay(_options.GateWaitInterval, _time, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task CancelQueuedOnEngageAsync(ChannelReader<bool> engaged, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var _ in engaged.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                if (_stop.IsActive)
                {
                    _service.CancelQueued(CodingTaskErrors.EmergencyStopActive);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    private async Task SweepExpiredAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.ExpirySweepInterval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    _service.ExpireDue(_time.GetUtcNow());
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _notifier.Audit("finish", "error", "-", "expiry_sweep_failed", new { exception = ex.GetType().Name });
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }
}
