using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>FIX-047a2: the additive <c>approval_id</c> column against a step table created before it.</summary>
public sealed class ExperimentRunStoreMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-exp-mig-" + Guid.NewGuid().ToString("n"));

    public ExperimentRunStoreMigrationTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void An_old_step_table_gets_the_column_and_its_rows_read_without_an_approval()
    {
        var paths = new AssistantDataPaths(_root);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE experiment_step_runs (experiment_id TEXT NOT NULL, step_index INTEGER NOT NULL, state TEXT NOT NULL, attempts INTEGER NOT NULL,
                    started_at TEXT, finished_at TEXT, outcome_code TEXT, idempotency_key TEXT, PRIMARY KEY (experiment_id, step_index));
                INSERT INTO experiment_step_runs VALUES ('exp-old', 0, 'waiting_approval', 1, NULL, NULL, 'approval_required', NULL);
                """;
            command.ExecuteNonQuery();
        }

        var store = new ExperimentRunStore(paths);
        _ = new ExperimentRunStore(paths);

        var row = Assert.Single(store.ListSteps("exp-old"));
        Assert.Equal(StepStates.WaitingApproval, row.State);
        Assert.Null(row.ApprovalId);
        store.SaveStep("exp-old", 0, StepStates.WaitingApproval, DateTimeOffset.UtcNow, approvalId: "appr-1");
        Assert.Equal("appr-1", Assert.Single(store.ListSteps("exp-old")).ApprovalId);
    }
}
