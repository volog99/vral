using Ryzhuk.Assistant.Core.Profile;
using Xunit;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

public sealed class ProfileServiceTests : IDisposable
{
    private readonly ProfileRig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task FirstRun_CreatesProposal_NotUsedInChat()
    {
        var view = _rig.Service.Get();

        Assert.Null(view.Error);
        Assert.Equal("proposed", view.Status);
        Assert.Null(view.Active);
        var profile = view.Proposal!;
        Assert.Equal(("Ryzhuk", "tu", "cordiale", "equilibrato", "proposed", "assistant"), (profile.Name, profile.Address, profile.Tone, profile.Style, profile.Status, profile.UpdatedBy));
        Assert.Equal(["preciso", "proattivo ma chiede prima di spendere"], profile.Traits);
        Assert.True(File.Exists(_rig.Paths.ProfilePath));
        Assert.Null(_rig.Service.BuildPromptBlock());

        // The chat path: a proposed profile adds nothing to the answer prompt.
        using var chat = new Chat.ChatRig(profile: _rig.Service);
        var reply = await chat.SendAsync("Che cosa devo fare oggi?");
        Assert.Equal(Core.Chat.ChatOutcome.Ok, reply.Outcome);
        var system = chat.Client.CallsOf(Chat.FakeChatClient.AnswerKind).Single().Messages.First(m => m.Role == Microsoft.Extensions.AI.ChatRole.System).Text;
        Assert.DoesNotContain("Profilo dell'assistente", system, StringComparison.Ordinal);
        Assert.Equal(Core.Chat.ChatService.AnswerSystemPrompt, system);
    }

    [Fact]
    public void AssistantCannotActivate()
    {
        // With nothing active, an assistant write only ever fills the proposal slot.
        var proposed = _rig.Service.Update(ProfileRig.Input("Nova"), "assistant");
        Assert.Equal(("proposed", "assistant"), (proposed.Status, proposed.UpdatedBy));
        var view = _rig.Service.Get();
        Assert.Null(view.Active);
        Assert.Equal("Nova", view.Proposal!.Name);
        Assert.Null(_rig.Service.ActiveProfile());
        Assert.Null(_rig.Service.BuildPromptBlock());

        Assert.Equal(ProfileCodes.Forbidden, Assert.Throws<ProfileException>(() => _rig.Service.Accept("assistant", null)).Code);
        Assert.Equal(ProfileCodes.Forbidden, Assert.Throws<ProfileException>(() => _rig.Service.Accept("untrusted", null)).Code);
        Assert.Equal(ProfileCodes.Forbidden, Assert.Throws<ProfileException>(() => _rig.Service.Update(ProfileRig.Input(), "untrusted")).Code);
        Assert.Null(_rig.Service.Get().Active);
    }

    [Fact]
    public void AssistantProposal_KeepsActiveProfileInChat()
    {
        _rig.Service.Update(ProfileRig.Input("Ada", "lei", "formale", "breve", "calma"), "owner");

        var proposed = _rig.Service.Update(ProfileRig.Input("Nova"), "assistant");

        Assert.Equal("proposed", proposed.Status);
        var view = _rig.Service.Get();
        Assert.Equal("Ada", view.Active!.Name);
        Assert.Equal("active", view.Status);
        Assert.Equal("Nova", view.Proposal!.Name);
        Assert.Contains("nome Ada", _rig.Service.BuildPromptBlock(), StringComparison.Ordinal);
        Assert.DoesNotContain("Nova", _rig.Service.BuildPromptBlock(), StringComparison.Ordinal);

        // Accepting moves the proposal into the active slot and clears it.
        var accepted = _rig.Service.Accept("owner", ProfileService.ProposalHash(view.Proposal!));
        Assert.Equal(("Nova", "active", "owner"), (accepted.Name, accepted.Status, accepted.UpdatedBy));
        Assert.Null(_rig.Service.Get().Proposal);
        Assert.Contains("nome Nova", _rig.Service.BuildPromptBlock(), StringComparison.Ordinal);
    }

    [Fact]
    public void OwnerUpdate_ClearsAPendingProposal()
    {
        _rig.Service.Get();

        _rig.Service.Update(ProfileRig.Input("Ada"), "owner");

        var view = _rig.Service.Get();
        Assert.Equal("Ada", view.Active!.Name);
        Assert.Null(view.Proposal);
    }

    [Fact]
    public void FirstRunDuringEmergencyStop_ReturnsTheDefaultAndWritesNothing()
    {
        _rig.Stop.Engage();

        var view = _rig.Service.Get();

        Assert.Equal("Ryzhuk", view.Proposal!.Name);
        Assert.False(File.Exists(_rig.Paths.ProfilePath));
        Assert.DoesNotContain(_rig.Audit.ReadAll(), r => r.Action.StartsWith("profile.", StringComparison.Ordinal));
    }

    [Fact]
    public void LegacySingleProfileFile_IsMigratedIntoTheSlots()
    {
        const string Legacy = """{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":["calma"],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""";
        using var rig = new ProfileRig(Legacy);
        Assert.Equal("Ada", rig.Service.Get().Active!.Name);

        _rig.Dispose();
        using var proposed = new ProfileRig(Legacy.Replace("\"active\"", "\"proposed\"", StringComparison.Ordinal));
        var view = proposed.Service.Get();
        Assert.Null(view.Active);
        Assert.Equal("Ada", view.Proposal!.Name);
    }

