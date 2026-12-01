using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Identity.Import;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1E2B: the importer turns a verified bundle into ONE grouped proposal; nothing becomes active and nothing is written outside the inbox.</summary>
public sealed class IdentityImporterTests : IDisposable
{
    private static string Feedback(string n) => "projects/p/memory/feedback-" + n + ".md";
    private readonly IdentityBundleFixture _f = new();
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly FailableAudit _rulesAudit;
    private readonly IdentityStore _store;
    private readonly IdentityProposalService _svc;
    private readonly OwnerRuleService _rules;
    private readonly IdentityImporter _importer;
    private readonly TripTime _svcTime;
    private readonly IdentityVersion _base;
    private readonly IdentityEntry[] _baseEntries = Enumerable.Range(0, 3).Select(i => Hashed(Entry(id: "style" + i, layer: IdentityLayer.Style, text: "Voce di stile " + i))).ToArray();

    public IdentityImporterTests()
    {
        _store = new IdentityStore(_f.Paths, _f.Audit, new FixedTime(At));
        _svcTime = new TripTime(At, _stop);
        _svc = new IdentityProposalService(_store, _f.Audit, _stop, Redactor(), _svcTime);
        _rulesAudit = new FailableAudit(_f.Paths);
        _rules = new OwnerRuleService(new OwnerRuleStore(_f.Paths), _rulesAudit, new FixedTime(At));
        _importer = new IdentityImporter(_f.Intake, _svc, _store, _rules, Redactor(), _f.Audit, new FixedTime(At), _stop, _f.Paths);
        _base = _store.Commit(new IdentityCommit(null, _baseEntries, "seed", IdentityActors.Owner, true, null, []), _ => { });
    }

    public void Dispose() => _f.Dispose();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Fails the owner-rule audit of the first rule only (a transient fault on one file).</summary>
    private sealed class FailableAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool FailNext { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (FailNext && action.StartsWith("owner_rule.", StringComparison.Ordinal))
            {
                FailNext = false;
                throw new IOException("audit disk full");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    /// <summary>Engages the emergency stop once, on the first read after <see cref="Arm"/>: the stop turns on while the proposal is being built.</summary>
    private sealed class TripTime(DateTimeOffset now, CapabilityEmergencyStop stop) : TimeProvider
    {
        private bool _armed;

        public void Arm() => _armed = true;

        public override DateTimeOffset GetUtcNow()
        {
            if (_armed)
            {
                _armed = false;
                stop.Engage();
            }

            return now;
        }
    }


    /// <summary>Fails the identity.imported summary only, and/or engages the stop on the first proposal audit (after the proposal is built, before the rules).</summary>
    private sealed class HookedAudit(AssistantDataPaths paths, CapabilityEmergencyStop stop) : AuditLedger(paths)
    {
        public bool FailSummary { get; set; }

