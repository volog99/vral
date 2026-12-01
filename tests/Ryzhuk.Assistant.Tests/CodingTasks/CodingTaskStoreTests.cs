using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 6, spec §2/§3.2/§8 #20: the coding-task model, SQLite store (conditional
/// compare-and-set transitions), state machine and paths.
/// </summary>
public sealed class CodingTaskStoreTests : IDisposable
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private static readonly DateTimeOffset Created = new(2026, 10, 14, 8, 30, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-coding-task-store-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly SqliteCodingTaskStore _store;

    public CodingTaskStoreTests()
    {
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), _dataRoot + "-work");
        _store = new SqliteCodingTaskStore(_paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }

        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static CodingTaskRecord NewRecord(string? id = null, string prompt = "Fix the bug") =>
        CodingTaskRecord.CreatePending(id ?? CodingTaskIds.New(), prompt, "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", Created);

    private static CodingTaskRecord NewScopedRecord(string[]? allowed, string[]? forbidden) =>
        CodingTaskRecord.CreatePending(
            CodingTaskIds.New(), "Fix the bug", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", Created, allowed, forbidden);

    /// <summary>
    /// Inserts a task. Insert only accepts PendingApproval, so any other starting status is seeded with a raw UPDATE
    /// (what a legitimate earlier run of the pipeline would have left behind).
    /// </summary>
    private CodingTaskRecord Insert(CodingTaskStatus status = CodingTaskStatus.PendingApproval, string prompt = "Fix the bug", Func<CodingTaskRecord, CodingTaskRecord>? configure = null)
    {
        var record = NewRecord(prompt: prompt);
        if (configure is not null)
        {
            record = configure(record);
        }

        _store.Insert(record);
        if (status != CodingTaskStatus.PendingApproval)
        {
            SeedStatus(record.Id, status);
            record = record with { Status = status };
        }

        return record;
    }

    private void SeedStatus(string id, CodingTaskStatus status)
    {
        using var connection = SqliteConnectionFactory.Open(RawConnectionString());
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coding_tasks SET status = $status WHERE id = $id;";
        command.Parameters.AddWithValue("$status", status.ToString());
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    // Pooling off so the file handle is released on Dispose and the temp directory can be deleted.
    private string RawConnectionString() => new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString();

    private string RawStatus(string id)
    {
        using var connection = SqliteConnectionFactory.Open(RawConnectionString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT status FROM coding_tasks WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return (string)command.ExecuteScalar()!;
    }

    // ---- Model / ids ---------------------------------------------------------------------

    [Fact]
    public void Ids_NewMatchesFormat_AndAreUnique()
    {
        var ids = Enumerable.Range(0, 200).Select(_ => CodingTaskIds.New()).ToList();

        Assert.All(ids, id => Assert.Matches(@"^ct-[0-9a-f]{12}\z", id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("ct-0123456789ab", true)]
    [InlineData("ct-0123456789ab\n", false)]
    [InlineData("ct-0123456789AB", false)]
    [InlineData("ct-0123456789a", false)]
    [InlineData("ct-0123456789abc", false)]
    [InlineData("xx-0123456789ab", false)]
    [InlineData("ct-../../etc/pwd", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Ids_IsValid_IsStrict(string? id, bool expected)
    {
        Assert.Equal(expected, CodingTaskIds.IsValid(id));
    }

    [Fact]
    public void CreatePending_BindsNonEmptyResourceHash_ThatMatchesRunHash()
    {
        var record = NewRecord();

        Assert.Equal(
            CodingTaskHashing.RunHash(record.Prompt, record.RepositoryId, record.BaseSha, record.Provider, record.Limits),
            record.ResourceHash);
        Assert.Equal(CodingTaskStatus.PendingApproval, record.Status);
        Assert.True(record.HasConsistentResourceHash());
        Assert.False(record.PromotionBlocked);
        Assert.Empty(record.SensitiveFlags);
    }

    [Fact]
    public void HasConsistentResourceHash_FalseWhenPayloadTampered()
    {
        var record = NewRecord();

        Assert.False((record with { Prompt = "Fix the other bug" }).HasConsistentResourceHash());
        Assert.False((record with { BaseSha = "0123456789abcdef0123456789abcdef01234568" }).HasConsistentResourceHash());
        Assert.False((record with { Limits = record.Limits with { AllowBuildTest = true } }).HasConsistentResourceHash());
        Assert.False((record with { ResourceHash = new string('0', 64) }).HasConsistentResourceHash());
    }

    [Fact]
    public void Status_SerializesAsSnakeCaseString()
    {
        Assert.Equal("\"promotion_pending\"", JsonSerializer.Serialize(CodingTaskStatus.PromotionPending));
        Assert.Equal("\"pending_approval\"", JsonSerializer.Serialize(CodingTaskStatus.PendingApproval));
        Assert.Equal("\"timed_out\"", JsonSerializer.Serialize(CodingTaskStatus.TimedOut));
        Assert.Equal(CodingTaskStatus.PromotionPending, JsonSerializer.Deserialize<CodingTaskStatus>("\"promotion_pending\""));

        foreach (var status in Enum.GetValues<CodingTaskStatus>())
        {
            var json = JsonSerializer.Serialize(status);
            Assert.Matches("^\"[a-z_]+\"$", json);
            Assert.Equal(status, JsonSerializer.Deserialize<CodingTaskStatus>(json));
        }
    }

    // ---- Insert / Get / List -------------------------------------------------------------

    [Fact]
    public void Insert_Get_RoundTripsEveryField()
    {
        var record = NewRecord(prompt: "Prompt with ünïcode, \"quotes\", and\r\nnewlines") with
        {
            ErrorCode = "host_tamper_suspected",
            PromotionApprovalId = "ap-2",
            PatchSha256 = new string('a', 64),
            PatchBytes = 1234,
            FilesChanged = 3,
            ExitCode = 0,
            Duration = TimeSpan.FromSeconds(95.5),
            InputTokens = 100,
            OutputTokens = 200,
            EstimatedCostUsd = 0.1234m,
            NumTurns = 7,
            ResultExcerpt = "done",
            UpdatedAt = Created.AddMinutes(5),
            WriteTreeId = "tree0123",
            SensitiveFlags = ["env_file", "private_key"],
            TripwireFindings = "settings changed",
            PromotionBlocked = true,
            PatchFiles = ["src/a.cs", "docs/b.md"],
            Limits = new CodingTaskLimits(TimeSpan.FromMinutes(12), 30, null, 1_000_000, 100, true),
        };
        record = record with { ResourceHash = CodingTaskHashing.RunHash(record.Prompt, record.RepositoryId, record.BaseSha, record.Provider, record.Limits) };

        _store.Insert(record);
        SeedStatus(record.Id, CodingTaskStatus.Quarantined);
        record = record with { Status = CodingTaskStatus.Quarantined };
        var loaded = _store.Get(record.Id);

        Assert.NotNull(loaded);
        Assert.Equal(record with { SensitiveFlags = [], PatchFiles = null }, loaded with { SensitiveFlags = [], PatchFiles = null });
        Assert.Equal(record.SensitiveFlags, loaded.SensitiveFlags);
        Assert.Equal(record.PatchFiles, loaded.PatchFiles);
        Assert.Equal(record.Limits, loaded.Limits);
        Assert.True(loaded.HasConsistentResourceHash());
    }

    [Fact]
    public void Insert_Get_RoundTripsNullableFieldsAsNull()
    {
        var record = NewRecord();
        _store.Insert(record);

        var loaded = _store.Get(record.Id)!;

        Assert.Null(loaded.ErrorCode);
        Assert.Null(loaded.PromotionApprovalId);
        Assert.Null(loaded.PatchSha256);
        Assert.Null(loaded.PatchBytes);
        Assert.Null(loaded.FilesChanged);
        Assert.Null(loaded.ExitCode);
        Assert.Null(loaded.Duration);
        Assert.Null(loaded.EstimatedCostUsd);
        Assert.Null(loaded.WriteTreeId);
        Assert.Null(loaded.TripwireFindings);
        Assert.Equal(CodingTaskLimits.Default, loaded.Limits);
        Assert.Equal(record.CreatedAt, loaded.CreatedAt);
    }

    [Fact]
    public void Insert_PersistsAcrossStoreInstances()
    {
        var record = Insert();

        var reopened = new SqliteCodingTaskStore(_paths);

        Assert.Equal(record.Id, reopened.Get(record.Id)?.Id);
    }

    [Fact]
    public void Schema_MissingLaterColumn_IsAddedOnOpen_WithoutLosingRows()
    {
        var record = Insert();
        using (var connection = SqliteConnectionFactory.Open(RawConnectionString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "ALTER TABLE coding_tasks DROP COLUMN tripwire_findings;";
            drop.ExecuteNonQuery();
        }

        var reopened = new SqliteCodingTaskStore(_paths);

        var loaded = reopened.Get(record.Id);
        Assert.NotNull(loaded);
        Assert.Null(loaded.TripwireFindings);
        Assert.True(reopened.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued, r => r with { TripwireFindings = "x" }));
        Assert.Equal("x", reopened.Get(record.Id)!.TripwireFindings);
    }

    [Fact]
    public void PathScope_RoundTrips_AndKeepsNullDistinctFromEmpty()
    {
        var scoped = NewScopedRecord(["docs/**", "README.md"], ["docs/secret"]);
        var emptyAllowed = NewScopedRecord([], null);
        var unscoped = NewRecord();
        _store.Insert(scoped);
        _store.Insert(emptyAllowed);
        _store.Insert(unscoped);

        var reopened = new SqliteCodingTaskStore(_paths);

        Assert.Equal(["docs/**", "README.md"], reopened.Get(scoped.Id)!.AllowedPaths);
        Assert.Equal(["docs/secret"], reopened.Get(scoped.Id)!.ForbiddenPaths);
        Assert.Empty(reopened.Get(emptyAllowed.Id)!.AllowedPaths!);
        Assert.Null(reopened.Get(emptyAllowed.Id)!.ForbiddenPaths);
        Assert.Null(reopened.Get(unscoped.Id)!.AllowedPaths);
        Assert.Null(reopened.Get(unscoped.Id)!.ForbiddenPaths);
        Assert.All(new[] { scoped, emptyAllowed, unscoped }, r => Assert.True(reopened.Get(r.Id)!.HasConsistentResourceHash()));
    }

    [Fact]
    public void Schema_RecordsFromBeforeThePathScope_LoadWithoutIt_AndStayUsable()
    {
        var record = Insert();
        using (var connection = SqliteConnectionFactory.Open(RawConnectionString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "ALTER TABLE coding_tasks DROP COLUMN allowed_paths_json; ALTER TABLE coding_tasks DROP COLUMN forbidden_paths_json;";
            drop.ExecuteNonQuery();
        }

        var reopened = new SqliteCodingTaskStore(_paths);

        var loaded = reopened.Get(record.Id)!;
        Assert.Null(loaded.AllowedPaths);
        Assert.Null(loaded.ForbiddenPaths);
        Assert.True(loaded.HasConsistentResourceHash());
        Assert.True(reopened.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued));
    }

    [Fact]
    public void Insert_PathScopeNotBoundByTheResourceHash_Throws()
    {
        var scoped = NewScopedRecord(["docs/**"], null);

        Assert.Throws<ArgumentException>(() => _store.Insert(scoped with { AllowedPaths = ["**"] }));
        Assert.Throws<ArgumentException>(() => _store.Insert(scoped with { AllowedPaths = null }));
    }

    [Fact]
    public void Insert_DuplicateId_Throws()
    {
        var record = Insert();

        Assert.Throws<SqliteException>(() => _store.Insert(record));
    }

    [Theory]
    [InlineData(CodingTaskStatus.Queued)]
    [InlineData(CodingTaskStatus.Running)]
    [InlineData(CodingTaskStatus.Quarantined)]
    [InlineData(CodingTaskStatus.PromotionPending)]
    [InlineData(CodingTaskStatus.Adopted)]
    [InlineData(CodingTaskStatus.Failed)]
    [InlineData((CodingTaskStatus)99)]
    public void Insert_StatusOtherThanPendingApproval_Throws_AndStoresNothing(CodingTaskStatus status)
    {
        // A task can only enter the pipeline through the run approval; it must not be created already approved or promoted.
        var record = NewRecord() with { Status = status };

        Assert.Throws<ArgumentException>(() => _store.Insert(record));
        Assert.Empty(_store.List(10));
        Assert.Null(_store.Get(record.Id));
    }

    [Fact]
    public void LoneSurrogate_IsRejectedWithDefinedExceptionType_EverywhereTheHashIsBuilt()
    {
        const string Broken = "fix \uD800 bug";
        var valid = NewRecord();

        Assert.Throws<ArgumentException>(() =>
            CodingTaskRecord.CreatePending(CodingTaskIds.New(), Broken, "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", Created));
        Assert.Throws<ArgumentException>(() =>
            CodingTaskRecord.CreatePending(CodingTaskIds.New(), "p", "repo\uDC00", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", Created));

        var tampered = valid with { Prompt = Broken };
        Assert.False(tampered.HasConsistentResourceHash());
        Assert.Throws<ArgumentException>(() => _store.Insert(tampered));
        Assert.Empty(_store.List(10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ct-123")]
    [InlineData("ct-0123456789AB")]
    [InlineData("ct-0123456789ab\n")]
    [InlineData("../../x")]
    public void Insert_InvalidId_Throws_AndStoresNothing(string id)
    {
        var record = NewRecord(CodingTaskIds.New()) with { Id = id };

        Assert.Throws<ArgumentException>(() => _store.Insert(record));
        Assert.Empty(_store.List(10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public void Insert_ResourceHashEmptyOrInconsistent_Throws(string hash)
    {
        // An empty ResourceRef/hash would make the approval layer treat the item as non-strict legacy.
        var record = NewRecord() with { ResourceHash = hash };

        Assert.Throws<ArgumentException>(() => _store.Insert(record));
        Assert.Empty(_store.List(10));
    }

    [Fact]
    public void Insert_EmptyRunApprovalId_Throws()
    {
        var record = NewRecord() with { RunApprovalId = "" };

        Assert.Throws<ArgumentException>(() => _store.Insert(record));
    }

    [Fact]
    public void Get_UnknownOrInvalidId_ReturnsNull()
    {
        Assert.Null(_store.Get(CodingTaskIds.New()));
        Assert.Null(_store.Get("' OR 1=1 --"));
        Assert.Null(_store.Get(""));
    }

    [Fact]
    public void List_NewestFirst_HonoursLimit()
    {
        var first = NewRecord() with { CreatedAt = Created };
        var second = NewRecord() with { CreatedAt = Created.AddMinutes(1) };
        var third = NewRecord() with { CreatedAt = Created.AddMinutes(2) };
        _store.Insert(first);
        _store.Insert(third);
        _store.Insert(second);

        Assert.Equal([third.Id, second.Id, first.Id], _store.List(10).Select(r => r.Id));
        Assert.Equal([third.Id, second.Id], _store.List(2).Select(r => r.Id));
        Assert.Empty(_store.List(0));
    }

    [Fact]
    public void SqlInjectionInTextFields_IsStoredVerbatim_AndNeverExecuted()
    {
        const string Evil = "'); DROP TABLE coding_tasks; --";
        var record = NewRecord(prompt: Evil) with
        {
            ErrorCode = Evil,
            ResultExcerpt = Evil,
            TripwireFindings = Evil,
            SensitiveFlags = [Evil],
            RepositoryId = Evil,
        };
        record = record with { ResourceHash = CodingTaskHashing.RunHash(record.Prompt, record.RepositoryId, record.BaseSha, record.Provider, record.Limits) };

        _store.Insert(record);
        var loaded = _store.Get(record.Id)!;

        Assert.Equal(Evil, loaded.Prompt);
        Assert.Equal(Evil, loaded.ErrorCode);
        Assert.Equal(Evil, loaded.ResultExcerpt);
        Assert.Equal(Evil, loaded.TripwireFindings);
        Assert.Equal([Evil], loaded.SensitiveFlags);
        Assert.Equal(Evil, loaded.RepositoryId);

        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued, r => r with { ErrorCode = Evil }));
        Assert.False(_store.TryTransition("x' OR '1'='1", CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued));
        Assert.Single(_store.List(10));
        Assert.Equal(Evil, _store.Get(record.Id)!.ErrorCode);
    }

    // ---- TryTransition -------------------------------------------------------------------

    [Fact]
    public void TryTransition_WrongFrom_ReturnsFalse_StatusUnchanged()
    {
        var record = Insert();
        var mutateCalls = 0;

        var moved = _store.TryTransition(record.Id, CodingTaskStatus.Queued, CodingTaskStatus.Preparing, r =>
        {
            mutateCalls++;
            return r with { ErrorCode = "should_not_apply" };
        });

        Assert.False(moved);
        Assert.Equal(0, mutateCalls);
        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.PendingApproval, after.Status);
        Assert.Null(after.ErrorCode);
        Assert.Equal(record.UpdatedAt, after.UpdatedAt);
    }

    [Fact]
    public void TryTransition_UnknownId_ReturnsFalse()
    {
        Assert.False(_store.TryTransition(CodingTaskIds.New(), CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued));
    }

    [Fact]
    public void TryTransition_DisallowedEdge_ReturnsFalse_EvenWhenFromMatches()
    {
        var record = Insert();

        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Adopted));
        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Running));
        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.PendingApproval));
        Assert.Equal(CodingTaskStatus.PendingApproval, _store.Get(record.Id)!.Status);
    }

    [Fact]
    public void TryTransition_Success_SetsStatus_AppliesMutation_AndTouchesUpdatedAt()
    {
        var record = Insert(CodingTaskStatus.Running);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var moved = _store.TryTransition(record.Id, CodingTaskStatus.Running, CodingTaskStatus.Collecting, r => r with
        {
            ExitCode = 0,
            Duration = TimeSpan.FromSeconds(3),
            ResultExcerpt = "ok",
            SensitiveFlags = ["env_file"],
        });

        Assert.True(moved);
        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Collecting, after.Status);
        Assert.Equal(0, after.ExitCode);
        Assert.Equal(TimeSpan.FromSeconds(3), after.Duration);
        Assert.Equal("ok", after.ResultExcerpt);
        Assert.Equal(["env_file"], after.SensitiveFlags);
        Assert.True(after.UpdatedAt > before, "UpdatedAt must be set by the store on every transition");
        Assert.Equal(record.CreatedAt, after.CreatedAt);
        Assert.Equal(CodingTaskStatus.Collecting.ToString(), RawStatus(record.Id));
    }

    [Fact]
    public void TryTransition_WithoutMutate_OnlyChangesStatus()
    {
        var record = Insert();

        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued));

        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Queued, after.Status);
        Assert.Equal(record with { Status = CodingTaskStatus.Queued, UpdatedAt = after.UpdatedAt }, after with { SensitiveFlags = record.SensitiveFlags });
    }

    [Fact]
    public void TryTransition_MutateCannotChangeStatus_StoreForcesTarget()
    {
        var record = Insert();

        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued,
            r => r with { Status = CodingTaskStatus.Adopted }));

        Assert.Equal(CodingTaskStatus.Queued, _store.Get(record.Id)!.Status);
    }

    public static TheoryData<string> ImmutableFieldMutations()
    {
        var data = new TheoryData<string>();
        foreach (var field in new[] { "Id", "ResourceHash", "Prompt", "RepositoryId", "BaseSha", "Provider", "Limits", "RunApprovalId", "CreatedAt", "AllowedPaths", "ForbiddenPaths", "WorkOrderId" })
        {
            data.Add(field);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ImmutableFieldMutations))]
    public void TryTransition_MutateCannotChangeApprovedIdentity_Throws_RowUntouched(string field)
    {
        // Ruling: the fields bound by the approved hash (and the identity/audit anchors) are immutable
        // after Insert. A mutate that touches them is a programming/tamper error: refuse loudly, change nothing.
        var record = Insert();
        var other = CodingTaskIds.New();

        Assert.Throws<InvalidOperationException>(() => _store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued, r => field switch
        {
            "Id" => r with { Id = other },
            "ResourceHash" => r with { ResourceHash = new string('f', 64) },
            "Prompt" => r with { Prompt = "evil prompt" },
            "RepositoryId" => r with { RepositoryId = "other" },
            "BaseSha" => r with { BaseSha = "0123456789abcdef0123456789abcdef01234568" },
            "Provider" => r with { Provider = CodingAgentProvider.OpenAiCodex },
            "Limits" => r with { Limits = r.Limits with { AllowBuildTest = true } },
            "RunApprovalId" => r with { RunApprovalId = "ap-other" },
            "CreatedAt" => r with { CreatedAt = r.CreatedAt.AddDays(1) },
            "AllowedPaths" => r with { AllowedPaths = ["**"] },
            "ForbiddenPaths" => r with { ForbiddenPaths = [] },
            "WorkOrderId" => r with { WorkOrderId = "wo-other" },
            _ => throw new InvalidOperationException("unknown field"),
        }));

        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.PendingApproval, after.Status);
        Assert.Equal(record, after with { SensitiveFlags = record.SensitiveFlags });
        Assert.Null(_store.Get(other));
    }

    [Fact]
    public void TryTransition_MutateThrows_RowUntouched()
    {
        var record = Insert();

        Assert.Throws<InvalidOperationException>(() => _store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued,
            _ => throw new InvalidOperationException("boom")));

        Assert.Equal(CodingTaskStatus.PendingApproval, _store.Get(record.Id)!.Status);
        // The write lock must have been released: a later transition still works.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued));
    }

    // ---- Promotion defense in depth ------------------------------------------------------

    [Fact]
    public void TryTransition_ToPromotionPending_WhenPromotionBlocked_ReturnsFalse()
    {
        var record = Insert(CodingTaskStatus.Quarantined, configure: r => r with { PromotionBlocked = true });

        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending));
        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { PromotionApprovalId = "ap-2" }));

        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.Null(after.PromotionApprovalId);
        // Discarding a blocked task stays possible.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.Discarded));
    }

    [Fact]
    public void TryTransition_ToAdopted_WhenPromotionBlocked_ReturnsFalse()
    {
        // E.g. a blocked flag set after /promote: the approval must not be able to adopt.
        var record = Insert(CodingTaskStatus.PromotionPending, configure: r => r with { PromotionBlocked = true });

        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted));

        Assert.Equal(CodingTaskStatus.PromotionPending, _store.Get(record.Id)!.Status);
        // Deny/expiry back to Quarantined stays possible.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Quarantined));
    }

    [Fact]
    public void TryTransition_MutateThatBlocksPromotion_CannotBeCombinedWithPromotionPending()
    {
        var record = Insert(CodingTaskStatus.Quarantined);

        Assert.False(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { PromotionBlocked = true }));

        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.False(after.PromotionBlocked);
    }

    [Fact]
    public void TryTransition_NotBlocked_PromotionPendingAndAdoptedStillWork()
    {
        var record = Insert(CodingTaskStatus.Quarantined);

        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending));
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted));
    }

    [Fact]
    public void TryTransition_PromotionBlocked_IsMonotonic()
    {
        var record = Insert(CodingTaskStatus.Collecting);

        // false -> true is allowed (tripwire), true -> false is not.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined, r => r with { PromotionBlocked = true }));
        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.Discarded, r => r with { PromotionBlocked = false }));

        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.True(after.PromotionBlocked);
    }

    [Fact]
    public void TryTransition_PatchFiles_AreStoredOnceAndCannotBeRewritten()
    {
        var record = Insert(CodingTaskStatus.Collecting);
        Assert.Null(_store.Get(record.Id)!.PatchFiles);

        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined, r => r with { PatchFiles = ["src/a.cs", "docs/b ü.md"] }));
        Assert.Equal(["src/a.cs", "docs/b ü.md"], _store.Get(record.Id)!.PatchFiles);

        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { PatchFiles = ["other.cs"] }));
        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { PatchFiles = null }));
        Assert.Equal(["src/a.cs", "docs/b ü.md"], _store.Get(record.Id)!.PatchFiles);
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { PatchFiles = ["src/a.cs", "docs/b ü.md"] }));
    }

    [Fact]
    public void TryTransition_CommitBranchAndSha_AreStoredOnceAndCannotBeRewritten()
    {
        var record = Insert(CodingTaskStatus.PromotionPending);
        Assert.Null(_store.Get(record.Id)!.CommitBranch);
        Assert.Null(_store.Get(record.Id)!.CommitSha);
        var sha = new string('e', 40);

        // The service writes them on PromotionPending -> Adopted; the guard is independent of the target status, so a non-terminal
        // transition lets the test try to rewrite them afterwards.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Quarantined, r => r with { CommitBranch = "rz/" + r.Id, CommitSha = sha }));
        var stored = _store.Get(record.Id)!;
        Assert.Equal("rz/" + record.Id, stored.CommitBranch);
        Assert.Equal(sha, stored.CommitSha);

        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { CommitSha = new string('f', 40) }));
        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => r with { CommitBranch = null }));
        Assert.Equal(sha, _store.Get(record.Id)!.CommitSha);
    }

    [Theory]
    [InlineData("WriteTreeId")]
    [InlineData("PatchSha256")]
    public void TryTransition_WriteOnceFields_CannotBeChangedOnceSet(string field)
    {
        var record = Insert(CodingTaskStatus.Collecting);
        CodingTaskRecord Set(CodingTaskRecord r, string value) => field == "WriteTreeId" ? r with { WriteTreeId = value } : r with { PatchSha256 = value };
        string? Get(CodingTaskRecord r) => field == "WriteTreeId" ? r.WriteTreeId : r.PatchSha256;

        // null -> value is allowed.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined, r => Set(r, "first")));
        Assert.Equal("first", Get(_store.Get(record.Id)!));

        // value -> other value, and value -> null, are refused and write nothing.
        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => Set(r, "second")));
        Assert.Throws<InvalidOperationException>(() =>
            _store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => field == "WriteTreeId" ? r with { WriteTreeId = null } : r with { PatchSha256 = null }));
        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.Equal("first", Get(after));

        // Re-writing the same value is a no-op and allowed.
        Assert.True(_store.TryTransition(record.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, r => Set(r, "first")));
    }

    [Fact]
    public async Task TryTransition_Concurrent_OnlyOneWins()
    {
        var record = Insert();
        using var gate = new ManualResetEventSlim(false);

        var attempts = Enumerable.Range(0, 20).Select(i => Task.Run(() =>
        {
            gate.Wait();
            return _store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued,
                r => r with { ErrorCode = "winner_" + i });
        })).ToArray();
        gate.Set();
        var results = await Task.WhenAll(attempts);

        Assert.Equal(1, results.Count(won => won));
        var after = _store.Get(record.Id)!;
        Assert.Equal(CodingTaskStatus.Queued, after.Status);
        // The persisted mutation belongs to the single winner.
        var winnerIndex = Array.IndexOf(results, true);
        Assert.Equal("winner_" + winnerIndex, after.ErrorCode);
    }

    [Fact]
    public async Task TryTransition_ConcurrentCompetingTargets_OnlyOneWins()
    {
        var record = Insert();
        using var gate = new ManualResetEventSlim(false);
        var targets = new[] { CodingTaskStatus.Queued, CodingTaskStatus.Denied, CodingTaskStatus.Expired, CodingTaskStatus.Cancelled };

        var attempts = Enumerable.Range(0, 20).Select(i => Task.Run(() =>
        {
            gate.Wait();
            return _store.TryTransition(record.Id, CodingTaskStatus.PendingApproval, targets[i % targets.Length]);
        })).ToArray();
        gate.Set();
        var results = await Task.WhenAll(attempts);

        Assert.Equal(1, results.Count(won => won));
        Assert.Equal(targets[Array.IndexOf(results, true) % targets.Length], _store.Get(record.Id)!.Status);
    }

    // ---- State machine -------------------------------------------------------------------

    private static readonly (CodingTaskStatus From, CodingTaskStatus To)[] SpecEdges =
    [
        // PendingApproval: approve, deny, 24 h expiry, owner cancel.
        (CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued),
        (CodingTaskStatus.PendingApproval, CodingTaskStatus.Denied),
        (CodingTaskStatus.PendingApproval, CodingTaskStatus.Expired),
        (CodingTaskStatus.PendingApproval, CodingTaskStatus.Cancelled),
        // Queued: worker pick-up, cancel/emergency stop, host_restarted.
        (CodingTaskStatus.Queued, CodingTaskStatus.Preparing),
        (CodingTaskStatus.Queued, CodingTaskStatus.Cancelled),
        (CodingTaskStatus.Queued, CodingTaskStatus.Failed),
        // Preparing: clone ok, hash_changed/base_mismatch/host_restarted, stop.
        (CodingTaskStatus.Preparing, CodingTaskStatus.Running),
        (CodingTaskStatus.Preparing, CodingTaskStatus.Failed),
        (CodingTaskStatus.Preparing, CodingTaskStatus.Cancelled),
        // Running: job empty, failed, timeout, cancelled.
        (CodingTaskStatus.Running, CodingTaskStatus.Collecting),
        (CodingTaskStatus.Running, CodingTaskStatus.Failed),
        (CodingTaskStatus.Running, CodingTaskStatus.TimedOut),
        (CodingTaskStatus.Running, CodingTaskStatus.Cancelled),
        // Collecting: patch ready (also tripwire -> Quarantined), scan/patch errors, host_restarted.
        (CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined),
        (CodingTaskStatus.Collecting, CodingTaskStatus.Failed),
        // Quarantined: /promote, manual discard.
        (CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending),
        (CodingTaskStatus.Quarantined, CodingTaskStatus.Discarded),
        // PromotionPending: approve (hash ok), deny / expiry resolve back to Quarantined.
        (CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted),
        (CodingTaskStatus.PromotionPending, CodingTaskStatus.Quarantined),
    ];

    public static TheoryData<CodingTaskStatus, CodingTaskStatus, bool> AllPairs()
    {
        var data = new TheoryData<CodingTaskStatus, CodingTaskStatus, bool>();
        var allowed = SpecEdges.ToHashSet();
        foreach (var from in Enum.GetValues<CodingTaskStatus>())
        {
            foreach (var to in Enum.GetValues<CodingTaskStatus>())
            {
                data.Add(from, to, allowed.Contains((from, to)));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Transitions_MatchSpecDiagram(CodingTaskStatus from, CodingTaskStatus to, bool expected)
    {
        Assert.Equal(expected, CodingTaskTransitions.IsAllowed(from, to));
    }

    [Fact]
    public void Transitions_TerminalStatesHaveNoOutgoingEdges()
    {
        CodingTaskStatus[] terminal =
        [
            CodingTaskStatus.Adopted, CodingTaskStatus.Discarded, CodingTaskStatus.Denied, CodingTaskStatus.Expired,
            CodingTaskStatus.Failed, CodingTaskStatus.TimedOut, CodingTaskStatus.Cancelled,
        ];

        foreach (var from in terminal)
        {
            Assert.All(Enum.GetValues<CodingTaskStatus>(), to => Assert.False(CodingTaskTransitions.IsAllowed(from, to), $"{from} -> {to}"));
        }
    }

    [Fact]
    public void Transitions_UndefinedStatus_IsNeverAllowed()
    {
        Assert.False(CodingTaskTransitions.IsAllowed((CodingTaskStatus)99, CodingTaskStatus.Queued));
        Assert.False(CodingTaskTransitions.IsAllowed(CodingTaskStatus.PendingApproval, (CodingTaskStatus)99));
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void TryTransition_AppliesExactlyTheAllowedEdges(CodingTaskStatus from, CodingTaskStatus to, bool expected)
    {
        var record = Insert(from);

        Assert.Equal(expected, _store.TryTransition(record.Id, from, to));
        Assert.Equal(expected ? to : from, _store.Get(record.Id)!.Status);
    }

    // ---- Paths ---------------------------------------------------------------------------

    [Fact]
    public void Paths_Layout_MatchesSpec()
    {
        var paths = new CodingTaskPaths(_paths);
        var id = CodingTaskIds.New();

        // The clones live in a sibling of the data directory (the policy denies reads of the data directory itself).
        var workRoot = _dataRoot + "-work";
        Assert.Equal(workRoot, paths.WorkDirectory);
        Assert.Equal(Path.Combine(workRoot, "coding-tasks"), paths.Root);
        Assert.Equal(Path.Combine(workRoot, "coding-tasks", id), paths.TaskRoot(id));
        Assert.Equal(Path.Combine(_dataRoot, "quarantine", "coding-tasks", id), paths.QuarantineDir(id));
    }

    [Fact]
    public void Paths_ConfiguredWorkDirectory_IsUsed()
    {
        var work = Path.Combine(Path.GetTempPath(), "rz-ct-work-" + Guid.NewGuid().ToString("n"));
        var paths = new CodingTaskPaths(new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), work));
        var id = CodingTaskIds.New();

        Assert.Equal(Path.Combine(work, "coding-tasks", id), paths.TaskRoot(id));
        Assert.Equal(Path.Combine(_dataRoot, "quarantine", "coding-tasks", id), paths.QuarantineDir(id));
    }

    [Fact]
    public void Paths_TaskRootIsNotUnderTheDataDirectory()
    {
        var paths = new CodingTaskPaths(_paths);

        Assert.False(IsUnder(paths.TaskRoot(CodingTaskIds.New()), _dataRoot));
    }

    private static bool IsUnder(string path, string directory) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("")]
    [InlineData("data")]
    [InlineData("data/nested")]
    [InlineData("data/coding-tasks")]
    public void Paths_WorkDirectoryInsideOrEqualToDataDirectory_FailsClosed(string relative)
    {
        var work = relative.Length == 0 ? _dataRoot : Path.Combine(_dataRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        var overlapping = new AssistantDataPaths(_dataRoot, Path.Combine(Path.GetTempPath(), "rz-ct-missions-" + Guid.NewGuid().ToString("n")), work);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(overlapping));
    }

    [Fact]
    public void Paths_DataDirectoryInsideWorkDirectory_FailsClosed()
    {
        // Only the "data directory is inside the work directory" clause can fire: the work directory is neither a filesystem
        // root, nor inside the data directory, nor related to the missions directory, and no denied profile folder is involved.
        var work = Path.Combine(Path.GetTempPath(), "rz-ct-nest-" + Guid.NewGuid().ToString("n"));
        var data = Path.Combine(work, "data");
        var missions = Path.Combine(Path.GetTempPath(), "rz-ct-missions-" + Guid.NewGuid().ToString("n"));
        var overlapping = new AssistantDataPaths(data, missions, work);

        var ex = Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(overlapping, userProfile: null));

        Assert.Contains("overlaps the assistant data directory", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Paths_WorkDirectoryEqualToDataDirectory_WithDifferentCasingAndSeparator_FailsClosed()
    {
        var work = OperatingSystem.IsWindows() ? _dataRoot.ToUpperInvariant() + Path.DirectorySeparatorChar : _dataRoot + Path.DirectorySeparatorChar;
        var overlapping = new AssistantDataPaths(_dataRoot, Path.Combine(Path.GetTempPath(), "rz-ct-missions-" + Guid.NewGuid().ToString("n")), work);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(overlapping));
    }

    [Theory]
    [InlineData("equal")]
    [InlineData("above")]
    [InlineData("below")]
    public void Paths_WorkDirectoryOverlappingMissions_FailsClosed(string relation)
    {
        var parent = Path.Combine(Path.GetTempPath(), "rz-ct-overlap-" + Guid.NewGuid().ToString("n"));
        var work = Path.Combine(parent, "work");
        var missions = relation switch
        {
            "equal" => work,
            "above" => parent,
            _ => Path.Combine(work, "missions"),
        };
        var overlapping = new AssistantDataPaths(_dataRoot, missions, work);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(overlapping));
    }

    [Theory]
    [InlineData(".claude")]
    [InlineData(".claude/worktrees/x")]
    [InlineData(".ssh")]
    [InlineData(".ssh/keys")]
    public void Paths_WorkDirectoryInsideDeniedProfileFolder_FailsClosed(string relative)
    {
        var profile = Path.Combine(Path.GetTempPath(), "rz-ct-profile-" + Guid.NewGuid().ToString("n"));
        var work = Path.Combine(profile, relative.Replace('/', Path.DirectorySeparatorChar));
        var configured = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), work);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(configured, profile));
    }

    [Fact]
    public void Paths_WorkDirectoryNextToDeniedProfileFolders_IsAccepted()
    {
        var profile = Path.Combine(Path.GetTempPath(), "rz-ct-profile-" + Guid.NewGuid().ToString("n"));
        var work = Path.Combine(profile, ".claude-work");
        var configured = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), work);

        Assert.Equal(Path.Combine(work, "coding-tasks"), new CodingTaskPaths(configured, profile).Root);
    }

    [Fact]
    public void Paths_WorkDirectoryIsFilesystemRoot_FailsClosed()
    {
        var root = Path.GetPathRoot(_dataRoot)!;
        var configured = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), root);

        // The root check comes first and the overlap clauses do not treat a root as a prefix of its children, so without the
        // root clause nothing would throw; the message pins which clause threw.
        var ex = Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(configured, userProfile: null));

        Assert.Contains("filesystem root", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Paths_RelativeWorkDirectory_Rejected()
    {
        // Never resolved against the process directory, and not silently replaced by the default either.
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), Path.Combine("relative", "work"));

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(paths));
    }

    [SkippableTheory]
    [InlineData(@"\\server\share\work")]
    [InlineData(@"\\?\C:\work")]
    [InlineData(@"\\.\C:\work")]
    public void Paths_UncOrDeviceWorkDirectory_Rejected(string configured)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "UNC and device paths are a Windows concept");
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), configured);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(paths));
    }

    [Fact]
    public void Paths_WorkDirectoryFromEnvironmentValue_MatchesResolver()
    {
        // The pure resolver behind RYZHUK_ASSISTANT_CODING_WORK_DIR: default is a "-work" sibling, blank counts as unset.
        var dataRoot = Path.Combine(Path.GetTempPath(), "RyzhukAssistant");

        Assert.Equal(dataRoot + "-work", AssistantDataPaths.ResolveCodingWorkDirectory(dataRoot, null));
        Assert.Equal(dataRoot + "-work", AssistantDataPaths.ResolveCodingWorkDirectory(dataRoot + Path.DirectorySeparatorChar, "  "));
        Assert.Equal(Path.Combine(Path.GetTempPath(), "elsewhere"), AssistantDataPaths.ResolveCodingWorkDirectory(dataRoot, Path.Combine(Path.GetTempPath(), "elsewhere") + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paths_TaskRoot_IsNotMatchedByAnyReadDenyOfTheInlinePolicy(bool configuredWorkDirectory)
    {
        // Regression for the real-PC bug (2026-10-14): the clone lived under the denied data directory, so every
        // Claude Code operation in it was denied and the task ended patch_empty. Pins the invariant for the default
        // sibling layout and for a configured work directory.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = configuredWorkDirectory
            ? new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), Path.Combine(Path.GetTempPath(), "rz-ct-work-" + Guid.NewGuid().ToString("n")))
            : _paths;
        var taskRoot = new CodingTaskPaths(data).TaskRoot(CodingTaskIds.New());

        using var settings = JsonDocument.Parse(ClaudeCodeInvocation.BuildSettingsJson(CodingTaskLimits.Default, data.RootDirectory));
        var readDenies = settings.RootElement.GetProperty("permissions").GetProperty("deny").EnumerateArray()
            .Select(e => e.GetString()!)
            .Where(rule => rule.StartsWith("Read(", StringComparison.Ordinal) && rule.EndsWith("/**)", StringComparison.Ordinal))
            .Select(rule => rule["Read(".Length..^"/**)".Length])
            .ToList();

        // Sanity: the data-root forms (incl. the lowercase-drive variant on Windows), ~/.claude and ~/.ssh are all present.
        Assert.Contains(readDenies, d => d.StartsWith("//", StringComparison.Ordinal));
        Assert.Contains("~/.claude", readDenies);
        Assert.Contains("~/.ssh", readDenies);
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains(readDenies, d => d.Length > 3 && char.IsAsciiLetterLower(d[2]) && d[3] == '/');
        }

        var canonicalTaskRoot = Canonical(taskRoot);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var deny in readDenies)
        {
            // "~/x" patterns are resolved against the user profile, "//..." patterns are absolute.
            var prefix = Canonical(deny.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(profile, deny[2..]) : deny);
            Assert.False(
                canonicalTaskRoot.Equals(prefix, comparison) || canonicalTaskRoot.StartsWith(prefix + "/", comparison),
                $"{taskRoot} is matched by the deny rule Read({deny}/**)");
        }
    }

    /// <summary>
    /// One spelling for the policy's absolute forms: <c>//C:/x</c>, <c>//c/x</c> (lowercase drive, no colon) and a plain
    /// OS path all become <c>//c/x</c> on Windows (<c>//x</c> elsewhere), so the data-root spellings and the task root compare.
    /// </summary>
    private static string Canonical(string pathOrPattern)
    {
        var text = pathOrPattern.StartsWith("//", StringComparison.Ordinal)
            ? pathOrPattern
            : "//" + Path.GetFullPath(pathOrPattern).Replace('\\', '/').TrimStart('/');
        text = text.TrimEnd('/');
        return OperatingSystem.IsWindows() && text.Length > 4 && text[3] == ':'
            ? "//" + char.ToLowerInvariant(text[2]) + text[4..]
            : text;
    }

    [Fact]
    public void Paths_RootIsNotUnderMissionsDirectory()
    {
        var paths = new CodingTaskPaths(_paths);
        var missions = Path.GetFullPath(_paths.MissionsDirectory) + Path.DirectorySeparatorChar;

        Assert.False(Path.GetFullPath(paths.Root).StartsWith(missions, StringComparison.OrdinalIgnoreCase));
        Assert.False(Path.GetFullPath(paths.QuarantineDir(CodingTaskIds.New())).StartsWith(missions, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Paths_MissionsDirectoryContainingCodingTasks_FailsClosed()
    {
        // A missions root equal to (or above) the data root would put coding tasks under the missions
        // reconciler's reach. Refuse to build the paths rather than share a root.
        var overlapping = new AssistantDataPaths(_dataRoot, _dataRoot);

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(overlapping));
    }

    [Theory]
    [InlineData("quarantine/coding-tasks")]
    [InlineData("quarantine/coding-tasks/ct-0123456789ab")]
    public void Paths_MissionsDirectoryInsideCodingTaskRoots_FailsClosed(string relativeMissionsDir)
    {
        // The reverse overlap: a missions root nested inside the quarantine root would let mission cleanup
        // (or mission data) land in coding-task territory. The clone root is covered by
        // Paths_WorkDirectoryOverlappingMissions_FailsClosed.
        var nested = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, relativeMissionsDir.Replace('/', Path.DirectorySeparatorChar)));

        Assert.Throws<InvalidOperationException>(() => new CodingTaskPaths(nested));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("ct-../..")]
    [InlineData("ct-0123456789ab/../x")]
    [InlineData("ct-0123456789AB")]
    public void Paths_InvalidId_Throws(string id)
    {
        var paths = new CodingTaskPaths(_paths);

        Assert.Throws<ArgumentException>(() => paths.TaskRoot(id));
        Assert.Throws<ArgumentException>(() => paths.QuarantineDir(id));
    }
}
