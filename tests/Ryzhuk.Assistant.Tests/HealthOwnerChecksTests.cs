using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>HEALTH2: the three owner checks of the doctor (audit chain, SQLite integrity, approvals waiting too long).</summary>
public sealed class HealthOwnerChecksTests : IDisposable
{
    private const string AuditFix = "Non cancellare file nella cartella dati; apri la sezione Recupero o chiedi aiuto: il registro non è più affidabile";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-health2-" + Guid.NewGuid().ToString("N"));

    public HealthOwnerChecksTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static HealthCheckResult Check(HealthReport report, string id) => Assert.Single(report.Checks, c => c.Id == id);

    private HealthDoctor Doctor(HealthDoctorOptions options) => new(options);

    [Fact]
    public async Task HealthDoctor_AuditChain_OkAndTampered()
    {
        var paths = new AssistantDataPaths(_root);
        var ledger = new AuditLedger(paths);
        ledger.Write("owner", "start", "allow");
        ledger.Write("owner", "patch_config", "allow", reason: "cambio autonomy_mode");

        var healthy = await Doctor(HealthTestSupport.Options(_root, auditVerify: ledger.Verify)).RunAsync();

        var ok = Check(healthy, "audit_chain");
        Assert.Equal("Registro delle azioni", ok.TitleIt);
        Assert.Equal(HealthStatus.Ok, ok.Status);
        Assert.Contains($"({ledger.Verify().Lines} righe)", ok.DetailIt, StringComparison.Ordinal);

        var lines = TestDirectories.ReadSharedLines(paths.AuditLogPath);
        lines[^1] = lines[^1].Replace("cambio autonomy_mode", "AZIONE MANOMESSA", StringComparison.Ordinal);
        File.WriteAllLines(paths.AuditLogPath, lines);
        var broken = new AuditLedger(paths).Verify();

        var tampered = Check(await Doctor(HealthTestSupport.Options(_root, auditVerify: () => broken)).RunAsync(), "audit_chain");

        Assert.False(broken.Ok);
        Assert.Equal(HealthStatus.Fail, tampered.Status);
        Assert.Contains(broken.Why, tampered.DetailIt, StringComparison.Ordinal);
        Assert.Equal(AuditFix, tampered.ActionIt);
    }

    private const string LaggingMessage = "Il segnalibro esterno del registro non si aggiorna.";

    private static AuditVerifyResult VerifyOk() => new(true, 4, null, "");