        public bool StopAfterProposal { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (FailSummary && action == "identity.imported")
            {
                throw new IOException("audit disk full");
            }

            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            if (StopAfterProposal && action == "identity.proposed")
            {
                stop.Engage();
            }

            return record;
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: every caller passes a literal.")]
    private void RawSql(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _f.Paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private Dictionary<string, string> InboxSnapshot(string hash) =>
        Directory.GetFiles(Path.Combine(_f.Paths.IdentityInboxDir, hash), "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(_f.Paths.IdentityInboxDir, p), p => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))), StringComparer.Ordinal);

    private void CopyFixture(string name)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Identity", "Fixtures", "bundle-sanitized");
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_f.BundleDir(name), Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>A proposal needs at least one op, so a feedback-only bundle also carries one style bullet.</summary>
    private static Dictionary<string, string> WithOneEntry(Dictionary<string, string> files)
    {
        files["skills/carlo/SKILL.md"] = "## Risposte\nRisposte brevi.\n- Rispondi con una frase — il titolare ha poco tempo\n";
        return files;
    }

    private static string Code(Action act) => Assert.IsType<IdentityException>(Record.Exception(act)).Code;

    private IdentityProposal Stored(ImportReport r) => _store.GetProposal(r.ProposalId)!;

    [Fact]
    public void Import_ProducesOneGroupedIcp_WithTheParsedCounts()
    {
        CopyFixture("carlo");
        var report = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);

        Assert.Equal(new Dictionary<string, int> { ["character"] = 3, ["style"] = 2, ["procedures"] = 8, ["lessons"] = 4, ["growth"] = 4, ["errors"] = 4 }, report.Groups);
        Assert.Equal(3, report.MemoryCandidates);
        Assert.NotEmpty(report.ReferenceOnly);
        var icp = Assert.Single(_store.ListProposals(ProposalStatus.Open, 50));
        Assert.Equal(report.ProposalId, icp.ProposalId);
        Assert.True(icp.IsImport);
        Assert.Equal(IdentityActors.Import, icp.Author);
        Assert.Equal(_base.VersionId, icp.BaseVersionId);
        Assert.StartsWith("Trasloco di Carlo 2026-11-01", icp.Motivation, StringComparison.Ordinal);
        Assert.Equal(report.Groups.Values.Sum(), icp.Ops.Count);
        Assert.All(icp.Ops, o => Assert.NotNull(o.Group));
    }

    [Fact]
    public void FeedbackMemory_BecomesOwnerRuleProposals_OneByOne_ByTheAssistantActor_NotActive()
    {
        var a = Feedback("a");
        var b = Feedback("b");
        _f.Make("fb", WithOneEntry(new Dictionary<string, string> { [a] = "---\ntype: feedback\n---\nRispondi breve\n", [b] = "---\ntype: feedback\n---\nNiente emoji\n" }));
        var report = _importer.Import("fb", IdentityActors.Owner, CancellationToken.None);

        Assert.Equal([a, b], report.OwnerRuleProposals.Keys.Order().ToArray());
        Assert.Equal(2, report.OwnerRuleProposals.Values.Distinct().Count());
        foreach (var (_, id) in report.OwnerRuleProposals)
        {
            var rule = _rules.Get(id)!;
            Assert.Equal(OwnerRuleStatuses.Proposed, rule.Status);
            Assert.Equal(OwnerRuleActors.Assistant, rule.ProposedBy);
            Assert.Equal(OwnerRuleScopes.Request, rule.Scope);
            Assert.Equal(OwnerRuleEffects.Ask, rule.Effect);
            Assert.StartsWith("[import] ", rule.Text, StringComparison.Ordinal);
        }

        Assert.Empty(_rules.List(OwnerRuleStatuses.Active, 50));
        Assert.Equal(2, _rules.List(null, 50).Count);
    }

    [Fact]
    public void FeedbackRule_FaultOnOneFile_IsASkipWithACode_TheIcpAndTheOtherFileStay()
    {
        var a = Feedback("a");
        var b = Feedback("b");
        _f.Make("fb", WithOneEntry(new Dictionary<string, string> { [a] = "---\ntype: feedback\n---\nRispondi breve\n", [b] = "---\ntype: feedback\n---\nNiente emoji\n" }));
        _rulesAudit.FailNext = true;
        var report = _importer.Import("fb", IdentityActors.Owner, CancellationToken.None);

        Assert.Equal([b], report.OwnerRuleProposals.Keys.ToArray());
        Assert.Contains(new ImportSkip(a, IdentityCodes.Unavailable), report.Skipped);
        Assert.Equal(ProposalStatus.Open, Stored(report).Status);
        Assert.Single(_rules.List(null, 50));
    }

    [Fact]
    public void Import_WithNoIdentityOps_IsRefusedAsInvalidOp_NoRuleIsProposed()
    {
        _f.Make("fb", new Dictionary<string, string> { [Feedback("a")] = "---\ntype: feedback\n---\nRispondi breve\n" });

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _importer.Import("fb", IdentityActors.Owner, CancellationToken.None)));

        Assert.Empty(_store.ListProposals(null, 50));
        Assert.Empty(_rules.List(null, 50));
    }

    [Fact]
    public void NothingIsActiveAfterImport_ActiveVersionUnchanged()
    {
        CopyFixture("carlo");
        var report = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);

        Assert.True(_store.TryGetActive(out var active));
        Assert.Equal(_base.VersionId, active!.Version.VersionId);
        Assert.Equal(_baseEntries.Select(e => e.EntryId).Order(), active.Entries.Select(e => e.EntryId).Order());
        Assert.Equal(0, _store.ErrorCount());
        Assert.Empty(_rules.List(OwnerRuleStatuses.Active, 50));
        Assert.Equal(ProposalStatus.Open, Stored(report).Status);

