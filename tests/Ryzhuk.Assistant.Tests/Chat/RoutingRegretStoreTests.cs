using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>FEATR3: the redone-answer signal per router reason. Real SQLite in a temp dir, a clock only the test moves.</summary>
public sealed class RoutingRegretStoreTests : IDisposable
{
    private const string Sentinel = "SENTINEL-REGRET-5a1f27";
    private const string ConversationA = "conv-aaaaaaaaaaaa";
    private const string ConversationB = "conv-bbbbbbbbbbbb";
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-regret-" + Guid.NewGuid().ToString("n"));
    private readonly AdvanceableTimeProvider _clock = new(Start);
    private readonly AssistantDataPaths _paths;
    private readonly RoutingRegretStore _store;

    public RoutingRegretStoreTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new RoutingRegretStore(_paths, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private RoutingWeek Week() => _store.Aggregate(Start.AddDays(-1), Start.AddDays(1));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(119, 1)]
    [InlineData(120, 1)]
    [InlineData(121, 0)]
    public void Correction_WindowBoundary(int seconds, int expectedRedone)
    {
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.HardKeyword, null);
        _clock.Advance(TimeSpan.FromSeconds(seconds));

        _store.ObserveOwnerMessage(ConversationA, "No, sbagliato");

        var week = Week();
        Assert.True(week.Answers == 1 && week.Redone == expectedRedone, $"answers={week.Answers} redone={week.Redone} after {seconds}s");
    }

    [Fact]
    public void Correction_OnlyNextMessageSameConversation()
    {
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.HardKeyword, null);

        _store.ObserveOwnerMessage(ConversationB, "No");        // another conversation: nothing to correct there
        Assert.Equal(0, Week().Redone);
        _store.ObserveOwnerMessage(ConversationA, "Ciao");      // the next message is not a correction and consumes the turn
        _store.ObserveOwnerMessage(ConversationA, "No");        // too late: only the message right after counts
        Assert.Equal(0, Week().Redone);

        _store.RecordAnswer(ConversationA, "turn-2", RouteReasons.HardKeyword, null);
        _store.RecordAnswer(ConversationA, "turn-3", RouteReasons.SimpleQuestion, null); // the latest turn replaces turn-2
        _store.ObserveOwnerMessage(ConversationA, "riprova");

        var week = Week();
        Assert.Equal(3, week.Answers);
        Assert.Equal(1, week.Redone);
        Assert.Equal(1, Assert.Single(week.Reasons, r => r.Reason == RouteReasons.SimpleQuestion).Redone);
        Assert.Equal(0, Assert.Single(week.Reasons, r => r.Reason == RouteReasons.HardKeyword).Redone);
    }

    [Fact]
    public void Escalation_MarksRedone()
    {
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.LongQuestion, "appr-1");
        _store.RecordAnswer(ConversationB, "turn-2", RouteReasons.LongQuestion, null);
        _clock.Advance(TimeSpan.FromHours(5)); // no window for the escalation

        _store.MarkEscalated("appr-unknown");
        Assert.Equal(0, _store.Aggregate(Start.AddDays(-1), Start.AddDays(1)).Redone);
        _store.MarkEscalated("appr-1");
        _store.MarkEscalated("appr-1"); // idempotent

        var week = _store.Aggregate(Start.AddDays(-1), Start.AddDays(1));
        Assert.Equal(2, week.Answers);
        Assert.Equal(1, week.Redone);
    }

    [Fact]
    public void Aggregate_PerReason()
    {
        _store.RecordAnswer(ConversationA, "turn-0", RouteReasons.CodeRequest, null);       // at Start: excluded by (since, until]
        _clock.Advance(TimeSpan.FromHours(1));
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.SimpleQuestion, null);
        _store.ObserveOwnerMessage(ConversationA, "sbagliato");
        _store.RecordAnswer(ConversationB, "turn-2", RouteReasons.SimpleQuestion, null);
        _clock.Advance(TimeSpan.FromHours(1));
        _store.RecordAnswer(ConversationA, "turn-3", RouteReasons.HardKeyword, "appr-9");
        _store.MarkEscalated("appr-9");
        _store.RecordAnswer(ConversationB, "turn-4", RouteReasons.LongQuestion, null);       // at until: included
        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.RecordAnswer(ConversationA, "turn-5", RouteReasons.LongQuestion, null);       // after until: excluded

        var week = _store.Aggregate(Start, Start.AddHours(2));

        Assert.Equal(4, week.Answers);
        Assert.Equal(2, week.Redone);
        var expected = new[] { RouteReasons.HardKeyword, RouteReasons.LongQuestion, RouteReasons.SimpleQuestion }.Order(StringComparer.Ordinal).ToList();
        Assert.Equal(expected, week.Reasons.Select(r => r.Reason).ToList());
        Assert.Equal((1, 1), Pair(week, RouteReasons.HardKeyword));
        Assert.Equal((1, 0), Pair(week, RouteReasons.LongQuestion));
        Assert.Equal((2, 1), Pair(week, RouteReasons.SimpleQuestion));
        Assert.Empty(_store.Aggregate(Start.AddDays(-9), Start.AddDays(-8)).Reasons);
    }

    private static (int, int) Pair(RoutingWeek week, string reason)
    {
        var row = Assert.Single(week.Reasons, r => r.Reason == reason);
        return (row.Answers, row.Redone);
    }

    [Fact]
    public void NoTextStored()
    {
        var conversation = "conv-" + Sentinel;
        _store.RecordAnswer(conversation, "turn-1", RouteReasons.HardKeyword, "appr-1");
        _store.ObserveOwnerMessage(conversation, "No, sbagliato " + Sentinel);

        var columns = new List<string>();
        var cells = new List<string>();
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString()))
        {
            using var info = connection.CreateCommand();
            info.CommandText = "SELECT name FROM pragma_table_info('chat_route_regret')";
            using (var names = info.ExecuteReader())
            {
                while (names.Read())
                {
                    columns.Add(names.GetString(0));
                }
            }

            using var all = connection.CreateCommand();
            all.CommandText = "SELECT * FROM chat_route_regret";
            using var reader = all.ExecuteReader();
            while (reader.Read())
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    cells.Add(Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? "");
                }
            }
        }

        Assert.Equal(new[] { "turn_id", "reason", "redone", "answered_at", "approval_id" }.ToList(), columns);
        Assert.Equal(5, cells.Count);
        Assert.All(cells, cell =>
        {
            Assert.DoesNotContain(Sentinel, cell, StringComparison.Ordinal);
            Assert.DoesNotContain(conversation, cell, StringComparison.Ordinal);
        });
        Assert.Equal(1, Week().Redone);
    }

    [Fact]
    public void UnknownReason_Ignored()
    {
        _store.RecordAnswer(ConversationA, "turn-1", "free text " + Sentinel, null);
        _store.RecordAnswer(ConversationA, "turn-2", "", null);
        _store.ObserveOwnerMessage(ConversationA, "No");

        var week = Week();
        Assert.Equal(0, week.Answers);
        Assert.Empty(week.Reasons);
    }

    [Fact]
    public void Replay_And_Odd_Input_NeverThrow()
    {
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.HardKeyword, null);
        _store.RecordAnswer(ConversationA, "turn-1", RouteReasons.HardKeyword, null); // same turn twice: one row
        _store.ObserveOwnerMessage(ConversationA, "\0\0" + new string('x', 100_000));
        _store.ObserveOwnerMessage(ConversationA, "");
        _store.MarkEscalated("");
        _store.MarkEscalated("appr-\0-x");

        Assert.Equal(1, Week().Answers);
    }

    [Fact]
    public void Concurrent_Writers_AllRecorded()
    {
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        Parallel.For(0, 16, i =>
        {
            try
            {
                var conversation = $"conv-{i:d12}";
                _store.RecordAnswer(conversation, $"turn-{i}", RouteReasons.SimpleQuestion, $"appr-{i}");
                _store.ObserveOwnerMessage(conversation, "No");
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        });

        Assert.True(errors.IsEmpty, string.Join(" | ", errors.Select(e => e.Message)));
        var week = Week();
        Assert.Equal(16, week.Answers);
        Assert.Equal(16, week.Redone);
    }

    [Fact]
    public void ProductionDefaultClock_And_ReopenedStore()
    {
        var real = new RoutingRegretStore(_paths); // no injected clock: the system clock
        real.RecordAnswer(ConversationB, "turn-real", RouteReasons.SimpleQuestion, null);
        real.ObserveOwnerMessage(ConversationB, "No");

        var reopened = new RoutingRegretStore(_paths);
        var week = reopened.Aggregate(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.Equal(1, week.Answers);
        Assert.Equal(1, week.Redone);
    }
}
