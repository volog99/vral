using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1B3: <c>ProfileService</c> over the identity style layer, built like production (migrator as store initializer, default options).</summary>
public sealed class IdentityProfileFacadeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ryzhuk-ident-facade-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FailableAudit _audit;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly Clock _clock = new(At);
    private readonly ProfileStore _profiles;
    private IdentityStore _store = null!;
    private ProfileService _service = null!;

    public IdentityProfileFacadeTests()
    {
        _paths = new AssistantDataPaths(_root);
        _audit = new FailableAudit(_paths);
        _profiles = new ProfileStore(_paths, Redactor());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        /// <summary>Runs after a record was written (the stop can turn on between two steps of one call).</summary>
        public Action<string>? After { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (Fail)
            {
                throw new IOException("audit disk full");
            }

            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            After?.Invoke(action);
            return record;
        }
    }

    private static ProfileInput In(string name, string trait = "calma") => new(name, "lei", "formale", "breve", [trait]);

    private static string Hash(ProfileView v) => ProfileService.ProposalHash(v.Proposal!);

    /// <summary>The legacy service writes profile.json as it did before IDENT1B3 (no facade), to seed an existing installation.</summary>
    private void Seed(Action<ProfileService> seed) => seed(new ProfileService(_profiles, _audit, _stop, _clock));

    private (IdentityStore Store, ProfileService Service) Stack(TimeProvider? storeTime = null, TimeProvider? proposalsTime = null, TimeProvider? facadeTime = null)
    {
        var store = new IdentityStore(_paths, _audit, storeTime ?? _clock);
        store.SetInitializer(new IdentityMigrator(store, _profiles, _audit, _clock).EnsureMigrated);
        var proposals = new IdentityProposalService(store, _audit, _stop, Redactor(), proposalsTime ?? _clock);
        var facade = new IdentityProfileFacade(store, proposals, _audit, _stop, Redactor(), facadeTime ?? _clock);
        return (store, new ProfileService(_profiles, _audit, _stop, _clock, facade));
    }

    /// <summary>A clock that engages the emergency stop once, on the first read after <see cref="Arm"/>: the stop turns on while a write is already running (the TripTime pattern of IdentityDecideTests).</summary>
    private sealed class TripClock(DateTimeOffset now, CapabilityEmergencyStop stop) : TimeProvider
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

    private ProfileService Start()
    {
        (_store, _service) = Stack();
        return _service;
    }

    private int Versions() => _store.ListVersions(null, 50).Count;

    private string AuditText() => string.Join('\n', _audit.ReadAll().Select(r => $"{r.Action}|{r.Reason}|{r.Detail}"));

    private static ProfileException Refused(Action act) => Assert.Throws<ProfileException>(act);

    [Fact]
    public void OwnerPut_CreatesAnIdentityVersion_AndLeavesProfileJsonUntouched()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();
        Assert.Equal("Ada", service.Get().Active!.Name);
        Assert.Equal(1, Versions());

        var saved = service.Update(In("Bea", "preciso"), ProfileActors.Owner);

        Assert.Equal(("Bea", ProfileStatuses.Active, ProfileActors.Owner), (saved.Name, saved.Status, saved.UpdatedBy));
        var view = service.Get();
        Assert.Equal(["preciso"], view.Active!.Traits);
        Assert.Null(view.Proposal);
        Assert.Equal(2, Versions());
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));
        Assert.True(AuditAssert.CountByAction(_audit.ReadAll(), "identity.decided") >= 1);
        Assert.DoesNotContain("Bea", AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public void AssistantPut_CreatesAnOpenStyleProposal_NothingActive()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();

        var proposed = service.Update(In("Bea"), ProfileActors.Assistant);
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));

        Assert.Equal((ProfileStatuses.Proposed, ProfileActors.Assistant), (proposed.Status, proposed.UpdatedBy));
        var view = service.Get();
        Assert.Equal(("Ada", "Bea"), (view.Active!.Name, view.Proposal!.Name));
        Assert.Equal(ProfileStatuses.Active, view.Status);
        Assert.Equal(1, Versions());
        Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Contains("Ada", service.BuildPromptBlock()!, StringComparison.Ordinal);
    }

    [Fact]
    public void Accept_WithTheShownHash_ActivatesTheStyleVersion()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var service = Start();
        service.Update(In("Bea", "preciso"), ProfileActors.Assistant);
        _clock.Now = At.AddHours(1);

        var accepted = service.Accept(ProfileActors.Owner, Hash(service.Get()));

        Assert.Equal(("Bea", ProfileStatuses.Active, ProfileActors.Owner), (accepted.Name, accepted.Status, accepted.UpdatedBy));
        var view = service.Get();
        Assert.Equal("Bea", view.Active!.Name);
        Assert.Null(view.Proposal);
        Assert.Equal(2, Versions());
        Assert.Empty(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Equal(ProfileCodes.NoProposal, Refused(() => service.Accept(ProfileActors.Owner, "00")).Code);
    }

    [Fact]
    public void Accept_WithAStaleHash_IsProposalChanged()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();
        service.Update(In("Bea"), ProfileActors.Assistant);
        var shown = Hash(service.Get());
        _clock.Now = At.AddMinutes(5);
        service.Update(In("Cleo"), ProfileActors.Assistant);

        Assert.Equal(ProfileCodes.ProposalChanged, Refused(() => service.Accept(ProfileActors.Owner, shown)).Code);
        Assert.Equal(ProfileCodes.ProposalChanged, Refused(() => service.Accept(ProfileActors.Owner, null)).Code);
        Assert.Equal(ProfileCodes.Forbidden, Refused(() => service.Accept(ProfileActors.Assistant, Hash(service.Get()))).Code);
        Assert.Equal("Ada", service.Get().Active!.Name);
        Assert.Equal(1, Versions());
        Assert.Contains("profile.refused", AuditText(), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));
        Assert.Equal(2, _store.ListProposals(ProposalStatus.Open, 10).Count);
    }

    [Fact]
    public void FirstRun_DefaultProposal_AcceptCreatesGenesis()
    {
        var service = Start();
        var view = service.Get();

        Assert.Equal((ProfileStatuses.Proposed, "Ryzhuk"), (view.Status, view.Proposal!.Name));
        Assert.Null(view.Active);
        Assert.False(File.Exists(_paths.ProfilePath));
        Assert.Equal(0, Versions());
        _clock.Now = At.AddDays(2);
        Assert.Equal(Hash(view), Hash(service.Get()));

        var accepted = service.Accept(ProfileActors.Owner, Hash(view));

        Assert.Equal(("Ryzhuk", ProfileStatuses.Active), (accepted.Name, accepted.Status));
        Assert.Equal(1, Versions());
        var genesis = _store.ListVersions(null, 1)[0];
        Assert.Null(genesis.ParentId);
        Assert.Equal(IdentityActors.Owner, genesis.Author);
        Assert.Equal(accepted.Traits.Count + 4, _store.GetEntries(genesis).Count(e => e.Layer == IdentityLayer.Style));
        Assert.False(File.Exists(_paths.ProfilePath));
        Assert.Equal("Ryzhuk", service.Get().Active!.Name);
    }

    [Fact]
    public void EmptyGenesisWithOpenProposal_ShowsTheProposal_NoActiveProfile()
    {
        Seed(s => s.Get());
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();

        var view = service.Get();

        Assert.Null(view.Active);
        Assert.Equal(("Ryzhuk", ProfileStatuses.Proposed), (view.Proposal!.Name, view.Status));
        Assert.Null(service.BuildPromptBlock());
        Assert.Empty(_store.GetEntries(_store.ListVersions(null, 1)[0]));
        Assert.Equal("Ryzhuk", service.Accept(ProfileActors.Owner, Hash(view)).Name);
        Assert.Equal("Ryzhuk", service.Get().Active!.Name);
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));
        Assert.Equal(2, Versions());
    }

    [Fact]
    public void UnavailableIdentity_WritesRefusedAsFileInvalid_ReadsFallBackToTheFile()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        Directory.CreateDirectory(_paths.IdentityDbPath);
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();

        Assert.Equal("Ada", service.Get().Active!.Name);
        Assert.Contains("nome Ada", service.BuildPromptBlock()!, StringComparison.Ordinal);
        Assert.Equal(ProfileCodes.FileInvalid, Refused(() => service.Update(In("Bea"), ProfileActors.Owner)).Code);
        Assert.Equal(ProfileCodes.FileInvalid, Refused(() => service.Update(In("Bea"), ProfileActors.Assistant)).Code);
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));
    }

    [Fact]
    public void BuildPromptBlock_ReadsTheActiveStyleEntries()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var service = Start();
        service.Update(In("Bea", "preciso"), ProfileActors.Owner);
        service.Update(In("Cleo"), ProfileActors.Assistant);
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));

        var block = service.BuildPromptBlock();

        Assert.Equal(ProfileService.FormatPromptBlock(service.Get().Active!), block);
        Assert.Contains("nome Bea", block, StringComparison.Ordinal);
        Assert.Contains("preciso", block, StringComparison.Ordinal);
        Assert.DoesNotContain("Cleo", block, StringComparison.Ordinal);
        Assert.DoesNotContain("Ada", block, StringComparison.Ordinal);
    }

    [Fact]
    public void WriteRefusals_StopAndAuditFailure_LeaveTheIdentityUntouched()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var service = Start();
        service.Get();

        _audit.Fail = true;
        Assert.Throws<IOException>(() => service.Update(In("Bea"), ProfileActors.Owner));
        _audit.Fail = false;
        Assert.Equal(("Ada", 1), (service.Get().Active!.Name, Versions()));

        _stop.Engage();
        Assert.Equal(ProfileCodes.EmergencyStop, Refused(() => service.Update(In("Bea"), ProfileActors.Owner)).Code);
        Assert.Equal(ProfileCodes.EmergencyStop, Refused(() => service.Update(In("Bea"), ProfileActors.Assistant)).Code);
        _stop.Reset();
        Assert.Equal(ProfileCodes.Forbidden, Refused(() => service.Update(In("Bea"), "import")).Code);
        Assert.Equal(ProfileCodes.InvalidName, Refused(() => service.Update(In("Bea‮"), ProfileActors.Owner)).Code);
        Assert.Equal(ProfileCodes.InvalidTraits, Refused(() => service.Update(In("Bea", "sk-" + new string('k', 24)), ProfileActors.Owner)).Code);
        Assert.Equal(("Ada", 1), (service.Get().Active!.Name, Versions()));
        Assert.DoesNotContain("sk-kkkk", AuditText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("store")]
    [InlineData("proposals")]
    [InlineData("facade")]
    public void OwnerPut_WithTheStopEngagedMidCall_ChangesNothingActive_AndWritesNoVersion(string tripAt)
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var before = File.ReadAllBytes(_paths.ProfilePath);
        var trip = new TripClock(At, _stop);
        (_store, _service) = Stack(tripAt == "store" ? trip : null, tripAt == "proposals" ? trip : null, tripAt == "facade" ? trip : null);
        var activeBefore = _service.Get().Active!;
        var versionBefore = _store.TryGetActive(out var active) ? active!.Version.VersionId : throw new InvalidOperationException("no active identity");
        trip.Arm();

        var refused = Refused(() => _service.Update(In("Bea", "preciso"), ProfileActors.Owner));

        Assert.Equal(ProfileCodes.EmergencyStop, refused.Code);
        Assert.True(_stop.IsActive, "the trip clock never fired: the stop was not engaged mid-call at " + tripAt);
        Assert.True(_store.TryGetActive(out var after) && after!.Version.VersionId == versionBefore);
        Assert.Equal(1, Versions());
        Assert.Equal(before, File.ReadAllBytes(_paths.ProfilePath));
        _stop.Reset();
        var view = _service.Get();
        Assert.Equal(activeBefore.Name, view.Active!.Name);
        Assert.Equal(activeBefore.Traits, view.Active.Traits);
        Assert.Contains("profile.refused", AuditText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Bea", AuditText(), StringComparison.Ordinal);
    }

    private AuditRecord GenesisAudit() => Assert.Single(_audit.ReadAll(), r => r.Action == "identity.genesis_created");

    [Fact]
    public void OwnerPut_OnAnEmptyIdentity_AuditsTheGenesisWithTheOwnerAsActor()
    {
        var service = Start();

        service.Update(In("Ada"), ProfileActors.Owner);

        Assert.Equal(IdentityActors.Owner, GenesisAudit().Actor);
        Assert.Equal(IdentityActors.Owner, _store.ListVersions(null, 1)[0].Author);
    }

    [Fact]
    public void AcceptingTheFirstRunDefault_AuditsTheGenesisWithTheOwnerAsActor()
    {
        var service = Start();

        service.Accept(ProfileActors.Owner, Hash(service.Get()));

        Assert.Equal(IdentityActors.Owner, GenesisAudit().Actor);
        Assert.Equal(IdentityActors.Owner, _store.ListVersions(null, 1)[0].Author);
    }

    [Fact]
    public void AssistantPut_OnAnEmptyIdentity_IsRefused_NoGenesisIsWritten_AndTheDefaultProposalSurvives()
    {
        var service = Start();
        var shown = Hash(service.Get());

        Assert.Equal(ProfileCodes.FileInvalid, Refused(() => service.Update(In("Bea"), ProfileActors.Assistant)).Code);

        Assert.Equal(0, Versions());
        Assert.False(_store.TryGetActive(out _));
        Assert.False(File.Exists(_paths.ProfilePath));
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "identity.genesis_created");
        Assert.Contains("profile.refused", AuditText(), StringComparison.Ordinal);
        Assert.Equal(shown, Hash(service.Get()));
        Assert.Equal("Ryzhuk", service.Accept(ProfileActors.Owner, shown).Name);
        Assert.Equal(1, Versions());
    }

    [Fact]
    public void OwnerProposal_WhenTheStopEngagesBeforeTheDecision_StaysOpen_NoNonOwnerCanAcceptIt_AndTheNextCommitMarksItStale()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var service = Start();
        Assert.Equal("Ada", service.Get().Active!.Name);
        _audit.After = action =>
        {
            if (action == "identity.proposed")
            {
                _stop.Engage();
            }
        };

        Assert.Equal(ProfileCodes.EmergencyStop, Refused(() => service.Update(In("Bea", "preciso"), ProfileActors.Owner)).Code);
        _audit.After = null;

        var open = Assert.Single(_store.ListProposals(ProposalStatus.Open, 10));
        Assert.Equal(IdentityActors.Owner, open.Author);
        Assert.Equal(1, Versions());
        Assert.Equal("Ada", service.Get().Active!.Name);
        _stop.Reset();
        var shown = service.Get();
        Assert.Equal("Bea", shown.Proposal!.Name);
        Assert.Equal(ProfileCodes.Forbidden, Refused(() => service.Accept(ProfileActors.Assistant, Hash(shown))).Code);
        var decide = new DecideInput(open.BaseVersionId, [0], new Dictionary<int, (string Text, string Why)>(), null);
        var direct = new IdentityProposalService(_store, _audit, _stop, Redactor(), _clock);
        Assert.Equal(IdentityCodes.Forbidden, Assert.Throws<IdentityException>(() => direct.Decide(open.ProposalId, decide, IdentityActors.Assistant)).Code);
        Assert.Equal(ProposalStatus.Open, _store.GetProposal(open.ProposalId)!.Status);
        Assert.Equal(1, Versions());

        _clock.Now = At.AddHours(1);
        service.Update(In("Cleo"), ProfileActors.Owner);

        Assert.Equal(2, Versions());
        Assert.Equal(ProposalStatus.Stale, _store.GetProposal(open.ProposalId)!.Status);
        Assert.Equal("Cleo", service.Get().Active!.Name);
        Assert.True(Assert.Throws<IdentityException>(() => direct.Decide(open.ProposalId, decide, IdentityActors.Owner)).Code is IdentityCodes.ProposalChanged or IdentityCodes.ProposalClosed);
    }

    [Fact]
    public async Task TwoOwnerPuts_OnTwoStoreInstances_LeaveOneConsistentActiveVersion()
    {
        Seed(s => s.Update(In("Ada"), ProfileActors.Owner));
        var first = Start();
        first.Get();
        var second = Stack().Service;

        var results = await Task.WhenAll(
            Task.Run(() => Try(() => first.Update(In("Bea"), ProfileActors.Owner))),
            Task.Run(() => Try(() => second.Update(In("Cleo"), ProfileActors.Owner))));

        Assert.All(results, r => Assert.True(r is null or ProfileCodes.ProposalChanged or ProfileCodes.FileInvalid, r));
        Assert.Contains(results, r => r is null);
        Assert.Equal(1 + results.Count(r => r is null), Versions());
        Assert.Contains(first.Get().Active!.Name, new[] { "Bea", "Cleo" });
    }

    private static string? Try(Action act)
    {
        try
        {
            act();
            return null;
        }
        catch (ProfileException ex)
        {
            return ex.Code;
        }
    }
}