        // The audit summary carries counts and rule ids, never imported text.
        var imported = Assert.Single(_f.AuditFor("identity.imported"));
        Assert.Equal(IdentityActors.Owner, imported.Actor);
        Assert.Contains(report.ProposalId, imported.Detail, StringComparison.Ordinal);
        Assert.Contains(report.OwnerRuleProposals.Values.Single(), imported.Detail, StringComparison.Ordinal);
        Assert.All(new[] { "Onesto", "Rispondi", "capo" }, text => Assert.DoesNotContain(text, imported.Detail, StringComparison.Ordinal));
    }

    [Fact]
    public void Import_WritesNothingOutsideTheInbox()
    {
        CopyFixture("carlo");
        var report = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);

        var candidates = Path.Combine(_f.Paths.IdentityInboxDir, report.BundleHash + ".candidates.json");
        Assert.True(File.Exists(candidates));
        Assert.Equal(3, JsonDocument.Parse(File.ReadAllText(candidates)).RootElement.GetArrayLength());
        Assert.False(Directory.Exists(Path.Combine(_f.Paths.IdentityDir, "skills")));
        var outside = Directory.GetFiles(_f.Root, "*", SearchOption.AllDirectories)
            .Where(p => !p.StartsWith(_f.Paths.IdentityInboxDir, StringComparison.Ordinal) && !p.StartsWith(_f.Paths.IdentityImportDropDir, StringComparison.Ordinal))
            .Where(p => !Path.GetFileName(p).StartsWith("identity.db", StringComparison.Ordinal) && p != _f.Paths.AuditLogPath)
            .Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(outside, n => n!.Contains("memor", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".md", StringComparison.Ordinal));
    }

    [Fact]
    public void Import_ThenDecideAllGroups_CreatesVersionAndInsertsRecords_NoLayerFull()
    {
        CopyFixture("carlo");
        var report = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        var icp = Stored(report);

        var version = _svc.Decide(icp.ProposalId, new DecideInput(icp.BaseVersionId, Enumerable.Range(0, icp.Ops.Count).ToList(), new Dictionary<int, (string, string)>(), "ok"), IdentityActors.Owner);

        Assert.NotNull(version);
        var entries = _store.GetEntries(version!);
        Assert.Equal(_baseEntries.Length + 3 + 2 + 8 + 4, entries.Count);
        Assert.Equal(2, _store.ErrorCount()); // 3 register entries, one of them "non contato"
    }

    [Theory]
    [InlineData(IdentityActors.Assistant)]
    [InlineData(IdentityActors.Import)]
    [InlineData("stranger")]
    public void Import_ByNonOwnerActor_IsForbidden(string actor)
    {
        CopyFixture("carlo");
        Assert.Equal(IdentityCodes.Forbidden, Code(() => _importer.Import("carlo", actor, CancellationToken.None)));

        Assert.Empty(_f.InboxEntries());
        Assert.Empty(_store.ListProposals(null, 50));
        Assert.Contains(_f.AuditFor("identity.refused"), r => r.Reason == IdentityCodes.Forbidden);
    }

    [Fact]
    public void Import_UnderEmergencyStop_IsRefusedBeforeAnyWrite()
    {
        CopyFixture("carlo");
        _stop.Engage();
        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Empty(_f.InboxEntries());
        Assert.Empty(_store.ListProposals(null, 50));
        Assert.Contains(_f.AuditFor("identity.refused"), r => r.Reason == IdentityCodes.EmergencyStop);
    }

    [Fact]
    public void Import_StopEngagedWhileTheProposalIsBuilt_NoProposalAndNoRule()
    {
        CopyFixture("carlo");
        _svcTime.Arm();
        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Empty(_store.ListProposals(null, 50));
        Assert.Empty(_rules.List(null, 50));
    }

    [Fact]
    public void Import_Twice_WhileTheFirstIsOpen_IsImportPending_AndAllowedAfterTheDecision()
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);

