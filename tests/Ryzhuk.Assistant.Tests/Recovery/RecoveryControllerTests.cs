using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Recovery;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Tray;

namespace Ryzhuk.Assistant.Tests.Recovery;

/// <summary>TASK-032b: the pure startup decision, the option resolution and the on-disk lifecycle of the recovery controller (temp dirs only, no host).</summary>
public sealed class RecoveryControllerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-recovery-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            TestDirectories.DeleteRecursive(_root);
        }
    }

    private AssistantDataPaths Paths() => new(_root, missionsRootOverride: Path.Combine(_root, "missions"));

    private RecoveryController NewController(RecoveryOptions? options = null, TimeProvider? clock = null)
    {
        var paths = Paths();
        return new RecoveryController(paths, options ?? new RecoveryOptions(), clock ?? new HealthTestSupport.MutableClock(Now), new AuditLedger(paths));
    }

    private static string ValidConfigJson(AutonomyMode mode = AutonomyMode.Manual, string presence = "focus") =>
        System.Text.Json.JsonSerializer.Serialize(
            new ConfigDto { AutonomyMode = mode, Permissions = PermissionCatalog.Defaults, PresenceMode = presence },
            RyzhukJson.Options);

    // ---- pure decision --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, 0, false, 0)]
    [InlineData(false, 1, false, 0)]
    [InlineData(false, 2, false, 1)]
    [InlineData(false, 5, false, 1)]
    [InlineData(true, 0, false, 1)]
    [InlineData(false, 0, true, 1)]
    [InlineData(true, 3, true, 3)]
    public void Decide_returns_one_reason_per_trigger(bool forced, int unclean, bool invalid, int expectedCount)
    {
        var reasons = RecoveryPolicy.Decide(forced, unclean, crashThreshold: 2, invalid);

        Assert.Equal(expectedCount, reasons.Count);
        Assert.Equal(forced, reasons.Contains(RecoveryReason.ForcedByOwner));
        Assert.Equal(unclean >= 2, reasons.Contains(RecoveryReason.RepeatedCrash));
        Assert.Equal(invalid, reasons.Contains(RecoveryReason.InvalidConfig));
    }

    [Fact]
    public void Crash_threshold_is_configurable()
    {
        Assert.Empty(RecoveryPolicy.Decide(false, 2, crashThreshold: 3, false));
        Assert.Equal([RecoveryReason.RepeatedCrash], RecoveryPolicy.Decide(false, 3, crashThreshold: 3, false));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData(" TRUE ", true)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData("yes", false)]
    [InlineData(null, false)]
    public void Environment_variable_forces_safe_mode_only_for_one_or_true(string? value, bool expected)
    {
        var options = RecoveryOptions.Resolve([], name => name == RecoveryOptions.SafeModeEnvironmentVariable ? value : null);

        Assert.Equal(expected, options.ForceSafeMode);
    }

    [Fact]
    public void Safe_mode_switch_among_the_arguments_forces_safe_mode()
    {
        Assert.True(RecoveryOptions.Resolve(["serve", "--safe-mode"], _ => null).ForceSafeMode);
        Assert.True(RecoveryOptions.Resolve(["--SAFE-MODE"], _ => null).ForceSafeMode);
        Assert.False(RecoveryOptions.Resolve(["serve"], _ => null).ForceSafeMode);
    }

    // ---- run marker / counter -------------------------------------------------------------------------------------

    [Fact]
    public void Marker_left_by_two_previous_unclean_runs_yields_RepeatedCrash()
    {
        // Run 1 and run 2 start and "crash" (no MarkCleanShutdown); run 3 is the one that must see two unclean predecessors.
        NewController().BeginStartup();
        var second = NewController();
        second.BeginStartup();
        Assert.Equal(1, second.ConsecutiveUncleanStarts);
        Assert.Empty(second.ResolveConfig(null).Reasons);

        var third = NewController();
        third.BeginStartup();

        Assert.Equal(2, third.ConsecutiveUncleanStarts);
        Assert.Equal([RecoveryReason.RepeatedCrash], third.ResolveConfig(null).Reasons);
    }

    [Fact]
    public void First_start_has_no_marker_and_no_reason_and_writes_its_own_marker()
    {
        var controller = NewController();

        controller.BeginStartup();

        Assert.Equal(0, controller.ConsecutiveUncleanStarts);
        Assert.Empty(controller.ResolveConfig(null).Reasons);
        Assert.True(File.Exists(Paths().RunMarkerPath));
        var marker = File.ReadAllText(Paths().RunMarkerPath);
        Assert.Contains("\"pid\":" + Environment.ProcessId, marker, StringComparison.Ordinal);
        Assert.Contains("started_utc", marker, StringComparison.Ordinal);
        Assert.Contains("version", marker, StringComparison.Ordinal);
    }

    [Fact]
    public void Clean_shutdown_removes_the_marker_and_resets_the_counter_so_the_next_start_is_normal()
    {
        NewController().BeginStartup();
        var crashed = NewController();
        crashed.BeginStartup();
        Assert.Equal(1, crashed.ConsecutiveUncleanStarts);

        crashed.MarkCleanShutdown();

        Assert.False(File.Exists(Paths().RunMarkerPath));
        var next = NewController();
        next.BeginStartup();
        Assert.Equal(0, next.ConsecutiveUncleanStarts);
        Assert.Empty(next.ResolveConfig(null).Reasons);
    }

    [Fact]
    public void Unreadable_counter_file_counts_as_zero_and_never_blocks_the_start()
    {
        NewController().BeginStartup();
        File.WriteAllText(Paths().RecoveryStatePath, "{ not json");

        var controller = NewController();
        controller.BeginStartup();

        Assert.Equal(1, controller.ConsecutiveUncleanStarts);
    }

    [Fact]
    public void Healthy_run_resets_the_counter_without_a_clean_shutdown()
    {
        NewController().BeginStartup();
        NewController().BeginStartup();
        var third = NewController();
        third.BeginStartup();
        Assert.Equal(2, third.ConsecutiveUncleanStarts);

        third.MarkHealthy(null);

        var fourth = NewController();
        fourth.BeginStartup();
        Assert.Equal(1, fourth.ConsecutiveUncleanStarts);
    }

    // ---- last known good / invalid configuration ------------------------------------------------------------------

    [Fact]
    public void Healthy_run_saves_a_valid_stored_config_as_last_known_good_and_never_an_invalid_one()
    {
        var controller = NewController();
        controller.BeginStartup();
        var good = ValidConfigJson();

        controller.MarkHealthy("{ broken");
        Assert.False(File.Exists(Paths().LastKnownGoodConfigPath));

        controller.MarkHealthy(good);
        Assert.Equal(good, File.ReadAllText(Paths().LastKnownGoodConfigPath));

        controller.MarkHealthy("{ broken");
        Assert.Equal(good, File.ReadAllText(Paths().LastKnownGoodConfigPath));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp-*"));
    }

    [Fact]
    public void Invalid_stored_config_is_preserved_and_replaced_by_the_last_known_good()
    {
        var controller = NewController();
        controller.BeginStartup();
        var good = ValidConfigJson(AutonomyMode.Manual, "silent");
        controller.MarkHealthy(good);
        const string corrupt = "{ \"autonomy_mode\": \"supervised\", \"permissions\": ";

        var resolution = controller.ResolveConfig(corrupt);

        Assert.Equal([RecoveryReason.InvalidConfig], resolution.Reasons);
        Assert.True(resolution.ReplaceStored);
        Assert.Equal(good, resolution.ReplacementJson);
        var preserved = Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));
        Assert.Equal(corrupt, File.ReadAllText(preserved));
        Assert.Equal(good, File.ReadAllText(Paths().LastKnownGoodConfigPath));
    }

    [Fact]
    public void Invalid_stored_config_without_a_usable_last_known_good_falls_back_to_defaults()
    {
        var controller = NewController();
        controller.BeginStartup();
        File.WriteAllText(Paths().LastKnownGoodConfigPath, "also broken");

        var resolution = controller.ResolveConfig("[]");

        Assert.Equal([RecoveryReason.InvalidConfig], resolution.Reasons);
        Assert.True(resolution.ReplaceStored);
        Assert.Null(resolution.ReplacementJson);
        Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));
    }

    [Fact]
    public void A_crash_loop_on_the_same_invalid_config_keeps_one_preserved_copy_and_a_different_one_gets_its_own()
    {
        var controller = NewController();
        controller.BeginStartup();

        controller.ResolveConfig("{ one");
        controller.ResolveConfig("{ one");
        Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));

        controller.ResolveConfig("{ two");
        Assert.Equal(2, Directory.GetFiles(_root, "config.invalid-*.json").Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"autonomy_mode\":\"no_such_mode\",\"permissions\":{}}")]
    [InlineData("{\"autonomy_mode\":\"supervised\"}")]
    [InlineData("{\"autonomy_mode\":\"supervised\",\"permissions\":{\"write_files\":{\"state\":\"maybe\"}}}")]
    public void Structurally_invalid_configs_fail_validation(string json)
    {
        Assert.False(RecoveryConfigValidator.IsValid(json));
    }

    [Fact]
    public void A_stored_config_with_a_bad_presence_mode_is_still_valid_because_presence_fails_closed_on_load()
    {
        Assert.True(RecoveryConfigValidator.IsValid(ValidConfigJson(presence: "no_such_presence")));
        Assert.False(RecoveryConfigValidator.IsValid(null));
    }

    [Fact]
    public void A_missing_stored_config_is_not_a_recovery_reason()
    {
        var controller = NewController();
        controller.BeginStartup();

        var resolution = controller.ResolveConfig(null);

        Assert.Empty(resolution.Reasons);
        Assert.False(resolution.ReplaceStored);
        Assert.Empty(Directory.GetFiles(_root, "config.invalid-*.json"));
    }

    // ---- audit / owner exit ---------------------------------------------------------------------------------------

    [Fact]
    public void Entering_safe_mode_writes_the_audit_event_with_reasons_only()
    {
        var controller = NewController(new RecoveryOptions { ForceSafeMode = true });
        controller.BeginStartup();
        var reasons = controller.ResolveConfig(null).Reasons;

        controller.EnterSafeMode(reasons);

        var audit = TestDirectories.ReadSharedText(Paths().AuditLogPath);
        Assert.Contains("recovery.safe_mode_entered", audit, StringComparison.Ordinal);
        Assert.Contains("forced_by_owner", audit, StringComparison.Ordinal);
        Assert.Equal(["forced_by_owner"], controller.ActiveReasonLabels);
    }

    [Fact]
    public void Owner_exit_clears_the_active_reasons_and_resets_the_counter()
    {
        NewController().BeginStartup();
        NewController().BeginStartup();
        var controller = NewController();
        controller.BeginStartup();
        controller.EnterSafeMode(controller.ResolveConfig(null).Reasons);
        Assert.NotEmpty(controller.ActiveReasons);

        controller.OwnerExitedSafeMode();

        Assert.Empty(controller.ActiveReasons);
        Assert.Equal(0, controller.ConsecutiveUncleanStarts);
        Assert.Contains("recovery.safe_mode_exited", TestDirectories.ReadSharedText(Paths().AuditLogPath), StringComparison.Ordinal);
        var next = NewController();
        next.BeginStartup();
        Assert.Equal(1, next.ConsecutiveUncleanStarts);
    }

    // ---- healthy-run timer (hosted service, fake clock, no sleeps) ------------------------------------------------

    [Fact]
    public async Task Healthy_run_timer_writes_the_last_known_good_and_resets_the_counter()
    {
        NewController().BeginStartup();
        NewController().BeginStartup();
        var controller = NewController();
        controller.BeginStartup();
        Assert.Equal(2, controller.ConsecutiveUncleanStarts);
        var paths = Paths();
        var store = new SqliteAssistantStore(paths);
        var good = ValidConfigJson();
        store.SaveConfigJson(good);
        var clock = new ImmediateTimeProvider();
        var options = new RecoveryOptions { HealthyAfter = TimeSpan.FromMinutes(7) };
        var service = new RecoveryHostedService(controller, store, options, clock);

        await service.StartAsync(CancellationToken.None);

        Assert.Equal([TimeSpan.FromMinutes(7)], clock.Delays);
        Assert.Equal(good, File.ReadAllText(paths.LastKnownGoodConfigPath));
        Assert.Equal(0, controller.ConsecutiveUncleanStarts);
        var next = NewController();
        next.BeginStartup();
        Assert.Equal(1, next.ConsecutiveUncleanStarts);
    }

    [Fact]
    public async Task Default_healthy_window_is_five_minutes_and_graceful_stop_removes_the_marker()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), new RecoveryOptions().HealthyAfter);
        var controller = NewController();
        controller.BeginStartup();
        var store = new SqliteAssistantStore(Paths());
        var service = new RecoveryHostedService(controller, store, new RecoveryOptions(), new HealthTestSupport.MutableClock(Now));
        await service.StartAsync(CancellationToken.None);
        Assert.True(File.Exists(Paths().RunMarkerPath));

        await service.StopAsync(CancellationToken.None);

        Assert.False(File.Exists(Paths().RunMarkerPath));
    }

    [Fact]
    public void A_failing_logger_does_not_stop_the_marker_removal_when_the_counter_cannot_be_reset()
    {
        // The counter file is blocked (a directory sits on its path): resetting it fails and is logged, the logger throws,
        // and the marker must still be removed.
        Directory.CreateDirectory(_root);
        var paths = Paths();
        File.WriteAllText(paths.RunMarkerPath, "{\"pid\":1}");
        Directory.CreateDirectory(paths.RecoveryStatePath);
        var controller = new RecoveryController(paths, new RecoveryOptions(), new HealthTestSupport.MutableClock(Now), new AuditLedger(paths), new ThrowingLogger());

        controller.MarkCleanShutdown();

        Assert.False(File.Exists(paths.RunMarkerPath));
    }

    [Fact]
    public void A_failing_logger_does_not_stop_the_counter_reset_when_the_marker_cannot_be_removed()
    {
        // The marker path is blocked (a non-empty directory): removing it fails and is logged, the logger throws, and the
        // counter must already be reset to zero.
        Directory.CreateDirectory(_root);
        var paths = Paths();
        File.WriteAllText(paths.RecoveryStatePath, "{\"consecutive_unclean_starts\":3}");
        Directory.CreateDirectory(paths.RunMarkerPath);
        File.WriteAllText(Path.Combine(paths.RunMarkerPath, "keep"), "x");
        var controller = new RecoveryController(paths, new RecoveryOptions(), new HealthTestSupport.MutableClock(Now), new AuditLedger(paths), new ThrowingLogger());

        controller.MarkCleanShutdown();

        Assert.Contains("\"consecutive_unclean_starts\":0", File.ReadAllText(paths.RecoveryStatePath), StringComparison.Ordinal);
    }

    // ---- invalid-copy preservation failure ------------------------------------------------------------------------

    private string BlockedCopyPath() =>
        Path.Combine(_root, $"{AssistantDataPaths.InvalidConfigFilePrefix}{Now.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}.json");

    [Fact]
    public void A_failed_preservation_of_the_invalid_copy_is_recorded()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(BlockedCopyPath());
        var controller = NewController();
        controller.BeginStartup();

        var resolution = controller.ResolveConfig("not json");

        Assert.True(resolution.ReplaceStored);
        Assert.True(controller.InvalidConfigCopyFailed);
    }

    [Fact]
    public void A_preserved_invalid_copy_is_not_reported_as_failed()
    {
        var controller = NewController();
        controller.BeginStartup();

        controller.ResolveConfig("not json");

        Assert.False(controller.InvalidConfigCopyFailed);
        Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));
    }

    private sealed class ThrowingLogger : Microsoft.Extensions.Logging.ILogger<RecoveryController>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new AggregateException(new ObjectDisposedException("EventLogInternal"));
    }
}
