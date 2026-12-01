using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Health;

/// <summary>STAB6-S2: the "background_errors" check reads the swallowed-error counters; the detail is numeric, never a site id or an exception text.</summary>
public sealed class HealthDoctorBackgroundErrorsTests : IDisposable
{
    private const string Id = "background_errors";
    private const string ExpectedAction = "Apri la sezione Salute e, se il numero cresce, riavvia l'assistente; se continua, chiedi aiuto";
    private static readonly TimeSpan HangCeiling = TimeSpan.FromSeconds(30);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-health-bgerr-" + Guid.NewGuid().ToString("N"));

    public HealthDoctorBackgroundErrorsTests()
    {
        Directory.CreateDirectory(_root);
        _ = new OwnerTokenStore(new AssistantDataPaths(_root)).EnsureToken();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static HealthCheckResult Check(HealthReport report) => Assert.Single(report.Checks, c => c.Id == Id);

    private HealthDoctorOptions Options(
        Func<(BackgroundErrorSnapshot AuditGaps, BackgroundErrorSnapshot SendLoops)>? probe,
        TimeProvider? clock = null,
        TimeProvider? budgetTimers = null,
        TimeSpan? checkTimeout = null,
        HealthRunMode mode = HealthRunMode.Service)
    {
        var o = HealthTestSupport.Options(_root, mode: mode, clock: clock, budgetTimers: budgetTimers, checkTimeout: checkTimeout);
        return new HealthDoctorOptions
        {
            DataRoot = o.DataRoot,
            OwnerTokenPath = o.OwnerTokenPath,
            EventsDirectory = o.EventsDirectory,
            DatabasePath = o.DatabasePath,
            Port = o.Port,
            Mode = o.Mode,
            CheckTimeout = o.CheckTimeout,
            TotalTimeout = o.TotalTimeout,
            Clock = o.Clock,
            BudgetTimers = o.BudgetTimers,
            Inventory = o.Inventory,
            DockerProbe = o.DockerProbe,
            PortProbe = o.PortProbe,
            EmergencyStopProbe = o.EmergencyStopProbe,
            LastBackupProbe = o.LastBackupProbe,
            RecoveryProbe = o.RecoveryProbe,
            BackgroundErrorsProbe = probe,
        };
    }

    private static (BackgroundErrorCounter Audit, BackgroundErrorCounter Send, HealthTestSupport.MutableClock Time) Counters()
    {
        var time = new HealthTestSupport.MutableClock(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));
        return (new BackgroundErrorCounter(time), new BackgroundErrorCounter(time), time);
    }

    private static Func<(BackgroundErrorSnapshot, BackgroundErrorSnapshot)> Probe(BackgroundErrorCounter audit, BackgroundErrorCounter send) =>
        () => (audit.Snapshot(), send.Snapshot());

    [Fact]
    public async Task NoErrors_IsOk()
    {
        var (audit, send, _) = Counters();

        var report = await new HealthDoctor(Options(Probe(audit, send))).RunAsync();

        var check = Check(report);
        Assert.Equal(HealthStatus.Ok, check.Status);
        Assert.Equal("Errori in sottofondo", check.TitleIt);
        Assert.Equal("Nessun errore in sottofondo dall'avvio.", check.DetailIt);
    }

