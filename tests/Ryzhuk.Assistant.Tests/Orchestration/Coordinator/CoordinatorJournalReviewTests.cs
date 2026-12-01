using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

public sealed class CoordinatorJournalReviewTests : IDisposable
{
    private const string Run = "r-0123456789abcdef";
    private const string Node = "n-0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-probe-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly CoordinatorJournal _journal;

    public CoordinatorJournalReviewTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _journal = new CoordinatorJournal(_paths, TimeProvider.System);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "probe")]
    private void Exec(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private void AppendThreeAndDropTriggers()
    {
        _journal.Append(Run, null, JournalEvents.RunCreated, new());
        _journal.Append(Run, Node, JournalEvents.StepStarted, new(Code: "dispatch", Attempt: 1));
        _journal.Append(Run, Node, JournalEvents.StepFinished, new(Code: "ok", Cents: 250));
        Exec("DROP TRIGGER IF EXISTS coord_journal_no_update");
        Exec("DROP TRIGGER IF EXISTS coord_journal_no_delete");
    }

    [Fact]
    public void Probe_A_deleting_a_middle_row_breaks_the_chain_at_the_next_seq()
    {
        AppendThreeAndDropTriggers();
        var rows = _journal.All(Run);
        Exec("DELETE FROM coord_journal WHERE seq = $s", ("$s", rows[1].Seq));
        Assert.Equal(new ChainCheck(false, rows[2].Seq), _journal.Verify(Run));
    }

    [Fact]
    public void Probe_B_zero_rows_with_a_genesis_head_never_verifies()
    {
        AppendThreeAndDropTriggers();
        Exec("DELETE FROM coord_journal WHERE run_id = $run", ("$run", Run));
        Exec("UPDATE coord_journal_head SET head_hash = $h, row_count = 0 WHERE run_id = $run", ("$h", new string('0', 64)), ("$run", Run));
        Assert.False(_journal.Verify(Run).Ok);
    }

    [Fact]
    public void Probe_C_two_instances_appending_concurrently_keep_one_valid_chain()
    {
        var second = new CoordinatorJournal(_paths, TimeProvider.System);
        var errors = new List<string>();
        using var barrier = new Barrier(16);
        var workers = Enumerable.Range(0, 16).Select(i => new Thread(() =>
        {
            var journal = i % 2 == 0 ? _journal : second;
            barrier.SignalAndWait();
            for (var k = 0; k < 5; k++)
            {
                try
                {
                    journal.Append(Run, null, JournalEvents.Notice, new(Attempt: k));
                }
                catch (SqliteException ex)
                {
                    lock (errors) { errors.Add(ex.SqliteErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                }
            }
        })).ToList();
        workers.ForEach(t => t.Start());
        workers.ForEach(t => t.Join());
        Assert.True(errors.Count == 0, "errors: " + string.Join(",", errors));
        Assert.Equal(80, _journal.All(Run).Count);
        Assert.Equal(new ChainCheck(true, null), _journal.Verify(Run));
    }
}
