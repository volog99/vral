using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD3: the hash-chained, append-only coordinator journal (table <c>coord_journal</c>).</summary>
public sealed class CoordinatorJournalTests : IDisposable
{
    private const string Run = "r-0123456789abcdef";
    private const string OtherRun = "r-fedcba9876543210";
    private const string Node = "n-0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coordjournal-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly StepClock _clock = new(new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly CoordinatorJournal _journal;

    public CoordinatorJournalTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _journal = new CoordinatorJournal(_paths, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private SqliteConnection Open() =>
        SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private int Exec(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command.ExecuteNonQuery();
    }

    private void DropTriggers()
    {
        Exec("DROP TRIGGER IF EXISTS coord_journal_no_update");
        Exec("DROP TRIGGER IF EXISTS coord_journal_no_delete");
    }

    private void AppendThree(string run = Run)
    {
        _journal.Append(run, null, JournalEvents.RunCreated, new());
        _journal.Append(run, Node, JournalEvents.StepStarted, new(Code: "dispatch", Ref: "act:1", Attempt: 1));
        _journal.Append(run, Node, JournalEvents.StepFinished, new(Code: "ok", Cents: 250));
    }

    private long RowCount()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM coord_journal";
        return (long)command.ExecuteScalar()!;
    }

    [Fact]
    public void Appended_rows_read_back_in_order_and_the_chain_verifies()
    {
        var first = _journal.Append(Run, null, JournalEvents.RunCreated, new());
        _clock.Advance(TimeSpan.FromSeconds(5));
        var second = _journal.Append(Run, Node, JournalEvents.StepStarted, new(Code: "dispatch", Ref: "act:1.x-y", Cents: 12, Attempt: 2, PlanVersion: 3));
        _clock.Advance(TimeSpan.FromSeconds(5));
        _journal.Append(Run, Node, JournalEvents.StepFinished, new(Code: "ok"));

        var rows = _journal.Read(Run, 0, 50);

        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].Seq < rows[1].Seq && rows[1].Seq < rows[2].Seq, string.Join(",", rows.Select(r => r.Seq)));
        Assert.Equal(first.Seq, rows[0].Seq);
        Assert.Null(rows[0].NodeId);
        Assert.Equal(Node, rows[1].NodeId);
        Assert.Equal(second.Data, rows[1].Data);
        Assert.Equal(second.At, rows[1].At);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 9, 0, 5, TimeSpan.Zero), rows[1].At);
        Assert.Equal(JournalEvents.StepFinished, rows[2].Event);
        Assert.Equal(new ChainCheck(true, null), _journal.Verify(Run));
        Assert.Equal(3, _journal.All(Run).Count);
        Assert.Equal(2, _journal.Read(Run, rows[0].Seq, 50).Count);
        Assert.Single(_journal.Read(Run, 0, 1));
    }

    [Fact]
    public void Update_is_rejected_by_the_trigger()
    {
        _journal.Append(Run, null, JournalEvents.RunCreated, new());

        var ex = Assert.Throws<SqliteException>(() => Exec("UPDATE coord_journal SET event='notice'"));

        Assert.Contains("append-only", ex.Message, StringComparison.Ordinal);
        Assert.Equal(JournalEvents.RunCreated, _journal.All(Run)[0].Event);
    }

    [Fact]
    public void Delete_is_rejected_by_the_trigger()
    {
        _journal.Append(Run, null, JournalEvents.RunCreated, new());

        var ex = Assert.Throws<SqliteException>(() => Exec("DELETE FROM coord_journal"));

        Assert.Contains("append-only", ex.Message, StringComparison.Ordinal);
        Assert.Single(_journal.All(Run));
    }

    [Fact]
    public void A_row_edited_with_triggers_dropped_breaks_the_chain_at_that_seq()
    {
        AppendThree();
        var seq2 = _journal.All(Run)[1].Seq;
        DropTriggers();

        Exec("UPDATE coord_journal SET data_json = $d WHERE seq = $s", ("$d", "{\"code\":\"forged\"}"), ("$s", seq2));

        Assert.Equal(new ChainCheck(false, seq2), _journal.Verify(Run));
    }

    [Fact]
    public void A_row_whose_prev_hash_is_rewritten_breaks_the_chain_at_that_seq()
    {
        AppendThree();
        var seq3 = _journal.All(Run)[2].Seq;
        DropTriggers();

        Exec("UPDATE coord_journal SET prev_hash = $p WHERE seq = $s", ("$p", new string('1', 64)), ("$s", seq3));

        Assert.Equal(new ChainCheck(false, seq3), _journal.Verify(Run));
    }

    [Fact]
    public void The_stored_hash_is_the_sha256_of_prev_seq_run_node_event_data_and_at()   // known answer: every column of the row is under the hash
    {
        AppendThree();
        var rows = new List<(long Seq, string Run, string? Node, string Event, string Data, string At, string Prev, string Hash)>();
        using (var connection = Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT seq, run_id, node_id, event, data_json, at, prev_hash, hash FROM coord_journal ORDER BY seq ASC";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6), reader.GetString(7)));
            }
        }

        Assert.Equal(3, rows.Count);
        Assert.Equal((Run, Node, JournalEvents.StepStarted), (rows[1].Run, rows[1].Node, rows[1].Event));
        Assert.Equal(new string('0', 64), rows[0].Prev);
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.At), "a journal row has no timestamp"));
        foreach (var r in rows)
        {
            var text = string.Join('\n', r.Prev, r.Seq.ToString(CultureInfo.InvariantCulture), r.Run, r.Node ?? string.Empty, r.Event, r.Data, r.At);
            var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            Assert.True(expected == r.Hash, $"seq {r.Seq} ({r.Event}): stored hash {r.Hash}, expected {expected}");
        }

        Assert.Equal(rows[0].Hash, rows[1].Prev);
        Assert.Equal(rows[1].Hash, rows[2].Prev);
    }

    [Theory]
    [InlineData("event")]
    [InlineData("node_id")]
    [InlineData("at")]
    public void A_row_whose_event_node_or_time_is_rewritten_breaks_the_chain_at_that_seq(string column)
    {
        AppendThree();
        var seq2 = _journal.All(Run)[1].Seq;
        DropTriggers();

        var changed = column switch
        {
            "event" => Exec("UPDATE coord_journal SET event = $v WHERE seq = $s", ("$v", JournalEvents.StepFinished), ("$s", seq2)),
            "node_id" => Exec("UPDATE coord_journal SET node_id = $v WHERE seq = $s", ("$v", "n-fedcba9876543210"), ("$s", seq2)),
            _ => Exec("UPDATE coord_journal SET at = $v WHERE seq = $s", ("$v", "2031-01-01T00:00:00.0000000+00:00"), ("$s", seq2)),
        };

        Assert.Equal(1, changed);
        Assert.Equal(new ChainCheck(false, seq2), _journal.Verify(Run));
    }

    [Fact]
    public void Deleting_the_tail_rows_breaks_the_chain_through_the_head_table()
    {
        AppendThree();
        var last = _journal.All(Run)[2].Seq;
        DropTriggers();

        Exec("DELETE FROM coord_journal WHERE seq = $s", ("$s", last));

        var check = _journal.Verify(Run);
        Assert.False(check.Ok, "a truncated tail must not verify");
        Assert.Equal(2, _journal.All(Run).Count);
    }

    [Fact]
    public void Deleting_every_row_and_the_head_of_an_existing_run_fails_verify()
    {
        AppendThree();
        DropTriggers();

        Exec("DELETE FROM coord_journal WHERE run_id = $run", ("$run", Run));
        Exec("DELETE FROM coord_journal_head WHERE run_id = $run", ("$run", Run));

        Assert.Equal(0, RowCount());
        Assert.False(_journal.Verify(Run).Ok, "an empty chain is never valid");
    }

    [Fact]
    public void A_run_with_no_rows_and_no_head_never_verifies()
    {
        Assert.Equal(new ChainCheck(false, null), _journal.Verify(Run));
    }

    [Fact]
    public void Chains_are_per_run()
    {
        AppendThree();
        AppendThree(OtherRun);
        DropTriggers();

        Exec("UPDATE coord_journal SET data_json = $d WHERE run_id = $run", ("$d", "{\"code\":\"forged\"}"), ("$run", OtherRun));

        Assert.True(_journal.Verify(Run).Ok);
        Assert.False(_journal.Verify(OtherRun).Ok);
        Assert.Equal(3, _journal.All(Run).Count);
        Assert.All(_journal.All(Run), e => Assert.Equal(Run, e.RunId));
    }

    [Theory]
    [InlineData("Code", "has space")]
    [InlineData("Code", "UPPER")]
    [InlineData("Code", "ok\n")]
    [InlineData("Code", "")]
    [InlineData("Code", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("Ref", "a/b\\c")]
    [InlineData("Ref", "x\0")]
    [InlineData("Ref", "C:\\Users\\someone\\secret.txt")]
    [InlineData("Ref", "caf\u00e9")]
    public void Free_text_is_refused_by_the_closed_schema(string field, string value)
    {
        var data = field == "Code" ? new JournalData(Code: value) : new JournalData(Ref: value);

        Assert.Throws<ArgumentException>(() => _journal.Append(Run, null, JournalEvents.Notice, data));

        Assert.Equal(0, RowCount());
    }

    [Theory]
    [InlineData(-1L, null, null)]
    [InlineData(BudgetMoney.MaxCents + 1, null, null)]
    [InlineData(null, -1, null)]
    [InlineData(null, 101, null)]
    [InlineData(null, null, 0)]
    [InlineData(null, null, 10001)]
    public void Numbers_outside_the_closed_schema_are_refused(long? cents, int? attempt, int? planVersion)
    {
        Assert.Throws<ArgumentException>(() => _journal.Append(Run, null, JournalEvents.Notice, new(Cents: cents, Attempt: attempt, PlanVersion: planVersion)));

        Assert.Equal(0, RowCount());
    }

    [Fact]
    public void Numbers_at_the_edges_of_the_closed_schema_are_accepted()
    {
        _journal.Append(Run, null, JournalEvents.RunCreated, new(Cents: BudgetMoney.MaxCents, Attempt: 100, PlanVersion: 10000));
        _journal.Append(Run, null, JournalEvents.Notice, new(Cents: 0, Attempt: 0, PlanVersion: 1, Code: new string('a', 40), Ref: new string('R', 80)));

        Assert.Equal(new ChainCheck(true, null), _journal.Verify(Run));
    }

    [Fact]
    public void Unknown_event_and_malformed_run_id_are_refused()
    {
        Assert.Throws<ArgumentException>(() => _journal.Append(Run, null, "free text event", new()));
        Assert.Throws<ArgumentException>(() => _journal.Append(Run, null, "RUN_CREATED", new()));
        Assert.Throws<ArgumentException>(() => _journal.Append("r-0123456789ABCDEF", null, JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Append("r-0123456789abcde", null, JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Append("r-0123456789abcdef\n", null, JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Append(Run, "n-xyz", JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Append(Run, "r-0123456789abcdef", JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Append("", null, JournalEvents.Notice, new()));
        Assert.Throws<ArgumentException>(() => _journal.Read("../etc", 0, 10));
        Assert.Throws<ArgumentException>(() => _journal.Verify("nope"));

        Assert.Equal(0, RowCount());
    }

    [Fact]
    public void Every_listed_event_is_accepted_and_the_list_is_the_closed_set()
    {
        foreach (var evt in JournalEvents.All)
        {
            _journal.Append(Run, null, evt, new());
        }

        Assert.Equal(10, JournalEvents.All.Count);
        Assert.Equal(JournalEvents.All, _journal.All(Run).Select(e => e.Event).ToList());
        Assert.True(_journal.Verify(Run).Ok);
    }

    [Fact]
    public void Concurrent_appends_to_one_run_keep_a_valid_chain_with_distinct_seqs()
    {
        var errors = new List<Exception>();
        var workers = Enumerable.Range(0, 16).Select(i => new Thread(() =>
        {
            try
            {
                _journal.Append(Run, null, JournalEvents.Notice, new(Attempt: i));
            }
            catch (Exception ex)
            {
                lock (errors) { errors.Add(ex); }
            }
        })).ToList();

        workers.ForEach(t => t.Start());
        workers.ForEach(t => t.Join());

        Assert.True(errors.Count == 0, string.Join(" | ", errors.Select(e => e.Message)));
        var rows = _journal.All(Run);
        Assert.Equal(16, rows.Count);
        Assert.Equal(16, rows.Select(r => r.Seq).Distinct().Count());
        Assert.Equal(new ChainCheck(true, null), _journal.Verify(Run));
    }

    [Fact]
    public void The_stored_payload_is_a_closed_snake_case_object_without_nulls_and_without_secrets()
    {
        _journal.Append(Run, Node, JournalEvents.StepFinished, new(Code: "ok", Cents: 7, PlanVersion: 2));

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data_json FROM coord_journal";
        var json = (string)command.ExecuteScalar()!;

        Assert.Equal("{\"code\":\"ok\",\"cents\":7,\"plan_version\":2}", json);
    }

    [Fact]
    public void A_journal_reopened_on_the_same_database_continues_the_same_chain()
    {
        AppendThree();

        var reopened = new CoordinatorJournal(_paths, _clock);
        reopened.Append(Run, null, JournalEvents.RunState, new(Code: "active"));

        Assert.Equal(4, reopened.All(Run).Count);
        Assert.Equal(new ChainCheck(true, null), reopened.Verify(Run));
    }

    private sealed class StepClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
