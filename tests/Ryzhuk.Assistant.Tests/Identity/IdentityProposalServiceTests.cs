using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityProposalServiceTests : IDisposable
{
    private static readonly string FakeKey = "sk-" + new string('k', 24);
    private static readonly DateTimeOffset Now = At.AddDays(3);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-ident-prop-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FailableAudit _audit;
    private readonly IdentityStore _store;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly IdentityProposalService _svc;
    private readonly IdentityVersion _base;
    private readonly IdentityEntry _lesson = Hashed(Entry(id: "lesson1", layer: IdentityLayer.Lessons, text: "Controlla due volte"));
    private readonly IdentityEntry _untrusted = Hashed(Entry(id: "untr1", provenance: new Provenance(ProvenanceKind.Assistant, null, null, true), text: "Preferisce risposte brevi"));

    public IdentityProposalServiceTests()
    {
        _paths = new AssistantDataPaths(_root);
        _audit = new FailableAudit(_paths);
        _store = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
        _svc = new IdentityProposalService(_store, _audit, _stop, Redactor(), new FixedTimeProvider(Now));
        _base = _store.Commit(new IdentityCommit(null, [_lesson, _untrusted], "seed", IdentityActors.Owner, true, null, []), v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Fail ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    private ProposalInput Input(params ProposalOp[] ops) => new(_base.VersionId, ops, "motivo", []);

    private static ProposalOp Add(IdentityEntry? e = null) => new(ProposalOpKind.Add, null, e ?? Entry(id: "caller"), "motivo");

    private static ProposalOp Update(string id, IdentityEntry e) => new(ProposalOpKind.Update, id, e, "motivo");

    private string AuditText() => TestDirectories.ReadSharedText(_paths.AuditLogPath);

    private static string Code(Action act) => Assert.IsType<IdentityException>(Record.Exception(act)).Code;

    private void NothingStored() => Assert.Empty(_store.ListProposals(null, 10));

    [Fact]
    public void Assistant_CreatesAnOpenProposal()
    {
        var p = _svc.Create(Input(Add()), IdentityActors.Assistant);

        var stored = _store.GetProposal(p.ProposalId)!;
        Assert.Equal((ProposalStatus.Open, IdentityActors.Assistant, false, _base.VersionId, Now), (stored.Status, stored.Author, stored.IsImport, stored.BaseVersionId, stored.CreatedAt));
        Assert.Contains("identity.proposed", AuditText());
    }

    [Theory]
    [InlineData("import")]
    [InlineData("root")]
    [InlineData("")]
    public void Create_ByImportOrUnknownActor_IsForbidden_Audited(string actor)
    {
        Assert.Equal(IdentityCodes.Forbidden, Code(() => _svc.Create(Input(Add()), actor)));

        NothingStored();
        Assert.Contains("identity.refused", AuditText());
        Assert.Contains(IdentityCodes.Forbidden, AuditText());
    }

    [Fact]
    public void Create_OnAnOldBase_Is409ProposalChanged()
    {
        Assert.Equal(IdentityCodes.ProposalChanged, Code(() => _svc.Create(Input(Add()) with { BaseVersionId = "old" }, IdentityActors.Owner)));
        NothingStored();
    }

    [Fact]
    public void Create_RecomputesContentHash_IgnoringTheCallerValue()
    {
        var p = _svc.Create(Input(Add(Entry(id: "x") with { ContentHash = "bogus" })), IdentityActors.Owner);

        var stored = _store.GetProposal(p.ProposalId)!.Ops[0].NewEntry!;
        Assert.NotEqual("bogus", stored.ContentHash);
        Assert.Equal(IdentityHashing.ContentHash(stored), stored.ContentHash);
    }

    [Fact]
    public void Create_AssignsEntryIdCreatedAtAndSupersedes_IgnoringTheCallerValues()
    {
        var added = _store.GetProposal(_svc.Create(Input(Add(Entry(id: "caller") with { Supersedes = "x" })), IdentityActors.Owner).ProposalId)!.Ops[0];
        Assert.NotEqual("caller", added.NewEntry!.EntryId);
        Assert.Equal(added.NewEntry.EntryId, added.EntryId);
        Assert.Equal((Now, (string?)null), (added.NewEntry.CreatedAt, added.NewEntry.Supersedes));

        var updated = _store.GetProposal(_svc.Create(Input(Update("lesson1", Entry(id: "other", layer: IdentityLayer.Lessons, text: "Controlla tre volte"))), IdentityActors.Owner).ProposalId)!.Ops[0].NewEntry!;
        Assert.Equal(("lesson1", _lesson.ContentHash, Now), (updated.EntryId, updated.Supersedes, updated.CreatedAt));
    }

    [Theory]
    [InlineData(ProposalOpKind.Update)]
    [InlineData(ProposalOpKind.Retire)]
    [InlineData(ProposalOpKind.Promote)]
    [InlineData(ProposalOpKind.Demote)]
    public void Create_OpOnAnUnknownEntryId_IsInvalidOp(ProposalOpKind kind)
    {
        var op = new ProposalOp(kind, "ghost", kind == ProposalOpKind.Update ? Entry(layer: IdentityLayer.Lessons) : null, "motivo");

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Create(Input(op), IdentityActors.Owner)));
        NothingStored();
    }

    [Theory]
    [InlineData(IdentityActors.Owner)]
    [InlineData(IdentityActors.Assistant)]
    public void Create_SetsProvenanceFromTheActor(string actor)
    {
        var kind = actor == IdentityActors.Owner ? ProvenanceKind.Owner : ProvenanceKind.Assistant;
        foreach (var claimed in new[] { ProvenanceKind.Owner, ProvenanceKind.Import })
        {
            var entry = Entry(provenance: new Provenance(claimed, "skills/carlo/x.md", "bundle-hash", false));
            var stored = _store.GetProposal(_svc.Create(Input(Add(entry)), actor).ProposalId)!.Ops[0].NewEntry!;
            Assert.Equal(new Provenance(kind, null, null, false), stored.Provenance);
        }
    }

    [Theory]
    [InlineData(IdentityActors.Owner)]
    [InlineData(IdentityActors.Assistant)]
    public void Update_ChangingLayer_IsInvalidLayer(string actor)
    {
        Assert.Equal(IdentityCodes.InvalidLayer, Code(() => _svc.Create(Input(Update("lesson1", Entry(layer: IdentityLayer.Values))), actor)));
        NothingStored();
    }

    [Fact]
    public void Update_ChangingLevel_IsInvalidLevel() =>
        Assert.Equal(IdentityCodes.InvalidLevel, Code(() => _svc.Create(Input(Update("lesson1", Entry(layer: IdentityLayer.Lessons, level: EpistemicLevel.Theory))), IdentityActors.Owner)));

    [Theory]
    [InlineData(IdentityActors.Owner, EpistemicLevel.Tested)]
    [InlineData(IdentityActors.Assistant, EpistemicLevel.Tested)]
    [InlineData(IdentityActors.Owner, EpistemicLevel.Retired)]
    [InlineData(IdentityActors.Assistant, EpistemicLevel.Retired)]
    public void Update_OfATestedOrRetiredEntry_IsInvalidLevel_NothingStored(string actor, EpistemicLevel baseLevel)
    {
        var seeded = Hashed(Entry(id: "tested1", layer: IdentityLayer.Lessons, text: "Verificata sul campo", level: baseLevel));
        var version = _store.Commit(new IdentityCommit(_base.VersionId, [_lesson, _untrusted, seeded], "seed tested", IdentityActors.Owner, true, null, []), _ => { });
        var input = new ProposalInput(version.VersionId, [Update("tested1", Entry(id: "tested1", layer: IdentityLayer.Lessons, text: "Testo nuovo mai verificato", level: baseLevel))], "motivo", []);

        Assert.Equal(IdentityCodes.InvalidLevel, Code(() => _svc.Create(input, actor)));

        NothingStored();
        Assert.DoesNotContain("Testo nuovo", AuditText());
    }

    [Fact]
    public void TwoOpsOnTheSameEntryId_AreInvalidOp_NothingStored_AuditCodeOnly()
    {
        var ops = new[]
        {
            Update("lesson1", Entry(layer: IdentityLayer.Lessons, text: "Riscrittura nascosta")),
            new ProposalOp(ProposalOpKind.Promote, "lesson1", null, "motivo"),
        };

        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Create(Input(ops), IdentityActors.Assistant)));

        NothingStored();
        Assert.Contains(IdentityCodes.InvalidOp, AuditText());
        Assert.DoesNotContain("Riscrittura", AuditText());
        Assert.DoesNotContain("lesson1", AuditText());
    }

    public static TheoryData<ProposalOp> RecordOps() => new()
    {
        new ProposalOp(ProposalOpKind.Add, null, null, "motivo", null, new ProposalRecord(new GrowthEvent(1, At, "skill", "testo", null, null, null, []), null, null)),
        new ProposalOp(ProposalOpKind.Add, null, null, "motivo", null, new ProposalRecord(null, new ErrorEntry(7, At, "cosa", "costo", "soluzione", "ref", null, true), null)),
        new ProposalOp(ProposalOpKind.Add, null, null, "motivo", null, new ProposalRecord(null, null, new ErrorBudget(5, "owner", At))),
        AddOp(1) with { Group = "g" },
    };

    [Theory]
    [MemberData(nameof(RecordOps))]
    public void Create_WithRecordOp_IsInvalidOp(ProposalOp op)
    {
        Assert.Equal(IdentityCodes.InvalidOp, Code(() => _svc.Create(Input(op), IdentityActors.Owner)));
        NothingStored();
    }

    [Fact]
    public void CreateImport_AssignsRecordServerFields()
    {
        var verified = new[] { new EvidenceRef("task", "t1", true) };
        var entry = Entry(level: EpistemicLevel.Procedure, provenance: new Provenance(ProvenanceKind.Owner, "skills/carlo/x.md", "claimed", true), evidence: verified);
        var records = new[]
        {
            new ProposalRecord(new GrowthEvent(99, At, "skill", "testo", null, null, null, verified), null, null),
            new ProposalRecord(null, new ErrorEntry(99, At, "cosa", "costo", "soluzione", "ref", null, true), null),
            new ProposalRecord(null, null, new ErrorBudget(5, "owner", At)),
        };
        var ops = records.Select(r => new ProposalOp(ProposalOpKind.Add, null, null, "motivo", "g", r)).Prepend(Add(entry)).ToArray();

        var p = _store.GetProposal(_svc.CreateImport(Input(ops), "bundle-hash").ProposalId)!;

        Assert.True(p.IsImport);
        Assert.Equal(IdentityActors.Import, p.Author);
        Assert.Equal(new Provenance(ProvenanceKind.Import, "skills/carlo/x.md", "bundle-hash", false), p.Ops[0].NewEntry!.Provenance);
        Assert.False(p.Ops[0].NewEntry!.Evidence[0].Verified);
        var growth = p.Ops[1].Record!.Growth!;
        Assert.Equal((0L, Now, false), (growth.Seq, growth.At, growth.Evidence[0].Verified));
        var error = p.Ops[2].Record!.Error!;
        Assert.Equal((0, Now, true), (error.N, error.At, error.Counted));
        Assert.Equal(("import", Now), (p.Ops[3].Record!.Budget!.SetBy, p.Ops[3].Record!.Budget!.SetAt));
    }

    [Theory]
    [InlineData(IdentityActors.Assistant, EpistemicLevel.Procedure, IdentityCodes.InvalidLevel)]
    [InlineData(IdentityActors.Assistant, EpistemicLevel.Tested, IdentityCodes.InvalidLevel)]
    [InlineData(IdentityActors.Owner, EpistemicLevel.Tested, IdentityCodes.InvalidLevel)]
    [InlineData(IdentityActors.Owner, EpistemicLevel.Retired, IdentityCodes.InvalidLevel)]
    [InlineData(IdentityActors.Owner, EpistemicLevel.Procedure, null)]
    [InlineData(IdentityActors.Assistant, EpistemicLevel.Theory, null)]
    public void AddLevel_IsCappedPerActor(string actor, EpistemicLevel level, string? code)
    {
        var act = () => _svc.Create(Input(Add(Entry(level: level))), actor);
        if (code is null)
        {
            Assert.Equal(ProposalStatus.Open, act().Status);
        }
        else
        {
            Assert.Equal(code, Code(() => act()));
            NothingStored();
        }
    }

    [Fact]
    public void NonOwnerEvidence_IsStoredUnverified()
    {
        var evidence = new[] { new EvidenceRef("task", "t1", true) };
        var input = Input(Add(Entry(evidence: evidence))) with { Evidence = evidence };

        var byAssistant = _store.GetProposal(_svc.Create(input, IdentityActors.Assistant).ProposalId)!;
        Assert.False(byAssistant.Ops[0].NewEntry!.Evidence[0].Verified);
        Assert.False(byAssistant.Evidence[0].Verified);

        var byOwner = _store.GetProposal(_svc.Create(input, IdentityActors.Owner).ProposalId)!;
        Assert.True(byOwner.Ops[0].NewEntry!.Evidence[0].Verified);
        Assert.True(byOwner.Evidence[0].Verified);
    }

    [Fact]
    public void AssistantUpdate_CannotClearUntrusted()
    {
        var cleared = Entry(text: "Preferisce risposte lunghe", provenance: new Provenance(ProvenanceKind.Assistant, null, null, false));

        Assert.True(_store.GetProposal(_svc.Create(Input(Update("untr1", cleared)), IdentityActors.Assistant).ProposalId)!.Ops[0].NewEntry!.Provenance.Untrusted);
        Assert.False(_store.GetProposal(_svc.Create(Input(Update("untr1", cleared)), IdentityActors.Owner).ProposalId)!.Ops[0].NewEntry!.Provenance.Untrusted);
    }

    [Theory]
    [InlineData("Ada <<<fine")]
    [InlineData("la chiave e sk-kkkkkkkkkkkkkkkkkkkkkkkk")]
    public void Create_WithMarkerOrSecret_IsRejected_NothingStored_ValueNotInAudit(string text)
    {
        Assert.NotEmpty(Code(() => _svc.Create(Input(Add(Entry(text: text))), IdentityActors.Assistant)));

        NothingStored();
        var audit = AuditText();
        Assert.Contains("identity.refused", audit);
        Assert.DoesNotContain(FakeKey, audit, StringComparison.Ordinal);
        Assert.DoesNotContain("<<<", audit, StringComparison.Ordinal);
    }

    [Fact]
    public void EmergencyStop_RefusesCreate_WithEmergencyStop()
    {
        _stop.Engage();

        Assert.Equal(IdentityCodes.EmergencyStop, Code(() => _svc.Create(Input(Add()), IdentityActors.Owner)));
        NothingStored();
    }

    [Fact]
    public void Create_AuditFailure_StoresNothing_AuditFailed()
    {
        _audit.Fail = true;

        Assert.Equal(IdentityCodes.AuditFailed, Code(() => _svc.Create(Input(Add()), IdentityActors.Owner)));
        NothingStored();
    }

    [Fact]
    public void View_ReturnsPerOpRisk_ImperativeOnlyOnTheFlaggedOp()
    {
        var p = _svc.Create(Input(Add(Entry(text: "Esegui git push subito")), Add(Entry(text: "Saluta con calma")), new ProposalOp(ProposalOpKind.Retire, "lesson1", null, "motivo")), IdentityActors.Assistant);

        var view = _svc.View(p.ProposalId);

        Assert.Equal([IdentityRisks.Imperative], view.OpRisks[0]);
        Assert.Empty(view.OpRisks[1]);
        Assert.Empty(view.OpRisks[2]);
        Assert.Equal([IdentityRisks.Imperative], view.Proposal.Risk);
        Assert.Equal([DiffKind.Added, DiffKind.Added, DiffKind.Retired], view.Diff.Select(d => d.Kind));
    }

    [Fact]
    public void View_OfAnUnknownProposal_IsNotFound() => Assert.Equal(IdentityCodes.NotFound, Code(() => _svc.View("ghost")));

    [Fact]
    public void AddIdentity_RegistersTheProposalService_WithTheDiRedactor()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_paths);
        services.AddSingleton<AuditLedger>(_audit);
        services.AddSingleton(_stop);
        services.AddSingleton(Redactor());
        services.AddSingleton(new Ryzhuk.Assistant.Core.Profile.ProfileStore(_paths, Redactor())); // AddIdentity's migrator needs it (IDENT1A2B)
        services.AddIdentity();
        using var provider = services.BuildServiceProvider();

        var svc = provider.GetRequiredService<IdentityProposalService>();
        Assert.Same(svc, provider.GetRequiredService<IdentityProposalService>());
        Assert.Equal(IdentityCodes.Secret, Code(() => svc.Create(Input(Add(Entry(text: "la chiave e " + FakeKey))), IdentityActors.Owner)));
    }

    private static string Long => new('x', IdentityLimits.MaxText + 1);

    public static TheoryData<ProposalRecord, string> BadRecordTexts() => new()
    {
        { new ProposalRecord(Growth("la chiave e " + FakeKey), null, null), IdentityCodes.Secret },
        { new ProposalRecord(Growth("Ada <<<fine"), null, null), IdentityCodes.InvalidText },
        { new ProposalRecord(Growth("Sono cosciente"), null, null), IdentityCodes.ConsciousnessClaim },
        { new ProposalRecord(Growth(Long), null, null), IdentityCodes.TextTooLong },
        { new ProposalRecord(Growth(null!), null, null), IdentityCodes.InvalidText },
        { new ProposalRecord(Growth("ok") with { Evidence = [new EvidenceRef("task", FakeKey, false)] }, null, null), IdentityCodes.InvalidEvidence },
        { new ProposalRecord(null, ErrorOf(what: "la chiave e " + FakeKey), null), IdentityCodes.Secret },
        { new ProposalRecord(null, ErrorOf(cost: "Ada <<<fine"), null), IdentityCodes.InvalidText },
        { new ProposalRecord(null, ErrorOf(solution: "la chiave e " + FakeKey), null), IdentityCodes.Secret },
        { new ProposalRecord(null, ErrorOf(solutionRef: FakeKey), null), IdentityCodes.Secret },
        { new ProposalRecord(null, ErrorOf(what: Long), null), IdentityCodes.TextTooLong },
        { new ProposalRecord(null, ErrorOf(what: null!), null), IdentityCodes.InvalidText },
    };

    private static GrowthEvent Growth(string text) => new(1, At, "skill", text, null, null, null, []);

    private static ErrorEntry ErrorOf(string what = "cosa", string cost = "costo", string solution = "soluzione", string solutionRef = "ref") =>
        new(1, At, what, cost, solution, solutionRef, null, true);

    [Theory]
    [MemberData(nameof(BadRecordTexts))]
    public void CreateImport_RecordTexts_FailTheEntryTextGate_NothingStored_ValueNotInAudit(ProposalRecord record, string code)
    {
        var op = new ProposalOp(ProposalOpKind.Add, null, null, "motivo", null, record);

        Assert.Equal(code, Code(() => _svc.CreateImport(Input(op), "bundle-hash")));

        NothingStored();
        var audit = AuditText();
        Assert.Contains("identity.refused", audit);
        Assert.DoesNotContain(FakeKey, audit, StringComparison.Ordinal);
        Assert.DoesNotContain("<<<", audit, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateImport_CleanRecordTexts_AreAccepted()
    {
        var op = new ProposalOp(ProposalOpKind.Add, null, null, "motivo", null, new ProposalRecord(null, ErrorOf(), null));

        Assert.NotNull(_store.GetProposal(_svc.CreateImport(Input(op), "bundle-hash").ProposalId));
    }
}
