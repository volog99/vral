using Ryzhuk.Assistant.Core.Profile;
using Xunit;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

public sealed class ProfileStoreTests
{
    private const string ValidJson = """{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":["calma"],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""";

    [Fact]
    public async Task CorruptFile_FailsSafe()
    {
        using var rig = new ProfileRig("{ this is not json");

        var load = rig.Store.Load();
        Assert.Null(load.Active);
        Assert.Null(load.Proposal);
        Assert.Equal("profile_file_invalid", load.Error);
        Assert.Equal("profile_file_invalid", rig.Service.Get().Error);
        Assert.Null(rig.Service.BuildPromptBlock());
        Assert.Equal("{ this is not json", File.ReadAllText(rig.Paths.ProfilePath)); // reading never rewrites it

        // The chat still answers, with no profile block.
        using var chat = new Chat.ChatRig(profile: rig.Service);
        var reply = await chat.SendAsync("Che cosa devo fare oggi?");
        Assert.Equal(Core.Chat.ChatOutcome.Ok, reply.Outcome);
        var system = chat.Client.CallsOf(Chat.FakeChatClient.AnswerKind).Single().Messages.First(m => m.Role == Microsoft.Extensions.AI.ChatRole.System).Text;
        Assert.Equal(Core.Chat.ChatService.AnswerSystemPrompt, system);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"name":"Ada"}""")]
    [InlineData("""{"active":{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":[],"status":"proposed","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}}""")]
    [InlineData("""{"proposal":{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":[],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"assistant"}}""")]
    [InlineData("""{"name":"Ada","address":"voi","tone":"formale","style":"breve","traits":[],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""")]
    [InlineData("""{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":[],"status":"hacked","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""")]
    [InlineData("""{"name":"Ada\n","address":"lei","tone":"formale","style":"breve","traits":[],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""")]
    [InlineData("""{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":["a","b","c","d","e","f"],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""")]
    [InlineData("""{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":[null],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"}""")]
    public void InvalidFile_IsReportedWithTheFixedCode(string content)
    {
        using var rig = new ProfileRig(content);

        var load = rig.Store.Load();

        Assert.Null(load.Active);
        Assert.Equal("profile_file_invalid", load.Error);
    }

    [Fact]
    public void ValidFile_IsReadBack_AndMissingFileIsNotAnError()
    {
        using var valid = new ProfileRig(ValidJson);
        Assert.Equal("Ada", valid.Store.Load().Active!.Name);
        Assert.Equal("Ada", valid.Service.ActiveProfile()!.Name);

        using var missing = new ProfileRig();
        var load = missing.Store.Load();
        Assert.Null(load.Active);
        Assert.Null(load.Error);
    }

    [Fact]
    public void SlotFile_IsReadBack_AndOnlyTheActiveSlotIsUsedByTheChat()
    {
        const string Slot = """{"active":{"name":"Ada","address":"lei","tone":"formale","style":"breve","traits":["calma"],"status":"active","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"owner"},"proposal":{"name":"Nova","address":"tu","tone":"diretto","style":"breve","traits":[],"status":"proposed","updated_at":"2026-10-22T10:00:00+00:00","updated_by":"assistant"}}""";
        using var rig = new ProfileRig(Slot);

        var load = rig.Store.Load();

        Assert.Equal(("Ada", "Nova"), (load.Active!.Name, load.Proposal!.Name));
        Assert.Equal("Ada", rig.Service.ActiveProfile()!.Name);
        Assert.DoesNotContain("Nova", rig.Service.BuildPromptBlock(), StringComparison.Ordinal);
    }

    [Fact]
    public void ActiveProfile_IsNull_ForAProposedOne()
    {
        using var rig = new ProfileRig(ValidJson.Replace("\"active\"", "\"proposed\"", StringComparison.Ordinal));

        Assert.Null(rig.Service.ActiveProfile());
    }

    [Fact]
    public void ABomAndOddButValidText_AreReadBack()
    {
        using var rig = new ProfileRig("﻿" + ValidJson.Replace("Ada", "Àdà – 名前", StringComparison.Ordinal));

        Assert.Equal("Àdà – 名前", rig.Store.Load().Active!.Name);
    }
}
