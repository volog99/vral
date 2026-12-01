using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK D1: the doctor's checks, timeouts, error containment and the guarantee that the owner token never leaks.</summary>
public sealed class HealthDoctorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-health-" + Guid.NewGuid().ToString("N"));

    public HealthDoctorTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string CreateToken() => new OwnerTokenStore(new AssistantDataPaths(_root)).EnsureToken();

    private static HealthCheckResult Check(HealthReport report, string id) => Assert.Single(report.Checks, c => c.Id == id);

    [Theory]
    [InlineData(HealthStatus.Ok, HealthStatus.Ok, HealthStatus.Ok)]
    [InlineData(HealthStatus.Ok, HealthStatus.Warn, HealthStatus.Warn)]
    [InlineData(HealthStatus.Warn, HealthStatus.Fail, HealthStatus.Fail)]
    [InlineData(HealthStatus.Fail, HealthStatus.Ok, HealthStatus.Fail)]
    [InlineData(HealthStatus.Ok, HealthStatus.Unknown, HealthStatus.Warn)]
    [InlineData(HealthStatus.Unknown, HealthStatus.Fail, HealthStatus.Fail)]
    public void Overall_is_the_worst_status(HealthStatus first, HealthStatus second, HealthStatus expected)
    {
        var checks = new[]
        {
            new HealthCheckResult("a", "A", first, "x"),
            new HealthCheckResult("b", "B", second, "y"),
        };

        Assert.Equal(expected, HealthDoctor.ComputeOverall(checks));
    }

    [Fact]
    public void Overall_ignores_the_expected_unknown_backup_but_not_other_unknowns()
    {
        Assert.Equal(HealthStatus.Ok, HealthDoctor.ComputeOverall([new HealthCheckResult("backup", "Backup", HealthStatus.Unknown, "n/d")]));
        Assert.Equal(HealthStatus.Ok, HealthDoctor.ComputeOverall([]));
    }

    [Fact]
    public async Task Healthy_system_reports_ok_and_leaves_no_probe_file_behind()
    {
        CreateToken();
        var before = Directory.GetFileSystemEntries(_root).Order().ToArray();

        var report = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();

        Assert.Equal(HealthStatus.Ok, report.Overall);
        Assert.Equal(
            ["data_dir", "owner_token", "port", "tool_git", "tool_claude", "tool_ollama", "tool_dotnet", "docker", "events", "backup", "emergency_stop", "background_errors", "recovery", "audit_chain", "sqlite_integrity", "approvals_waiting"],
            report.Checks.Select(c => c.Id));
        Assert.Equal(HealthStatus.Unknown, Check(report, "backup").Status);
        Assert.Contains("Nessun backup", Check(report, "backup").DetailIt, StringComparison.Ordinal);
        Assert.Equal(before, Directory.GetFileSystemEntries(_root).Order().ToArray());
        Assert.All(report.Checks, c => Assert.False(string.IsNullOrWhiteSpace(c.TitleIt) || string.IsNullOrWhiteSpace(c.DetailIt)));
    }

    [Fact]
    public async Task Missing_data_directory_is_a_failure_with_an_action_and_is_not_created()
    {
        var missing = Path.Combine(_root, "does-not-exist");

        var report = await new HealthDoctor(HealthTestSupport.Options(missing)).RunAsync();

        var data = Check(report, "data_dir");
        Assert.Equal(HealthStatus.Fail, data.Status);
        Assert.False(string.IsNullOrWhiteSpace(data.ActionIt));
        Assert.Equal(HealthStatus.Fail, report.Overall);
        Assert.False(Directory.Exists(missing));
        Assert.DoesNotContain(missing, JsonSerializer.Serialize(report, RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_owner_token_is_a_failure_pointing_at_serve_and_is_not_created()
    {
        var report = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();

        var token = Check(report, "owner_token");
        Assert.Equal(HealthStatus.Fail, token.Status);
        Assert.Contains("serve", token.ActionIt, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "owner.token")));
    }

    [Fact]
    public async Task Unreadable_owner_token_file_is_a_failure()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "owner.token"), "not-a-token!!");

        var report = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();

        Assert.Equal(HealthStatus.Fail, Check(report, "owner_token").Status);
    }

    [Fact]
    public async Task The_owner_token_never_appears_in_the_report()
    {
        var token = CreateToken();

        var report = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();

        var tokenCheck = Check(report, "owner_token");
        Assert.Equal(HealthStatus.Ok, tokenCheck.Status);
        var json = JsonSerializer.Serialize(report, RyzhukJson.Options);
        Assert.DoesNotContain(token, json, StringComparison.Ordinal);
        Assert.DoesNotContain(token, HealthCli.Render(report), StringComparison.Ordinal);
        // Not even its length (32 bytes / 43 characters) is mentioned.
        Assert.DoesNotContain("43", tokenCheck.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("32", tokenCheck.DetailIt, StringComparison.Ordinal);
    }

    // FLAKE-LOAD: the budgets run on manual timers fired by the test once every other check has finished, so a loaded machine
    // (thread-pool queueing of the 300 ms checks) can no longer turn data_dir unknown. The ceiling only fails a hang, it never orders.
    private static readonly TimeSpan HangCeiling = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task A_probe_that_hangs_becomes_unknown_within_the_budget()
    {
        CreateToken();
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var checkTimeout = TimeSpan.FromMilliseconds(300);
        var timers = new ManualBudgetTimers();
        var options = HealthTestSupport.Options(
            _root,
            docker: () => { started.Set(); release.Wait(HangCeiling); return true; },
            checkTimeout: checkTimeout,
            totalTimeout: TimeSpan.FromSeconds(10),
            budgetTimers: timers);
        try
        {
            var run = new HealthDoctor(options).RunAsync();
            Assert.True(started.Wait(HangCeiling), "the docker probe never started");
            await WaitUntilAsync(() => timers.Armed(checkTimeout) == 1, () => $"check budgets still armed: {timers.Armed(checkTimeout)}");

            // Only the check budget expires (the total budget never fires): the hanging probe alone must not hold the run.
            Assert.Equal(1, timers.Fire(checkTimeout));
            var report = await run.WaitAsync(HangCeiling);

            var docker = Check(report, "docker");
            Assert.Equal(HealthStatus.Unknown, docker.Status);
            Assert.False(string.IsNullOrWhiteSpace(docker.ActionIt));
            Assert.Equal(HealthStatus.Ok, Check(report, "data_dir").Status);
            Assert.Equal(HealthStatus.Warn, report.Overall);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_slow_probe_is_not_cut_when_the_fake_budget_timer_does_not_advance()
    {
        CreateToken();
        var options = HealthTestSupport.Options(
            _root,
            docker: () => { Thread.Sleep(250); return true; },
            checkTimeout: TimeSpan.FromMilliseconds(1),
            totalTimeout: TimeSpan.FromMilliseconds(1),
            budgetTimers: new ManualBudgetTimers());

        var report = await new HealthDoctor(options).RunAsync().WaitAsync(HangCeiling);

        Assert.Equal(HealthStatus.Ok, Check(report, "docker").Status);
    }

    [Fact]
    public async Task The_total_budget_also_bounds_the_run()
    {
        CreateToken();
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var checkTimeout = TimeSpan.FromSeconds(60);
        var totalTimeout = TimeSpan.FromMilliseconds(300);
        var timers = new ManualBudgetTimers();
        var options = HealthTestSupport.Options(
            _root,
            docker: () => { started.Set(); release.Wait(HangCeiling); return true; },
            checkTimeout: checkTimeout,
            totalTimeout: totalTimeout,
            budgetTimers: timers);
        try
        {
            var run = new HealthDoctor(options).RunAsync();
            Assert.True(started.Wait(HangCeiling), "the docker probe never started");
            await WaitUntilAsync(() => timers.Armed(checkTimeout) == 1, () => $"check budgets still armed: {timers.Armed(checkTimeout)}");

            // Only the total budget expires, long before the 60 s check budget: it alone must end the run.
            Assert.Equal(1, timers.Fire(totalTimeout));
            var report = await run.WaitAsync(HangCeiling);

            Assert.Equal(HealthStatus.Unknown, Check(report, "docker").Status);
            Assert.Equal(HealthStatus.Ok, Check(report, "data_dir").Status);
        }
        finally
        {
            release.Set();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Func<string> lastState)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(deadline.Elapsed < HangCeiling, lastState());
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task A_throwing_probe_becomes_unknown_without_leaking_the_exception()
    {
        CreateToken();
        const string Secret = "SECRET-LEAK C:\\Users\\someone\\private\\file.txt";
        var options = HealthTestSupport.Options(
            _root,
            inventory: new HealthTestSupport.FakeInventory(_ => throw new InvalidOperationException(Secret)),
            docker: () => throw new InvalidOperationException(Secret),
            port: (_, _) => throw new InvalidOperationException(Secret),
            emergencyStop: () => throw new InvalidOperationException(Secret),
            lastBackup: () => throw new InvalidOperationException(Secret));

        var report = await new HealthDoctor(options).RunAsync();

        foreach (var id in new[] { "port", "tool_git", "tool_claude", "tool_ollama", "tool_dotnet", "docker", "backup", "emergency_stop" })
        {
            Assert.Equal(HealthStatus.Unknown, Check(report, id).Status);
        }

        var json = JsonSerializer.Serialize(report, RyzhukJson.Options);
        Assert.DoesNotContain("SECRET-LEAK", json, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", json, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", json, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Warn, report.Overall);
    }

    [Fact]
    public async Task Cancelling_the_caller_cancels_the_run()
    {
        CreateToken();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync(cts.Token));
    }

    [Fact]
    public async Task Port_checks_cover_free_assistant_other_and_unusable_settings()
    {
        CreateToken();

        async Task<HealthCheckResult> Run(PortState state, string? raw = null, HealthRunMode mode = HealthRunMode.Cli)
        {
            var calls = 0;
            var report = await new HealthDoctor(HealthTestSupport.Options(_root, port: (_, _) => { calls++; return Task.FromResult(state); }, rawPortSetting: raw, mode: mode)).RunAsync();
            if (mode == HealthRunMode.Service) Assert.Equal(0, calls);
            return Check(report, "port");
        }

        Assert.Equal(HealthStatus.Ok, (await Run(PortState.Free)).Status);
        Assert.Equal(HealthStatus.Ok, (await Run(PortState.InUseByAssistant)).Status);
        var other = await Run(PortState.InUseByOther);
        Assert.Equal(HealthStatus.Fail, other.Status);
        Assert.False(string.IsNullOrWhiteSpace(other.ActionIt));
        var forbidden = await Run(PortState.Forbidden);
        Assert.Equal(HealthStatus.Fail, forbidden.Status);
        Assert.Contains("RYZHUK_ASSISTANT_PORT", forbidden.ActionIt, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Warn, (await Run(PortState.Free, raw: "abc")).Status);
        Assert.Equal(HealthStatus.Fail, (await Run(PortState.Free, raw: "70000")).Status);
        Assert.Equal(HealthStatus.Ok, (await Run(PortState.InUseByOther, mode: HealthRunMode.Service)).Status);
    }

    [Fact]
    public async Task Missing_tools_are_warnings_and_an_unobserved_inventory_is_unknown()
    {
        CreateToken();
        var inventory = new HealthTestSupport.FakeInventory(
            HealthTestSupport.Tool("git", false),
            HealthTestSupport.Tool("claude", true),
            new EnvironmentInventoryValue("tool.ollama.available", null, InventoryValueState.Unknown, "test"));

        var report = await new HealthDoctor(HealthTestSupport.Options(_root, inventory: inventory)).RunAsync();

        var git = Check(report, "tool_git");
        Assert.Equal(HealthStatus.Warn, git.Status);
        Assert.False(string.IsNullOrWhiteSpace(git.ActionIt));
        Assert.Equal(HealthStatus.Ok, Check(report, "tool_claude").Status);
        Assert.Equal(HealthStatus.Unknown, Check(report, "tool_ollama").Status);
        Assert.Equal(HealthStatus.Unknown, Check(report, "tool_dotnet").Status);
    }

    [Fact]
    public async Task Docker_unavailable_and_an_engaged_emergency_stop_are_warnings_with_actions()
    {
        CreateToken();

        var report = await new HealthDoctor(HealthTestSupport.Options(_root, docker: () => false, emergencyStop: () => true)).RunAsync();

        var docker = Check(report, "docker");
        var stop = Check(report, "emergency_stop");
        Assert.Equal(HealthStatus.Warn, docker.Status);
        Assert.Equal(HealthStatus.Warn, stop.Status);
        Assert.False(string.IsNullOrWhiteSpace(docker.ActionIt));
        Assert.False(string.IsNullOrWhiteSpace(stop.ActionIt));
        Assert.Equal(HealthStatus.Warn, report.Overall);
    }

    [Fact]
    public async Task Recovery_check_warns_with_the_reason_while_in_recovery_safe_mode_and_is_ok_otherwise()
    {
        CreateToken();

        var normal = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();
        var recovering = await new HealthDoctor(HealthTestSupport.Options(_root, recovery: () => ["repeated_crash", "invalid_config"])).RunAsync();

        Assert.Equal(HealthStatus.Ok, Check(normal, "recovery").Status);
        var check = Check(recovering, "recovery");
        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.Contains("Avvio in modalità sicura", check.DetailIt, StringComparison.Ordinal);
        Assert.Contains("arresti anomali ripetuti", check.DetailIt, StringComparison.Ordinal);
        Assert.Contains("configurazione non valida", check.DetailIt, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(check.ActionIt));
        Assert.Equal(HealthStatus.Warn, recovering.Overall);
    }

    [Fact]
    public async Task Recovery_check_warns_when_the_copy_of_the_invalid_configuration_failed()
    {
        CreateToken();

        var report = await new HealthDoctor(HealthTestSupport.Options(_root, recovery: () => ["invalid_config"], recoveryCopyFailed: () => true)).RunAsync();

        var check = Check(report, "recovery");
        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.Contains("copia della configurazione non valida non riuscita", check.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recovery_check_is_informational_when_the_state_is_not_knowable_as_in_the_cli()
    {
        CreateToken();

        var report = await new HealthDoctor(HealthTestSupport.Options(_root, recoveryKnown: false)).RunAsync();

        Assert.Equal(HealthStatus.Unknown, Check(report, "recovery").Status);
        Assert.Equal(HealthStatus.Ok, report.Overall);
    }

    [Fact]
    public async Task Backup_record_is_ok_when_recent_and_a_warning_when_older_than_a_week()
    {
        CreateToken();

        var recent = await new HealthDoctor(HealthTestSupport.Options(_root, lastBackup: () => HealthTestSupport.Now.AddDays(-1))).RunAsync();
        var old = await new HealthDoctor(HealthTestSupport.Options(_root, lastBackup: () => HealthTestSupport.Now.AddDays(-8))).RunAsync();

        Assert.Equal(HealthStatus.Ok, Check(recent, "backup").Status);
        Assert.Equal(HealthStatus.Warn, Check(old, "backup").Status);
        Assert.Equal(HealthStatus.Ok, recent.Overall);
        Assert.Equal(HealthStatus.Warn, old.Overall);
    }

    [Fact]
    public async Task Recent_error_events_are_counted_without_exposing_event_content()
    {
        CreateToken();
        WriteEvents(
            EventLine("coding.task.failed", HealthTestSupport.Now.AddHours(-1), "PRIVATE-PAYLOAD"),
            EventLine("coding.task.failed", HealthTestSupport.Now.AddHours(-30), "old"),
            EventLine("coding.task.completed", HealthTestSupport.Now.AddHours(-1), "fine"),
            "{ this is not json",
            EventLine("events.degraded", HealthTestSupport.Now.AddMinutes(-5), "x"));

        var report = await new HealthDoctor(HealthTestSupport.Options(_root)).RunAsync();

        var events = Check(report, "events");
        Assert.Equal(HealthStatus.Warn, events.Status);
        Assert.Contains("2 ", events.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE-PAYLOAD", JsonSerializer.Serialize(report, RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_options_run_the_budgets_on_the_system_timer()
    {
        Assert.Same(TimeProvider.System, HealthDoctorOptions.ForCli(_root, 5000, null).BudgetTimers);
    }

    [Fact]
    public async Task A_degraded_live_event_log_is_a_warning()
    {
        CreateToken();
        var options = new HealthDoctorOptions
        {
            DataRoot = _root,
            OwnerTokenPath = Path.Combine(_root, "owner.token"),
            EventsDirectory = Path.Combine(_root, "events"),
            DatabasePath = Path.Combine(_root, "assistant.db"),
            Port = 5599,
            Mode = HealthRunMode.Service,
            Clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now),
            Inventory = new HealthTestSupport.FakeInventory(),
            DockerProbe = static () => true,
            EmergencyStopProbe = static () => false,
            EventLogLiveProbe = static () => (true, 3),
        };

        var report = await new HealthDoctor(options).RunAsync();

        Assert.Equal(HealthStatus.Warn, Check(report, "events").Status);
        Assert.Contains("3", Check(report, "events").DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Port_probe_reports_a_foreign_listener_as_in_use_and_a_released_port_as_free()
    {
        // An ephemeral port that was just released can be taken by anything else on the machine before the second probe
        // (parallel tests binding port 0 or opening outgoing loopback connections draw from the same range). That is not
        // a probe defect, so a fresh port is tried a bounded number of times; a probe that never reports Free still fails.
        const int attempts = 5;
        var state = PortState.InUseByOther;
        for (var attempt = 0; attempt < attempts && state != PortState.Free; attempt++)
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            try
            {
                // The listener accepts no HTTP: the identification request times out, so the holder is "another program".
                Assert.Equal(PortState.InUseByOther, await HealthProbes.ProbePortAsync(port, CancellationToken.None));
            }
            finally
            {
                listener.Stop();
            }

            state = await HealthProbes.ProbePortAsync(port, CancellationToken.None);
        }

        Assert.Equal(PortState.Free, state);
        Assert.Equal(PortState.Free, await HealthProbes.ProbePortAsync(0, CancellationToken.None));
    }

    [Fact]
    public async Task Port_probe_never_follows_a_redirect_from_the_port_holder()
    {
        var target = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        var holder = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        target.Start();
        holder.Start();
        var targetPort = ((System.Net.IPEndPoint)target.LocalEndpoint).Port;
        var holderPort = ((System.Net.IPEndPoint)holder.LocalEndpoint).Port;
        var targetHits = 0;
        var serving = Task.WhenAll(
            Serve(holder, $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/assistant\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", null),
            Serve(target, "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\nPannello Ryzhuk Assistant", () => Interlocked.Increment(ref targetHits)));
        try
        {
            var state = await HealthProbes.ProbePortAsync(holderPort, CancellationToken.None);

            Assert.Equal(PortState.InUseByOther, state);
            Assert.Equal(0, Volatile.Read(ref targetHits));
        }
        finally
        {
            holder.Stop();
            target.Stop();
            await serving;
        }

        static async Task Serve(System.Net.Sockets.TcpListener listener, string response, Action? onConnection)
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    onConnection?.Invoke();
                    var stream = client.GetStream();
                    var buffer = new byte[4096];
                    _ = await stream.ReadAsync(buffer);
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response));
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Net.Sockets.SocketException or IOException or InvalidOperationException)
            {
                // The listener was stopped: end of the fake server.
            }
        }
    }

    [Fact]
    public async Task PortProbe_RecognisesTheMetaMarker_WithACustomDisplayName()
    {
        const string Head = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n";
        Assert.Equal(PortState.InUseByAssistant, await ProbeAsync(Head + "<html><head><meta charset=\"utf-8\"><meta name=\"ryzhuk-assistant-panel\" content=\"1\"><title>Pannello Prova</title></head></html>"));
        Assert.Equal(PortState.InUseByAssistant, await ProbeAsync(Head + "Pannello Ryzhuk Assistant"));
        Assert.Equal(PortState.InUseByOther, await ProbeAsync(Head + "<html><head><title>Pannello Prova</title></head></html>"));

        static async Task<PortState> ProbeAsync(string response)
        {
            var holder = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            holder.Start();
            var port = ((System.Net.IPEndPoint)holder.LocalEndpoint).Port;
            var serving = Serve(holder, response);
            try
            {
                // Race this removes: the holder answers over a real socket, so the production 2 s identify timeout could expire on a loaded
                // machine and turn the expected marker match into InUseByOther. A generous timeout is passed; the 2 s default is covered below.
                return await HealthProbes.ProbePortAsync(port, TimeSpan.FromSeconds(30), CancellationToken.None);
            }
            finally
            {
                holder.Stop();
                await serving;
            }
        }

        static async Task Serve(System.Net.Sockets.TcpListener listener, string response)
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[4096];
                    _ = await stream.ReadAsync(buffer);
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response));
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Net.Sockets.SocketException or IOException or InvalidOperationException)
            {
                // The listener was stopped: end of the fake server.
            }
        }
    }

    [Fact]
    public async Task PortProbe_AStalledHolder_IsInUseByOther_WithinTheDefaultIdentifyGuard()
    {
        // Production default (public 2 s overload): a holder that accepts and never answers must not hang the probe.
        var holder = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        holder.Start();
        var port = ((System.Net.IPEndPoint)holder.LocalEndpoint).Port;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepting = Task.Run(async () =>
        {
            try
            {
                using var client = await holder.AcceptTcpClientAsync();
                await release.Task;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                // The listener was stopped: end of the fake holder.
            }
        });
        try
        {
            var state = await HealthProbes.ProbePortAsync(port, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(PortState.InUseByOther, state);
        }
        finally
        {
            release.TrySetResult();
            holder.Stop();
            await accepting;
        }
    }

    [Fact]
    public void Error_event_scan_stops_when_its_budget_is_cancelled()
    {
        CreateToken();
        WriteEvents(Enumerable.Range(0, 5000).Select(i => EventLine("coding.task.failed", HealthTestSupport.Now.AddMinutes(-1), "n" + i)).ToArray());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => HealthProbes.CountErrorEvents(Path.Combine(_root, "events"), HealthTestSupport.Now, cts.Token));
    }

    [Fact]
    public void Error_event_counter_ignores_a_missing_directory()
    {
        var counts = HealthProbes.CountErrorEvents(Path.Combine(_root, "nope"), HealthTestSupport.Now);

        Assert.False(counts.DirectoryExists);
        Assert.Equal(0, counts.ErrorEvents);
    }

    [Fact]
    public void Emergency_stop_reader_is_read_only_and_reflects_the_persisted_mode()
    {
        var databasePath = Path.Combine(_root, "assistant.db");
        Assert.Null(HealthProbes.ReadEmergencyStop(databasePath));
        Assert.False(File.Exists(databasePath));

        var store = new SqliteAssistantStore(new AssistantDataPaths(_root));
        Assert.Null(HealthProbes.ReadEmergencyStop(databasePath));

        store.SaveRuntimeState(AssistantState.Online, AutonomyMode.EmergencyStop, AutonomyMode.Manual);
        Assert.True(HealthProbes.ReadEmergencyStop(databasePath));

        store.SaveRuntimeState(AssistantState.Online, AutonomyMode.Manual, null);
        Assert.False(HealthProbes.ReadEmergencyStop(databasePath));
    }

    [Fact]
    public async Task For_cli_options_derive_the_data_files_from_the_root_without_touching_the_disk()
    {
        var missing = Path.Combine(_root, "never-created");

        var options = HealthDoctorOptions.ForCli(missing, 5599, null);
        var report = await new HealthDoctor(options.WithFakeExternalProbes()).RunAsync();

        Assert.Equal(Path.Combine(missing, "owner.token"), options.OwnerTokenPath);
        Assert.Equal(Path.Combine(missing, "assistant.db"), options.DatabasePath);
        Assert.False(Directory.Exists(missing));
        Assert.Equal(HealthStatus.Fail, report.Overall);
    }

    private static string EventLine(string type, DateTimeOffset time, string detail) =>
        JsonSerializer.Serialize(new { type, time = time.ToString("O", CultureInfo.InvariantCulture), detail });

    private void WriteEvents(params string[] lines)
    {
        var events = Path.Combine(_root, "events");
        Directory.CreateDirectory(events);
        var path = Path.Combine(events, EventLogStore.FileNameFor(DateOnly.FromDateTime(HealthTestSupport.Now.UtcDateTime)));
        File.WriteAllLines(path, lines);
    }
}

internal static class HealthDoctorOptionsTestExtensions
{
    /// <summary>The CLI defaults would probe real Docker and the real inventory; swap those two for fakes, keep the rest.</summary>
    public static HealthDoctorOptions WithFakeExternalProbes(this HealthDoctorOptions source) => new()
    {
        DataRoot = source.DataRoot,
        OwnerTokenPath = source.OwnerTokenPath,
        EventsDirectory = source.EventsDirectory,
        DatabasePath = source.DatabasePath,
        Port = source.Port,
        RawPortSetting = source.RawPortSetting,
        Mode = source.Mode,
        EmergencyStopProbe = source.EmergencyStopProbe,
        Inventory = new HealthTestSupport.FakeInventory(),
        DockerProbe = static () => true,
        PortProbe = static (_, _) => Task.FromResult(PortState.Free),
    };
}
