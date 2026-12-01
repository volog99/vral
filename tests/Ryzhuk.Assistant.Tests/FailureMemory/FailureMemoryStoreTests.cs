using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.FailureMemory;

/// <summary>TASK-016: the failure memory table, its upsert, redaction, search and declared retention.</summary>
public sealed class FailureMemoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 15, 8, 0, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-failure-memory-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly MutableClock _clock = new(Start);

    public FailureMemoryStoreTests()
    {
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), _dataRoot + "-work");
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private FailureMemoryStore NewStore(FailureMemoryOptions? options = null) =>
        new(_paths, CodingTaskRedactor.Default, options, _clock);

    private static FailureMemoryInput Input(
        string repository = "repo-a",
        string code = "task_failed",
        string message = "The coding task failed.",
        string sourceId = "ct-000000000001",
        bool retryable = false) =>
        new(FailureMemorySources.CodingTask, sourceId, repository, "claude_code", code, message, retryable);

    private static IReadOnlyList<FailureMemoryEntry> All(FailureMemoryStore store) =>
        store.Search(new FailureMemoryQuery(null, null, null, null, FailureMemoryStore.MaxLimit));

    [Fact]
    public void Record_FirstFailure_IsOpenWithOneAttempt()
    {
        var store = NewStore();

        store.Record(Input(retryable: true));

        var entry = Assert.Single(All(store));
        Assert.Equal("coding_task", entry.SourceType);
        Assert.Equal("ct-000000000001", entry.SourceId);
        Assert.Equal("repo-a", entry.RepositoryId);
        Assert.Equal("claude_code", entry.Provider);
        Assert.Equal("task_failed", entry.Code);
        Assert.Equal("The coding task failed.", entry.Message);
        Assert.True(entry.Retryable);
        Assert.Equal("open", entry.Status);
        Assert.Equal(1, entry.Attempts);
        Assert.Equal(Start, entry.FirstSeen);
        Assert.Equal(Start, entry.LastSeen);
        Assert.StartsWith("fm_", entry.Id, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_SameRepositoryAndCode_IncrementsAttemptsAndMarksRecurring()
    {
        var store = NewStore();
        store.Record(Input(sourceId: "ct-000000000001"));
        _clock.Advance(TimeSpan.FromHours(2));

        store.Record(Input(sourceId: "ct-000000000002", message: "A newer message."));

        var entry = Assert.Single(All(store));
        Assert.Equal(2, entry.Attempts);
        Assert.Equal("recurring", entry.Status);
        Assert.Equal("ct-000000000002", entry.SourceId);
        Assert.Equal("A newer message.", entry.Message);
        Assert.Equal(Start, entry.FirstSeen);
        Assert.Equal(Start.AddHours(2), entry.LastSeen);
    }

    [Fact]
    public void Record_DifferentRepositoryOrCode_KeepsSeparateRows()
    {
        var store = NewStore();

        store.Record(Input(repository: "repo-a"));
        store.Record(Input(repository: "repo-b"));
        store.Record(Input(repository: "repo-a", code: "task_timeout"));

        var entries = All(store);
        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Equal(1, e.Attempts));
        Assert.All(entries, e => Assert.Equal("open", e.Status));
    }

    [Fact]
    public void Record_SecretInTheMessage_IsRedactedAndNeverStored()
    {
        var store = NewStore();
        var secret = "ghp_" + new string('c', 36);

        store.Record(Input(message: $"Leaked {secret} in the log"));

        var entry = Assert.Single(All(store));
        Assert.DoesNotContain(secret, entry.Message, StringComparison.Ordinal);
        Assert.Contains("[REDACTED", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, RawDatabaseText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Record_LongMessage_IsCutAfterRedactionToTheLimit()
    {
        var store = NewStore();

        store.Record(Input(message: new string('x', 5_000)));

        Assert.Equal(FailureMemoryStore.MaxMessageLength, Assert.Single(All(store)).Message.Length);
    }

    [Fact]
    public void Record_AbsolutePathsAndNewlinesInTheMessage_AreScrubbed()
    {
        var store = NewStore();

        store.Record(Input(message: "Could not open C:\\Users\\owner\\secret.txt\nand /home/owner/.ssh/id_rsa or \\\\server\\share\\x"));

        var message = Assert.Single(All(store)).Message;
        Assert.DoesNotContain("owner", message, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", message, StringComparison.Ordinal);
        Assert.Contains("[path]", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Record_EmptyMessage_StoresRedactedMarker(string message)
    {
        var store = NewStore();

        store.Record(Input(message: message));

        Assert.Equal(FailureMemoryStore.RedactedMessage, Assert.Single(All(store)).Message);
    }

    [Theory]
    [InlineData("Task_Failed")]
    [InlineData("1code")]
    [InlineData("")]
    [InlineData("code with space")]
    public void Record_InvalidCode_IsRejectedAndWritesNothing(string code)
    {
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Record(Input(code: code)));

        Assert.Empty(All(store));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("bad\nid")]
    public void Record_InvalidRepositoryId_IsRejected(string repository)
    {
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Record(Input(repository: repository)));

        Assert.Empty(All(store));
    }

    [Fact]
    public void Record_UnknownSourceType_IsRejected()
    {
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Record(Input() with { SourceType = "other" }));
    }

    [Fact]
    public void Search_TextIsACaseInsensitiveSubstringOfCodeOrMessage()
    {
        var store = NewStore();
        store.Record(Input(code: "task_timeout", message: "The task exceeded its time limit."));
        store.Record(Input(code: "check_failed", message: "A required CHECK did not pass."));

        Assert.Equal(["task_timeout"], Search(store, text: "TIMEOUT"));
        Assert.Equal(["task_timeout"], Search(store, text: "time limit"));
        Assert.Equal(["check_failed"], Search(store, text: "required check"));
        Assert.Empty(Search(store, text: "nothing like this"));
    }

    [Theory]
    [InlineData("%", "check_failed")]
    [InlineData("100%", "check_failed")]
    [InlineData("10%", null)]
    [InlineData("a_b", "check_failed")]
    [InlineData("t_s", null)]
    [InlineData("task_%", null)]
    [InlineData("\\", null)]
    public void Search_LikeWildcardsInTheTextAreLiteral(string text, string? expectedCode)
    {
        var store = NewStore();
        store.Record(Input(code: "task_timeout", message: "The task exceeded its time limit."));
        store.Record(Input(code: "check_failed", message: "Progress 100% done, path a_b."));

        // A wildcard reading of "%", "10%", "t_s" or "task_%" would match a row; the literal reading matches only what is written.
        var hits = Search(store, text: text);

        Assert.Equal(expectedCode is null ? Array.Empty<string>() : new[] { expectedCode }, hits);
    }

    [Fact]
    public void Search_FiltersByRepositoryCodeAndStatus()
    {
        var store = NewStore();
        store.Record(Input(repository: "repo-a", code: "task_failed"));
        store.Record(Input(repository: "repo-a", code: "task_failed"));
        store.Record(Input(repository: "repo-b", code: "task_failed"));
        store.Record(Input(repository: "repo-a", code: "task_timeout"));

        Assert.Equal(2, store.Search(new FailureMemoryQuery(null, "repo-a", null, null, 50)).Count);
        Assert.Equal(2, store.Search(new FailureMemoryQuery(null, null, "task_failed", null, 50)).Count);
        Assert.Single(store.Search(new FailureMemoryQuery(null, null, null, "recurring", 50)));
        Assert.Equal(2, store.Search(new FailureMemoryQuery(null, null, null, "open", 50)).Count);
        Assert.Single(store.Search(new FailureMemoryQuery(null, "repo-a", "task_failed", "recurring", 50)));
        Assert.Empty(store.Search(new FailureMemoryQuery(null, "repo-b", null, "recurring", 50)));
    }

    [Fact]
    public void Search_IsNewestFirst_AndHonoursTheLimit()
    {
        var store = NewStore();
        for (var i = 0; i < 5; i++)
        {
            store.Record(Input(code: $"code_{i}"));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var entries = store.Search(new FailureMemoryQuery(null, null, null, null, 3));

        Assert.Equal(["code_4", "code_3", "code_2"], entries.Select(e => e.Code));
        Assert.Empty(store.Search(new FailureMemoryQuery(null, null, null, null, 0)));
        Assert.Equal(5, store.Search(new FailureMemoryQuery(null, null, null, null, 10_000)).Count);
    }

    [Fact]
    public void Search_SameInstantTies_AreBrokenByInsertionOrderNewestFirst()
    {
        var store = NewStore();
        for (var i = 0; i < 4; i++)
        {
            store.Record(Input(code: $"code_{i}"));
        }

        Assert.Equal(["code_3", "code_2", "code_1", "code_0"], All(store).Select(e => e.Code));
    }

    [Fact]
    public void Recent_ReturnsOnlyTheRepositoryNewestFirst()
    {
        var store = NewStore();
        store.Record(Input(repository: "repo-a", code: "first_one"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Record(Input(repository: "repo-b", code: "other_repo"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Record(Input(repository: "repo-a", code: "second_one"));

        Assert.Equal(["second_one", "first_one"], store.Recent("repo-a", 5).Select(e => e.Code));
        Assert.Equal(["second_one"], store.Recent("repo-a", 1).Select(e => e.Code));
        Assert.Empty(store.Recent("repo-c", 5));
    }

    [Fact]
    public void Retention_DefaultsAreTheDeclaredValues()
    {
        var options = new FailureMemoryOptions();

        Assert.Equal(180, options.RetentionDays);
        Assert.Equal(10_000, options.MaxRows);
    }

    [Fact]
    public void Retention_DeletesRowsNotSeenWithinTheRetentionDays_OnWrite()
    {
        var store = NewStore(new FailureMemoryOptions { RetentionDays = 30 });
        store.Record(Input(code: "old_failure"));
        store.Record(Input(code: "kept_failure"));
        _clock.Advance(TimeSpan.FromDays(29));
        store.Record(Input(code: "kept_failure"));
        Assert.Equal(2, All(store).Count);

        _clock.Advance(TimeSpan.FromDays(2));
        store.Record(Input(code: "fresh_failure"));

        Assert.DoesNotContain(All(store), e => e.Code == "old_failure");
        Assert.Equal(["fresh_failure", "kept_failure"], All(store).Select(e => e.Code));
    }

    [Fact]
    public void Retention_AFailureSeenAgainSurvivesBeyondTheRetentionOfItsFirstSighting()
    {
        var store = NewStore(new FailureMemoryOptions { RetentionDays = 30 });
        store.Record(Input(code: "persistent_failure"));
        for (var i = 0; i < 4; i++)
        {
            _clock.Advance(TimeSpan.FromDays(20));
            store.Record(Input(code: "persistent_failure"));
        }

        var entry = Assert.Single(All(store));
        Assert.Equal(5, entry.Attempts);
    }

    [Fact]
    public void Retention_KeepsAtMostMaxRows_DroppingTheLeastRecentlySeen()
    {
        var store = NewStore(new FailureMemoryOptions { MaxRows = 3 });
        for (var i = 0; i < 5; i++)
        {
            store.Record(Input(code: $"code_{i}"));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(["code_4", "code_3", "code_2"], All(store).Select(e => e.Code));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-1, 10)]
    public void Constructor_RejectsNonPositiveRetention(int days, int rows)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewStore(new FailureMemoryOptions { RetentionDays = days, MaxRows = rows }));
    }

    [Fact]
    public void Store_SurvivesReopening_AndKeepsTheUniqueRow()
    {
        NewStore().Record(Input());

        var reopened = NewStore();
        reopened.Record(Input());

        Assert.Equal(2, Assert.Single(All(reopened)).Attempts);
    }

    private static string[] Search(FailureMemoryStore store, string? text) =>
        store.Search(new FailureMemoryQuery(text, null, null, null, 50)).Select(e => e.Code).ToArray();

    private string RawDatabaseText()
    {
        SqliteConnection.ClearAllPools();
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(message || ' ' || code || ' ' || source_id || ' ' || repository_id, ' ') FROM failure_memory;";
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