    [Fact]
    public void OwnerAccept_ActivatesTheProposal_AndASecondAcceptIsConflict()
    {
        var hash = ProfileService.ProposalHash(_rig.Service.Get().Proposal!);

        var accepted = _rig.Service.Accept("owner", hash);

        Assert.Equal(("active", "owner"), (accepted.Status, accepted.UpdatedBy));
        Assert.Equal(ProfileCodes.NoProposal, Assert.Throws<ProfileException>(() => _rig.Service.Accept("owner", null)).Code);
    }

    [Fact]
    public void OwnerUpdate_IsActive_AndAuditHoldsFieldNamesNeverValues()
    {
        _rig.Service.Get();

        var saved = _rig.Service.Update(ProfileRig.Input("ValoreSegretoUnico", "lei", "diretto", "dettagliato", "tratto-riservato-xyz"), "owner");

        Assert.Equal(("active", "owner"), (saved.Status, saved.UpdatedBy));
        var record = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "profile.updated");
        Assert.Contains("name", record.Detail, StringComparison.Ordinal);
        Assert.Contains("traits", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("ValoreSegretoUnico", record.Detail + record.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("tratto-riservato-xyz", record.Detail + record.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("diretto", record.Detail + record.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("ValoreSegretoUnico", TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Accept_AuditsFieldNamesOnly()
    {
        var hash = ProfileService.ProposalHash(_rig.Service.Get().Proposal!);
        _rig.Service.Accept("owner", hash);

        var record = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "profile.accepted");
        Assert.StartsWith("slot=active fields=", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Ryzhuk", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("preciso", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void EmergencyStop_RefusesEveryChange_AndAuditsTheRefusalWithoutValues()
    {
        _rig.Service.Get();
        var before = File.ReadAllText(_rig.Paths.ProfilePath);
        _rig.Stop.Engage();

        Assert.Equal(ProfileCodes.EmergencyStop, Assert.Throws<ProfileException>(() => _rig.Service.Update(ProfileRig.Input("MaiScritto"), "owner")).Code);
        Assert.Equal(ProfileCodes.EmergencyStop, Assert.Throws<ProfileException>(() => _rig.Service.Accept("owner", null)).Code);
        Assert.Equal(ProfileCodes.EmergencyStop, Assert.Throws<ProfileException>(() => _rig.Service.Update(ProfileRig.Input(), "assistant")).Code);

        Assert.Equal(before, File.ReadAllText(_rig.Paths.ProfilePath));
        var refused = _rig.Audit.ReadAll().Where(r => r.Action == "profile.refused").ToList();
        Assert.Equal(3, refused.Count);
        Assert.All(refused, r => Assert.Equal("deny", r.Outcome));
        Assert.DoesNotContain(refused, r => (r.Detail + r.Reason).Contains("MaiScritto", StringComparison.Ordinal));
    }

    [Fact]
    public void FailingAudit_UndoesTheChange()
    {
        _rig.Service.Get();
        var before = File.ReadAllText(_rig.Paths.ProfilePath);
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        var failure = Record.Exception(() => _rig.Service.Update(ProfileRig.Input("NonDeveRestare"), "owner"));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.GetType().Name);

        Assert.Equal(before, File.ReadAllText(_rig.Paths.ProfilePath));
        Assert.Empty(Directory.GetFiles(_rig.Paths.RootDirectory, "profile.json.tmp-*"));
    }

    [Fact]
    public async Task TwoConcurrentAccepts_OneWins_TheOtherIsConflict()
    {
        var hash = ProfileService.ProposalHash(_rig.Service.Get().Proposal!);
        using var gate = new ManualResetEventSlim();
        var attempts = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            gate.Wait();
            try
            {
                _rig.Service.Accept("owner", hash);
                return "ok";
            }
            catch (ProfileException ex)
            {
                return ex.Code;
            }
        })).ToArray();
        gate.Set();

        var results = await Task.WhenAll(attempts);

        Assert.Equal(["ok", ProfileCodes.NoProposal], results.OrderBy(r => r == "ok" ? 0 : 1));
        Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "profile.accepted");
    }

    [Fact]
    public void ProductionDefaults_AreTheShippedLimits()
    {
        Assert.Equal((40, 5, 60), (ProfileLimits.MaxName, ProfileLimits.MaxTraits, ProfileLimits.MaxTrait));
        var atTheLimit = ProfileRig.Input(new string('n', 40), "tu", "cordiale", "equilibrato", Enumerable.Range(0, 5).Select(i => new string((char)('a' + i), 60)).ToArray());
        Assert.Equal("active", _rig.Service.Update(atTheLimit, "owner").Status);
    }

    [Fact]
    public void ChangingThePath_ThenReading_AlwaysSeesTheFile()
    {
        _rig.Service.Get();
        File.WriteAllText(_rig.Paths.ProfilePath, "{ not json");

        Assert.Equal(ProfileCodes.FileInvalid, _rig.Service.Get().Error);
        // The owner can repair the file by saving a new profile.
        Assert.Equal("active", _rig.Service.Update(ProfileRig.Input(), "owner").Status);
        Assert.Null(_rig.Service.Get().Error);
    }
}
