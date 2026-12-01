using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityMigratorTests : IDisposable
{
    private const string ActiveJson = """{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":["calma","curiosa"],"status":"active","updated_at":"2026-10-01T10:00:00+00:00","updated_by":"owner"}""";
    private const string ProposalJson = """{"name":"Ada","address":"tu","tone":"formale","style":"breve","traits":["calma"],"status":"proposed","updated_at":"2026-10-02T10:00:00+00:00","updated_by":"assistant"}""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-migr-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly ProfileStore _profiles;
    private readonly IdentityStore _store;
    private readonly IdentityMigrator _migrator;

    public IdentityMigratorTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _profiles = new ProfileStore(_paths, Redactor());
        var time = new FixedTimeProvider(At);
        _store = new IdentityStore(_paths, _audit, time);
        _migrator = new IdentityMigrator(_store, _profiles, _audit, time);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void WriteProfile(string? active, string? proposal) =>
        File.WriteAllText(_paths.ProfilePath, "{" + string.Join(",", new[] { active is null ? null : "\"active\":" + active, proposal is null ? null : "\"proposal\":" + proposal }.Where(x => x is not null)) + "}");

    private List<AuditRecord> IdentityAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("identity.", StringComparison.Ordinal)).ToList();

    [Fact]
    public void Migration_FromActiveProfile_CreatesGenesisWithTheFiveStyleFacts_AndTheMotivation()
    {
        WriteProfile(ActiveJson, null);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(["name: Ada", "address: lei", "tone: formale", "style: breve", "traits: calma", "traits: curiosa"], active!.Entries.Select(e => e.Text));
        Assert.All(active.Entries, e =>
        {
            Assert.Equal(IdentityLayer.Style, e.Layer);
            Assert.Equal(EpistemicLevel.Observed, e.Level);
            Assert.Equal(new Provenance(ProvenanceKind.Owner, "profile.json", null, false), e.Provenance);
        });
        Assert.Equal("migration from profile 048 v1", active.Version.Motivation);
        Assert.Equal(IdentityActors.Owner, active.Version.Author);
        Assert.Null(active.Version.ParentId);
        Assert.Empty(_store.ListProposals(null, 10));
        var migrated = Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
        Assert.DoesNotContain("Ada", migrated.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_PendingProposal_BecomesAnOpenProposal()
    {
        WriteProfile(ActiveJson, ProposalJson);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        var proposal = Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Equal(active!.Version.VersionId, proposal.BaseVersionId);
        Assert.Equal(IdentityActors.Assistant, proposal.Author);
        Assert.Equal(["address: tu"], proposal.Ops.Where(o => o.Op == ProposalOpKind.Update).Select(o => o.NewEntry!.Text));
        var retire = Assert.Single(proposal.Ops, o => o.Op == ProposalOpKind.Retire);
        Assert.Equal(active.Entries.Single(e => e.Text == "traits: curiosa").EntryId, retire.EntryId);
        var update = proposal.Ops.Single(o => o.Op == ProposalOpKind.Update);
        Assert.Equal(active.Entries.Single(e => e.Text == "address: lei").EntryId, update.EntryId);
        Assert.Equal(update.EntryId, update.NewEntry!.EntryId);
        Assert.Equal(active.Entries.Single(e => e.Text == "address: lei").ContentHash, update.NewEntry.Supersedes);
    }

    [Fact]
    public void Migration_PendingProposalWithoutActiveProfile_SetsAnEmptyActiveGenesis_AndAnOpenAddProposal()
    {
        WriteProfile(null, ProposalJson);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Empty(active!.Entries);
        Assert.Equal("migration: empty genesis, profile 048 had only a proposal", active.Version.Motivation);
        Assert.Equal(IdentityActors.Owner, active.Version.Author);
        var proposal = Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Equal(active.Version.VersionId, proposal.BaseVersionId);
        Assert.Equal(IdentityActors.Assistant, proposal.Author);
        Assert.All(proposal.Ops, o => Assert.Equal(ProposalOpKind.Add, o.Op));
        Assert.Equal(["name: Ada", "address: tu", "tone: formale", "style: breve", "traits: calma"], proposal.Ops.Select(o => o.NewEntry!.Text));
    }

    [Theory]
    [InlineData(false, "profile_missing")]
    [InlineData(true, ProfileCodes.FileInvalid)]
    public void Migration_MissingOrUnreadableProfile_CreatesNothing_AuditsTheCodeOnly(bool unreadable, string code)
    {
        const string secretLookingContent = "{\"name\":\"Zorro-private\",";
        if (unreadable)
        {
            File.WriteAllText(_paths.ProfilePath, secretLookingContent);
        }

        _migrator.EnsureMigrated();

        Assert.False(_store.TryGetActive(out _));
        Assert.Empty(_store.ListVersions(null, 10));
        Assert.Empty(_store.ListProposals(null, 10));
        var skipped = Assert.Single(IdentityAudit(), r => r.Action == "identity.migration_skipped");
        Assert.Equal(code, skipped.Detail);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.migrated");
        Assert.DoesNotContain("Zorro", string.Concat(IdentityAudit().Select(r => r.Detail + r.Reason)), StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_IsIdempotent()
    {
        WriteProfile(ActiveJson, ProposalJson);
        _migrator.EnsureMigrated();
        Assert.True(_store.TryGetActive(out var first));

        _migrator.EnsureMigrated();
        new IdentityMigrator(_store, _profiles, _audit, new FixedTimeProvider(At.AddDays(3))).EnsureMigrated();

        Assert.True(_store.TryGetActive(out var second));
        Assert.Equal(first!.Version.VersionId, second!.Version.VersionId);
        Assert.Single(_store.ListVersions(null, 10));
        Assert.Single(_store.ListProposals(null, 10));
        Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
    }

    [Fact]
    public void Migration_AfterTheOwnerAddedAVersion_DoesNothing()
    {
        WriteProfile(ActiveJson, null);
        _migrator.EnsureMigrated();
        Assert.True(_store.TryGetActive(out var migrated));
        var child = _store.Commit(new IdentityCommit(migrated!.Version.VersionId, [Hashed(Entry(id: "e9"))], "owner edit", IdentityActors.Owner, true, null, []), _ => { });

        _migrator.EnsureMigrated();

        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(child.VersionId, active!.Version.VersionId);
        Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
    }

    [Fact]
    public void Migration_KeepsTheProfileTraitOrder_OneEntryPerTrait()
    {
        WriteProfile(ActiveJson.Replace("\"calma\",\"curiosa\"", "\"zelante\",\"agile\",\"calma\"", StringComparison.Ordinal), null);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(["traits: zelante", "traits: agile", "traits: calma"], active!.Entries.Skip(4).Select(e => e.Text));
        Assert.Equal(7, active.Entries.Count);
    }

    [Fact]
    public void Migration_DoesNotRunWhenTheStoreAlreadyHasAVersion()
    {
        var genesis = _store.Commit(new IdentityCommit(null, [Hashed(Entry(id: "e1"))], "owner genesis", IdentityActors.Owner, true, null, []), _ => { });
        WriteProfile(ActiveJson, null);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(genesis.VersionId, active!.Version.VersionId);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action.StartsWith("identity.migrat", StringComparison.Ordinal));
    }

    [Fact]
    public void Migration_NeverWritesProfileJson()
    {
        WriteProfile(ActiveJson, ProposalJson);
        var bytes = File.ReadAllBytes(_paths.ProfilePath);
        var written = File.GetLastWriteTimeUtc(_paths.ProfilePath);
        File.SetLastWriteTimeUtc(_paths.ProfilePath, written.AddDays(-30));
        written = File.GetLastWriteTimeUtc(_paths.ProfilePath);

        _migrator.EnsureMigrated();
        _migrator.EnsureMigrated();

        Assert.Equal(bytes, File.ReadAllBytes(_paths.ProfilePath));
        Assert.Equal(written, File.GetLastWriteTimeUtc(_paths.ProfilePath));
        Assert.Empty(Directory.GetFiles(_root, "profile.json.tmp-*"));
    }

    [Fact]
    public void Migration_RunsLazilyThroughTheStoreInitializer()
    {
        WriteProfile(ActiveJson, null);
        var services = new ServiceCollection();
        services.AddSingleton(_paths);
        services.AddSingleton(_audit);
        services.AddSingleton(_profiles);
        services.AddIdentity();
        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IdentityStore>();
        Assert.False(File.Exists(_paths.IdentityDbPath));
        Assert.Empty(IdentityAudit());

        Assert.True(store.TryGetActive(out var active));
        Assert.Equal(6, active!.Entries.Count);
        Assert.True(store.TryGetActive(out _));
        Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
    }

    [Fact]
    public void Migration_WhenTheAuditWriteFails_RollsBackAndTheStoreFailsClosed()
    {
        WriteProfile(ActiveJson, null);
        var failing = new FailingAudit(_paths, "identity.migrated");
        var store = new IdentityStore(_paths, failing, new FixedTimeProvider(At));
        store.SetInitializer(new IdentityMigrator(store, _profiles, failing, new FixedTimeProvider(At)).EnsureMigrated);

        Assert.False(store.TryGetActive(out _));
        Assert.Equal(IdentityAvailability.Unavailable, store.Availability);
        Assert.Empty(_store.ListVersions(null, 10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Migration_WhenTheProposalSaveFailsAfterTheGenesis_TheNextRunSavesTheProposalOnce(bool withActive)
    {
        WriteProfile(withActive ? ActiveJson : null, ProposalJson);
        var failing = new FailingAudit(_paths, "identity.proposal");
        var time = new FixedTimeProvider(At);
        Assert.Throws<IOException>(() => new IdentityMigrator(_store, _profiles, failing, time).EnsureMigrated());
        Assert.Single(_store.ListVersions(null, 10));
        Assert.Empty(_store.ListProposals(null, 10));

        _migrator.EnsureMigrated();
        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        var proposal = Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Equal(active!.Version.VersionId, proposal.BaseVersionId);
        Assert.Single(_store.ListVersions(null, 10));
        Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
        Assert.Single(IdentityAudit(), r => r.Action == "identity.proposal");
    }

    [Fact]
    public void Migration_AProposalAlreadyDecided_IsNeverRecreated()
    {
        WriteProfile(ActiveJson, ProposalJson);
        _migrator.EnsureMigrated();
        var saved = Assert.Single(_store.ListProposals(null, 10));
        _store.SaveProposal(saved with { Status = ProposalStatus.Rejected }, _ => { });

        _migrator.EnsureMigrated();

        var only = Assert.Single(_store.ListProposals(null, 10));
        Assert.Equal(ProposalStatus.Rejected, only.Status);
    }

    [Fact]
    public void Migration_ARejectedProposalRowThatCannotBeRead_IsNeverRecreatedAsAnOpenCopy()
    {
        WriteProfile(ActiveJson, ProposalJson);
        _migrator.EnsureMigrated();
        var saved = Assert.Single(_store.ListProposals(null, 10));
        _store.SaveProposal(saved with { Status = ProposalStatus.Rejected }, _ => { });
        using (var c = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString()))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE proposals SET json = '{x'";
            cmd.ExecuteNonQuery();
        }

        var fresh = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
        new IdentityMigrator(fresh, _profiles, _audit, new FixedTimeProvider(At)).EnsureMigrated();

        Assert.Empty(fresh.ListProposals(ProposalStatus.Open, 10));
        var only = Assert.Single(fresh.ListProposals(null, 10));
        Assert.Equal(saved.ProposalId, only.ProposalId);
        Assert.Equal(ProposalStatus.Rejected, only.Status);
        Assert.Single(IdentityAudit(), r => r.Action == "identity.proposal");
    }

    [Fact]
    public void Migration_AnOwnerGenesisWithAPendingProfileProposal_IsLeftAlone()
    {
        _store.Commit(new IdentityCommit(null, [Hashed(Entry(id: "e1"))], "owner genesis", IdentityActors.Owner, true, null, []), _ => { });
        WriteProfile(ActiveJson, ProposalJson);

        _migrator.EnsureMigrated();

        Assert.Empty(_store.ListProposals(null, 10));
    }

    [Fact]
    public void Migration_TheOnlyVersionRowIsMalformed_NeverResumesAProposalNorAddsAVersion()
    {
        WriteProfile(ActiveJson, null);
        _migrator.EnsureMigrated();
        using (var c = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString()))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE versions SET json = '{not json'";
            cmd.ExecuteNonQuery();
        }

        WriteProfile(ActiveJson, ProposalJson);
        var fresh = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
        new IdentityMigrator(fresh, _profiles, _audit, new FixedTimeProvider(At)).EnsureMigrated();

        Assert.Empty(fresh.ListProposals(null, 10));
        var only = Assert.Single(fresh.ListVersions(null, 10));
        Assert.False(IdentityHashing.Verify(only, fresh.GetEntries(only)));
    }

    private static string WithTraits(string json, params string[] traits) =>
        System.Text.RegularExpressions.Regex.Replace(json, "\"traits\":\\[[^\\]]*\\]", "\"traits\":[" + string.Join(",", traits.Select(t => "\"" + t + "\"")) + "]");

    private string SkippedAudit() => string.Concat(IdentityAudit().Where(r => r.Action == "identity.migration_skipped").Select(r => r.Detail + "|" + r.Reason));

    [Theory]
    [InlineData("sono cosciente", "consciousness_claim")]
    [InlineData("m\u00b2", "invalid_text")]
    public void Migration_AnActiveTraitTheIdentityGateRefuses_IsSkipped_TheStoreStaysAvailable_AuditsTheCodeOnly(string trait, string code)
    {
        WriteProfile(WithTraits(ActiveJson, "calma", trait, "curiosa"), null);

        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        Assert.Equal(["name: Ada", "address: lei", "tone: formale", "style: breve", "traits: calma", "traits: curiosa"], active!.Entries.Select(e => e.Text));
        var skipped = Assert.Single(IdentityAudit(), r => r.Action == "identity.migration_skipped");
        Assert.StartsWith(code + ";", skipped.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(trait, SkippedAudit(), StringComparison.Ordinal);
        Assert.Single(IdentityAudit(), r => r.Action == "identity.migrated");
    }

    [Fact]
    public void Migration_ARefusedActiveNameAndTrait_DropsThemFromTheGenesis_DoesNotImportTheMisalignedProposal_AndTheStoreStaysAvailable()
    {
        WriteProfile(ActiveJson.Replace("\"name\":\"Ada\"", "\"name\":\"sono cosciente\"", StringComparison.Ordinal).Replace("\"calma\",\"curiosa\"", "\"i am conscious\"", StringComparison.Ordinal), ProposalJson);

        _migrator.EnsureMigrated();
        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(["address: lei", "tone: formale", "style: breve"], active!.Entries.Select(e => e.Text));
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        Assert.Empty(_store.ListProposals(null, 10));
        Assert.Equal(2, IdentityAudit().Count(r => r.Action == "identity.migration_skipped"));
        Assert.DoesNotContain("sono cosciente", SkippedAudit(), StringComparison.Ordinal);
        Assert.DoesNotContain("i am conscious", SkippedAudit(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sono cosciente", "consciousness_claim")]
    [InlineData("m\u00b2", "invalid_text")]
    public void Migration_AProposalTraitTheIdentityGateRefuses_IsSkipped_TheGenesisAndTheRestStay_AndLaterRestartsDoNotThrow(string trait, string code)
    {
        WriteProfile(ActiveJson, WithTraits(ProposalJson, "calma", trait));

        _migrator.EnsureMigrated();
        _migrator.EnsureMigrated();
        _migrator.EnsureMigrated();

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        Assert.Equal(6, active!.Entries.Count);
        var proposal = Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.DoesNotContain(proposal.Ops, o => o.NewEntry is { } e && e.Text.Contains(trait, StringComparison.Ordinal));
        Assert.Contains(proposal.Ops, o => o.NewEntry?.Text == "address: tu");
        Assert.Contains(code, SkippedAudit(), StringComparison.Ordinal);
        Assert.DoesNotContain(trait, SkippedAudit(), StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_AProposalWhollyRefused_KeepsTheGenesis_AndEveryRestartStaysAvailable()
    {
        WriteProfile(null, WithTraits(ProposalJson, "sono cosciente").Replace("\"Ada\"", "\"i am conscious\"", StringComparison.Ordinal));

        for (var i = 0; i < 3; i++)
        {
            var migrator = new IdentityMigrator(_store, _profiles, _audit, new FixedTimeProvider(At.AddDays(i)));
            migrator.EnsureMigrated();
        }

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(IdentityAvailability.Available, _store.Availability);
        Assert.Equal(["address: tu", "tone: formale", "style: breve"], _store.ListProposals(null, 10).SelectMany(p => p.Ops).Select(o => o.NewEntry!.Text));
        Assert.Single(_store.ListVersions(null, 10));
        Assert.NotNull(active);
    }

    [Fact]
    public void Migration_ARefusedActiveTrait_ThroughTheStoreInitializer_DoesNotMakeTheStoreUnavailable()
    {
        WriteProfile(WithTraits(ActiveJson, "sono cosciente"), WithTraits(ProposalJson, "sono cosciente"));
        var services = new ServiceCollection();
        services.AddSingleton(_paths);
        services.AddSingleton(_audit);
        services.AddSingleton(_profiles);
        services.AddIdentity();
        using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IdentityStore>();

        Assert.True(store.TryGetActive(out var active));
        Assert.Equal(IdentityAvailability.Available, store.Availability);
        Assert.Equal(4, active!.Entries.Count);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.unavailable");
    }

    [Fact]
    public void Migration_AProfileProposalWrittenAfterTheMigration_IsNeverImported()
    {
        WriteProfile(ActiveJson, null);
        _migrator.EnsureMigrated();
        WriteProfile(ActiveJson, ProposalJson.Replace("2026-10-02T10:00:00+00:00", "2026-11-05T10:00:00+00:00", StringComparison.Ordinal));

        _migrator.EnsureMigrated();
        new IdentityMigrator(_store, _profiles, _audit, new FixedTimeProvider(At.AddDays(9))).EnsureMigrated();

        Assert.Empty(_store.ListProposals(null, 10));
        Assert.Single(_store.ListVersions(null, 10));
    }

    private sealed class FailingAudit(AssistantDataPaths paths, string failingAction) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == failingAction ? throw new IOException("audit down") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
