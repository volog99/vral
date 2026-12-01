using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// TASK-040a: the chat service without HTTP. The model is a scripted fake, the assistant actions are a recording fake, the
/// conversation store and the audit ledger are real and live in a temp directory.
/// </summary>
public sealed class ChatServiceTests : IDisposable
{
    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    // ------------------------------------------------------------------ domanda

    [Fact]
    public async Task Question_IsAnsweredByTheModel_AndBothTurnsArePersisted()
    {
        _rig.Client.ClassifyAs("domanda");
        _rig.Client.Answer = "Roma.";

        var result = await _rig.SendAsync("Qual è la capitale d'Italia?");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        var response = result.Response!;
        Assert.Equal("domanda", response.Intent);
        Assert.Equal("Roma.", response.Reply);
        Assert.Null(response.MissionId);
        Assert.Null(response.JobId);
        Assert.Null(response.ProposalId);
        Assert.False(string.IsNullOrEmpty(response.ConversationId));

        var turns = _rig.Store.GetTurns(response.ConversationId);
        Assert.Collection(
            turns,
            first =>
            {
                Assert.Equal("user", first.Role);
                Assert.Equal("Qual è la capitale d'Italia?", first.Text);
            },
            second =>
            {
                Assert.Equal("assistant", second.Role);
                Assert.Equal("Roma.", second.Text);
                Assert.Equal("domanda", second.Intent);
            });
        Assert.Empty(_rig.Actions.Orders);
        Assert.Empty(_rig.Actions.Missions);
    }

    [Fact]
    public async Task Question_GivesTheModelOnlyTheLastConfiguredTurns()
    {
        using var rig = new ChatRig(settings => settings.HistoryTurns = 2);
        string? conversation = null;
        for (var i = 1; i <= 3; i++)
        {
            rig.Client.ClassifyAs("domanda");
            rig.Client.Answer = $"risposta {i}";
            conversation = (await rig.SendAsync($"domanda {i}", conversation)).Response!.ConversationId;
        }

        var lastAnswerCall = rig.Client.CallsOf(FakeChatClient.AnswerKind)[^1];
        var texts = lastAnswerCall.Messages.Select(m => m.Text).ToArray();

        // System prompt, then the latest 2 stored turns (question and answer of the 2nd exchange), then the new question.
        Assert.Equal(ChatService.AnswerSystemPrompt, texts[0]);
        Assert.Equal(["domanda 2", "risposta 2"], texts[1..^1]);
        Assert.Equal("domanda 3", texts[^1]);
    }

    [Fact]
    public async Task Question_HistoryDefaultIsTen()
    {
        Assert.Equal(10, new ChatSettings().HistoryTurns);
        string? conversation = null;
        for (var i = 1; i <= 8; i++)
        {
            _rig.Client.ClassifyAs("domanda");
            conversation = (await _rig.SendAsync($"domanda {i}", conversation)).Response!.ConversationId;
        }

        // 7 earlier exchanges = 14 stored turns; only the latest 10 reach the model, plus system prompt and the new question.
        Assert.Equal(1 + 10 + 1, _rig.Client.CallsOf(FakeChatClient.AnswerKind)[^1].Messages.Count);
    }

    [Fact]
    public async Task Question_AnswerWithReasoningBlock_IsStrippedBeforeItIsShown()
    {
        _rig.Client.ClassifyAs("domanda");
        _rig.Client.Answer = "<think>ragiono in inglese</think>Risposta pulita.";

        var result = await _rig.SendAsync("Ciao, come stai?");

        Assert.Equal("Risposta pulita.", result.Response!.Reply);
    }

    // ------------------------------------------------------------------ ordine

