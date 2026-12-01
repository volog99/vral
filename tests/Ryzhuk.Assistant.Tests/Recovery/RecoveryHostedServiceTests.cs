using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Recovery;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Tray;

namespace Ryzhuk.Assistant.Tests.Recovery;

/// <summary>The healthy-run timer callback must never throw (it runs on a thread-pool thread, an escape kills the process), even when the logger is already disposed during host shutdown.</summary>
public sealed class RecoveryHostedServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-recovery-svc-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            TestDirectories.DeleteRecursive(_root);
        }
    }

    private AssistantDataPaths Paths() => new(_root, missionsRootOverride: Path.Combine(_root, "missions"));

    private RecoveryController NewController(AssistantDataPaths paths) =>
        new(paths, new RecoveryOptions(), new HealthTestSupport.MutableClock(Now), new AuditLedger(paths));

    [Fact]
    public async Task Healthy_callback_does_not_throw_when_bookkeeping_fails_and_the_logger_is_disposed()
    {
        var paths = Paths();
        var controller = NewController(paths);
        controller.BeginStartup();
        var store = new SqliteAssistantStore(paths);
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE config;";
            drop.ExecuteNonQuery();
        }

        var clock = new ManualTimeProvider();
        var service = new RecoveryHostedService(controller, store, new RecoveryOptions(), clock, new DisposedLogger());
        await service.StartAsync(CancellationToken.None);

        var thrown = Record.Exception(() => clock.Fire());

        Assert.Null(thrown);
    }

    [Fact]
    public async Task Healthy_callback_after_stop_does_nothing()
    {
        var paths = Paths();
        var controller = NewController(paths);
        NewController(paths).BeginStartup();
        controller.BeginStartup();
        Assert.Equal(1, controller.ConsecutiveUncleanStarts);
        var store = new SqliteAssistantStore(paths);
        var clock = new ManualTimeProvider();
        var service = new RecoveryHostedService(controller, store, new RecoveryOptions(), clock);
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(1, controller.ConsecutiveUncleanStarts);

        clock.Fire();

        // MarkHealthy would have reset the counter (and written the last known good file); MarkCleanShutdown only resets the file.
        Assert.Equal(1, controller.ConsecutiveUncleanStarts);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private TimerCallback? _callback;
        private object? _state;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _callback = callback;
            _state = state;
            return new NoopTimer();
        }

        public void Fire() => _callback!(_state);

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class DisposedLogger : ILogger<RecoveryHostedService>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new ObjectDisposedException("EventLogInternal");
    }
}
