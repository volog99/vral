using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>
/// Drives the two moments of the recovery lifecycle (TASK-032b): after <see cref="RecoveryOptions.HealthyAfter"/> of uptime the
/// start counts as healthy (crash counter reset, last known good configuration saved); on graceful shutdown the run marker is
/// removed. A crash skips the second, which is exactly what the next start detects.
/// </summary>
public sealed class RecoveryHostedService : IHostedService
{
    private readonly RecoveryController _controller;
    private readonly SqliteAssistantStore _store;
    private readonly RecoveryOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<RecoveryHostedService>? _logger;
    private ITimer? _timer;
    private volatile bool _stopped;

    public RecoveryHostedService(RecoveryController controller, SqliteAssistantStore store, RecoveryOptions options, TimeProvider clock, ILogger<RecoveryHostedService>? logger = null)
    {
        _controller = controller;
        _store = store;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = _clock.CreateTimer(_ => OnHealthy(), null, _options.HealthyAfter, Timeout.InfiniteTimeSpan);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stopped = true;
        _timer?.Dispose();
        _timer = null;
        _controller.MarkCleanShutdown();
        return Task.CompletedTask;
    }

    private void OnHealthy()
    {
        // A timer tick can race with shutdown: once stopped the controller must not be touched.
        if (_stopped)
        {
            return;
        }

        try
        {
            _controller.MarkHealthy(_store.LoadConfigJson());
        }
        catch (Exception ex)
        {
            // Timer callback: nothing may escape, not even from the logger (it may already be disposed while the host shuts down).
            // Type only, no message.
            try
            {
                _logger?.LogWarning("Recovery: healthy-run bookkeeping failed ({ExceptionType})", ex.GetType().Name);
            }
            catch
            {
                // Nothing left to report to.
            }
        }
    }
}