    [Fact]
    public async Task Order_CreatesTheJobThroughTheExistingService_ReturnsItsId_AndWritesAudit()
    {
        _rig.Client.ClassifyAs("ordine");

        var result = await _rig.SendAsync("Correggi il refactoring del parser");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Equal("ordine", result.Response!.Intent);
        Assert.Equal("ct-0123456789ab", result.Response.JobId);
        Assert.Equal("appr-1", result.Response.ApprovalId);
        Assert.Contains("ct-0123456789ab", result.Response.Reply, StringComparison.Ordinal);
        Assert.Equal(["Correggi il refactoring del parser"], _rig.Actions.Orders);

        var audit = Assert.Single(_rig.AuditOf("chat.message"));
        Assert.Equal("allow", audit.Outcome);
        Assert.Contains("intent=ordine", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("job=ct-0123456789ab", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("model=qwen3.5:4b", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("latency_ms=", audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Order_RefusedByThePolicy_CreatesNothingAndSaysWhy()
    {
        _rig.Client.ClassifyAs("ordine");
        _rig.Actions.OrderResult = ChatActionResult.Denied("Azione negata: modalità sicura attiva.");

        var result = await _rig.SendAsync("Correggi il parser");

        Assert.Equal(ChatOutcome.Denied, result.Outcome);
        Assert.Equal("Azione negata: modalità sicura attiva.", result.Message);
        Assert.Null(result.Response!.JobId);
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("chat.message")).Outcome);
    }

    // ------------------------------------------------------------------ obiettivo

    [Fact]
    public async Task Goal_CreatesAProposalAwaitingConfirmation_AndNoMission()
    {
        _rig.Client.ClassifyAs("obiettivo", "Portare la copertura dei test al 90%");

        var result = await _rig.SendAsync("Voglio che la copertura dei test arrivi al 90%");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        var response = result.Response!;
        Assert.Equal("obiettivo", response.Intent);
        Assert.Equal(["Primo passo", "Secondo passo"], response.Steps);
        Assert.Matches("^prop-[0-9a-f]{12}$", response.ProposalId);
        Assert.Null(response.MissionId);
        Assert.Contains("Conferma", response.Reply, StringComparison.Ordinal);

        var proposal = _rig.Store.GetProposal(response.ProposalId!)!;
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, proposal.Status);
        Assert.Equal("Portare la copertura dei test al 90%", proposal.Summary);
        Assert.Equal(["Primo passo", "Secondo passo"], proposal.Steps);
        Assert.Empty(_rig.Actions.Missions);
    }

    [Fact]
    public async Task Goal_StoresAndShowsTheRepository_AndConfirmUsesTheStoredOne()
    {
        _rig.Actions.RepositoryId = "repo-uno";
        _rig.Client.ClassifyAs("obiettivo", "Riordinare la documentazione");

        var result = await _rig.SendAsync("Riordina la documentazione");

        var response = result.Response!;
        Assert.Equal("repo-uno", response.Repository);
        Assert.Contains("Repository: repo-uno", response.Reply, StringComparison.Ordinal);
        Assert.Equal("repo-uno", _rig.Store.GetProposal(response.ProposalId!)!.RepositoryId);

        // The target was fixed when the proposal was made: what the resolver says later does not matter.
        _rig.Actions.RepositoryId = "repo-due";
        var confirmed = await ConfirmAsync(response.ProposalId!);

        Assert.Equal(ChatOutcome.Ok, confirmed.Outcome);
        Assert.Equal("repo-uno", Assert.Single(_rig.Actions.Missions).RepositoryId);
    }

    [Fact]
    public async Task Goal_WithoutADeterminableRepository_IsStillProposed_AndTheReplyAsksToSpecifyIt()
    {
        _rig.Actions.RepositoryId = null;
        _rig.Client.ClassifyAs("obiettivo", "Riordinare la documentazione");

        var result = await _rig.SendAsync("Riordina la documentazione");

        var response = result.Response!;
        Assert.Null(response.Repository);
        Assert.Contains("Chat:MissionRepositoryId", response.Reply, StringComparison.Ordinal);
        Assert.Null(_rig.Store.GetProposal(response.ProposalId!)!.RepositoryId);
    }

    [Fact]
    public async Task Goal_WithUnreadablePlan_ProposesTheSummaryAsTheOnlyStep()
    {
        _rig.Client.ClassifyAs("obiettivo", "Riordinare la documentazione");
        _rig.Client.Plan = "non è json";

        var result = await _rig.SendAsync("Riordina la documentazione");

        Assert.Equal(["Riordinare la documentazione"], result.Response!.Steps);
    }

    [Fact]
    public async Task Confirm_ByTheOwner_TurnsTheProposalIntoAMission()
    {
        var proposalId = await ProposeGoalAsync();

        var result = await ConfirmAsync(proposalId);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Equal("mission-0123456789ab", result.Response!.MissionId);
        Assert.Equal(proposalId, Assert.Single(_rig.Actions.Missions).Id);
        var proposal = _rig.Store.GetProposal(proposalId)!;
        Assert.Equal(ProposalStatus.Confirmed, proposal.Status);
        Assert.Equal("mission-0123456789ab", proposal.MissionId);
        Assert.NotNull(proposal.ConfirmedAt);

        var audit = Assert.Single(_rig.AuditOf("chat.proposal_confirmed"));
        Assert.Equal("allow", audit.Outcome);
        Assert.Contains($"proposal={proposalId}", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("mission=mission-0123456789ab", audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Confirm_Twice_CreatesOnlyOneMission()
    {
        var proposalId = await ProposeGoalAsync();
        await ConfirmAsync(proposalId);

        var second = await ConfirmAsync(proposalId);

        Assert.Equal(ChatOutcome.Rejected, second.Outcome);
        Assert.Contains("già stato confermato", second.Message, StringComparison.Ordinal);
        Assert.Single(_rig.Actions.Missions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirm_ByANonOwnerOrigin_IsDenied_AndNothingIsCreated(bool secondAttemptByOwner)
    {
        var proposalId = await ProposeGoalAsync();

        var result = await _rig.Service.ConfirmProposalAsync(proposalId, ChatRig.Untrusted, "corr-test", CancellationToken.None);

        Assert.Equal(ChatOutcome.Denied, result.Outcome);
        Assert.Empty(_rig.Actions.Missions);
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, _rig.Store.GetProposal(proposalId)!.Status);
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("chat.proposal_confirmed")).Outcome);

        if (secondAttemptByOwner)
        {
            // The denied attempt did not burn the proposal: the owner can still confirm it.
            Assert.Equal(ChatOutcome.Ok, (await ConfirmAsync(proposalId)).Outcome);
        }
    }

    [Fact]
    public async Task Confirm_WhenTheActionIsRefused_ReleasesTheProposalSoTheOwnerCanRetry()
    {
        var proposalId = await ProposeGoalAsync();
        _rig.Actions.MissionResult = ChatActionResult.Denied("Creazione della missione negata: modalità sicura.");

        var refused = await ConfirmAsync(proposalId);

        Assert.Equal(ChatOutcome.Denied, refused.Outcome);
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, _rig.Store.GetProposal(proposalId)!.Status);
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("chat.proposal_confirmed")).Outcome);

        _rig.Actions.MissionResult = ChatActionResult.Created("mission-aaaaaaaaaaaa", "Fatto.");
        Assert.Equal(ChatOutcome.Ok, (await ConfirmAsync(proposalId)).Outcome);
    }

    [Theory]
    [InlineData("prop-000000000000")]
    [InlineData("not-a-proposal")]
    [InlineData("prop-000000000000'; DROP TABLE chat_proposals;--")]
    public async Task Confirm_UnknownOrMalformedProposal_IsNotFound(string proposalId)
    {
        var result = await ConfirmAsync(proposalId);

        Assert.Equal(ChatOutcome.NotFound, result.Outcome);
        Assert.Empty(_rig.Actions.Missions);
    }

    // ------------------------------------------------------------------ classifier robustness

    [Fact]
    public async Task Classifier_InvalidJsonTwice_FallsBackToQuestion_WithoutAnException()
    {
        _rig.Client.EnqueueClassifier("non è affatto json");
        _rig.Client.EnqueueClassifier("{\"intent\": ");
        _rig.Client.Answer = "Ti rispondo comunque.";

        var result = await _rig.SendAsync("Cosa ne pensi?");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Equal("domanda", result.Response!.Intent);
        Assert.Equal("Ti rispondo comunque.", result.Response.Reply);
        Assert.Equal(2, _rig.Client.CallsOf(FakeChatClient.ClassifierKind).Count);
        Assert.Contains("classifier_fallback=true", Assert.Single(_rig.AuditOf("chat.message")).Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Actions.Orders);
    }

    [Fact]
    public async Task Classifier_UnknownIntentTwice_AlsoFallsBackToQuestion()
    {
        _rig.Client.EnqueueClassifier("""{"intent":"saluto","summary":"ciao"}""");
        _rig.Client.EnqueueClassifier("""{"intent":"ORDINE!!","summary":"ciao"}""");

        var result = await _rig.SendAsync("Ciao");

        Assert.Equal("domanda", result.Response!.Intent);
        Assert.Empty(_rig.Actions.Orders);
    }

    [Fact]
    public async Task Classifier_InvalidOnce_IsRetriedOnce()
    {
        _rig.Client.EnqueueClassifier("boh");
        _rig.Client.ClassifyAs("ordine");

        var result = await _rig.SendAsync("Fai il lavoro");

        Assert.Equal("ordine", result.Response!.Intent);
        Assert.Equal(2, _rig.Client.CallsOf(FakeChatClient.ClassifierKind).Count);
        Assert.DoesNotContain("classifier_fallback", Assert.Single(_rig.AuditOf("chat.message")).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Classifier_ReasoningAndCodeFence_AreToleratedAroundTheJson()
    {
        _rig.Client.EnqueueClassifier("<think>forse un ordine</think>\n```json\n{\"intent\":\"ordine\",\"summary\":\"x\"}\n```");

        var result = await _rig.SendAsync("Fai il lavoro");

        Assert.Equal("ordine", result.Response!.Intent);
    }

    [Fact]
    public async Task Classifier_AsksForJsonOnly_AndQuestionAnswerDoesNot()
    {
        _rig.Client.ClassifyAs("domanda");

        await _rig.SendAsync("Che ore sono?");

        var classify = Assert.Single(_rig.Client.CallsOf(FakeChatClient.ClassifierKind));
        Assert.IsType<ChatResponseFormatJson>(classify.Options!.ResponseFormat);
        Assert.Equal("qwen3.5:4b", classify.Options.ModelId);
        Assert.Null(Assert.Single(_rig.Client.CallsOf(FakeChatClient.AnswerKind)).Options!.ResponseFormat);
    }

    // ------------------------------------------------------------------ model unavailable

    [Fact]
    public async Task ModelUnreachable_ReturnsAnItalianUnavailableMessage_Audits_AndPersistsNothing()
    {
        _rig.Client.FailAll = new HttpRequestException("connection refused");

        var result = await _rig.SendAsync("Ciao");

        Assert.Equal(ChatOutcome.ModelUnavailable, result.Outcome);
        Assert.StartsWith("Modello locale non disponibile:", result.Message, StringComparison.Ordinal);
        var audit = Assert.Single(_rig.AuditOf("chat.message"));
        Assert.Equal("model_unavailable", audit.Outcome);
        Assert.Contains("cause=HttpRequestException", audit.Detail, StringComparison.Ordinal);
        Assert.Equal(2, _rig.Client.Calls.Count); // the configured model, then its fallback: both unreachable
        Assert.Empty(_rig.Actions.Orders);
    }

    [Fact]
    public async Task PrimaryModelMissing_TheFallbackModelAnswers()
    {
        _rig.Client.FailingModels.Add("qwen3.5:4b");
        _rig.Client.ClassifyAs("domanda");

        var result = await _rig.SendAsync("Ciao");

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Contains("model=qwen3:8b", Assert.Single(_rig.AuditOf("chat.message")).Detail, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ audit hygiene and input validation

    [Fact]
    public async Task AuditNeverContainsTheMessageTextOrTheReply()
    {
        _rig.Client.Answer = $"risposta con {ChatRig.Sentinel}-REPLY";
        _rig.Client.ClassifyAs("domanda", $"riassunto con {ChatRig.Sentinel}-SUMMARY");
        _rig.Client.ClassifyAs("ordine", $"riassunto con {ChatRig.Sentinel}-SUMMARY");
        _rig.Client.ClassifyAs("obiettivo", $"riassunto con {ChatRig.Sentinel}-SUMMARY");
        _rig.Client.Plan = $$"""{"steps":["passo {{ChatRig.Sentinel}}-STEP"]}""";

        await _rig.SendAsync($"{ChatRig.Sentinel} domanda");
        await _rig.SendAsync($"{ChatRig.Sentinel} ordine");
        var goal = await _rig.SendAsync($"{ChatRig.Sentinel} obiettivo");
        await ConfirmAsync(goal.Response!.ProposalId!);
        _rig.Client.FailAll = new HttpRequestException($"errore con {ChatRig.Sentinel}-EXCEPTION");
        await _rig.SendAsync($"{ChatRig.Sentinel} offline");

        Assert.Equal(4, _rig.AuditOf("chat.message").Count);
        var rawLedger = TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath);
        Assert.DoesNotContain(ChatRig.Sentinel, rawLedger, StringComparison.Ordinal);
        Assert.Contains("chat.proposal_confirmed", rawLedger, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task EmptyMessage_IsInvalid_AndNeverReachesTheModel(string? text)
    {
        var result = await _rig.Service.HandleMessageAsync(null, text, ChatRig.Owner, "corr-test", CancellationToken.None);

        Assert.Equal(ChatOutcome.Invalid, result.Outcome);
        Assert.Empty(_rig.Client.Calls);
    }

    [Fact]
    public async Task TooLongMessage_IsInvalid()
    {
        var result = await _rig.SendAsync(new string('a', _rig.Settings.MaxMessageChars + 1));

        Assert.Equal(ChatOutcome.Invalid, result.Outcome);
        Assert.Empty(_rig.Client.Calls);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("../../etc/passwd")]
    [InlineData("conversation id with spaces")]
    public async Task MalformedConversationId_IsInvalid(string conversationId)
    {
        var result = await _rig.SendAsync("Ciao", conversationId);

        Assert.Equal(ChatOutcome.Invalid, result.Outcome);
        Assert.Empty(_rig.Client.Calls);
    }

    [Fact]
    public async Task GetConversation_ReturnsTheStoredTurns_AndNullForAnUnknownId()
    {
        _rig.Client.ClassifyAs("domanda");
        var sent = await _rig.SendAsync("Ciao");

        var view = _rig.Service.GetConversation(sent.Response!.ConversationId);

        Assert.Equal(2, view!.Turns.Count);
        Assert.Null(_rig.Service.GetConversation("conversazione-inesistente"));
        Assert.Null(_rig.Service.GetConversation("../../etc/passwd"));
    }

    [Fact]
    public async Task ConversationContinues_UnderTheSameId()
    {
        _rig.Client.ClassifyAs("domanda");
        var first = await _rig.SendAsync("Prima");
        _rig.Client.ClassifyAs("domanda");

        var second = await _rig.SendAsync("Seconda", first.Response!.ConversationId);

        Assert.Equal(first.Response.ConversationId, second.Response!.ConversationId);
        Assert.Equal(4, _rig.Service.GetConversation(first.Response.ConversationId)!.Turns.Count);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<string> ProposeGoalAsync()
    {
        _rig.Client.ClassifyAs("obiettivo", "Portare la copertura dei test al 90%");
        var result = await _rig.SendAsync("Voglio la copertura al 90%");
        return result.Response!.ProposalId!;
    }

    private Task<ChatResult> ConfirmAsync(string proposalId) =>
        _rig.Service.ConfirmProposalAsync(proposalId, ChatRig.Owner, "corr-test", CancellationToken.None);
}
