using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRequests;

/// <summary>FIX-047a2: the additive <c>paused_mission</c> migration against a database created by the schema before FIX-047a.</summary>
public sealed class OwnerRequestStoreMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-owner-requests-mig-" + Guid.NewGuid().ToString("n"));

    public OwnerRequestStoreMigrationTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void CreateOldSchemaWithOpenBlocker(AssistantDataPaths paths)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE owner_requests (
                id TEXT PRIMARY KEY, kind TEXT NOT NULL, what TEXT NOT NULL, why TEXT NOT NULL, steps_json TEXT NOT NULL, cost_eur REAL NOT NULL,
                benefit TEXT NOT NULL, deadline TEXT, fallback TEXT NOT NULL, blocker TEXT, mission_id TEXT, subject_id TEXT, evidence TEXT,
                evidence_hash TEXT NOT NULL, dedupe_key TEXT NOT NULL, status TEXT NOT NULL, answer_note TEXT, budget_zero INTEGER NOT NULL,
                created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, resolved_at TEXT
            );
            INSERT INTO owner_requests VALUES ('req-old000000001', 'human_action', 'Captcha', 'Serve', '["Apri il sito"]', 0, 'Vantaggio', NULL, 'Gratis',
                'captcha', 'mission-old', NULL, NULL, 'h', 'k', 'open', NULL, 0, 'assistant', '2026-10-01T09:00:00.0000000+00:00', '2026-10-01T09:00:00.0000000+00:00', NULL);
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task An_old_schema_gets_the_column_with_default_zero_and_old_rows_are_never_auto_resumed()
    {
        var paths = new AssistantDataPaths(_root);
        CreateOldSchemaWithOpenBlocker(paths);

        var store = new OwnerRequestStore(paths);
        _ = new OwnerRequestStore(paths);

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var info = connection.CreateCommand();
            info.CommandText = "SELECT dflt_value, \"notnull\" FROM pragma_table_info('owner_requests') WHERE name = 'paused_mission'";
            using var reader = info.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("0", reader.GetString(0));
            Assert.Equal(1, reader.GetInt32(1));
        }

        Assert.False(store.Get("req-old000000001")!.PausedMission);

        var missions = new FakePauser();
        var audit = new AuditLedger(paths);
        var service = new OwnerRequestService(store, audit, new TestClock(new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.Zero)), missions, new NullMemory());
        await service.MarkDoneAsync("req-old000000001", null, OwnerRequestActors.Owner);

        Assert.Empty(missions.Resumed);
        Assert.Contains(audit.ReadAll(), r => r.Action == "owner_request.mission_left_paused");
    }

    private sealed class FakePauser : IMissionPauser
    {
        public List<string> Resumed { get; } = [];

        public bool Exists(string missionId) => true;

        public bool Pause(string missionId, string reason) => true;

        public bool IsPausedForRequest(string missionId) => true;

        public Task<bool> ResumeAsync(string missionId, CancellationToken ct)
        {
            Resumed.Add(missionId);
            return Task.FromResult(true);
        }
    }

    private sealed class NullMemory : IRequestMemorySink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }
    }
}
