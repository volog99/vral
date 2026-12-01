using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>FEATS2-A criterion 2: the additive risk_class column.</summary>
public sealed class ApprovalStoreRiskColumnTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-risk-col-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public ApprovalStoreRiskColumnTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static ApprovalRecord Record(string id, RiskClass? risk) => new()
    {
        Id = id,
        Kind = ApprovalKind.Approval,
        ResourceRef = "plain:" + id,
        State = ApprovalState.Pending,
        RequestedBy = "test",
        Reason = "reason",
        CreatedAt = "2099-01-01T09:00:00.0000000+00:00",
        ExpiresAt = "2099-01-02T09:00:00.0000000+00:00",
        ActionKind = "kind",
        PayloadJson = "{}",
        RiskClass = risk,
    };

    private SqliteConnection OpenRaw() => SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());

    [Fact]
    public void Opens_database_created_by_previous_schema()
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        using (var connection = OpenRaw())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
            CREATE TABLE approvals (id TEXT PRIMARY KEY, kind TEXT NOT NULL, resource_ref TEXT NOT NULL, resource_hash TEXT NOT NULL, state TEXT NOT NULL,
                requested_by TEXT NOT NULL, reason TEXT NOT NULL, created_at TEXT NOT NULL, expires_at TEXT NOT NULL, action_kind TEXT NOT NULL,
                payload_json TEXT NOT NULL, snapshot_required INTEGER NOT NULL);
            INSERT INTO approvals VALUES ('appr-old', 'Approval', 'plain:old', '', 'Pending', 'test', 'reason', '2099-01-01T09:00:00.0000000+00:00', '2099-01-02T09:00:00.0000000+00:00', 'kind', '{}', 0);
            """;
            command.ExecuteNonQuery();
        }

        var store = new ApprovalStore(_paths);

        Assert.Null(store.Get("appr-old")!.RiskClass);
        store.Insert(Record("appr-new", RiskClass.G4CriticalAction));
        Assert.Equal(RiskClass.G4CriticalAction, store.Get("appr-new")!.RiskClass);
        store.Update(store.Get("appr-old")! with { RiskClass = RiskClass.G1SafeOptimization });
        Assert.Equal(RiskClass.G1SafeOptimization, store.Get("appr-old")!.RiskClass);
        Assert.Equal(2, store.ListAll().Count);
        _ = new ApprovalStore(_paths);
    }

    [Fact]
    public void Unknown_risk_label_reads_as_null()
    {
        var store = new ApprovalStore(_paths);
        store.Insert(Record("appr-a", RiskClass.G3ControlledChange));
        store.Insert(Record("appr-b", null));
        using (var connection = OpenRaw())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE approvals SET risk_class = 'g99' WHERE id = 'appr-a';";
            command.ExecuteNonQuery();
        }

        Assert.Null(store.Get("appr-a")!.RiskClass);
        Assert.Null(store.Get("appr-b")!.RiskClass);
        Assert.Equal(2, store.ListAll().Count);
        Assert.Equal(2, store.ListPage(new PageRequest(10, null)).Items.Count);
    }
}