        Assert.Equal(IdentityBundleCodes.ImportPending, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));
        Assert.Single(_store.ListProposals(null, 50));
        Assert.Single(_rules.List(null, 50)); // the refused second import proposed no second rule
        Assert.Contains(_f.AuditFor("identity.refused"), r => r.Reason == IdentityBundleCodes.ImportPending);

        var icp = Stored(first);
        Assert.Null(_svc.Decide(icp.ProposalId, new DecideInput(icp.BaseVersionId, [], new Dictionary<int, (string, string)>(), "no"), IdentityActors.Owner));
        Assert.NotEqual(first.ProposalId, _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None).ProposalId);
    }

    [Fact]
    public async Task Import_TwoConcurrentCallers_OneProposal_TheOtherIsImportPending()
    {
        CopyFixture("carlo");
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Record.Exception(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)))));

        Assert.Single(results, r => r is null);
        Assert.Equal(IdentityBundleCodes.ImportPending, Assert.IsType<IdentityException>(results.Single(r => r is not null)).Code);
        Assert.Single(_store.ListProposals(null, 50));
    }

    [Fact]
    public void Reimport_WhilePending_Is409_AndTheOpenImportsInboxIsByteIdentical()
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        var before = InboxSnapshot(first.BundleHash);
        Assert.DoesNotContain(before.Keys, k => k.EndsWith("memory-candidates.json", StringComparison.Ordinal));
        Assert.True(before.Count > 3);
        var candidatesBefore = File.ReadAllText(Path.Combine(_f.Paths.IdentityInboxDir, first.BundleHash + ".candidates.json"));

        Assert.Equal(IdentityBundleCodes.ImportPending, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Equal(before, InboxSnapshot(first.BundleHash));
        Assert.Equal(candidatesBefore, File.ReadAllText(Path.Combine(_f.Paths.IdentityInboxDir, first.BundleHash + ".candidates.json")));
        Assert.Single(Directory.GetDirectories(_f.Paths.IdentityInboxDir));
        Assert.Single(_store.ListProposals(null, 50));
    }

    [Fact]
    public void Reimport_OfANormalBundle_AfterTheProposalIsRejected_Works_AndTheContentAddressedFolderStaysIntact()
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        Assert.DoesNotContain(InboxSnapshot(first.BundleHash).Keys, k => k.EndsWith("memory-candidates.json", StringComparison.Ordinal));
        var icp = Stored(first);
        Assert.Null(_svc.Decide(icp.ProposalId, new DecideInput(icp.BaseVersionId, [], new Dictionary<int, (string, string)>(), "no"), IdentityActors.Owner));

        var second = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);

        Assert.Equal(first.BundleHash, second.BundleHash);
        Assert.NotEqual(first.ProposalId, second.ProposalId);
        Assert.True(File.Exists(Path.Combine(_f.Paths.IdentityInboxDir, second.BundleHash + ".candidates.json")));
        Assert.DoesNotContain(InboxSnapshot(second.BundleHash).Keys, k => k.EndsWith("memory-candidates.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Reimport_WhilePending_WithAFailingReceivedAudit_DeletesNothingAndTouchesNothing()
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        var before = InboxSnapshot(first.BundleHash);
        var failing = new IdentityBundleIntake(_f.Paths, Redactor(), new FailingReceivedAudit(_f.Paths));
        var importer = new IdentityImporter(failing, _svc, _store, _rules, Redactor(), _f.Audit, new FixedTime(At), _stop, _f.Paths);

        Assert.NotNull(Record.Exception(() => importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Equal(before, InboxSnapshot(first.BundleHash));
        Assert.Single(_store.ListProposals(null, 50));
    }

    private sealed class FailingReceivedAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "identity.import.received" ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public void Reimport_With51NewerOpenProposals_IsStillImportPending()
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        RawSql("UPDATE proposals SET created_at = '2000-01-01T00:00:00.0000000+00:00' WHERE is_import = 1");
        for (var i = 0; i < 51; i++)
        {
            _svc.Create(new ProposalInput(_base.VersionId, [AddOp(i)], "motivo " + i, []), IdentityActors.Assistant);
        }

        Assert.DoesNotContain(_store.ListProposals(ProposalStatus.Open, 200), p => p.ProposalId == first.ProposalId); // the page really hides it
        Assert.Equal(IdentityBundleCodes.ImportPending, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Equal(52, CountRows("SELECT COUNT(*) FROM proposals"));
    }

    [Theory]
    [InlineData("UPDATE proposals SET json = '{x' WHERE is_import = 1")]
    [InlineData("UPDATE proposals SET json = json_set(json, '$.proposal_id', 'forged') WHERE is_import = 1")]
    [InlineData("UPDATE proposals SET json = '{}' WHERE is_import = 1")]
    public void Reimport_WithACorruptedOpenImportRow_IsStillImportPending(string corrupt)
    {
        CopyFixture("carlo");
        var first = _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None);
        var before = InboxSnapshot(first.BundleHash);
        RawSql(corrupt);

        Assert.Equal(IdentityBundleCodes.ImportPending, Code(() => _importer.Import("carlo", IdentityActors.Owner, CancellationToken.None)));

        Assert.Equal(1, CountRows("SELECT COUNT(*) FROM proposals"));
        Assert.Equal(before, InboxSnapshot(first.BundleHash));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: every caller passes a literal.")]
    private long CountRows(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _f.Paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Import_Refused_WritesNoMemoryCandidates()
    {
        var a = Feedback("a");
        _f.Make("fb", new Dictionary<string, string> { [a] = "---\ntype: feedback\n---\nRispondi breve\n", ["projects/p/memory/user-x.md"] = "---\ntype: user\n---\nUn ricordo\n" });

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _importer.Import("fb", IdentityActors.Owner, CancellationToken.None)));

        Assert.Empty(Directory.GetFiles(_f.Paths.IdentityInboxDir, "*candidates.json", SearchOption.AllDirectories));
        Assert.Empty(_store.ListProposals(null, 50));
    }

    [Fact]
    public void FailingSummaryAudit_AfterTheCommit_ReportsTheFlag_TheProposalAndRulesStay()
    {
        var a = Feedback("a");
        _f.Make("fb", WithOneEntry(new Dictionary<string, string> { [a] = "---\ntype: feedback\n---\nRispondi breve\n" }));
        var audit = new HookedAudit(_f.Paths, _stop) { FailSummary = true };
        var importer = new IdentityImporter(_f.Intake, _svc, _store, _rules, Redactor(), audit, new FixedTime(At), _stop, _f.Paths);

        var report = importer.Import("fb", IdentityActors.Owner, CancellationToken.None);

        Assert.True(report.SummaryAuditFailed);
        Assert.Equal(ProposalStatus.Open, Stored(report).Status);
        Assert.Single(_rules.List(null, 50));
        Assert.True(File.Exists(Path.Combine(_f.Paths.IdentityInboxDir, report.BundleHash + ".candidates.json")));
        Assert.Empty(_f.AuditFor("identity.imported"));
    }

    [Fact]
    public void Import_WithAWorkingSummaryAudit_DoesNotSetTheFlag()
    {
        CopyFixture("carlo");
        Assert.False(_importer.Import("carlo", IdentityActors.Owner, CancellationToken.None).SummaryAuditFailed);
    }

    [Fact]
    public void Import_StopEngagedAfterTheProposalIsSaved_ProposesNoOwnerRule_EachFileIsASkip()
    {
        var a = Feedback("a");
        var b = Feedback("b");
        _f.Make("fb", WithOneEntry(new Dictionary<string, string> { [a] = "---\ntype: feedback\n---\nRispondi breve\n", [b] = "---\ntype: feedback\n---\nNiente emoji\n" }));
        var svc = new IdentityProposalService(_store, new HookedAudit(_f.Paths, _stop) { StopAfterProposal = true }, _stop, Redactor(), new FixedTime(At));
        var importer = new IdentityImporter(_f.Intake, svc, _store, _rules, Redactor(), _f.Audit, new FixedTime(At), _stop, _f.Paths);

        var report = importer.Import("fb", IdentityActors.Owner, CancellationToken.None);

        Assert.Empty(_rules.List(null, 50));
        Assert.Empty(report.OwnerRuleProposals);
        Assert.Equal([new ImportSkip(a, IdentityCodes.EmergencyStop), new ImportSkip(b, IdentityCodes.EmergencyStop)], report.Skipped.Where(s => s.Code == IdentityCodes.EmergencyStop).OrderBy(s => s.SourcePath, StringComparer.Ordinal).ToArray());
        Assert.Equal(ProposalStatus.Open, Stored(report).Status);
    }
}
