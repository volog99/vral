using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TrustStoreTests : IDisposable
{
    private readonly string _root = TrustTestPaths.NewRoot();
    private readonly MutableClock _clock = new();
    private readonly AssistantDataPaths _paths;
    private readonly TrustStore _store;

    public TrustStoreTests()
    {
        _paths = new AssistantDataPaths(_root);
        _store = new TrustStore(_paths, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static string Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static SignedRuleSet Rule(long seq, string prevHash, string body = "{\"v\":1}") =>
        new(seq, prevHash, body, Hex(body + seq), "sig-" + seq, "key-software", new DateTimeOffset(2026, 11, 22, 8, 0, 0, TimeSpan.Zero), "challenge-1");

    private PendingChange Pending(string id, string summary = "Allow the new device", PendingState state = PendingState.Waiting) =>
        new(id, "device.add", summary, "{\"device\":\"d1\"}", Hex("{\"device\":\"d1\"}"), _clock.GetUtcNow(), _clock.GetUtcNow().AddHours(24), state, false);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private void RawSql(string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.TrustDatabasePath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void AssertUnavailable(Action action)
    {
        var ex = Assert.Throws<TrustStoreUnavailableException>(action);
        Assert.Equal("trust_store_unavailable", ex.Code);
    }

    [Fact]
    public void Paths_AreUnderTrustDirectory()
    {
        Assert.Equal(Path.Combine(_root, "trust"), _paths.TrustDirectory);
        Assert.Equal(Path.Combine(_root, "trust", "trust.db"), _paths.TrustDatabasePath);
        Assert.Equal(Path.Combine(_root, "trust", "rules-signing.key"), _paths.TrustRulesKeyPath);
        Assert.Equal(Path.Combine(_root, "trust", "enforced.marker"), _paths.TrustEnforcedMarkerPath);
    }

    [Theory]
    [InlineData(FactorId.A)]
    [InlineData(FactorId.B)]
    [InlineData(FactorId.C)]
    public void FactorState_DefaultsForNewFactor(FactorId factor)
    {
        var state = _store.GetFactorState(factor);
        Assert.Equal(new FactorState(factor, 0, null, -1, null, null), state);
        Assert.True(File.Exists(_paths.TrustDatabasePath));
    }

    [Fact]
    public void UpdateFactorState_RoundTripsNonUtcOffsets()
    {
        var lockedUntil = new DateTimeOffset(2026, 11, 22, 9, 15, 0, TimeSpan.FromHours(5.5));
        _store.UpdateFactorState(FactorId.C, s => (s with { ConsecutiveFailures = 5, LockedUntil = lockedUntil, LastAcceptedStep = 123456, DeviceId = "device-1" }, 0));
        var read = _store.GetFactorState(FactorId.C);
        Assert.Equal(5, read.ConsecutiveFailures);
        Assert.Equal(lockedUntil, read.LockedUntil);
        Assert.Equal(123456, read.LastAcceptedStep);
        Assert.Equal("device-1", read.DeviceId);
    }

    [Fact]
    public void UpdateFactorState_SixteenConcurrentCallers_AreSerialized()
    {
        // Two store instances: a per-instance lock would hide a missing database transaction.
        var other = new TrustStore(new AssistantDataPaths(_root), _clock);
        var results = new int[16];
        var errors = new List<Exception>();
        using var start = new ManualResetEventSlim(false);
        var threads = Enumerable.Range(0, 16).Select(i => new Thread(() =>
        {
            try
            {
                start.Wait();
                var store = i % 2 == 0 ? _store : other;
                results[i] = store.UpdateFactorState(FactorId.C, s => (s with { ConsecutiveFailures = s.ConsecutiveFailures + 1 }, s.ConsecutiveFailures + 1));
            }
            catch (Exception ex)
            {
                lock (errors)
                {
                    errors.Add(ex);
                }
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        start.Set();
        threads.ForEach(t => t.Join());

        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.GetType().Name + ":" + e.Message)));
        Assert.Equal(16, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
        Assert.Equal(Enumerable.Range(1, 16), results.OrderBy(x => x));
    }

    [Fact]
    public void UpdateFactorState_CallbackThrows_RollsBackAndRejectsWrongFactor()
    {
        Assert.Throws<InvalidOperationException>(() => _store.UpdateFactorState<int>(FactorId.C, _ => throw new InvalidOperationException("boom")));
        Assert.Throws<ArgumentException>(() => _store.UpdateFactorState(FactorId.C, s => (s with { Factor = FactorId.A, ConsecutiveFailures = 9 }, 0)));
        Assert.Throws<ArgumentException>(() => _store.UpdateFactorState(FactorId.C, s => (s with { ConsecutiveFailures = -1 }, 0)));
        Assert.Throws<ArgumentException>(() => _store.UpdateFactorState(FactorId.C, s => (s with { DeviceId = "bad\0id" }, 0)));
        Assert.Equal(0, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
        Assert.Equal(0, _store.GetFactorState(FactorId.A).ConsecutiveFailures);
    }

    [Fact]
    public void RecordProofFailure_CountsOnlyLastHour()
    {
        var t0 = _clock.GetUtcNow();
        for (var i = 0; i < 3; i++)
        {
            _store.RecordProofFailure(FactorId.C, t0);
        }

        Assert.Equal(3, _store.RecordProofFailure(null, t0) - 1);
        _clock.Set(t0.AddMinutes(61));
        _store.RecordProofFailure(FactorId.A, _clock.GetUtcNow());
        Assert.Equal(2, _store.RecordProofFailure(FactorId.B, _clock.GetUtcNow()));
    }

    [Fact]
    public void RecordProofFailure_NonZeroOffsetAndBoundary_CountsByInstant()
    {
        var t0 = new DateTimeOffset(2026, 11, 22, 8, 0, 0, TimeSpan.Zero);
        _clock.Set(t0.AddHours(1));
        _store.RecordProofFailure(FactorId.A, t0);
        var sameInstantOtherOffset = t0.ToOffset(TimeSpan.FromHours(-7)).AddHours(1);
        Assert.Equal(2, _store.RecordProofFailure(FactorId.B, sameInstantOtherOffset));
        _clock.Set(t0.AddHours(1).AddMilliseconds(1));
        Assert.Equal(1, _store.RecordProofFailure(FactorId.B, t0.AddHours(1).AddMilliseconds(1)) - 1);
    }

    [Fact]
    public void RecordProofFailure_FutureInstantCannotEraseRecentFailures()
    {
        var now = _clock.GetUtcNow();
        for (var i = 0; i < 9; i++)
        {
            _store.RecordProofFailure(FactorId.C, now);
        }

        _store.RecordProofFailure(FactorId.C, now.AddDays(30));
        // 9 recent failures survive the far-future insert (pruning is measured from the earlier of `at` and the clock); the future-stamped
        // row counts too (no upper bound), plus this one.
        Assert.Equal(11, _store.RecordProofFailure(FactorId.C, now));
    }

    [Fact]
    public void RecordProofFailure_ClockStepsBack_DoesNotResetTheCount()
    {
        var t = _clock.GetUtcNow();
        for (var i = 0; i < 9; i++)
        {
            _store.RecordProofFailure(FactorId.C, t);
        }

        _clock.Set(t.AddHours(-2));
        Assert.Equal(10, _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
    }

    [Fact]
    public void RecordProofFailure_FutureStampedRow_Counts()
    {
        var now = _clock.GetUtcNow();
        Assert.Equal(1, _store.RecordProofFailure(FactorId.A, now.AddMinutes(30)));
        Assert.Equal(2, _store.RecordProofFailure(FactorId.B, now));
        Assert.Equal(3, _store.RecordProofFailure(null, now.AddMinutes(30)));
    }

    [Fact]
    public void RecordProofFailure_ProductionClock_CountsNow()
    {
        var real = new TrustStore(new AssistantDataPaths(Path.Combine(_root, "prod")), TimeProvider.System);
        Assert.Equal(1, real.RecordProofFailure(FactorId.C, DateTimeOffset.UtcNow));
        Assert.Equal(2, real.RecordProofFailure(null, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Alarm_RoundTrip()
    {
        Assert.Equal(new AlarmState(LockdownKind.None, null, null), _store.GetAlarm());
        var since = new DateTimeOffset(2026, 11, 22, 9, 0, 0, TimeSpan.FromHours(2));
        _store.SetAlarm(new AlarmState(LockdownKind.RedAlarm, "ten_failures", since));
        Assert.Equal(new AlarmState(LockdownKind.RedAlarm, "ten_failures", since), _store.GetAlarm());
        _store.SetAlarm(new AlarmState(LockdownKind.Duress, null, since));
        Assert.Equal(LockdownKind.Duress, _store.GetAlarm().Kind);
        Assert.Throws<ArgumentException>(() => _store.SetAlarm(new AlarmState((LockdownKind)99, null, null)));
        Assert.Throws<ArgumentException>(() => _store.SetAlarm(new AlarmState(LockdownKind.Duress, "free text with spaces", null)));
        Assert.Equal(LockdownKind.Duress, _store.GetAlarm().Kind);
    }

    [Fact]
    public void RuleVersions_NewestFirst()
    {
        var v1 = Rule(1, string.Empty);
        var v2 = Rule(2, v1.BodySha256, "{\"v\":2}");
        var v3 = Rule(3, v2.BodySha256, "{\"v\":3}");
        Assert.Equal(1, _store.AppendRuleVersion(v1));
        Assert.Equal(2, _store.AppendRuleVersion(v2));
        Assert.Equal(3, _store.AppendRuleVersion(v3));
        Assert.Equal([v3, v2, v1], _store.ListRuleVersionsNewestFirst(10));
        Assert.Equal([v3, v2], _store.ListRuleVersionsNewestFirst(2));
        Assert.Empty(_store.ListRuleVersionsNewestFirst(0));
    }

    [Fact]
    public void AppendRuleVersion_RequiresContiguousSeqAndPrevHash()
    {
        var v1 = Rule(1, string.Empty);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(2, v1.BodySha256))).Code);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(1, v1.BodySha256))).Code);
        _store.AppendRuleVersion(v1);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(3, v1.BodySha256))).Code);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(2, Hex("other")))).Code);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(2, string.Empty))).Code);
        Assert.Equal("rule_chain_broken", Assert.Throws<TrustStoreUnavailableException>(() => _store.AppendRuleVersion(Rule(1, string.Empty))).Code);
        Assert.Equal([v1], _store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void AppendRuleVersion_SixteenConcurrentCallersForSameSeq_OneWins()
    {
        var v1 = Rule(1, string.Empty);
        var other = new TrustStore(new AssistantDataPaths(_root), _clock);
        var outcomes = new string[16];
        using var start = new ManualResetEventSlim(false);
        var threads = Enumerable.Range(0, 16).Select(i => new Thread(() =>
        {
            start.Wait();
            try
            {
                (i % 2 == 0 ? _store : other).AppendRuleVersion(v1 with { Signature = "sig-" + i });
                outcomes[i] = "ok";
            }
            catch (TrustStoreUnavailableException ex)
            {
                outcomes[i] = ex.Code;
            }
            catch (Exception ex)
            {
                outcomes[i] = ex.GetType().Name;
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        start.Set();
        threads.ForEach(t => t.Join());
        Assert.Equal(1, outcomes.Count(o => o == "ok"));
        Assert.Equal(15, outcomes.Count(o => o == "rule_chain_broken"));
        Assert.Single(_store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void Pending_TransitionIsCompareAndSet()
    {
        _store.InsertPending(Pending("p1"));
        Assert.True(_store.TryTransitionPending("p1", PendingState.Waiting, PendingState.Applied));
        Assert.False(_store.TryTransitionPending("p1", PendingState.Waiting, PendingState.Applied));
        Assert.False(_store.TryTransitionPending("p1", PendingState.Applied, PendingState.Waiting));
        Assert.False(_store.TryTransitionPending("p1", PendingState.Applied, PendingState.Cancelled));
        Assert.False(_store.TryTransitionPending("missing", PendingState.Waiting, PendingState.Applied));
        Assert.Equal(PendingState.Applied, Assert.Single(_store.ListPending()).State);
        Assert.Empty(_store.ListPending(PendingState.Waiting));
        Assert.Single(_store.ListPending(PendingState.Applied));
    }

    [Fact]
    public void Pending_SixteenConcurrentTransitions_OneWins()
    {
        _store.InsertPending(Pending("p1"));
        var other = new TrustStore(new AssistantDataPaths(_root), _clock);
        var wins = 0;
        var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var start = new ManualResetEventSlim(false);
        var threads = Enumerable.Range(0, 16).Select(i => new Thread(() =>
        {
            start.Wait();
            try
            {
                if ((i % 2 == 0 ? _store : other).TryTransitionPending("p1", PendingState.Waiting, i % 3 == 0 ? PendingState.Cancelled : PendingState.Applied))
                {
                    Interlocked.Increment(ref wins);
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.GetType().Name + ":" + ex.Message);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        start.Set();
        threads.ForEach(t => t.Join());
        Assert.True(errors.IsEmpty, string.Join("; ", errors));
        Assert.Equal(1, wins);
    }

    [Fact]
    public void Pending_HalfwayNotifiedIsMarkedOnce()
    {
        _store.InsertPending(Pending("p1"));
        Assert.True(_store.MarkHalfwayNotified("p1"));
        Assert.False(_store.MarkHalfwayNotified("p1"));
        Assert.False(_store.MarkHalfwayNotified("missing"));
        Assert.True(Assert.Single(_store.ListPending()).HalfwayNotified);
    }

    [Fact]
    public void Pending_InsertRefusesForgedStateAndBadShape()
    {
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p1", state: PendingState.Applied)));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p1") with { HalfwayNotified = true }));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p1") with { ActivatesAt = _clock.GetUtcNow().AddHours(-1) }));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("bad id")));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending(string.Empty)));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p1") with { PayloadJson = "not json" }));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p1") with { PayloadSha256 = "short" }));
        Assert.Empty(_store.ListPending());
    }

    [Fact]
    public void Setting_RoundTripsBinary()
    {
        Assert.Null(_store.GetSetting("alarm.phrase.hmac"));
        var bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        _store.SetSetting("alarm.phrase.hmac", bytes);
        Assert.Equal(bytes, Assert.IsType<byte[]>(_store.GetSetting("alarm.phrase.hmac")));
        _store.SetSetting("alarm.phrase.hmac", []);
        Assert.Empty(Assert.IsType<byte[]>(_store.GetSetting("alarm.phrase.hmac")));
        Assert.Throws<ArgumentException>(() => _store.SetSetting("bad key", bytes));
        Assert.Throws<ArgumentException>(() => _store.SetSetting("k", new byte[16 * 1024 + 1]));
    }

    [Theory]
    [InlineData("alarm", "UPDATE alarm SET kind = 'Bogus'")]
    [InlineData("alarm", "UPDATE alarm SET kind = '1'")]
    [InlineData("alarm", "UPDATE alarm SET since = 'yesterday'")]
    [InlineData("factor", "UPDATE factor_state SET consecutive_failures = 'many'")]
    [InlineData("factor", "UPDATE factor_state SET consecutive_failures = -4")]
    [InlineData("factor", "UPDATE factor_state SET last_accepted_step = 'later'")]
    [InlineData("pending", "UPDATE pending_changes SET state = 'Done'")]
    [InlineData("pending", "UPDATE pending_changes SET activates_at = 'soon'")]
    [InlineData("pending", "UPDATE pending_changes SET summary = char(8238)")]
    [InlineData("rules", "UPDATE rule_versions SET created_at = 9223372036854775807")]
    [InlineData("rules", "UPDATE rule_versions SET signature = x'0102'")]
    public void MalformedRow_IsUnavailable(string area, string corruption)
    {
        _store.SetAlarm(new AlarmState(LockdownKind.RedAlarm, "ten_failures", _clock.GetUtcNow()));
        _store.UpdateFactorState(FactorId.C, s => (s with { ConsecutiveFailures = 2 }, 0));
        _store.InsertPending(Pending("p1"));
        _store.AppendRuleVersion(Rule(1, string.Empty));
        RawSql(corruption);

        switch (area)
        {
            case "alarm":
                AssertUnavailable(() => _store.GetAlarm());
                break;
            case "factor":
                AssertUnavailable(() => _store.GetFactorState(FactorId.C));
                AssertUnavailable(() => _store.UpdateFactorState(FactorId.C, s => (s, 0)));
                break;
            case "pending":
                AssertUnavailable(() => _store.ListPending());
                break;
            default:
                AssertUnavailable(() => _store.ListRuleVersionsNewestFirst(5));
                AssertUnavailable(() => _store.AppendRuleVersion(Rule(2, Rule(1, string.Empty).BodySha256)));
                break;
        }
    }

    [Fact]
    public void MalformedRow_InOneRule_NeverHidesTheNewestBehindAnOlderOne()
    {
        var v1 = Rule(1, string.Empty);
        _store.AppendRuleVersion(v1);
        _store.AppendRuleVersion(Rule(2, v1.BodySha256, "{\"v\":2}"));
        RawSql("UPDATE rule_versions SET key_id = x'0102' WHERE seq = 2");
        AssertUnavailable(() => _store.ListRuleVersionsNewestFirst(1));
    }

    [Fact]
    public void OversizeSummary_IsRejected()
    {
        _store.InsertPending(Pending("p500", new string('a', 500)));
        _store.InsertPending(Pending("p500e", string.Concat(Enumerable.Repeat("\U0001F600", 500))));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p501", new string('a', 501))));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("p501e", string.Concat(Enumerable.Repeat("\U0001F600", 501)))));
        Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("pempty", string.Empty)));
        Assert.Equal(2, _store.ListPending().Count);
    }

    [Fact]
    public void DuplicatePendingId_IsRejected()
    {
        _store.InsertPending(Pending("p1", "first"));
        Assert.Throws<InvalidOperationException>(() => _store.InsertPending(Pending("p1", "second")));
        Assert.Equal("first", Assert.Single(_store.ListPending()).Summary);
    }

    [Fact]
    public void NonAsciiCrLfAndNulInSummary_RoundTripOrReject()
    {
        const string good = "Dispositivo nuovo è 日本語 \U0001F600\r\nsecond line\tend";
        _store.InsertPending(Pending("good", good));
        Assert.Equal(good, _store.ListPending().Single(p => p.Id == "good").Summary);
        foreach (var bad in new[] { "a\0b", Wrap(0x202E), Wrap(0x200B), Wrap(0xFEFF), Wrap(0xE0041), Wrap(0xE0100), Wrap(0xFE0F), "a" + (char)0xD800 + "b", "a\u0007b", Wrap(0x2028) })
        {
            Assert.Throws<ArgumentException>(() => _store.InsertPending(Pending("bad", bad)));
        }

        Assert.Single(_store.ListPending());
    }

    private static string Wrap(int codePoint) => "a" + char.ConvertFromUtf32(codePoint) + "b";

    [Fact]
    public void UnknownSchemaVersion_IsUnavailable()
    {
        _store.GetAlarm();
        RawSql("UPDATE meta SET schema_version = 2");
        AssertUnavailable(() => _store.GetAlarm());
        AssertUnavailable(() => _store.SetSetting("k", [1]));
        AssertUnavailable(() => new TrustStore(new AssistantDataPaths(_root), _clock).GetFactorState(FactorId.A));
        RawSql("INSERT INTO meta(schema_version) VALUES (1)");
        AssertUnavailable(() => _store.GetAlarm());
    }

    [Fact]
    public void GarbageDatabaseFile_IsUnavailable()
    {
        Directory.CreateDirectory(_paths.TrustDirectory);
        File.WriteAllBytes(_paths.TrustDatabasePath, Encoding.ASCII.GetBytes(new string('x', 4096)));
        AssertUnavailable(() => _store.GetAlarm());
        AssertUnavailable(() => _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
        Assert.Equal(new string('x', 4096), TestDirectories.ReadSharedText(_paths.TrustDatabasePath));
    }

    [Theory]
    [InlineData("CREATE TRIGGER evil AFTER INSERT ON proof_failures BEGIN DELETE FROM proof_failures; END")]
    [InlineData("CREATE TRIGGER evil2 AFTER UPDATE ON alarm BEGIN UPDATE alarm SET kind = 'None'; END")]
    [InlineData("CREATE VIEW evil AS SELECT 1 AS x")]
    [InlineData("CREATE TABLE evil(x INTEGER)")]
    [InlineData("CREATE INDEX evil ON proof_failures(factor)")]
    [InlineData("DROP INDEX ix_proof_failures_at")]
    [InlineData("DROP TABLE settings")]
    public void PlantedSchemaObject_OrMissingOne_IsUnavailable(string sql)
    {
        _store.GetAlarm();
        RawSql(sql);
        AssertUnavailable(() => _store.GetAlarm());
        AssertUnavailable(() => _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
        AssertUnavailable(() => new TrustStore(new AssistantDataPaths(_root), _clock).GetFactorState(FactorId.A));
    }

    [Theory]
    // Bypass 1: same table name, extra UNIQUE ON CONFLICT IGNORE column (its autoindex has an auto name) drops every insert after the first.
    [InlineData("DROP TABLE proof_failures; CREATE TABLE proof_failures(at INTEGER NOT NULL, factor TEXT, x INTEGER NOT NULL DEFAULT 0 UNIQUE ON CONFLICT IGNORE); CREATE INDEX ix_proof_failures_at ON proof_failures(at)")]
    // An altered column or constraint on an expected table, with the same object names.
    [InlineData("ALTER TABLE alarm ADD COLUMN extra TEXT")]
    [InlineData("DROP TABLE alarm; CREATE TABLE alarm(id INTEGER NOT NULL PRIMARY KEY, kind TEXT NOT NULL, reason_code TEXT, since INTEGER)")]
    [InlineData("DROP INDEX ix_proof_failures_at; CREATE INDEX ix_proof_failures_at ON proof_failures(factor)")]
    [InlineData("DROP TABLE settings; CREATE TABLE settings(key TEXT NOT NULL, value BLOB NOT NULL)")]
    public void AlteredExpectedObject_IsUnavailable(string sql)
    {
        _store.GetAlarm();
        RawSql(sql);
        AssertUnavailable(() => _store.GetAlarm());
        AssertUnavailable(() => _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
        AssertUnavailable(() => new TrustStore(new AssistantDataPaths(_root), _clock).GetFactorState(FactorId.A));
    }

    [Fact]
    public void TriggerPlantedWithAutoindexName_ThroughWritableSchema_IsUnavailable()
    {
        _store.GetAlarm();
        // Bypass 2: a trigger named like an SQLite autoindex, written straight into the schema table.
        RawSql("PRAGMA writable_schema = ON; " +
               "INSERT INTO sqlite_schema(type, name, tbl_name, rootpage, sql) VALUES ('trigger', 'sqlite_autoindex_x_9', 'proof_failures', 0, " +
               "'CREATE TRIGGER sqlite_autoindex_x_9 AFTER INSERT ON proof_failures BEGIN DELETE FROM proof_failures; END')");
        AssertUnavailable(() => _store.GetAlarm());
        AssertUnavailable(() => _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
        AssertUnavailable(() => new TrustStore(new AssistantDataPaths(_root), _clock).GetFactorState(FactorId.A));
    }

    [Fact]
    public void CleanDatabase_StillOpensAfterUse()
    {
        _store.SetAlarm(new AlarmState(LockdownKind.RedAlarm, "ten_failures", _clock.GetUtcNow()));
        _store.InsertPending(Pending("p1"));
        _store.AppendRuleVersion(Rule(1, string.Empty));
        var again = new TrustStore(new AssistantDataPaths(_root), _clock);
        Assert.Equal(LockdownKind.RedAlarm, again.GetAlarm().Kind);
        Assert.Equal(1, again.RecordProofFailure(FactorId.C, _clock.GetUtcNow()));
    }

    [Fact]
    public void StoredRows_ContainNoSecretValues()
    {
        const string cCode = "492039";
        var seed = Encoding.ASCII.GetBytes("JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP");
        var seedBase32 = Encoding.ASCII.GetString(seed);
        // The store has no field for a code or a seed: drive every write path with realistic data and scan the live db and its -wal.
        _store.UpdateFactorState(FactorId.C, s => (s with { ConsecutiveFailures = 1, LastAcceptedStep = 56_000_000 }, 0));
        _store.RecordProofFailure(FactorId.C, _clock.GetUtcNow());
        _store.SetAlarm(new AlarmState(LockdownKind.RedAlarm, "ten_failures", _clock.GetUtcNow()));
        _store.SetSetting("alarm.phrase.hmac", HMACSHA256.HashData(seed, Encoding.UTF8.GetBytes("phrase")));
        _store.InsertPending(Pending("p1"));
        _store.AppendRuleVersion(Rule(1, string.Empty));

        foreach (var file in new[] { _paths.TrustDatabasePath, _paths.TrustDatabasePath + "-wal" })
        {
            if (!File.Exists(file))
            {
                continue;
            }

            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var raw = copy.ToArray();
            var text = Encoding.Latin1.GetString(raw);
            Assert.DoesNotContain(cCode, text, StringComparison.Ordinal);
            Assert.DoesNotContain(seedBase32, text, StringComparison.Ordinal);
            Assert.False(raw.AsSpan().IndexOf(seed) >= 0, file + " contains the seed bytes");
        }

    }
}
