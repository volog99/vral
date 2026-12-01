using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-ident-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IdentityStore _store;

    public IdentityStoreTests()
    {
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _store = NewStore();
    }

    private sealed record Outcome(IdentityVersion? Version, string? Error);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private IdentityStore NewStore() => new(_paths, _audit, new FixedTimeProvider(At));

    private static IdentityEntry E(string id, string text = "Risponde in modo calmo") => Hashed(Entry(text: text, id: id));

    private IdentityVersion Commit(IdentityStore store, string? parent, IdentityEntry[] entries, bool move = true, IdentityProposal? proposal = null, Action<IdentityVersion>? audit = null) =>
        store.Commit(new IdentityCommit(parent, entries, "motivo", IdentityActors.Owner, move, proposal, []),
            audit ?? (v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId)));

    private IdentityVersion Commit(string? parent, params IdentityEntry[] entries) => Commit(_store, parent, entries);

    private static IdentityProposal Proposal(string id, string baseId, ProposalStatus status = ProposalStatus.Open) =>
        new(id, baseId, [AddOp(1)], "motivo", [], IdentityActors.Assistant, status, [], null, At, null, null);

    private void SaveProposal(IdentityProposal p) => _store.SaveProposal(p, x => _audit.Write(IdentityActors.Assistant, "identity.proposal", "ok", detail: x.ProposalId));

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: every caller passes a literal.")]
    private long Scalar(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: every caller passes a literal.")]
    private void RawSql(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private List<AuditRecord> IdentityAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("identity.", StringComparison.Ordinal)).ToList();

    [Fact]
    public void Paths_LiveUnderTheIdentityDirectory()
    {
        Assert.Equal(Path.Combine(_root, "identity"), _paths.IdentityDir);
        Assert.Equal(Path.Combine(_root, "identity", "identity.db"), _paths.IdentityDbPath);
        Assert.Equal(Path.Combine(_root, "identity", "inbox"), _paths.IdentityInboxDir);
        Assert.Equal(Path.Combine(_root, "identity", "import"), _paths.IdentityImportDropDir);
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        Assert.True(Directory.Exists(_paths.IdentityInboxDir) && Directory.Exists(_paths.IdentityImportDropDir) && File.Exists(_paths.IdentityDbPath));
    }

    [Fact]
    public void AddIdentity_RegistersOneStoreAsSingleton_WithProductionDefaults()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_paths);
        services.AddSingleton(_audit);
        services.AddSingleton(new Ryzhuk.Assistant.Core.Profile.ProfileStore(_paths, Redactor()));
        services.AddIdentity();
        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<IdentityStore>();
        Assert.Same(first, provider.GetRequiredService<IdentityStore>());
        Assert.Equal(IdentityAvailability.Available, first.Availability);
    }

    [Fact]
    public void CorruptDb_IsUnavailable_NoException_AuditWritten()
    {
        Directory.CreateDirectory(_paths.IdentityDir);
        File.WriteAllBytes(_paths.IdentityDbPath, Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 % 251)).ToArray());
        var store = NewStore();

        Assert.Equal(IdentityAvailability.Unavailable, store.Availability);
        Assert.False(store.TryGetActive(out var active));
        Assert.Null(active);
        Assert.Null(store.GetVersion("x"));
        Assert.Empty(store.ListVersions(null, 10));
        Assert.Empty(store.ListProposals(null, 10));
        Assert.Equal(0, store.ErrorCount());
        Assert.Equal(IdentityCodes.Unavailable, Assert.Throws<IdentityException>(() => Commit(store, null, [E("a")])).Code);
        Assert.Equal(IdentityCodes.Unavailable, Assert.Throws<IdentityException>(() => store.SaveProposal(Proposal("p", "b"), _ => { })).Code);

        var records = IdentityAudit();
        Assert.True(records.Count == 1 && records[0].Outcome == "deny", $"audited {records.Count} identity records");
        Assert.DoesNotContain(_root, string.Join("|", records.Select(r => r.Reason + r.Detail)), StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedRow_IsUnavailable()
    {
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        RawSql("UPDATE meta SET schema_version = 'garbage'");
        Assert.Equal(IdentityAvailability.Unavailable, NewStore().Availability);

        RawSql("UPDATE meta SET schema_version = 99");
        var future = NewStore();
        Assert.Equal(IdentityAvailability.Unavailable, future.Availability);
        Assert.False(future.TryGetActive(out _));
    }

    [Fact]
    public void MalformedVersionRow_TryGetActiveReturnsFalse_NoException()
    {
        Commit(null, E("a"));
        RawSql("UPDATE versions SET json = '{not json'");

        Assert.False(_store.TryGetActive(out var active));
        Assert.Null(active);
        Assert.Null(_store.GetVersion("anything"));
    }

    [Fact]
    public void ListVersions_OneMalformedRow_IsKeptAsAnUnverifiableRow_TheOthersStayListed()
    {
        var first = Commit(null, E("a"));
        var second = Commit(first.VersionId, E("a"), E("b", "Seconda voce"));
        RawSql("UPDATE versions SET json = '{not json' WHERE version_id = '" + second.VersionId + "'");

        var list = _store.ListVersions(null, 50);

        Assert.Equal([second.VersionId, first.VersionId], list.Select(v => v.VersionId));
        Assert.Equal(2, list[0].Seq);
        Assert.Equal(first.VersionId, list[0].ParentId);
        Assert.False(IdentityHashing.Verify(list[0], _store.GetEntries(list[0])));
        Assert.True(IdentityHashing.Verify(list[1], _store.GetEntries(list[1])));
    }

    [Fact]
    public void HasVersions_IsFalseOnAnEmptyStore_TrueOnceAVersionExists()
    {
        Assert.False(_store.HasVersions());

        Commit(null, E("a"));

        Assert.True(_store.HasVersions());
    }

    [Fact]
    public void TamperedEntryRow_FallsBackToTheLastVerifiedVersion()
    {
        var first = Commit(null, E("a"));
        var second = Commit(first.VersionId, E("a"), E("b", "Seconda voce"));
        Assert.True(_store.TryGetActive(out var before));
        Assert.True(before is { FellBack: false } && before.Version.VersionId == second.VersionId);

        RawSql("UPDATE entries SET json = replace(json, 'Seconda voce', 'Seconda vocx') WHERE entry_id = 'b'");

        Assert.True(_store.TryGetActive(out var after));
        Assert.True(after!.FellBack);
        Assert.Equal(first.VersionId, after.Version.VersionId);
        Assert.Equal(["a"], after.Entries.Select(e => e.EntryId).ToArray());
    }

    [Theory]
    [InlineData("UPDATE entries SET json = json_set(json, '$.provenance', json('null')) WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = json_set(json, '$.evidence', json('[null]')) WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = json_set(json, '$.evidence', json('null')) WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = json_set(json, '$.scope', json('null')) WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = '{bad' WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = 'null' WHERE entry_id = 'b'")]
    [InlineData("UPDATE entries SET json = '[]' WHERE entry_id = 'b'")]
    [InlineData("UPDATE versions SET json = json_set(json, '$.entryHashes', json('null')) WHERE seq = 2")]
    public void CorruptActiveVersionRow_NeverThrows_AndFallsBackToTheVerifiedParent(string corruption)
    {
        var first = Commit(null, E("a"));
        Commit(first.VersionId, E("a"), E("b", "Seconda voce"));
        RawSql(corruption);

        var ex = Record.Exception(() => _store.TryGetActive(out _));
        Assert.Null(ex);
        Assert.True(_store.TryGetActive(out var active), corruption);
        Assert.True(active!.FellBack);
        Assert.Equal(first.VersionId, active.Version.VersionId);
        Assert.Equal(["a"], active.Entries.Select(e => e.EntryId).ToArray());
    }

    [Fact]
    public void DuplicateVersion_StillMovesTheActivePointer_UpsertsTheProposalAndRecordsAndAudits()
    {
        var parent = Commit(null, E("a"));
        var created = Commit(_store, parent.VersionId, [E("a"), E("b", "B")], move: false);
        var audits = 0;
        var accepted = Proposal("p1", parent.VersionId, ProposalStatus.Accepted);
        var growth = new ProposalRecord(new GrowthEvent(0, At, "skill", "n", null, null, null, []), null, null);

        var again = _store.Commit(new IdentityCommit(parent.VersionId, [E("a"), E("b", "B")], "motivo", IdentityActors.Owner, true, accepted, [growth]), _ => audits++);

        Assert.Equal(created.VersionId, again.VersionId);
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(created.VersionId, active!.Version.VersionId);
        Assert.Equal(ProposalStatus.Accepted, _store.GetProposal("p1")?.Status);
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM growth"));
        Assert.Equal(1, audits);
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM versions"));
    }

    [Fact]
    public void DuplicateVersion_WithMoveActive_RefusesWhenTheActiveIsNeitherTheParentNorTheVersion()
    {
        var parent = Commit(null, E("a"));
        var created = Commit(_store, parent.VersionId, [E("a"), E("b", "B")], move: false);
        var other = Commit(parent.VersionId, E("a"), E("c", "C"));
        var audits = 0;

        var ex = Assert.Throws<IdentityException>(() => _store.Commit(new IdentityCommit(parent.VersionId, [E("a"), E("b", "B")], "motivo", IdentityActors.Owner, true, null, []), _ => audits++));

        Assert.Equal(IdentityCodes.ProposalChanged, ex.Code);
        Assert.Equal(0, audits);
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(other.VersionId, active!.Version.VersionId);
        Assert.NotEqual(created.VersionId, active.Version.VersionId);
    }

    [Fact]
    public void NoVerifiedVersion_TryGetActiveReturnsFalse()
    {
        Assert.False(_store.TryGetActive(out var none));
        Assert.Null(none);
        Assert.Equal(IdentityAvailability.Available, _store.Availability);

        Commit(null, E("a"));
        RawSql("UPDATE entries SET json = replace(json, 'calmo', 'calmx')");
        Assert.False(_store.TryGetActive(out var tampered));
        Assert.Null(tampered);
    }

    [Fact]
    public void EmptyActiveVersion_TryGetActiveReturnsItWithNoEntries()
    {
        var genesis = Commit(null);

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(genesis.VersionId, active!.Version.VersionId);
        Assert.Empty(active.Entries);
        Assert.False(active.FellBack);
    }

    [Fact]
    public void Commit_AuditFailure_RollsBackEverything()
    {
        var first = Commit(null, E("a"));
        SaveProposal(Proposal("p-open", first.VersionId));
        TestDirectories.ReplaceFileWithDirectory(_paths.AuditLogPath);

        var next = new IdentityCommit(first.VersionId, [E("a"), E("b", "Nuova voce")], "motivo", IdentityActors.Owner, true, Proposal("p-new", first.VersionId, ProposalStatus.Accepted),
            [new ProposalRecord(new GrowthEvent(0, At, "skill", "nota", null, null, null, []), null, null)]);
        Assert.NotNull(Record.Exception(() => _store.Commit(next, v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId))));

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(first.VersionId, active!.Version.VersionId);
        Assert.Equal((1, 1, 0, 1), ((int)Scalar("SELECT COUNT(*) FROM versions"), (int)Scalar("SELECT COUNT(*) FROM entries"), (int)Scalar("SELECT COUNT(*) FROM growth"), (int)Scalar("SELECT COUNT(*) FROM proposals")));
        Assert.Equal(ProposalStatus.Open, _store.GetProposal("p-open")!.Status);
        Assert.Null(_store.GetProposal("p-new"));
    }

    [Fact]
    public void SaveProposal_AuditFailure_RollsBack()
    {
        Commit(null, E("a"));
        TestDirectories.ReplaceFileWithDirectory(_paths.AuditLogPath);

        Assert.NotNull(Record.Exception(() => _store.SaveProposal(Proposal("p", "b"), x => _audit.Write("a", "identity.proposal", "ok", detail: x.ProposalId))));
        Assert.Null(_store.GetProposal("p"));
    }

    [Fact]
    public void Commit_MarksOtherOpenProposalsStale()
    {
        var first = Commit(null, E("a"));
        SaveProposal(Proposal("p-winner", first.VersionId));
        SaveProposal(Proposal("p-other", first.VersionId));
        SaveProposal(Proposal("p-rejected", first.VersionId, ProposalStatus.Rejected));

        var second = Commit(_store, first.VersionId, [E("a"), E("b", "Altra voce")], proposal: Proposal("p-winner", first.VersionId, ProposalStatus.Accepted));

        Assert.Equal(ProposalStatus.Accepted, _store.GetProposal("p-winner")!.Status);
        Assert.Equal(ProposalStatus.Stale, _store.GetProposal("p-other")!.Status);
        Assert.Equal(ProposalStatus.Rejected, _store.GetProposal("p-rejected")!.Status);
        Assert.Equal(second.VersionId, _store.GetVersion(second.VersionId)!.VersionId);
        Assert.Equal("p-winner", second.ProposalId);
        Assert.Equal(["p-other"], _store.ListProposals(ProposalStatus.Stale, 10).Select(p => p.ProposalId).ToArray());
    }

    [Fact]
    public async Task TwoConcurrentCommits_OnTheSameParent_SecondSeesTheMovedActive()
    {
        var first = Commit(null, E("a"));
        var start = new TaskCompletionSource();
        var workers = Enumerable.Range(0, 16).Select(i => Task.Run(async () =>
        {
            await start.Task;
            try
            {
                return new Outcome(Commit(_store, first.VersionId, [E("a"), E("w" + i, "Voce " + i)]), null);
            }
            catch (IdentityException ex)
            {
                return new Outcome(null, ex.Code);
            }
        })).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(workers);

        var winners = results.Where(r => r.Version is not null).ToList();
        Assert.True(winners.Count == 1, "winners: " + winners.Count + ", errors: " + string.Join(",", results.Select(r => r.Error)));
        Assert.All(results.Where(r => r.Version is null), r => Assert.Equal(IdentityCodes.ProposalChanged, r.Error));
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(winners[0].Version!.VersionId, active!.Version.VersionId);
        Assert.Equal(2, _store.ListVersions(null, 50).Count);
    }

    [Fact]
    public void ConcurrentWriter_AnotherStoreInstance_CannotMoveTheActiveFromTheSameParent()
    {
        var first = Commit(null, E("a"));
        var other = NewStore();

        var winner = Commit(other, first.VersionId, [E("a"), E("b", "Voce b")]);
        var ex = Assert.Throws<IdentityException>(() => Commit(_store, first.VersionId, [E("a"), E("c", "Voce c")]));

        Assert.Equal(IdentityCodes.ProposalChanged, ex.Code);
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(winner.VersionId, active!.Version.VersionId);
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM versions"));
    }

    [Fact]
    public void DuplicateVersion_IsIdempotent()
    {
        var audits = 0;
        var first = Commit(_store, null, [E("a")], audit: _ => audits++);
        var again = Commit(_store, null, [E("a")], audit: _ => audits++);

        Assert.Equal(first.VersionId, again.VersionId);
        Assert.Equal(first.Seq, again.Seq);
        Assert.Equal(2, audits); // a re-commit still audits its decision; only the row inserts are skipped
        Assert.Equal((1, 1), ((int)Scalar("SELECT COUNT(*) FROM versions"), (int)Scalar("SELECT COUNT(*) FROM version_entries")));
    }

    [Fact]
    public void Initializer_RunsOnce_BeforeTheFirstRead()
    {
        var runs = 0;
        _store.SetInitializer(() =>
        {
            runs++;
            Commit(_store, null, [E("seed")]);
        });

        Assert.True(_store.TryGetActive(out var active));
        Assert.True(_store.TryGetActive(out _));
        Assert.Equal(1, runs);
        Assert.Equal(["seed"], active!.Entries.Select(e => e.EntryId).ToArray());
    }

    [Fact]
    public void ThrowingInitializer_MakesTheStoreUnavailable()
    {
        _store.SetInitializer(() => throw new InvalidOperationException("boom with secret-looking value sk-123"));

        Assert.Equal(IdentityAvailability.Unavailable, _store.Availability);
        Assert.False(_store.TryGetActive(out _));
        Assert.Equal(IdentityCodes.Unavailable, Assert.Throws<IdentityException>(() => Commit(null, E("a"))).Code);
        var records = IdentityAudit();
        Assert.Single(records);
        Assert.DoesNotContain("sk-123", records[0].Reason + records[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ListVersions_PagesBySeq_NewestFirst_LimitCappedAt50()
    {
        string? parent = null;
        for (var i = 1; i <= 55; i++)
        {
            parent = Commit(parent, E("e" + i, "Voce " + i)).VersionId;
        }

        var all = _store.ListVersions(null, 1000);
        Assert.Equal(Enumerable.Range(6, 50).Reverse().Select(n => (long)n), all.Select(v => v.Seq));
        Assert.Equal([5L, 4L, 3L], _store.ListVersions(6, 3).Select(v => v.Seq));
        Assert.Equal(5, _store.ListVersions(6, 100).Count);
        Assert.Single(_store.ListVersions(null, 0));
        Assert.Empty(_store.ListVersions(1, 10));
    }

    [Fact]
    public void OversizeText_RoundTripsOnlyUnderTheCap()
    {
        var atCap = Commit(null, E("a", new string('x', IdentityLimits.MaxText)));
        Assert.Equal(IdentityLimits.MaxText, _store.GetEntries(atCap)[0].Text.Length);

        var over = E("b", new string('y', IdentityLimits.MaxText + 1));
        Assert.Equal(IdentityCodes.TextTooLong, Assert.Throws<IdentityException>(() => Commit(atCap.VersionId, over)).Code);
        var longWhy = Hashed(Entry(why: new string('w', IdentityLimits.MaxWhy + 1), id: "c"));
        Assert.Equal(IdentityCodes.WhyTooLong, Assert.Throws<IdentityException>(() => Commit(atCap.VersionId, longWhy)).Code);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM versions"));
    }

    [Fact]
    public void NonAsciiBomCrlfAndNul_TextRoundTripOrReject()
    {
        const string text = "Perché è così﻿\r\nriga due\0fine \U0001F600";
        var version = Commit(null, E("a", text));

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(text, active!.Entries.Single().Text);
        Assert.Equal(text, _store.GetEntries(version).Single().Text);
        Assert.False(active.FellBack);
    }

    [Fact]
    public void EntriesOfAVersion_ReadBackInTheOrderTheyWereInserted()
    {
        var entries = new[] { "e5", "e3", "e1", "e4", "e2" }.Select(id => E(id, "Voce " + id)).ToArray();
        Assert.NotEqual(entries.Select(e => e.EntryId), entries.OrderBy(e => e.ContentHash, StringComparer.Ordinal).Select(e => e.EntryId));

        var version = Commit(null, entries);

        Assert.Equal(["e5", "e3", "e1", "e4", "e2"], _store.GetEntries(version).Select(e => e.EntryId));
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(["e5", "e3", "e1", "e4", "e2"], active!.Entries.Select(e => e.EntryId));
    }

    [Fact]
    public void CommitRefusesAnEntryWhoseHashDoesNotMatch()
    {
        var forged = E("a") with { Text = "cambiato dopo l'hash" };

        Assert.Equal(IdentityCodes.IntegrityFailed, Assert.Throws<IdentityException>(() => Commit(null, forged)).Code);
        Assert.False(_store.TryGetActive(out _));
    }

    [Fact]
    public void ErrorRecordsAndBudget_AreStoredWithTheCommit()
    {
        var error = new ErrorEntry(1, At, "what", "cost", "solution", "ref", null, true);
        var notCounted = error with { N = 2, Counted = false };
        _store.Commit(new IdentityCommit(null, [E("a")], "motivo", IdentityActors.Owner, true, null,
            [new ProposalRecord(null, error, null), new ProposalRecord(null, notCounted, null), new ProposalRecord(null, null, new ErrorBudget(3, "owner", At))]),
            _ => { });

        Assert.Equal(1, _store.ErrorCount());
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM error_budget"));
    }
}