    [Fact]
    public async Task AuditChain_AnchorLagging_IsWarn()
    {
        var check = Check(await Doctor(HealthTestSupport.Options(_root, auditVerify: VerifyOk, auditAnchorLagging: () => true)).RunAsync(), "audit_chain");

        Assert.Equal(HealthStatus.Warn, check.Status);
        Assert.StartsWith(LaggingMessage + " ", check.DetailIt, StringComparison.Ordinal);
        Assert.True(check.DetailIt.Length > LaggingMessage.Length + 10);
        Assert.False(string.IsNullOrWhiteSpace(check.ActionIt));
        Assert.DoesNotContain("ancora", check.ActionIt!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkpoint", check.ActionIt!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("trust.db", check.ActionIt!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task AuditChain_AnchorNotLagging_IsOk(bool? lagging)
    {
        Func<bool>? probe = lagging is { } value ? () => value : null;

        var check = Check(await Doctor(HealthTestSupport.Options(_root, auditVerify: VerifyOk, auditAnchorLagging: probe)).RunAsync(), "audit_chain");

        Assert.Equal(HealthStatus.Ok, check.Status);
        Assert.Contains("(4 righe)", check.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuditChain_BrokenChain_FailWinsOverLagging()
    {
        var broken = new AuditVerifyResult(false, 3, 3, "catena spezzata");

        var check = Check(await Doctor(HealthTestSupport.Options(_root, auditVerify: () => broken, auditAnchorLagging: () => true)).RunAsync(), "audit_chain");

        Assert.Equal(HealthStatus.Fail, check.Status);
        Assert.Equal(AuditFix, check.ActionIt);
        Assert.DoesNotContain(LaggingMessage, check.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthDoctor_SqliteIntegrity_Cases()
    {
        // No database file yet: a missing file is not an error.
        var none = Check(await Doctor(HealthTestSupport.Options(_root, sqliteDatabases: [Path.Combine(_root, "assistant.db")])).RunAsync(), "sqlite_integrity");
        Assert.Equal("Archivi dei dati", none.TitleIt);
        Assert.Equal(HealthStatus.Ok, none.Status);

        var good = Path.Combine(_root, "assistant.db");
        CreateDatabase(good);
        var healthy = Check(await Doctor(HealthTestSupport.Options(_root, sqliteDatabases: [good])).RunAsync(), "sqlite_integrity");
        Assert.Equal(HealthStatus.Ok, healthy.Status);

        // Garbage over a page in the middle of a copy: the file name is named, the full path never.
        var bad = Path.Combine(_root, "research.db");
        File.Copy(good, bad);
        using (var stream = new FileStream(bad, FileMode.Open, FileAccess.Write))
        {
            stream.Seek(4096 * 3, SeekOrigin.Begin);
            stream.Write(Enumerable.Repeat((byte)0xA5, 4096).ToArray());
        }

        var corrupt = Check(await Doctor(HealthTestSupport.Options(_root, sqliteDatabases: [good, bad])).RunAsync(), "sqlite_integrity");
        Assert.Equal(HealthStatus.Fail, corrupt.Status);
        Assert.Contains("research.db", corrupt.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain(_root, corrupt.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain(_root, corrupt.ActionIt ?? "", StringComparison.Ordinal);
        Assert.Equal("Ripristina dall'ultimo backup (sezione Recupero)", corrupt.ActionIt);
    }

    [Fact]
    public async Task HealthDoctor_ApprovalsWaiting_StaleWarns()
    {
        var paths = new AssistantDataPaths(_root);
        var store = new ApprovalStore(paths);
        var now = HealthTestSupport.Now;
        store.Insert(Approval("old-aaaa-1111", now.AddHours(-25), "SEGRETO-PAYLOAD"));
        store.Insert(Approval("old-bbbb-2222", now.AddHours(-26), "SEGRETO-PAYLOAD"));
        store.Insert(Approval("new-cccc-3333", now.AddHours(-1), "SEGRETO-PAYLOAD"));

        var warn = Check(await Doctor(HealthTestSupport.Options(_root)).RunAsync(), "approvals_waiting");

        Assert.Equal("Approvazioni in attesa", warn.TitleIt);
        Assert.Equal(HealthStatus.Warn, warn.Status);
        Assert.StartsWith("2 approvazioni aspettano da più di un giorno", warn.DetailIt, StringComparison.Ordinal);
        Assert.Contains("old-aaaa", warn.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("new-cccc", warn.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("SEGRETO", warn.DetailIt, StringComparison.Ordinal);
        Assert.Equal("Aprile nel pannello e decidi: approva o rifiuta", warn.ActionIt);

        // Nothing is older than StaleAfter: Ok.
        var fresh = Check(await Doctor(HealthTestSupport.Options(_root, clock: new HealthTestSupport.MutableClock(now.AddHours(-24)))).RunAsync(), "approvals_waiting");
        Assert.Equal(HealthStatus.Ok, fresh.Status);

        // More than five waiting items: the count is honest, the list of ids stops at five.
        var many = Enumerable.Range(0, 8).Select(i => new WaitingItem($"id{i}-xxxxxxxx", now.AddDays(-2))).ToList();
        var capped = Check(await Doctor(HealthTestSupport.Options(_root, waitingApprovals: () => many)).RunAsync(), "approvals_waiting");
        Assert.StartsWith("8 approvazioni", capped.DetailIt, StringComparison.Ordinal);
        Assert.Equal(5, Enumerable.Range(0, 8).Count(i => capped.DetailIt.Contains($"id{i}-xxxx", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task HealthDoctor_NewChecks_ThrowBecomesUnknown()
    {
        const string leak = "C:\\secret\\place\\owner-token-123";
        var report = await Doctor(HealthTestSupport.Options(
            _root,
            auditVerify: () => throw new InvalidOperationException(leak),
            waitingApprovals: () => throw new IOException(leak))).RunAsync();

        foreach (var id in new[] { "audit_chain", "approvals_waiting" })
        {
            var check = Check(report, id);
            Assert.Equal(HealthStatus.Unknown, check.Status);
            Assert.Equal("Il controllo non è riuscito.", check.DetailIt);
            Assert.DoesNotContain("secret", check.DetailIt + check.ActionIt, StringComparison.Ordinal);
        }

        // The other checks still ran.
        Assert.Equal(HealthStatus.Ok, Check(report, "sqlite_integrity").Status);
        Assert.NotEqual(HealthStatus.Unknown, Check(report, "data_dir").Status);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task HealthDi_RegistersNewChecks()
    {
        var provider = new ServiceCollection().AddRyzhukAssistantCore(_root).AddRyzhukAssistantHealth(5599).BuildServiceProvider();
        await using (provider)
        {
            var report = await provider.GetRequiredService<IHealthDoctor>().RunAsync();

            Assert.Equal(HealthStatus.Ok, Check(report, "audit_chain").Status);
            Assert.Equal(HealthStatus.Ok, Check(report, "sqlite_integrity").Status);
            Assert.Equal(HealthStatus.Ok, Check(report, "approvals_waiting").Status);
        }
    }

    [Fact]
    public async Task HealthDoctor_ApprovalsWaiting_ExpiredNotCounted()
    {
        // The default approval lifetime is 24 h: one created 25 h ago and expired 1 h ago is still Pending in the table,
        // but the panel hides it and approve answers "scaduta", so the owner cannot clear a warning about it.
        var store = new ApprovalStore(new AssistantDataPaths(_root));
        var now = HealthTestSupport.Now;
        store.Insert(Approval("exp-aaaa-1111", now.AddHours(-25), "SEGRETO-PAYLOAD", expires: now.AddHours(-1)));
        store.Insert(Approval("exp-bbbb-2222", now.AddHours(-30), "SEGRETO-PAYLOAD", expires: now));

        var check = Check(await Doctor(HealthTestSupport.Options(_root)).RunAsync(), "approvals_waiting");

        Assert.Equal(HealthStatus.Ok, check.Status);

        // A live one (expiry in the future) that is stale still counts, next to the expired ones.
        store.Insert(Approval("liv-cccc-3333", now.AddHours(-25), "SEGRETO-PAYLOAD", expires: now.AddHours(1)));
        var warn = Check(await Doctor(HealthTestSupport.Options(_root)).RunAsync(), "approvals_waiting");
        Assert.Equal(HealthStatus.Warn, warn.Status);
        Assert.StartsWith("1 approvazione aspetta", warn.DetailIt, StringComparison.Ordinal);
        Assert.Contains("liv-cccc", warn.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("exp-", warn.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthDoctor_ApprovalsWaiting_CountsStaleMissions()
    {
        var missions = new MissionStore(new AssistantDataPaths(_root));
        var now = HealthTestSupport.Now;
        missions.Save(Mission("mis-aaaa-1111", MissionStatus.AwaitingApproval, now.AddHours(-25)));
        missions.Save(Mission("mis-bbbb-2222", MissionStatus.Running, now.AddHours(-25)));
        missions.Save(Mission("mis-cccc-3333", MissionStatus.AwaitingApproval, now.AddHours(-1)));

        var warn = Check(await Doctor(HealthTestSupport.Options(_root)).RunAsync(), "approvals_waiting");

        Assert.Equal(HealthStatus.Warn, warn.Status);
        Assert.StartsWith("1 approvazione aspetta", warn.DetailIt, StringComparison.Ordinal);
        Assert.Contains("mis-aaaa", warn.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("mis-bbbb", warn.DetailIt, StringComparison.Ordinal);
        Assert.DoesNotContain("mis-cccc", warn.DetailIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthDoctor_AuditChain_HostThrowIsNotInformational()
    {
        // In the host a verification that throws (or a probe that cannot run) must show up in the overall result.
        _ = new OwnerTokenStore(new AssistantDataPaths(_root)).EnsureToken();
        var throwing = await Doctor(HealthTestSupport.Options(_root, mode: HealthRunMode.Service, auditVerify: () => throw new IOException("busy"))).RunAsync();
        var healthy = await Doctor(HealthTestSupport.Options(_root, mode: HealthRunMode.Service, auditVerify: () => new AuditVerifyResult(true, 3, null, ""))).RunAsync();

        Assert.Equal(HealthStatus.Unknown, Check(throwing, "audit_chain").Status);
        Assert.Equal(HealthStatus.Warn, throwing.Overall);
        Assert.Equal(HealthStatus.Ok, Check(healthy, "audit_chain").Status);
        Assert.NotEqual(HealthStatus.Warn, healthy.Overall);

        // The CLI has no ledger probe by design: Unknown there stays informational, with its own explicit path.
        var cli = await Doctor(HealthTestSupport.Options(_root, mode: HealthRunMode.Cli)).RunAsync();
        Assert.Equal(HealthStatus.Unknown, Check(cli, "audit_chain").Status);
        Assert.Equal(healthy.Overall, cli.Overall);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task HealthDi_AuditChain_ReadsThroughTheSharedRead()
    {
        // The writer holds the log open with FileShare.Read: the host probe must verify through the shared read path.
        var spy = new SharedReadSpy(new AssistantDataPaths(_root));
        var services = new ServiceCollection().AddRyzhukAssistantCore(_root);
        services.AddSingleton<AuditLedger>(spy);
        var provider = services.AddRyzhukAssistantHealth(5598).BuildServiceProvider();
        await using (provider)
        {
            var report = await provider.GetRequiredService<IHealthDoctor>().RunAsync();

            Assert.Equal(HealthStatus.Ok, Check(report, "audit_chain").Status);
            Assert.True(spy.SharedReads > 0);
        }
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task HealthDoctor_FromDi_AnchorLagging_IsWarn()
    {
        // Production wiring: the host doctor must read AuditLedger.AnchorLagging itself (no probe injected through HealthTestSupport).
        var ledger = new AuditLedger(new AssistantDataPaths(_root), anchors: new FailingAdvanceAnchorStore());
        var services = new ServiceCollection().AddRyzhukAssistantCore(_root);
        services.AddSingleton<AuditLedger>(ledger);
        var provider = services.AddRyzhukAssistantHealth(5597).BuildServiceProvider();
        await using (provider)
        {
            ledger.Write("owner", "health.anchor.lagging", "allow");
            Assert.True(ledger.AnchorLagging);

            var report = await provider.GetRequiredService<IHealthDoctor>().RunAsync();

            Assert.Equal(HealthStatus.Warn, Check(report, "audit_chain").Status);
        }
    }

    private sealed class FailingAdvanceAnchorStore : IAuditAnchorStore
    {
        public (long Seq, string Mac)? Read() => null;

        public void Advance(long seq, string mac) => throw new IOException("anchor store down");
    }

    private sealed class SharedReadSpy(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public int SharedReads { get; private set; }

        protected override IReadOnlyList<string> ReadLogLines()
        {
            SharedReads++;
            return base.ReadLogLines();
        }
    }

    private static MissionRecord Mission(string id, MissionStatus status, DateTimeOffset updated) => new()
    {
        Id = id,
        Goal = "g",
        WorkingFolder = "wf",
        Branch = "b",
        BudgetCapEur = 1m,
        AcceptanceCriteria = [],
        Status = status,
        TranscriptJson = "[]",
        CreatedAt = updated.AddHours(-1).ToString("O", CultureInfo.InvariantCulture),
        UpdatedAt = updated.ToString("O", CultureInfo.InvariantCulture),
    };

    private static void CreateDatabase(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT NOT NULL);";
        command.ExecuteNonQuery();
        using var transaction = connection.BeginTransaction();
        for (var i = 0; i < 400; i++)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO t (v) VALUES ($v);";
            insert.Parameters.AddWithValue("$v", new string((char)('a' + (i % 26)), 200));
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static ApprovalRecord Approval(string id, DateTimeOffset created, string payload, DateTimeOffset? expires = null) => new()
    {
        Id = id,
        Kind = ApprovalKind.Approval,
        ResourceRef = "resource",
        State = ApprovalState.Pending,
        RequestedBy = "assistant",
        Reason = "test",
        CreatedAt = created.ToString("O", CultureInfo.InvariantCulture),
        ExpiresAt = (expires ?? created.AddDays(7)).ToString("O", CultureInfo.InvariantCulture),
        ActionKind = "test.action",
        PayloadJson = payload,
    };
}
