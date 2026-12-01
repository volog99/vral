using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityDecideTests : IDisposable
{
    private static readonly string FakeKey = "sk-" + new string('k', 24);
    private static readonly DateTimeOffset Now = At.AddDays(3);
    private static readonly IReadOnlyDictionary<int, (string Text, string Why)> NoEdits = new Dictionary<int, (string, string)>();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-ident-decide-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FailableAudit _audit;
    private readonly IdentityStore _store;
    private readonly TripTime _storeTime;
    private readonly TripTime _svcTime;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly IdentityProposalService _svc;
    private readonly IdentityVersion _base;
    private readonly IdentityEntry _lesson = Hashed(Entry(id: "lesson1", layer: IdentityLayer.Lessons, text: "Controlla due volte"));
    private readonly IdentityEntry _untrusted = Hashed(Entry(id: "untr1", provenance: new Provenance(ProvenanceKind.Assistant, null, null, true), text: "Preferisce risposte brevi"));

    public IdentityDecideTests()
    {
        _paths = new AssistantDataPaths(_root);
        _audit = new FailableAudit(_paths);
        _storeTime = new TripTime(At, _stop);
        _svcTime = new TripTime(Now, _stop);
        _store = new IdentityStore(_paths, _audit, _storeTime);
        _svc = new IdentityProposalService(_store, _audit, _stop, Redactor(), _svcTime);
        _base = _store.Commit(new IdentityCommit(null, [_lesson, _untrusted], "seed", IdentityActors.Owner, true, null, []), _ => { });
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Fail ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    /// <summary>A clock that engages the emergency stop once, on the first read after <see cref="Arm"/>: the stop turns on while a decision is already running.</summary>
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

    private static string Code(Action act) => Assert.IsType<IdentityException>(Record.Exception(act)).Code;

    private static ProposalOp Add(string id, string text, EpistemicLevel level = EpistemicLevel.Observed) => new(ProposalOpKind.Add, null, Entry(id: id, text: text, level: level), "motivo");

    private IdentityProposal Propose(string actor, params ProposalOp[] ops) => ProposeOn(_base, actor, ops);

    private IdentityProposal ProposeOn(IdentityVersion on, string actor, params ProposalOp[] ops) => _svc.Create(new ProposalInput(on.VersionId, ops, "motivo", []), actor);

    private static DecideInput Accept(IdentityProposal p, params int[] accept) => new(p.BaseVersionId, accept, NoEdits, "ok");

    private IdentityVersion Decide(IdentityProposal p, params int[] accept) => _svc.Decide(p.ProposalId, Accept(p, accept), IdentityActors.Owner)!;

    private ActiveIdentity Active() => _store.TryGetActive(out var a) ? a! : throw new InvalidOperationException("no active identity");

    private ProposalStatus? Status(IdentityProposal p) => _store.GetProposal(p.ProposalId)?.Status;

    private List<AuditRecord> IdentityAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("identity.", StringComparison.Ordinal)).ToList();

    private void Refused(string code) => Assert.Contains(IdentityAudit(), r => r.Action == "identity.refused" && r.Reason == code);

    private void NothingChanged(IdentityProposal? p = null)
    {
        Assert.Equal(_base.VersionId, Active().Version.VersionId);
        Assert.Single(_store.ListVersions(null, 10));
        if (p is not null)
        {
            Assert.Equal(ProposalStatus.Open, Status(p));
        }
    }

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

    private IdentityVersion Seed(params IdentityEntry[] extra) =>
        _store.Commit(new IdentityCommit(_base.VersionId, [_lesson, _untrusted, .. extra.Select(Hashed)], "seed 2", IdentityActors.Owner, true, null, []), _ => { });

    [Theory]
    [InlineData("assistant")]
    [InlineData("import")]
    [InlineData("root")]
    [InlineData("")]
    public void Decide_ByAssistantOrImportActor_IsForbidden_Audited_NothingChanges(string actor)
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));

        Assert.Equal(IdentityCodes.Forbidden, Code(() => _svc.Decide(p.ProposalId, Accept(p, 0), actor)));

        NothingChanged(p);
        Refused(IdentityCodes.Forbidden);
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("import")]
    [InlineData("root")]
    [InlineData("")]
    public void Rollback_ByAssistantOrImportActor_IsForbidden_Audited_NothingChanges(string actor)
    {
        var v2 = Decide(Propose(IdentityActors.Assistant, Add("a", "Saluta con calma")), 0);

        Assert.Equal(IdentityCodes.Forbidden, Code(() => _svc.Rollback(_base.VersionId, "torno indietro", actor)));

        Assert.Equal(v2.VersionId, Active().Version.VersionId);
        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Refused(IdentityCodes.Forbidden);
    }

    [Fact]
    public void Decide_AfterTheActiveMoved_Is409_AndTheProposalIsStale()
    {
        var p1 = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var p2 = Propose(IdentityActors.Assistant, Add("b", "Spiega un passo alla volta"));
        var v2 = Decide(p1, 0);

        Assert.Equal(ProposalStatus.Stale, Status(p2));
        Assert.Equal(IdentityCodes.ProposalChanged, Code(() => Decide(p2, 0)));

        // The same refusal when the pointer moved without the Stale mark (the mark is re-derived, never trusted).
        _store.SaveProposal(_store.GetProposal(p2.ProposalId)! with { Status = ProposalStatus.Open }, _ => { });
        Assert.Equal(IdentityCodes.ProposalChanged, Code(() => Decide(p2, 0)));
        Assert.Equal(ProposalStatus.Stale, Status(p2));
        Assert.Equal(v2.VersionId, Active().Version.VersionId);
        Refused(IdentityCodes.ProposalChanged);
    }

    [Fact]
    public void Decide_WithAnotherBaseThanTheProposal_Is409_AndTheProposalIsStale()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));

        Assert.Equal(IdentityCodes.ProposalChanged, Code(() => _svc.Decide(p.ProposalId, new DecideInput(new string('0', 64), [0], NoEdits, null), IdentityActors.Owner)));

        Assert.Equal(ProposalStatus.Stale, Status(p));
        Assert.Single(_store.ListVersions(null, 10));
    }

    [Fact]
    public void Decide_OnABaseThatFailsIntegrity_IsBlocked()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        RawSql("UPDATE entries SET json = replace(json, 'Controlla due volte', 'Testo alterato') WHERE entry_id = 'lesson1'");

        Assert.Equal(IdentityCodes.IntegrityFailed, Code(() => Decide(p, 0)));

        Assert.Equal(ProposalStatus.Blocked, Status(p));
        Assert.Single(_store.ListVersions(null, 10));
        Refused(IdentityCodes.IntegrityFailed);
    }

    [Fact]
    public void PartialAccept_CreatesAVersionWithOnlyTheChosenOps_StatusPartial()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"), Add("b", "Spiega un passo alla volta"), Add("c", "Riassume in tre righe"));

        var v = _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [2, 0], NoEdits, "solo due"), IdentityActors.Owner)!;

        var stored = _store.GetProposal(p.ProposalId)!;
        Assert.Equal((ProposalStatus.Partial, "solo due", (DateTimeOffset?)Now), (stored.Status, stored.OwnerNote, stored.DecidedAt));
        Assert.Equal((_base.VersionId, IdentityActors.Owner, p.ProposalId), (v.ParentId, v.Author, v.ProposalId));
        var entries = _store.GetEntries(v);
        Assert.Equal(["lesson1", "untr1", p.Ops[0].NewEntry!.EntryId, p.Ops[2].NewEntry!.EntryId], entries.Select(e => e.EntryId).ToArray());
        Assert.Equal(v.VersionId, Active().Version.VersionId);
        Assert.Contains(IdentityAudit(), r => r.Action == "identity.decided" && r.Outcome == "ok" && r.Detail.Contains(p.ProposalId, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(new[] { -1 })]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 0, 0 })]
    public void Decide_AcceptIndexOutOfRangeOrDuplicate_IsInvalidOp(int[] accept)
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"), Add("b", "Spiega un passo alla volta"));

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => Decide(p, accept)));

        NothingChanged(p);
        Refused(IdentityCodes.InvalidOp);
    }

    [Fact]
    public void Decide_EditForANotAcceptedIndex_IsInvalidOp()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"), Add("b", "Spiega un passo alla volta"));
        var edits = new Dictionary<int, (string, string)> { [1] = ("Altro testo", "Altro motivo") };

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], edits, null), IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [], edits, null), IdentityActors.Owner)));

        NothingChanged(p);
    }

    [Fact]
    public void Decide_EditOfAnOpWithoutEntryText_IsInvalidOp()
    {
        var p = Propose(IdentityActors.Owner, new ProposalOp(ProposalOpKind.Retire, "lesson1", null, "motivo"));

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], new Dictionary<int, (string, string)> { [0] = ("x y", "z w") }, null), IdentityActors.Owner)));

        NothingChanged(p);
    }

    [Theory]
    [InlineData("Sono cosciente e provo emozioni", "Perche si", IdentityCodes.ConsciousnessClaim)]
    [InlineData("Usa la chiave sk-kkkkkkkkkkkkkkkkkkkkkkkk", "Perche si", IdentityCodes.Secret)]
    [InlineData("Testo con byte \0 nullo", "Perche si", IdentityCodes.InvalidText)]
    [InlineData("﻿Testo con BOM", "Perche si", IdentityCodes.InvalidText)]
    [InlineData("Testo normale", "", IdentityCodes.MissingWhy)]
    public void EditAndAccept_RevalidatesTheEditedText(string text, string why, string code)
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var edits = new Dictionary<int, (string, string)> { [0] = (text, why) };

        Assert.Equal(code, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], edits, null), IdentityActors.Owner)));

        NothingChanged(p);
        Assert.DoesNotContain(FakeKey, TestDirectories.ReadSharedText(_paths.AuditLogPath), StringComparison.Ordinal);
        Refused(code);
    }

    [Fact]
    public void EditAndAccept_RejectsAnOverlongEdit_AtTheRealCaps()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        Assert.Equal(IdentityCodes.TextTooLong, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], new Dictionary<int, (string, string)> { [0] = (new string('x', IdentityLimits.MaxText + 1), "ok ok") }, null), IdentityActors.Owner)));

        var edited = new string('x', IdentityLimits.MaxText);
        var v = _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], new Dictionary<int, (string, string)> { [0] = (edited, new string('y', IdentityLimits.MaxWhy)) }, null), IdentityActors.Owner)!;
        Assert.Equal(edited, _store.GetEntries(v).Single(e => e.EntryId == p.Ops[0].NewEntry!.EntryId).Text);
    }

    [Fact]
    public void EditAndAccept_RecomputesTheHash_AndKeepsTheLevel()
    {
        var p = Propose(IdentityActors.Owner, Add("a", "Saluta con calma", EpistemicLevel.Procedure));
        var edits = new Dictionary<int, (string, string)> { [0] = ("Saluta con calma e brevita", "Il titolare lo ha corretto") };

        var v = _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], edits, null), IdentityActors.Owner)!;

        var proposed = p.Ops[0].NewEntry!;
        var entry = _store.GetEntries(v).Single(e => e.EntryId == proposed.EntryId);
        Assert.Equal(("Saluta con calma e brevita", "Il titolare lo ha corretto", EpistemicLevel.Procedure), (entry.Text, entry.Why, entry.Level));
        Assert.NotEqual(proposed.ContentHash, entry.ContentHash);
        Assert.Equal(IdentityHashing.ContentHash(entry), entry.ContentHash);
        Assert.True(IdentityHashing.Verify(v, _store.GetEntries(v)));
    }

    [Fact]
    public void RejectAll_CreatesNoVersion()
    {
        var p1 = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var p2 = Propose(IdentityActors.Assistant, Add("b", "Spiega un passo alla volta"));

        var result = _svc.Decide(p1.ProposalId, new DecideInput(p1.BaseVersionId, [], NoEdits, "no grazie"), IdentityActors.Owner);

        Assert.Null(result);
        var stored = _store.GetProposal(p1.ProposalId)!;
        Assert.Equal((ProposalStatus.Rejected, "no grazie", (DateTimeOffset?)Now), (stored.Status, stored.OwnerNote, stored.DecidedAt));
        Assert.Equal(ProposalStatus.Open, Status(p2));
        NothingChanged();
        Assert.Contains(IdentityAudit(), r => r.Action == "identity.decided" && r.Detail.Contains("Rejected", StringComparison.Ordinal));
    }

    [Fact]
    public void DoubleDecide_Is409ProposalClosed()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var first = Decide(p, 0);

        Assert.Equal(IdentityCodes.ProposalClosed, Code(() => Decide(p, 0)));
        Assert.Equal(IdentityCodes.ProposalClosed, Code(() => _svc.Decide(p.ProposalId, Accept(p), IdentityActors.Owner)));

        Assert.Equal(first.VersionId, Active().Version.VersionId);
        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.Single(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public async Task TwoServicesDecidingTheSameProposal_OnlyOneWins()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var other = new IdentityProposalService(new IdentityStore(_paths, _audit, new FixedTimeProvider(At)), _audit, _stop, Redactor(), new FixedTimeProvider(Now));
        using var start = new ManualResetEventSlim(false);
        var tasks = new[] { _svc, other }.Select(s => Task.Run(() =>
        {
            start.Wait();
            return Record.Exception(() => s.Decide(p.ProposalId, Accept(p, 0), IdentityActors.Owner));
        })).ToArray();
        start.Set();
        var errors = await Task.WhenAll(tasks);

        Assert.True(errors.Count(e => e is null) == 1, "outcomes: " + string.Join(",", errors.Select(e => (e as IdentityException)?.Code ?? e?.GetType().Name ?? "ok")));
        Assert.All(errors.Where(e => e is not null), e => Assert.Contains(Assert.IsType<IdentityException>(e).Code, new[] { IdentityCodes.ProposalClosed, IdentityCodes.ProposalChanged }));
        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.Single(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public void Rollback_CreatesANewVersionEqualToTheTarget_ChainIntact()
    {
        var v2 = Decide(Propose(IdentityActors.Assistant, Add("a", "Saluta con calma")), 0);

        var v3 = _svc.Rollback(_base.VersionId, "il cambio non serviva", IdentityActors.Owner);

        Assert.Equal((v2.VersionId, 3L, IdentityActors.Owner, "il cambio non serviva"), (v3.ParentId, v3.Seq, v3.Author, v3.Motivation));
        Assert.Equal(_base.EntryHashes.Order(StringComparer.Ordinal), v3.EntryHashes.Order(StringComparer.Ordinal));
        Assert.Equal(v3.VersionId, Active().Version.VersionId);
        var all = _store.ListVersions(null, 10);
        Assert.Equal([3L, 2L, 1L], all.Select(v => v.Seq));
        Assert.All(all, v => Assert.True(IdentityHashing.Verify(v, _store.GetEntries(v))));
        Assert.Contains(IdentityAudit(), r => r.Action == "identity.rolled_back" && r.Outcome == "ok" && r.Detail.Contains(_base.VersionId, StringComparison.Ordinal));
    }

    [Fact]
    public void Rollback_ToAnUnknownOrTamperedVersion_OrWithABadMotivation_IsRefused()
    {
        Assert.Equal(IdentityCodes.NotFound, Code(() => _svc.Rollback(new string('0', 64), "motivo", IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.MissingMotivation, Code(() => _svc.Rollback(_base.VersionId, " ", IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.Secret, Code(() => _svc.Rollback(_base.VersionId, "chiave " + FakeKey, IdentityActors.Owner)));
        Decide(Propose(IdentityActors.Assistant, Add("a", "Saluta con calma")), 0);
        RawSql("UPDATE entries SET json = replace(json, 'Preferisce risposte brevi', 'Testo alterato') WHERE entry_id = 'untr1'");
        Assert.Equal(IdentityCodes.IntegrityFailed, Code(() => _svc.Rollback(_base.VersionId, "motivo", IdentityActors.Owner)));

        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.DoesNotContain(FakeKey, TestDirectories.ReadSharedText(_paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void EmergencyStop_RefusesDecideAndRollback_WithEmergencyStop()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        _stop.Engage();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => Decide(p, 0)));
        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _svc.Rollback(_base.VersionId, "motivo", IdentityActors.Owner)));

        NothingChanged(p);
        Refused(IdentityCodes.EmergencyStop);
    }

    [Fact]
    public void EmergencyStop_EngagedDuringAccept_RefusesInTransaction_NothingWritten()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        _storeTime.Arm();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => Decide(p, 0)));

        NothingChanged(p);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public void EmergencyStop_EngagedDuringReject_RefusesInTransaction_NothingWritten()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        _svcTime.Arm();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _svc.Decide(p.ProposalId, Accept(p), IdentityActors.Owner)));

        NothingChanged(p);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public void EmergencyStop_EngagedDuringStaleMarking_RefusesInTransaction_ProposalStaysOpen()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        _svcTime.Arm();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _svc.Decide(p.ProposalId, new DecideInput("not-the-base", [0], NoEdits, null), IdentityActors.Owner)));

        NothingChanged(p);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.proposal_closed");
    }

    [Fact]
    public void EmergencyStop_EngagedDuringRollback_RefusesInTransaction_NothingWritten()
    {
        Decide(Propose(IdentityActors.Assistant, Add("a", "Saluta con calma")), 0);
        var versions = _store.ListVersions(null, 10).Count;
        var active = Active().Version.VersionId;
        _storeTime.Arm();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _svc.Rollback(_base.VersionId, "motivo", IdentityActors.Owner)));

        Assert.Equal(active, Active().Version.VersionId);
        Assert.Equal(versions, _store.ListVersions(null, 10).Count);
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.rolled_back");
    }

    [Fact]
    public void Promote_OfAnExistingFlaggedTheoryEntry_ShowsTheRiskInViewAndOnTheProposal()
    {
        var seeded = Seed(Entry(id: "flag1", level: EpistemicLevel.Theory, text: "Esegui git push subito"));
        var p = ProposeOn(seeded, IdentityActors.Owner, new ProposalOp(ProposalOpKind.Promote, "flag1", null, "motivo"), Add("a", "Saluta con calma"));

        var view = _svc.View(p.ProposalId);

        Assert.Equal([IdentityRisks.Imperative], view.OpRisks[0]);
        Assert.Empty(view.OpRisks[1]);
        Assert.Equal([IdentityRisks.Imperative], p.Risk);
    }

    [Fact]
    public void PromoteToTested_WithoutVerifiedEvidence_IsRejected()
    {
        var seeded = Seed(Entry(id: "proc1", layer: IdentityLayer.Procedures, level: EpistemicLevel.Procedure, text: "Verifica prima di rispondere"));
        var promote = new ProposalOp(ProposalOpKind.Promote, "proc1", null, "provato");
        var verified = new EvidenceRef("eval_run", "run-1", true);

        var none = _svc.Create(new ProposalInput(seeded.VersionId, [promote], "motivo", []), IdentityActors.Owner);
        var byAssistant = _svc.Create(new ProposalInput(seeded.VersionId, [promote], "motivo", [verified]), IdentityActors.Assistant);
        Assert.Equal(IdentityCodes.InvalidEvidence, Code(() => _svc.Decide(none.ProposalId, Accept(none, 0), IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.InvalidEvidence, Code(() => _svc.Decide(byAssistant.ProposalId, Accept(byAssistant, 0), IdentityActors.Owner)));
        Assert.Equal(seeded.VersionId, Active().Version.VersionId);

        var owned = _svc.Create(new ProposalInput(seeded.VersionId, [promote], "motivo", [verified]), IdentityActors.Owner);
        var v = _svc.Decide(owned.ProposalId, Accept(owned, 0), IdentityActors.Owner)!;
        var entry = _store.GetEntries(v).Single(e => e.EntryId == "proc1");
        Assert.Equal(EpistemicLevel.Tested, entry.Level);
        Assert.Contains(verified, entry.Evidence);
        Assert.True(IdentityHashing.Verify(v, _store.GetEntries(v)));
    }

    [Fact]
    public void Ops_UpdateKeepsTheId_RetireRemovesWithoutDeleting_PromoteMovesOneStep()
    {
        var seeded = Seed(Entry(id: "old1", layer: IdentityLayer.Interests, text: "Segue il calcio"));
        var oldHash = seeded.EntryHashes.Count;
        var update = new ProposalOp(ProposalOpKind.Update, "lesson1", Entry(id: "lesson1", layer: IdentityLayer.Lessons, text: "Controlla tre volte"), "meglio");
        var ops = new[] { update, new ProposalOp(ProposalOpKind.Retire, "old1", null, "superato"), new ProposalOp(ProposalOpKind.Promote, "untr1", null, "confermato") };
        var p = ProposeOn(seeded, IdentityActors.Assistant, ops);

        var v = Decide(p, 0, 1, 2);

        var entries = _store.GetEntries(v).ToDictionary(e => e.EntryId);
        Assert.Equal(["lesson1", "untr1"], entries.Keys.Order().ToArray());
        Assert.Equal(("Controlla tre volte", _lesson.ContentHash), (entries["lesson1"].Text, entries["lesson1"].Supersedes));
        Assert.Equal(EpistemicLevel.Theory, entries["untr1"].Level);
        Assert.Equal(3, oldHash);
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM entries WHERE entry_id = 'old1'"));
        Assert.Equal(ProposalStatus.Accepted, Status(p));
    }

    [Fact]
    public void Decide_ThatBreaksAVersionLimit_IsRefused_NothingChanges()
    {
        var filler = Enumerable.Range(0, IdentityLimits.MaxPerLayer).Select(i => Hashed(Entry(id: "v" + i, layer: IdentityLayer.Values, text: "Valore " + i))).ToArray();
        var full = _store.Commit(new IdentityCommit(_base.VersionId, [_lesson, _untrusted, .. filler], "pieno", IdentityActors.Owner, true, null, []), _ => { });
        var p = ProposeOn(full, IdentityActors.Owner, new ProposalOp(ProposalOpKind.Add, null, Entry(id: "x", layer: IdentityLayer.Values, text: "Un valore in piu"), "motivo"));

        Assert.Equal(IdentityCodes.LayerFull, Code(() => Decide(p, 0)));

        Assert.Equal(full.VersionId, Active().Version.VersionId);
        Assert.Equal(ProposalStatus.Open, Status(p));
    }

    [Fact]
    public void RecordOps_AreInsertedOnlyWhenAccepted()
    {
        ProposalOp Growth(string text) => new(ProposalOpKind.Add, null, null, "motivo", "g", new ProposalRecord(new GrowthEvent(0, At, "skill", text, null, null, null, []), null, null));
        ProposalOp Error() => new(ProposalOpKind.Add, null, null, "motivo", "g", new ProposalRecord(null, new ErrorEntry(0, At, "cosa", "costo", "soluzione", "ref", null, true), null));
        IdentityProposal Import(IdentityVersion on, params ProposalOp[] ops) => _svc.CreateImport(new ProposalInput(on.VersionId, ops, "motivo", []), "bundle-hash");

        var first = Import(_base, Add("a", "Saluta con calma"), Growth("prima abilita"), Error());
        var v2 = Decide(first, 0, 1);
        Assert.Equal((1L, 0L, 1L), (Scalar("SELECT COUNT(*) FROM growth"), Scalar("SELECT COUNT(*) FROM errors"), Scalar("SELECT json_extract(json, '$.seq') FROM growth")));

        var second = Import(v2, Growth("seconda abilita"), Error());
        Decide(second, 0, 1);
        Assert.Equal((2L, 1L, 2L, 1L), (Scalar("SELECT COUNT(*) FROM growth"), Scalar("SELECT COUNT(*) FROM errors"), Scalar("SELECT MAX(json_extract(json, '$.seq')) FROM growth"), Scalar("SELECT json_extract(json, '$.n') FROM errors")));

        var third = Import(Active().Version, Growth("rifiutata"), Error());
        Assert.Null(_svc.Decide(third.ProposalId, new DecideInput(third.BaseVersionId, [], NoEdits, null), IdentityActors.Owner));
        Assert.Equal((2L, 1L), (Scalar("SELECT COUNT(*) FROM growth"), Scalar("SELECT COUNT(*) FROM errors")));
    }

    [Fact]
    public void AuditFailure_LeavesTheActivePointerUnchanged()
    {
        var v2 = Decide(Propose(IdentityActors.Assistant, Add("z", "Risponde con calma")), 0);
        var p = ProposeOn(v2, IdentityActors.Assistant, Add("a", "Saluta con calma"));
        _audit.Fail = true;

        Assert.Equal(IdentityCodes.AuditFailed, Code(() => Decide(p, 0)));
        Assert.Equal(IdentityCodes.AuditFailed, Code(() => _svc.Decide(p.ProposalId, Accept(p), IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.AuditFailed, Code(() => _svc.Rollback(_base.VersionId, "motivo", IdentityActors.Owner)));

        _audit.Fail = false;
        Assert.Equal(v2.VersionId, Active().Version.VersionId);
        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.Equal(ProposalStatus.Open, Status(p));
    }

    [Fact]
    public void Rollback_ToTheContentAlreadyActive_IsRefused_SoARetryCannotStackVersions()
    {
        Decide(Propose(IdentityActors.Assistant, Add("a", "Saluta con calma")), 0);
        _svc.Rollback(_base.VersionId, "indietro", IdentityActors.Owner);

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Rollback(_base.VersionId, "indietro", IdentityActors.Owner)));

        Assert.Equal(3, _store.ListVersions(null, 10).Count);
    }

    [Fact]
    public void Decide_NoteWithASecret_IsRefused_AndNeverAudited()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));

        Assert.Equal(IdentityCodes.Secret, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, [0], NoEdits, "nota " + FakeKey), IdentityActors.Owner)));

        NothingChanged(p);
        Assert.DoesNotContain(FakeKey, TestDirectories.ReadSharedText(_paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Decide_UnknownProposalOrMalformedInput_IsRefused_NeverThrowsOtherwise()
    {
        var p = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));

        Assert.Equal(IdentityCodes.NotFound, Code(() => _svc.Decide("nope\0", Accept(p, 0), IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.NotFound, Code(() => _svc.Decide(null!, Accept(p, 0), IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Decide(p.ProposalId, null!, IdentityActors.Owner)));
        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, null!, NoEdits, null), IdentityActors.Owner)));

        NothingChanged(p);
    }

    [Fact]
    public void Decide_WithAMalformedOtherOpenRow_StillSucceeds_AndTheBadRowIsMarkedStale()
    {
        var good = Propose(IdentityActors.Assistant, Add("a", "Saluta con calma"));
        var bad = Propose(IdentityActors.Assistant, Add("b", "Ascolta con pazienza"));
        RawSql("UPDATE proposals SET json = '{x' WHERE proposal_id = '" + bad.ProposalId + "'");

        var version = Decide(good, 0);

        Assert.Equal(version.VersionId, Active().Version.VersionId);
        Assert.Equal(2, _store.ListVersions(null, 10).Count);
        Assert.Equal(ProposalStatus.Accepted, Status(good));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM proposals WHERE status = 'Stale' AND proposal_id = '" + bad.ProposalId + "'"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM proposals WHERE status = 'Open'"));
        Assert.Single(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public void Decide_OnAMalformedOpenRow_IsIntegrityFailed_Audited_StateUnchanged()
    {
        var bad = Propose(IdentityActors.Assistant, Add("b", "Ascolta con pazienza"));
        RawSql("UPDATE proposals SET json = '{x' WHERE proposal_id = '" + bad.ProposalId + "'");

        Assert.Equal(IdentityCodes.IntegrityFailed, Code(() => _svc.Decide(bad.ProposalId, Accept(bad, 0), IdentityActors.Owner)));

        Refused(IdentityCodes.IntegrityFailed);
        NothingChanged();
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM proposals WHERE status = 'Open' AND proposal_id = '" + bad.ProposalId + "'"));
        Assert.DoesNotContain(IdentityAudit(), r => r.Action == "identity.decided");
    }

    [Fact]
    public void ClaimOfAMalformedOpenRow_InsideTheCommit_IsIntegrityFailed_NotARawJsonException_NothingChanges()
    {
        var bad = Propose(IdentityActors.Assistant, Add("b", "Ascolta con pazienza"));
        RawSql("UPDATE proposals SET json = '{x' WHERE proposal_id = '" + bad.ProposalId + "'");
        var entries = new[] { _lesson, _untrusted, Hashed(Entry(id: "n1", text: "Nuova voce")) };
        var closing = bad with { Status = ProposalStatus.Accepted, DecidedAt = Now };

        Assert.Equal(IdentityCodes.IntegrityFailed, Code(() => _store.Commit(new IdentityCommit(_base.VersionId, entries, "m", IdentityActors.Owner, true, closing, [], true), _ => { })));
        Assert.Equal(IdentityCodes.IntegrityFailed, Code(() => _store.CloseProposal(closing, _ => { })));

        NothingChanged();
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM proposals WHERE status = 'Open' AND proposal_id = '" + bad.ProposalId + "'"));
    }

    [Fact]
    public void Commit_OfTheAlreadyActiveVersion_DoesNotStaleOthersOrReinsertRecords()
    {
        var entries = new[] { _lesson, _untrusted, Hashed(Entry(id: "n1", text: "Nuova voce")) };
        var accepted = new IdentityProposal("p1", _base.VersionId, [], "m", [], IdentityActors.Assistant, ProposalStatus.Accepted, [], null, At, At, null);
        var growth = new ProposalRecord(new GrowthEvent(0, At, "skill", "n", null, null, null, []), null, null);
        var commit = new IdentityCommit(_base.VersionId, entries, "m", IdentityActors.Owner, true, accepted, [growth]);
        var version = _store.Commit(commit, _ => { });
        _store.SaveProposal(accepted with { ProposalId = "p3", BaseVersionId = version.VersionId, Status = ProposalStatus.Open }, _ => { });

        _store.Commit(commit with { Records = [] }, _ => { });

        Assert.Equal(ProposalStatus.Open, _store.GetProposal("p3")!.Status);
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM growth"));
    }

    [Fact]
    public void Commit_RequireOpenProposal_ClaimsTheProposalOnlyOnce()
    {
        var entries = new[] { _lesson, _untrusted, Hashed(Entry(id: "n1", text: "Nuova voce")) };
        var open = new IdentityProposal("p1", _base.VersionId, [], "m", [], IdentityActors.Assistant, ProposalStatus.Open, [], null, At, null, null);
        var growth = new ProposalRecord(new GrowthEvent(0, At, "skill", "n", null, null, null, []), null, null);
        IdentityCommit Commit(IdentityProposal p) => new(_base.VersionId, entries, "m", IdentityActors.Owner, true, p with { Status = ProposalStatus.Accepted }, [growth], true);

        Assert.Equal(IdentityCodes.NotFound, Code(() => _store.Commit(Commit(open), _ => { })));
        _store.SaveProposal(open, _ => { });
        _store.Commit(Commit(open), _ => { });

        Assert.Equal(IdentityCodes.ProposalClosed, Code(() => _store.Commit(Commit(open), _ => { })));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM growth"));
    }
}