    [Fact]
    public async Task Errors_AreWarnWithCountsAndAction()
    {
        var (audit, send, time) = Counters();
        audit.Record("approvals.deny_audit");
        audit.Record("approvals.deny_audit");
        audit.Record("approvals.deny_audit");
        time.Advance(TimeSpan.FromMinutes(30));
        send.Record("send_loop.round");
        send.Record("send_loop.round");
        // A fixed +02:00 zone: the time shown is the local one of the doctor's clock, not UTC (10:30Z -> 12:30).
        var clock = new LocalZoneClock(time.GetUtcNow(), TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test+2", "test+2"));

        var report = await new HealthDoctor(Options(Probe(audit, send), clock)).RunAsync();

        var check = Check(report);
        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.Equal(
            "Dall'avvio: 3 registrazioni nel registro attività non riuscite, 2 errori nell'invio a Ryzhuk OS. Ultimo alle 12:30.",
            check.DetailIt);
        Assert.Equal(ExpectedAction, check.ActionIt);
        Assert.Equal(HealthStatus.Warn, report.Overall);
    }

    [Fact]
    public async Task OneCounterOnly_IsStillWarn()
    {
        var (audit, send, _) = Counters();
        send.Record("send_loop.round");

        var check = Check(await new HealthDoctor(Options(Probe(audit, send))).RunAsync());

        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.StartsWith("Dall'avvio: 0 registrazioni nel registro attività non riuscite, 1 errori nell'invio a Ryzhuk OS. Ultimo alle ", check.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Detail_HasNoSiteOrText()
    {
        var (audit, send, _) = Counters();
        audit.Record("approvals.deny_audit");
        send.Record("send_loop.round");
        send.Record("secret C:\\Users\\someone\\x.txt");

        var report = await new HealthDoctor(Options(Probe(audit, send))).RunAsync();

        var json = JsonSerializer.Serialize(report, RyzhukJson.Options);
        // HEALTH2's "approvals_waiting" check id is legitimately in the report: "approvals" is asserted on this check only.
        var checkJson = JsonSerializer.Serialize(Check(report), RyzhukJson.Options);
        Assert.DoesNotContain("approvals", checkJson, StringComparison.Ordinal);
        Assert.DoesNotContain("approvals.deny", json, StringComparison.Ordinal);
        Assert.DoesNotContain("deny_audit", json, StringComparison.Ordinal);
        Assert.DoesNotContain("send_loop", json, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", json, StringComparison.Ordinal);
        Assert.DoesNotContain("invalid_site", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cli_IsUnknownInformational()
    {
        var report = await new HealthDoctor(Options(probe: null, mode: HealthRunMode.Cli)).RunAsync();

        var check = Check(report);
        Assert.Equal(HealthStatus.Unknown, check.Status);
        Assert.Equal("Rilevabile solo con l'assistente avviato.", check.DetailIt);
        Assert.Equal(HealthStatus.Ok, HealthDoctor.ComputeOverall([check]));
        Assert.Equal(HealthStatus.Ok, report.Overall);
    }

    [Fact]
    public async Task ProbeThrows_IsUnknownWithoutMessage()
    {
        const string Secret = "SECRET-LEAK C:\\Users\\someone\\private\\file.txt";
        var options = Options(() => throw new InvalidOperationException(Secret));

        var report = await new HealthDoctor(options).RunAsync();

        Assert.Equal(HealthStatus.Unknown, Check(report).Status);
        Assert.Equal("Il controllo non è riuscito.", Check(report).DetailIt);
        var json = JsonSerializer.Serialize(report, RyzhukJson.Options);
        Assert.DoesNotContain("SECRET-LEAK", json, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", json, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeHangs_IsUnknownByTimeout()
    {
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var checkTimeout = TimeSpan.FromMilliseconds(300);
        var timers = new ManualBudgetTimers();
        var options = Options(
            () => { started.Set(); release.Wait(HangCeiling); return (new BackgroundErrorSnapshot(0, null, null), new BackgroundErrorSnapshot(0, null, null)); },
            budgetTimers: timers,
            checkTimeout: checkTimeout);
        try
        {
            var run = new HealthDoctor(options).RunAsync();
            Assert.True(started.Wait(HangCeiling), "the background errors probe never started");
            await WaitUntilAsync(() => timers.Armed(checkTimeout) >= 1, () => $"check budgets still armed: {timers.Armed(checkTimeout)}");

            Assert.True(timers.Fire(checkTimeout) >= 1);
            var report = await run.WaitAsync(HangCeiling);

            var check = Check(report);
            Assert.Equal(HealthStatus.Unknown, check.Status);
            Assert.Equal("Il controllo non si è concluso entro il tempo previsto.", check.DetailIt);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task ServiceReport_ContainsCheck()
    {
        var dataRoot = Path.Combine(_root, "service");
        var app = AssistantApiHost.Build(args: [], dataRootOverride: dataRoot, portOverride: 0);
        try
        {
            await app.StartAsync();
            Assert.NotEmpty(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses);

            var report = await app.Services.GetRequiredService<IHealthDoctor>().RunAsync();

            // The shared process-wide counters may be non-zero (other tests): the wiring is proven by a known (not Unknown) status.
            var check = Check(report);
            Assert.True(check.Status is HealthStatus.Ok or HealthStatus.Warn, $"status={check.Status}, detail={check.DetailIt}");
        }
        finally
        {
            await app.DisposeAsync();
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

    private sealed class LocalZoneClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => zone;
    }
}
