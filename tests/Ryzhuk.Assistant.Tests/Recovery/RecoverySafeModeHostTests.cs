using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Recovery;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Recovery;

/// <summary>
/// TASK-032b acceptance on a real host (temp data dir, ephemeral port). "Crash" states are seeded as files, because a graceful
/// dispose would remove the run marker. The owner's stored configuration must never be rewritten by recovery.
/// </summary>
[Trait("Category", "Slow")]
public sealed class RecoverySafeModeHostTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-recovery-host-" + Guid.NewGuid().ToString("n"));
    private readonly List<WebApplication> _apps = [];

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }

        if (Directory.Exists(_root))
        {
            TestDirectories.DeleteRecursive(_root);
        }
    }

    private async Task<WebApplication> StartAsync(params string[] args)
    {
        var app = AssistantApiHost.Build(args, dataRootOverride: _root, portOverride: 0);
        _apps.Add(app);
        await app.StartAsync();
        return app;
    }

    private static async Task StopAsync(WebApplication app) => await app.StopAsync();

    private string MarkerPath => Path.Combine(_root, AssistantDataPaths.RunMarkerFileName);

    /// <summary>A previous run that never shut down: the marker is there, and the counter says how many unclean starts came before it.</summary>
    private void SeedCrashedRuns(int alreadyCounted)
    {
        File.WriteAllText(MarkerPath, "{\"pid\":1}");
        File.WriteAllText(Path.Combine(_root, AssistantDataPaths.RecoveryStateFileName), $"{{\"consecutive_unclean_starts\":{alreadyCounted}}}");
    }

    private void SeedStoredConfig(string json)
    {
        var store = new SqliteAssistantStore(new AssistantDataPaths(_root, missionsRootOverride: Path.Combine(_root, "missions")));
        store.SaveConfigJson(json);
    }

    private static string ConfigJson(AutonomyMode mode, string presence = "work") =>
        JsonSerializer.Serialize(new ConfigDto { AutonomyMode = mode, Permissions = PermissionCatalog.Defaults, PresenceMode = presence }, RyzhukJson.Options);

    private static AssistantService Service(WebApplication app) => app.Services.GetRequiredService<AssistantService>();

    private static ActionOrigin Owner => ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);

    private string AuditText() => TestDirectories.ReadSharedText(Path.Combine(_root, "audit", "audit.jsonl"));

    // ---- acceptance 1 -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Marker_from_two_previous_unclean_runs_starts_in_SafeMode_audits_it_and_denies_a_G2_action()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Supervised));
        SeedCrashedRuns(alreadyCounted: 1);

        var app = await StartAsync();

        var status = Service(app).GetStatus();
        Assert.Equal(AutonomyMode.SafeMode, status.AutonomyMode);
        Assert.Equal(["repeated_crash"], status.SafeModeReason);
        Assert.Contains("recovery.safe_mode_entered", AuditText(), StringComparison.Ordinal);
        Assert.Contains("repeated_crash", AuditText(), StringComparison.Ordinal);
        var decision = Service(app).EvaluateForGate(Owner, "write_files", RiskClass.G2ReversibleExperiment, inScope: true);
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        var read = Service(app).EvaluateForGate(Owner, "read_files", RiskClass.G0Observation, inScope: true);
        Assert.Equal(PolicyOutcome.Allow, read.Decision);
    }

    [Fact]
    public async Task One_previous_unclean_run_is_not_enough()
    {
        SeedCrashedRuns(alreadyCounted: 0);

        var app = await StartAsync();

        Assert.Equal(AutonomyMode.Supervised, Service(app).GetStatus().AutonomyMode);
        Assert.Null(Service(app).GetStatus().SafeModeReason);
    }

    // ---- acceptance 2 -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Graceful_shutdown_removes_the_marker_and_the_next_start_is_normal()
    {
        SeedCrashedRuns(alreadyCounted: 1);
        var crashed = await StartAsync();
        Assert.Equal(AutonomyMode.SafeMode, Service(crashed).GetStatus().AutonomyMode);
        Assert.True(File.Exists(MarkerPath));

        await StopAsync(crashed);

        Assert.False(File.Exists(MarkerPath));
        var next = await StartAsync();
        Assert.NotEqual(AutonomyMode.SafeMode, Service(next).GetStatus().AutonomyMode);
        Assert.Null(Service(next).GetStatus().SafeModeReason);
    }

    // ---- acceptance 3 / 4 ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Corrupt_config_with_a_valid_last_known_good_uses_it_in_SafeMode_and_preserves_the_invalid_file()
    {
        const string corrupt = "{ \"autonomy_mode\": \"supervised\", \"permiss";
        SeedStoredConfig(corrupt);
        File.WriteAllText(Path.Combine(_root, AssistantDataPaths.LastKnownGoodConfigFileName), ConfigJson(AutonomyMode.Manual, "silent"));

        var app = await StartAsync();

        var service = Service(app);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Equal(["invalid_config"], service.GetStatus().SafeModeReason);
        Assert.Equal("silent", service.GetStoredConfig().PresenceMode);
        var preserved = Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));
        Assert.Equal(corrupt, File.ReadAllText(preserved));
        // The stored row is not rewritten by the recovery itself.
        Assert.Equal(corrupt, app.Services.GetRequiredService<SqliteAssistantStore>().LoadConfigJson());
    }

    [Fact]
    public async Task Corrupt_config_without_a_last_known_good_starts_with_safe_defaults_in_SafeMode()
    {
        SeedStoredConfig("not json at all");

        var app = await StartAsync();

        var service = Service(app);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Equal(["invalid_config"], service.GetStatus().SafeModeReason);
        Assert.Equal(PermissionCatalog.Defaults.Count, service.GetConfig().Permissions.Count);
        Assert.Single(Directory.GetFiles(_root, "config.invalid-*.json"));
    }

    [Fact]
    public async Task Stored_config_that_fails_validation_is_treated_like_a_corrupt_one()
    {
        SeedStoredConfig("{\"autonomy_mode\":\"supervised\"}");

        var app = await StartAsync();

        Assert.Equal(["invalid_config"], Service(app).GetStatus().SafeModeReason);
    }

    // ---- acceptance 5 -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Safe_mode_switch_forces_SafeMode_and_the_stored_mode_survives_a_config_change_and_a_restart()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Manual));

        var forced = await StartAsync("--safe-mode");
        var service = Service(forced);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Equal(["forced_by_owner"], service.GetStatus().SafeModeReason);

        // An ordinary owner change (not of the autonomy mode) must keep the stored mode untouched.
        var patch = service.PatchConfig(new ConfigPatch { PresenceMode = "focus" }, Owner, "c1");
        Assert.Equal(PolicyOutcome.Allow, patch.Decision!.Decision);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Contains("\"manual\"", forced.Services.GetRequiredService<SqliteAssistantStore>().LoadConfigJson(), StringComparison.Ordinal);
        await StopAsync(forced);

        var normal = await StartAsync();
        Assert.Equal(AutonomyMode.Manual, Service(normal).GetStatus().AutonomyMode);
        Assert.Equal("focus", Service(normal).GetStoredConfig().PresenceMode);
        Assert.Null(Service(normal).GetStatus().SafeModeReason);
    }

    [Fact]
    public async Task Forced_safe_mode_is_visible_in_GET_status_and_the_health_check()
    {
        var app = await StartAsync("--safe-mode");
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        using var status = JsonDocument.Parse(await client.GetStringAsync("/v1/assistant/status"));
        Assert.Equal("safe_mode", status.RootElement.GetProperty("autonomy_mode").GetString());
        Assert.Equal("forced_by_owner", status.RootElement.GetProperty("safe_mode_reason")[0].GetString());

        var report = await app.Services.GetRequiredService<IHealthDoctor>().RunAsync();
        var check = report.Checks.Single(c => c.Id == "recovery");
        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.Contains("richiesta dal proprietario", check.DetailIt, StringComparison.Ordinal);
    }

    // ---- acceptance 6 -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Owner_mode_change_exits_SafeMode_and_resets_the_crash_counter()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Supervised));
        SeedCrashedRuns(alreadyCounted: 1);
        var app = await StartAsync();
        var service = Service(app);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);

        var result = service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Supervised }, Owner, "c2");

        Assert.Equal(PolicyOutcome.Allow, result.Decision!.Decision);
        Assert.Equal(AutonomyMode.Supervised, service.GetStatus().AutonomyMode);
        Assert.Null(service.GetStatus().SafeModeReason);
        Assert.Contains("recovery.safe_mode_exited", AuditText(), StringComparison.Ordinal);
        Assert.Contains("\"consecutive_unclean_starts\":0", File.ReadAllText(Path.Combine(_root, AssistantDataPaths.RecoveryStateFileName)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ActionOriginType.SelfInitiative, PolicyOutcome.RequireApproval)]
    [InlineData(ActionOriginType.UntrustedContent, PolicyOutcome.Deny)]
    public async Task A_non_owner_origin_cannot_leave_SafeMode(ActionOriginType originType, PolicyOutcome expected)
    {
        var app = await StartAsync("--safe-mode");
        var service = Service(app);
        var origin = new ActionOrigin { Type = originType, SourceRef = "test" };

        var result = service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Mission }, origin, "c3");

        Assert.Equal(expected, result.Decision!.Decision);
        Assert.Null(result.UpdatedConfig);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Equal(["forced_by_owner"], service.GetStatus().SafeModeReason);
    }

    // ---- review fixes (security review of 032b) -----------------------------------------------------------------------

    private void SeedRuntimeState(AssistantState state, AutonomyMode mode, AutonomyMode? preEmergency)
    {
        var store = new SqliteAssistantStore(new AssistantDataPaths(_root, missionsRootOverride: Path.Combine(_root, "missions")));
        store.SaveRuntimeState(state, mode, preEmergency);
    }

    [Fact]
    public async Task A_persisted_emergency_stop_survives_an_invalid_config_row_with_a_last_known_good()
    {
        SeedStoredConfig("not json at all");
        File.WriteAllText(Path.Combine(_root, AssistantDataPaths.LastKnownGoodConfigFileName), ConfigJson(AutonomyMode.Supervised));
        SeedRuntimeState(AssistantState.Offline, AutonomyMode.EmergencyStop, AutonomyMode.Manual);

        var app = await StartAsync();

        var service = Service(app);
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetStatus().AutonomyMode);
        Assert.Null(service.GetStatus().SafeModeReason);
        // The emergency stop is still there for the next start (not overwritten) and /resume restores the mode saved before it.
        Assert.Equal(AutonomyMode.EmergencyStop, app.Services.GetRequiredService<SqliteAssistantStore>().LoadRuntimeState()!.Value.Mode);
        service.Resume(Owner, "c-resume");
        Assert.Equal(AutonomyMode.Manual, service.GetStatus().AutonomyMode);
    }

    [Fact]
    public async Task The_snapshot_config_never_carries_the_temporary_safe_mode()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Manual));

        var app = await StartAsync("--safe-mode");

        Assert.Equal(AutonomyMode.SafeMode, Service(app).GetStatus().AutonomyMode);
        Assert.Equal(AutonomyMode.Manual, Service(app).GetStoredConfig().AutonomyMode);
    }

    [Fact]
    public async Task Emergency_stop_during_recovery_safe_mode_resumes_to_the_stored_mode_not_to_safe_mode()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Manual));
        var app = await StartAsync("--safe-mode");
        var service = Service(app);

        var stop = service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }, Owner, "c-stop");
        Assert.Equal(PolicyOutcome.Allow, stop.Decision!.Decision);
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetStatus().AutonomyMode);
        Assert.Equal(AutonomyMode.Manual, app.Services.GetRequiredService<SqliteAssistantStore>().LoadRuntimeState()!.Value.PreEmergencyMode);

        service.Resume(Owner, "c-resume");

        Assert.Equal(AutonomyMode.Manual, service.GetStatus().AutonomyMode);
    }

    [Fact]
    public async Task The_runtime_state_keeps_the_stored_mode_while_recovery_safe_mode_is_in_force()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.Manual));
        var app = await StartAsync("--safe-mode");
        var service = Service(app);

        var start = service.Start(Owner, "c-start");

        Assert.Equal(PolicyOutcome.Allow, start.Decision!.Decision);
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        var persisted = app.Services.GetRequiredService<SqliteAssistantStore>().LoadRuntimeState()!.Value;
        Assert.Equal(AssistantState.Online, persisted.State);
        Assert.Equal(AutonomyMode.Manual, persisted.Mode);
    }

    private sealed class FixedUtcProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task A_failed_copy_of_the_invalid_config_refuses_every_commit_over_the_row_and_the_doctor_warns()
    {
        var now = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        const string corrupt = "{ \"autonomy_mode\": \"supervised\", \"permiss";
        SeedStoredConfig(corrupt);
        // The copy's target name is deterministic with the fixed clock: a directory sits on it, so writing the copy fails.
        Directory.CreateDirectory(Path.Combine(_root, "config.invalid-20261015T120000Z.json"));
        var app = AssistantApiHost.Build([], dataRootOverride: _root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(new FixedUtcProvider(now)));
        _apps.Add(app);
        await app.StartAsync();
        var service = Service(app);
        Assert.Equal(["invalid_config"], service.GetStatus().SafeModeReason);

        // A later ordinary change would overwrite the only copy of the invalid row: it is refused and the row stays as it was.
        Assert.Throws<InvalidConfigNotPreservedException>(() => service.PatchConfig(new ConfigPatch { PresenceMode = "focus" }, Owner, "c-copy"));
        Assert.Equal(corrupt, app.Services.GetRequiredService<SqliteAssistantStore>().LoadConfigJson());

        var check = (await app.Services.GetRequiredService<IHealthDoctor>().RunAsync()).Checks.Single(c => c.Id == "recovery");
        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.Contains("copia della configurazione non valida non riuscita", check.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_emergency_stop_still_applies_when_the_copy_of_the_invalid_config_failed_and_leaves_the_row_alone()
    {
        var now = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        const string corrupt = "not json at all";
        SeedStoredConfig(corrupt);
        Directory.CreateDirectory(Path.Combine(_root, "config.invalid-20261015T120000Z.json"));
        var app = AssistantApiHost.Build([], dataRootOverride: _root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(new FixedUtcProvider(now)));
        _apps.Add(app);
        await app.StartAsync();
        var service = Service(app);

        service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }, Owner, "c-stop");

        Assert.Equal(AutonomyMode.EmergencyStop, service.GetStatus().AutonomyMode);
        var store = app.Services.GetRequiredService<SqliteAssistantStore>();
        Assert.Equal(corrupt, store.LoadConfigJson());
        Assert.Equal(AutonomyMode.EmergencyStop, store.LoadRuntimeState()!.Value.Mode);
    }

    [Fact]
    public async Task Resume_leaves_an_emergency_stop_when_the_copy_of_the_invalid_config_failed_and_leaves_the_row_alone()
    {
        var now = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        const string corrupt = "not json at all";
        SeedStoredConfig(corrupt);
        Directory.CreateDirectory(Path.Combine(_root, "config.invalid-20261015T120000Z.json"));
        var app = AssistantApiHost.Build([], dataRootOverride: _root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(new FixedUtcProvider(now)));
        _apps.Add(app);
        await app.StartAsync();
        var service = Service(app);
        var store = app.Services.GetRequiredService<SqliteAssistantStore>();
        service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }, Owner, "c-stop");
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetStatus().AutonomyMode);
        var preEmergency = store.LoadRuntimeState()!.Value.PreEmergencyMode;
        Assert.NotNull(preEmergency);

        var resume = service.Resume(Owner, "c-resume");

        Assert.Equal(PolicyOutcome.Allow, resume.Decision!.Decision);
        Assert.Equal(preEmergency, service.GetStatus().AutonomyMode);
        Assert.Equal(AssistantState.Online, service.GetStatus().State);
        Assert.Equal(corrupt, store.LoadConfigJson());
        Assert.Equal(preEmergency, store.LoadRuntimeState()!.Value.Mode);
    }

    [Fact]
    public async Task A_mixed_emergency_stop_patch_applies_only_the_mode_when_the_copy_of_the_invalid_config_failed_and_resume_does_not_make_the_rest_live()
    {
        var now = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        const string corrupt = "not json at all";
        SeedStoredConfig(corrupt);
        Directory.CreateDirectory(Path.Combine(_root, "config.invalid-20261015T120000Z.json"));
        var app = AssistantApiHost.Build([], dataRootOverride: _root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(new FixedUtcProvider(now)));
        _apps.Add(app);
        await app.StartAsync();
        var service = Service(app);
        var store = app.Services.GetRequiredService<SqliteAssistantStore>();
        var before = service.GetConfig();
        const string permission = "write_files";
        var original = before.Permissions[permission];
        var flipped = new PermissionEntry { State = original.State == PermissionToggle.On ? PermissionToggle.Off : PermissionToggle.On, Scope = original.Scope, OwnerCommandOnly = original.OwnerCommandOnly };
        var otherPresence = before.PresenceMode == "focus" ? "silent" : "focus";

        service.PatchConfig(
            new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop, PresenceMode = otherPresence, Permissions = new Dictionary<string, PermissionEntry> { [permission] = flipped } },
            Owner,
            "c-mixed-stop");

        // The stop applies; the non-mode part is dropped, and the invalid row is untouched.
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetStatus().AutonomyMode);
        Assert.Equal(original.State, service.GetConfig().Permissions[permission].State);
        Assert.Equal(corrupt, store.LoadConfigJson());
        Assert.Contains(app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "policy.version_write_failed" && r.Outcome == "stop_applied_unversioned");

        service.Resume(Owner, "c-mixed-resume");

        var after = service.GetConfig();
        Assert.NotEqual(AutonomyMode.EmergencyStop, after.AutonomyMode);
        Assert.Equal(original.State, after.Permissions[permission].State);
        Assert.Equal(before.PresenceMode, after.PresenceMode);
        Assert.Equal(corrupt, store.LoadConfigJson());
    }

    [Fact]
    public async Task A_mode_only_change_applies_when_the_copy_of_the_invalid_config_failed_but_a_mixed_change_is_refused()
    {
        var now = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);
        const string corrupt = "not json at all";
        SeedStoredConfig(corrupt);
        Directory.CreateDirectory(Path.Combine(_root, "config.invalid-20261015T120000Z.json"));
        var app = AssistantApiHost.Build([], dataRootOverride: _root, portOverride: 0, configureServices: services => services.AddSingleton<TimeProvider>(new FixedUtcProvider(now)));
        _apps.Add(app);
        await app.StartAsync();
        var service = Service(app);
        var store = app.Services.GetRequiredService<SqliteAssistantStore>();

        // A change that carries other configuration content would overwrite the invalid row: refused, row unchanged.
        Assert.Throws<InvalidConfigNotPreservedException>(() => service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Manual, PresenceMode = "focus" }, Owner, "c-mixed"));
        Assert.Equal(AutonomyMode.SafeMode, service.GetStatus().AutonomyMode);
        Assert.Equal(corrupt, store.LoadConfigJson());

        // An autonomy-mode-only change is runtime state: it applies, ends safe mode and does not touch the row.
        var change = service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Manual }, Owner, "c-mode");

        Assert.Equal(PolicyOutcome.Allow, change.Decision!.Decision);
        Assert.Equal(AutonomyMode.Manual, service.GetStatus().AutonomyMode);
        Assert.Null(service.GetStatus().SafeModeReason);
        Assert.Equal(corrupt, store.LoadConfigJson());
        Assert.Equal(AutonomyMode.Manual, store.LoadRuntimeState()!.Value.Mode);
    }

    // ---- precedence ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Emergency_stop_stays_stronger_than_a_recovery_reason()
    {
        SeedStoredConfig(ConfigJson(AutonomyMode.EmergencyStop));

        var app = await StartAsync("--safe-mode");

        Assert.Equal(AutonomyMode.EmergencyStop, Service(app).GetStatus().AutonomyMode);
        Assert.Null(Service(app).GetStatus().SafeModeReason);
    }
}
