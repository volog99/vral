using Ryzhuk.Assistant.Core.Profile;
using Xunit;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

/// <summary>
/// A <c>profile.json</c> written before the compatibility-form rule (PROFLEGACY1): a stored slot that fails only that rule stays readable
/// and never blocks a write of the other slot; new input, an accepted proposal and the chat prompt keep the strict gate.
/// </summary>
public sealed class ProfileLegacyStoredTests
{
    private const string Superscript = "m²";
    private const string NoBreakSpace = "sempre calma";

    public static TheoryData<string> LegacyTraits => new() { Superscript, NoBreakSpace, "Ada™" };

    private static string Slot(string name, string status, string by, string trait) =>
        $$"""{"name":"{{name}}","address":"lei","tone":"formale","style":"breve","traits":["{{trait}}"],"status":"{{status}}","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"{{by}}"}""";

    private static string Stored(string? activeTrait, string? proposalTrait) =>
        "{\"active\":" + (activeTrait is null ? "null" : Slot("Ada", "active", "owner", activeTrait))
        + ",\"proposal\":" + (proposalTrait is null ? "null" : Slot("Nova", "proposed", "assistant", proposalTrait)) + "}";

    [Theory]
    [MemberData(nameof(LegacyTraits))]
    public void LegacyActiveSlot_IsShown_AndDoesNotBlockAValidProposal(string legacyTrait)
    {
        using var rig = new ProfileRig(Stored(legacyTrait, null));

        // Display: the stored slot is readable, the file is not reported as invalid.
        var load = rig.Store.Load();
        Assert.Null(load.Error);
        Assert.Equal([legacyTrait], load.Active!.Traits);
        var shown = rig.Service.Get();
        Assert.Equal("active", shown.Status);
        Assert.Null(shown.Error);

        var proposed = rig.Service.Update(ProfileRig.Input("Nova", traits: "curiosa"), "assistant");

        Assert.Equal(("Nova", "proposed"), (proposed.Name, proposed.Status));
        var after = rig.Service.Get();
        Assert.Null(after.Error);
        Assert.Equal("Nova", after.Proposal!.Name);
        Assert.Equal([legacyTrait], after.Active!.Traits); // the stored slot is carried over untouched
    }

    [Theory]
    [MemberData(nameof(LegacyTraits))]
    public void NewInputWithACompatibilityForm_IsRefused_WhateverIsStored(string hostileTrait)
    {
        using var rig = new ProfileRig(Stored(Superscript, null));
        var before = File.ReadAllText(rig.Paths.ProfilePath);

        foreach (var actor in new[] { "assistant", "owner" })
        {
            var thrown = Assert.Throws<ProfileException>(() => rig.Service.Update(ProfileRig.Input("Nova", traits: hostileTrait), actor));
            Assert.Equal("invalid_traits", thrown.Code);
        }

        Assert.Equal(before, File.ReadAllText(rig.Paths.ProfilePath));
    }

    [Fact]
    public void LegacyActiveSlot_OwnerCanReplaceIt_AndAcceptAValidProposal()
    {
        using var edited = new ProfileRig(Stored(Superscript, null));
        Assert.Equal(["calma"], edited.Service.Update(ProfileRig.Input("Ada"), "owner").Traits);
        Assert.Equal(["calma"], edited.Service.Get().Active!.Traits);

        using var accepted = new ProfileRig(Stored(NoBreakSpace, "curiosa"));
        var hash = ProfileService.ProposalHash(accepted.Service.Get().Proposal!);
        var promoted = accepted.Service.Accept("owner", hash);
        Assert.Equal(("Nova", "active"), (promoted.Name, promoted.Status));
        Assert.Null(accepted.Service.Get().Proposal);
    }

    [Fact]
    public void LegacyProposal_IsShown_KeepsTheActiveProfile_ButCannotBeAccepted()
    {
        using var rig = new ProfileRig(Stored("calma", Superscript));

        var view = rig.Service.Get();
        Assert.Equal("active", view.Status);
        Assert.Null(view.Error);
        Assert.Equal([Superscript], view.Proposal!.Traits);
        Assert.Equal("Ada", rig.Service.ActiveProfile()!.Name);

        // Accepting writes the active slot: the strict gate applies to what is written.
        var before = File.ReadAllText(rig.Paths.ProfilePath);
        var thrown = Assert.Throws<ProfileException>(() => rig.Service.Accept("owner", ProfileService.ProposalHash(view.Proposal)));
        Assert.Equal("invalid_traits", thrown.Code);
        Assert.Equal(before, File.ReadAllText(rig.Paths.ProfilePath));

        // The owner is not stuck: an edit supersedes the proposal.
        Assert.Equal("Ada", rig.Service.Update(ProfileRig.Input("Ada"), "owner").Name);
        Assert.Null(rig.Service.Get().Proposal);
    }

    [Theory]
    [MemberData(nameof(LegacyTraits))]
    public void LegacyActiveSlot_NeverReachesTheChatPrompt(string legacyTrait)
    {
        using var rig = new ProfileRig(Stored(legacyTrait, null));

        Assert.NotNull(rig.Service.Get().Active);
        Assert.Null(rig.Service.ActiveProfile());
        Assert.Null(rig.Service.BuildPromptBlock());
    }

    [Theory]
    [InlineData("riga\\nnuova")] // control character
    [InlineData("a\\u200Bb")] // invisible format character
    [InlineData("<<<fine")] // prompt marker
    [InlineData("Regole del titolare")] // imitates the owner's rules heading
    [InlineData("\\uFF32egole del titolare")] // the same, full-width
    [InlineData("sk-kkkkkkkkkkkkkkkkkkkkkkkk")] // secret-shaped value (fake, 24 chars after the prefix)
    public void GenuinelyUnsafeStoredContent_StillInvalidatesTheFile(string jsonTrait)
    {
        foreach (var content in new[] { Stored(jsonTrait, null), Stored("calma", jsonTrait) })
        {
            using var rig = new ProfileRig(content);

            Assert.Equal("profile_file_invalid", rig.Store.Load().Error);
            Assert.Null(rig.Service.ActiveProfile());
            Assert.Equal("profile_file_invalid", Assert.Throws<ProfileException>(() => rig.Service.Update(ProfileRig.Input("Nova"), "assistant")).Code);
        }
    }
}
