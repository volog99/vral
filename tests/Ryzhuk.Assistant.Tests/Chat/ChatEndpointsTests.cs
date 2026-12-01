using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Ryzhuk.Assistant.Tests.CodingTasks;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// TASK-040a: the <c>/v1/assistant/chat*</c> routes on an in-process Kestrel host (ephemeral port, temp data root) with the
/// real policy engine, audit ledger and stores. The model is a scripted fake (no Ollama), the isolated-clone manager is a fake
/// and the mission and coding-task workers are removed, so no git, no process and no model ever runs.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ChatEndpointsTests : IDisposable
{
    private const string ChatRoute = "/v1/assistant/chat";
    private const string AllowlistRepositoryId = "chat-test-repo";
    private const string KnownProposalId = "prop-0123456789ab";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-chat-api-" + Guid.NewGuid().ToString("n"));

    public ChatEndpointsTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    // ------------------------------------------------------------------ authentication and origin

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task EveryRoute_WithoutAValidBearer_401_AndTheModelIsNeverCalled(string? token)
    {
        await using var host = await StartAsync();
        var requests = new[]
        {
            (HttpMethod.Post, ChatRoute, (object?)new { text = "ciao" }),
            (HttpMethod.Get, ChatRoute + "/conversazione-di-prova", null),
            (HttpMethod.Post, ChatRoute + "/proposals/" + KnownProposalId + "/confirm", null),
        };

        foreach (var (method, path, body) in requests)
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(host.Model.Calls);
        Assert.DoesNotContain(host.Audit, r => r.Action.StartsWith("chat.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task Message_FromANonOwnerOrigin_403_AndTheModelIsNeverCalled(string origin)
    {
        await using var host = await StartAsync();

        using var post = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "ciao" }, origin: origin));
        using var get = await host.SendAsync(host.Request(HttpMethod.Get, ChatRoute + "/conversazione-di-prova", origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task Message_WithoutAnOriginHeader_400()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "ciao" }, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Model.Calls);
    }

    // ------------------------------------------------------------------ Telegram origin channel (TASK-040b part 1)

    [Fact]
    public async Task Telegram_Order_CreatesThePendingCodingTask_AsFromThePanel()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("ordine");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Correggi il parser dei log" }, channel: "telegram"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("ordine", body.GetProperty("intent").GetString());
        var task = host.CodingTasks.Get(body.GetProperty("job_id").GetString()!)!;
        Assert.Equal(CodingTaskStatus.PendingApproval, task.Status);
        Assert.Equal("Correggi il parser dei log", task.Prompt);
    }

    [Fact]
    public async Task Telegram_ConfirmProposal_CreatesTheMission()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("obiettivo", "Portare la copertura dei test al 90%");
        using var proposed = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Voglio la copertura dei test al 90%" }, channel: "telegram"));
        Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
        var proposalId = (await ReadJsonAsync(proposed)).GetProperty("proposal_id").GetString()!;

        using var confirmed = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute + "/proposals/" + proposalId + "/confirm", channel: "telegram"));

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var missionId = (await ReadJsonAsync(confirmed)).GetProperty("mission_id").GetString()!;
        Assert.Equal(missionId, Assert.Single(host.Missions.ListAll()).Id);
    }

    [Fact]
    public async Task Telegram_WithoutTheBearer_401()
    {
        await using var host = await StartAsync();

        using var post = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "ciao" }, bearer: false, channel: "telegram"));
        using var confirm = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute + "/proposals/" + KnownProposalId + "/confirm", bearer: false, channel: "telegram"));

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, confirm.StatusCode);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task UnknownChannel_400_WithTheItalianError_AndTheModelIsNeverCalled()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "ciao" }, channel: "telegrams"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("non valido", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task Telegram_MessageAudit_RecordsTheChannel_AndNeverTheText()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("domanda");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = $"{ChatRig.Sentinel} domanda" }, channel: "telegram"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var audit = Assert.Single(host.Audit, r => r.Action == "chat.message");
        Assert.Contains("channel=telegram", audit.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(ChatRig.Sentinel, TestDirectories.ReadSharedText(host.AuditPath), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"text\":\"\"}")]
    [InlineData("{\"text\":\"ciao\",\"conversation_id\":\"../etc\"}")]
    [InlineData("non json")]
    public async Task InvalidBody_IsRejected_AndNothingIsStored(string rawBody)
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, ChatRoute);
        request.Content = new StringContent(rawBody, Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, response.StatusCode.ToString());
        Assert.Empty(host.Model.Calls);
    }

    // ------------------------------------------------------------------ the three intents over HTTP

    [Fact]
    public async Task Question_200_ReturnsTheAnswer_AndTheConversationCanBeReadBack()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("domanda");
        host.Model.Answer = "Roma.";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Qual è la capitale d'Italia?" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("domanda", body.GetProperty("intent").GetString());
        Assert.Equal("Roma.", body.GetProperty("reply").GetString());
        var conversationId = body.GetProperty("conversation_id").GetString()!;

        using var history = await host.SendAsync(host.Request(HttpMethod.Get, ChatRoute + "/" + conversationId));
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var turns = (await ReadJsonAsync(history)).GetProperty("turns");
        Assert.Equal(2, turns.GetArrayLength());
        Assert.Equal("user", turns[0].GetProperty("role").GetString());
        Assert.Equal("Roma.", turns[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task UnknownConversation_404()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, ChatRoute + "/conversazione-inesistente"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Order_CreatesAPendingCodingTask_ReturnsItsId_AndWritesAudit()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("ordine");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Correggi il parser dei log" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("ordine", body.GetProperty("intent").GetString());
        var jobId = body.GetProperty("job_id").GetString()!;
        var task = host.CodingTasks.Get(jobId)!;
        Assert.Equal(CodingTaskStatus.PendingApproval, task.Status);
        Assert.Equal("Correggi il parser dei log", task.Prompt);
        Assert.Contains(jobId, body.GetProperty("reply").GetString(), StringComparison.Ordinal);

        var audit = Assert.Single(host.Audit, r => r.Action == "chat.message");
        Assert.Equal("allow", audit.Outcome);
        Assert.Contains($"job={jobId}", audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Goal_ThenOwnerConfirm_CreatesTheMission_AndANonOwnerConfirmIsDenied()
    {
        await using var host = await StartAsync();
        host.Model.ClassifyAs("obiettivo", "Portare la copertura dei test al 90%");

        using var proposed = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Voglio la copertura dei test al 90%" }));

        Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
        var proposal = await ReadJsonAsync(proposed);
        Assert.Equal("obiettivo", proposal.GetProperty("intent").GetString());
        var proposalId = proposal.GetProperty("proposal_id").GetString()!;
        Assert.Equal(2, proposal.GetProperty("steps").GetArrayLength());
        Assert.Equal(AllowlistRepositoryId, proposal.GetProperty("repository").GetString());
        Assert.Contains("Repository: " + AllowlistRepositoryId, proposal.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.Equal(AllowlistRepositoryId, host.Conversations.GetProposal(proposalId)!.RepositoryId);
        Assert.Empty(host.Missions.ListAll());
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, host.Conversations.GetProposal(proposalId)!.Status);

        var confirmPath = ChatRoute + "/proposals/" + proposalId + "/confirm";
        using var denied = await host.SendAsync(host.Request(HttpMethod.Post, confirmPath, origin: "untrusted_content"));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Empty(host.Missions.ListAll());
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, host.Conversations.GetProposal(proposalId)!.Status);

        using var confirmed = await host.SendAsync(host.Request(HttpMethod.Post, confirmPath));
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var missionId = (await ReadJsonAsync(confirmed)).GetProperty("mission_id").GetString()!;
        var mission = Assert.Single(host.Missions.ListAll());
        Assert.Equal(missionId, mission.Id);
        Assert.Equal(AllowlistRepositoryId, mission.RepositoryId);
        Assert.Contains("Primo passo", mission.Goal, StringComparison.Ordinal);
        Assert.Equal(ProposalStatus.Confirmed, host.Conversations.GetProposal(proposalId)!.Status);

        using var again = await host.SendAsync(host.Request(HttpMethod.Post, confirmPath));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Single(host.Missions.ListAll());

        Assert.Equal(["deny", "allow"], host.Audit.Where(r => r.Action == "chat.proposal_confirmed").Select(r => r.Outcome).ToArray());
    }

    [Fact]
    public async Task Confirm_UnknownProposal_404()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute + "/proposals/" + KnownProposalId + "/confirm"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Missions.ListAll());
    }

    // ------------------------------------------------------------------ safe mode and emergency stop

    [Theory]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public async Task SafeModeAndEmergencyStop_QuestionsAreAnswered_OrdersAndConfirmationsAreDenied(AutonomyMode mode)
    {
        await using var host = await StartAsync();

        // A goal proposed (and nothing else) before the restriction, to confirm afterwards.
        host.Model.ClassifyAs("obiettivo", "Riordinare la documentazione");
        using var proposed = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Voglio la documentazione in ordine" }));
        var proposalId = (await ReadJsonAsync(proposed)).GetProperty("proposal_id").GetString()!;

        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/config", new { autonomy_mode = ToWire(mode) }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        host.Model.ClassifyAs("domanda");
        host.Model.Answer = "Posso rispondere anche ora.";
        using var question = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Che cosa puoi fare ora?" }));
        Assert.Equal(HttpStatusCode.OK, question.StatusCode);
        // PERMREAL1E (D6): the mode denies memory_write, so learning stops and the answer carries the fixed notice once (answer text unchanged before it).
        var reply = (await ReadJsonAsync(question)).GetProperty("reply").GetString()!;
        var reason = mode == AutonomyMode.SafeMode
            ? "In modalità sicura si può solo leggere e diagnosticare: questa azione è negata."
            : "L'arresto di emergenza è attivo: tutto è negato, tranne le tue operazioni di configurazione."; // pinned, not read from PolicyReasonText
        Assert.Equal("Posso rispondere anche ora.\n\nNon sto imparando da questa conversazione perché la scrittura in memoria è negata (" + reason + ").", reply);

        host.Model.ClassifyAs("ordine");
        using var order = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Correggi il parser dei log" }));
        Assert.Equal(HttpStatusCode.Forbidden, order.StatusCode);
        var orderBody = await ReadJsonAsync(order);
        Assert.Equal("forbidden", orderBody.GetProperty("error").GetString());
        Assert.False(string.IsNullOrWhiteSpace(orderBody.GetProperty("message").GetString()));
        Assert.Empty(host.CodingTasks.List(100));

        using var confirm = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute + "/proposals/" + proposalId + "/confirm"));
        Assert.Equal(HttpStatusCode.Forbidden, confirm.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace((await ReadJsonAsync(confirm)).GetProperty("message").GetString()));
        Assert.Empty(host.Missions.ListAll());
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, host.Conversations.GetProposal(proposalId)!.Status);

        Assert.Contains(host.Audit, r => r.Action == "chat.message" && r.Outcome == "deny");
        Assert.Contains(host.Audit, r => r.Action == "chat.proposal_confirmed" && r.Outcome == "deny");
    }

    // ------------------------------------------------------------------ the real ChatActions: policy and repository

    [Fact]
    public async Task RealActions_ANonOwnerOrigin_IsDenied_AndNothingIsCreated()
    {
        await using var host = await StartAsync();
        var actions = host.Services.GetRequiredService<IChatActions>();
        Assert.IsType<ChatActions>(actions);
        var untrusted = new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "test-page" };
        var self = new ActionOrigin { Type = ActionOriginType.SelfInitiative, SourceRef = "test" };

        foreach (var origin in new[] { untrusted, self })
        {
            var order = actions.SubmitOrder("Correggi il parser dei log", origin);
            var mission = await actions.CreateMissionAsync(NewProposal(AllowlistRepositoryId), origin, "corr-test", CancellationToken.None);

            Assert.Equal(ChatActionKind.Denied, order.Kind);
            Assert.Equal(ChatActionKind.Denied, mission.Kind);
            Assert.StartsWith("Solo il titolare", order.Message, StringComparison.Ordinal);
            Assert.StartsWith("Solo il titolare", mission.Message, StringComparison.Ordinal);
        }

        Assert.Empty(host.CodingTasks.List(100));
        Assert.Empty(host.Missions.ListAll());
    }

    [Theory]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public async Task RealActions_SafeModeAndEmergencyStop_RefuseTheOwnerToo_AndNothingIsCreated(AutonomyMode mode)
    {
        await using var host = await StartAsync();
        var actions = host.Services.GetRequiredService<IChatActions>();
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/config", new { autonomy_mode = ToWire(mode) }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var order = actions.SubmitOrder("Correggi il parser dei log", owner);
        var mission = await actions.CreateMissionAsync(NewProposal(AllowlistRepositoryId), owner, "corr-test", CancellationToken.None);

        Assert.Equal(ChatActionKind.Denied, order.Kind);
        Assert.Equal(ChatActionKind.Denied, mission.Kind);
        Assert.False(string.IsNullOrWhiteSpace(order.Message));
        Assert.False(string.IsNullOrWhiteSpace(mission.Message));
        Assert.Empty(host.CodingTasks.List(100));
        Assert.Empty(host.Missions.ListAll());
    }

    [Fact]
    public async Task RealActions_ResolveMissionRepositoryId_IsTheConfiguredOne_OrTheOnlyAllowlistedOne_NeverTheFirstOfMany()
    {
        await using var host = await StartAsync();

        Assert.Equal("beta", NewActions(host, Allowlist("alpha", "beta"), "beta").ResolveMissionRepositoryId());
        Assert.Equal("beta", NewActions(host, Allowlist("beta", "alpha"), "beta").ResolveMissionRepositoryId());
        Assert.Equal("alpha", NewActions(host, Allowlist("alpha"), null).ResolveMissionRepositoryId());
        Assert.Null(NewActions(host, Allowlist("alpha", "beta"), null).ResolveMissionRepositoryId());
        Assert.Null(NewActions(host, Allowlist("beta", "alpha"), null).ResolveMissionRepositoryId());
        Assert.Null(NewActions(host, Allowlist(), null).ResolveMissionRepositoryId());
    }

    [Fact]
    public async Task RealActions_Confirm_UsesTheStoredRepository_EvenIfTheAllowlistIsReordered()
    {
        await using var host = await StartAsync();
        // "zzz-first" now comes first in the list; the proposal was made for the repository the owner saw.
        var actions = NewActions(host, Allowlist("zzz-first", AllowlistRepositoryId), null);

        var result = await actions.CreateMissionAsync(NewProposal(AllowlistRepositoryId), ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "corr-test", CancellationToken.None);

        Assert.Equal(ChatActionKind.Created, result.Kind);
        Assert.Equal(AllowlistRepositoryId, Assert.Single(host.Missions.ListAll()).RepositoryId);
    }

    [Fact]
    public async Task RealActions_Confirm_RefusesARepositoryThatIsNoLongerAllowlisted()
    {
        await using var host = await StartAsync();
        var actions = NewActions(host, Allowlist("other-repo"), null);

        var result = await actions.CreateMissionAsync(NewProposal(AllowlistRepositoryId), ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "corr-test", CancellationToken.None);

        Assert.Equal(ChatActionKind.Rejected, result.Kind);
        Assert.Contains(AllowlistRepositoryId, result.Message, StringComparison.Ordinal);
        Assert.Contains("allowlist", result.Message, StringComparison.Ordinal);
        Assert.Empty(host.Missions.ListAll());
    }

    [Fact]
    public async Task RealActions_Confirm_WithManyRepositoriesAndNoneChosen_AsksToSpecifyIt()
    {
        await using var host = await StartAsync();
        var actions = NewActions(host, Allowlist("alpha", AllowlistRepositoryId), null);
        Assert.Null(actions.ResolveMissionRepositoryId());

        var result = await actions.CreateMissionAsync(NewProposal(repositoryId: null), ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "corr-test", CancellationToken.None);

        Assert.Equal(ChatActionKind.Rejected, result.Kind);
        Assert.Equal("Specifica il repository (Chat:MissionRepositoryId)", result.Message);
        Assert.Empty(host.Missions.ListAll());
    }

    private static ChatProposal NewProposal(string? repositoryId) => new(
        "prop-0123456789ab",
        "conversazione-di-prova",
        "Riordinare la documentazione",
        ["Primo passo"],
        ProposalStatus.AwaitingOwnerConfirmation,
        MissionId: null,
        DateTimeOffset.UtcNow.ToString("O"),
        ConfirmedAt: null,
        RepositoryId: repositoryId);

    private static CommandAllowlistProvider Allowlist(params string[] repositoryIds) => new(new CommandAllowlistConfig
    {
        SchemaVersion = "1.1",
        Repositories = repositoryIds
            .Select(id => new CommandAllowlistRepository { RepositoryId = id, Commands = [new CommandAllowlistEntry { Program = "git", Args = ["status"] }] })
            .ToList(),
    });

    /// <summary>The real <see cref="ChatActions"/> over the host's services, with its own allowlist view and configured repository.</summary>
    private static ChatActions NewActions(ChatHost host, CommandAllowlistProvider allowlist, string? configuredRepositoryId) => new(
        host.Services.GetRequiredService<AssistantService>(),
        host.Services.GetRequiredService<ControlPlaneGate>(),
        host.Services.GetRequiredService<CodingTaskService>(),
        host.Services.GetRequiredService<MissionService>(),
        allowlist,
        new ChatSettings { MissionRepositoryId = configuredRepositoryId });

    // ------------------------------------------------------------------ model unavailable

    [Fact]
    public async Task OllamaUnreachable_503_WithAnItalianMessage_AndAuditEntry()
    {
        await using var host = await StartAsync();
        host.Model.FailAll = new HttpRequestException("connection refused");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Ciao" }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("model_unavailable", body.GetProperty("error").GetString());
        Assert.StartsWith("Modello locale non disponibile:", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        var audit = Assert.Single(host.Audit, r => r.Action == "chat.message");
        Assert.Equal("model_unavailable", audit.Outcome);

        // The host is still alive and answers once the model is back.
        host.Model.FailAll = null;
        host.Model.ClassifyAs("domanda");
        using var recovered = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = "Ciao di nuovo" }));
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    // ------------------------------------------------------------------ production defaults

    [Fact]
    public async Task ProductionDefaults_AreBoundFromTheShippedAppsettings()
    {
        // The shipped file must be next to the test assembly (it is copied from the Api project), and hold the agreed values.
        var shipped = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        Assert.True(File.Exists(shipped), "appsettings.json of the Api project was not copied to the output directory");
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(shipped));
        var section = document.RootElement.GetProperty("Chat");
        Assert.Equal("http://localhost:11434", section.GetProperty("OllamaBaseUrl").GetString());
        Assert.Equal("qwen3.5:4b", section.GetProperty("Model").GetString());
        Assert.Equal(["qwen3:8b"], section.GetProperty("FallbackModels").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(10, section.GetProperty("HistoryTurns").GetInt32());

        await using var host = await StartAsync(fakeModel: false);

        var settings = host.Services.GetRequiredService<ChatSettings>();
        Assert.Equal("http://localhost:11434", settings.OllamaBaseUrl);
        Assert.Equal("qwen3.5:4b", settings.Model);
        Assert.Equal(["qwen3:8b"], settings.EffectiveFallbackModels);
        Assert.Equal(10, settings.HistoryTurns);

        // One IChatClient, and by default it is the local Ollama through OllamaSharp.
        var client = Assert.IsType<OllamaApiClient>(host.Services.GetRequiredService<IChatClient>());
        Assert.Equal(new Uri("http://localhost:11434"), client.Uri);
        Assert.Equal("qwen3.5:4b", client.SelectedModel);
    }

    // ------------------------------------------------------------------ no text, no token in audit or logs

    [Fact]
    public async Task AuditAndLogs_NeverContainTheMessageText_TheReply_OrTheOwnerToken()
    {
        await using var host = await StartAsync();
        host.Model.Answer = $"risposta {ChatRig.Sentinel}-REPLY";
        host.Model.Plan = $$"""{"steps":["passo {{ChatRig.Sentinel}}-STEP"]}""";

        host.Model.ClassifyAs("domanda", $"riassunto {ChatRig.Sentinel}-SUMMARY");
        using var question = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = $"{ChatRig.Sentinel} domanda" }));
        host.Model.ClassifyAs("ordine", $"riassunto {ChatRig.Sentinel}-SUMMARY");
        using var order = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = $"{ChatRig.Sentinel} ordine" }));
        host.Model.ClassifyAs("obiettivo", $"riassunto {ChatRig.Sentinel}-SUMMARY");
        using var goal = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = $"{ChatRig.Sentinel} obiettivo" }));
        var proposalId = (await ReadJsonAsync(goal)).GetProperty("proposal_id").GetString()!;
        using var confirm = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute + "/proposals/" + proposalId + "/confirm"));
        host.Model.FailAll = new HttpRequestException($"errore {ChatRig.Sentinel}-EXCEPTION");
        using var offline = await host.SendAsync(host.Request(HttpMethod.Post, ChatRoute, new { text = $"{ChatRig.Sentinel} offline" }));

        Assert.Equal(HttpStatusCode.OK, question.StatusCode);
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);

        var ledger = TestDirectories.ReadSharedText(host.AuditPath);
        Assert.Contains("chat.proposal_confirmed", ledger, StringComparison.Ordinal);
        Assert.DoesNotContain(ChatRig.Sentinel, ledger, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, ledger, StringComparison.Ordinal);
        Assert.NotEmpty(host.LogLines);
        foreach (var line in host.LogLines)
        {
            Assert.DoesNotContain(ChatRig.Sentinel, line, StringComparison.Ordinal);
            Assert.DoesNotContain(host.Token, line, StringComparison.Ordinal);
        }
    }

    // ------------------------------------------------------------------ the panel

    [Fact]
    public async Task Panel_HasAChatSection_WithAConfirmButton_AndNoRawMarkupInjection()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/assistant"));
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("filo", Panel.PanelHtml.LensOf(html, "chat"));
        Assert.Contains("id=\"chat\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"chInput\"", html, StringComparison.Ordinal);
        Assert.Contains("\"Conferma\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/*CHAT_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--CHAT_", html, StringComparison.Ordinal);

        // Same rule as every panel: server and owner text only through textContent.
        var script = ChatPanel.Script;
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "createContextualFragment", "DOMParser", "document.write" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
            Assert.DoesNotContain(forbidden, MemoryPanel.Script, StringComparison.Ordinal); // TASK-043a: memory items carry owner text too
        }

        Assert.Contains("\"Repository: \"", script, StringComparison.Ordinal);

        // Task 048: the "Profilo" section is wired (accept button, edit form) and renders owner/server text as text only.
        Assert.Contains("id=\"prfBox\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfName\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfAddress\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfTone\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfStyle\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfTraits\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfAccept\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"prfProposal\"", html, StringComparison.Ordinal);
        Assert.Contains("Accetta proposta", html, StringComparison.Ordinal);
        Assert.Contains("api(\"/profile\"", script, StringComparison.Ordinal);
        Assert.Contains("\"/profile/accept\"", script, StringComparison.Ordinal);
        Assert.Contains("proposal_hash:prfHash", script, StringComparison.Ordinal);
        Assert.Contains("$(\"prfAccept\").addEventListener(\"click\"", script, StringComparison.Ordinal);
        Assert.Contains("$(\"prfSave\").addEventListener(\"click\"", script, StringComparison.Ordinal);
        Assert.Contains("prfLoad()", html, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ host

    private static string ToWire(AutonomyMode mode) => JsonSerializer.Serialize(mode, RyzhukJson.Options).Trim('"');

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<ChatHost> StartAsync(bool fakeModel = true)
    {
        var sourceRepo = Path.Combine(_dataRoot, "source-repo");
        Directory.CreateDirectory(sourceRepo);
        WriteAllowlistConfig(sourceRepo);

        var model = new FakeChatClient();
        var logs = new CapturingLoggerProvider();
        // TASK-044b1: a mission needs the owner's global caps (none by default = level 4 denied).
        Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport.SeedGenerousCaps(_dataRoot);
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                // Hermetic: no model, no git clone, no process, no background mutation (startup reconcile, queue consumption).
                if (fakeModel)
                {
                    services.AddSingleton<IChatClient>(model);
                }

                services.AddSingleton<IWorktreeManager>(new FakeWorktreeManager(Path.Combine(_dataRoot, "fake-clones")));
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => true });
                services.AddSingleton<ICodingTaskGate>(new OpenGate());
                services.AddSingleton<ICodingTaskSourceRepositoryResolver>(new FixedResolver());
                services.AddSingleton<ICodingAgentProcessExecutor>(new FakeCodingAgentProcessExecutor());
                services.AddSingleton<ILoggerProvider>(logs);
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && (d.ImplementationType == typeof(CodingTaskWorker) || d.ImplementationType == typeof(MissionQueueWorker)))
                    .ToList())
                {
                    services.Remove(worker);
                }
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ChatHost(app, new Uri(address), token, model, logs);
    }

    private void WriteAllowlistConfig(string sourceRepo)
    {
        var config = new
        {
            schemaVersion = "1.1",
            repositories = new[]
            {
                new
                {
                    repositoryId = AllowlistRepositoryId,
                    sourcePath = sourceRepo,
                    containerImage = "mcr.microsoft.com/dotnet/sdk:10.0@sha256:35d40304542c8689331f8cab17c65926cdf48fe711e289321d71924b230a7d29",
                    commands = new object[] { new { program = "git", args = new[] { "status" }, sandbox = "container" } },
                },
            },
        };
        File.WriteAllText(Path.Combine(_dataRoot, "command-allowlist.json"), JsonSerializer.Serialize(config));
    }

    private sealed class OpenGate : ICodingTaskGate
    {
        public string? ClosedReason() => null;
    }

    private sealed class FixedResolver : ICodingTaskSourceRepositoryResolver
    {
        public SourceRepositoryResolution Resolve() => new(null, "ryzhuk-assistant", "unused-source-path", "unused-git-dir", new string('a', 40));
    }

    private sealed class FakeWorktreeManager(string root) : IWorktreeManager
    {
        public Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct)
        {
            var path = Path.Combine(root, missionId);
            Directory.CreateDirectory(path);
            return Task.FromResult(new WorktreeCreateResult
            {
                Ok = true,
                Handle = new WorktreeHandle
                {
                    RepositoryId = repositoryId,
                    MissionId = missionId,
                    Branch = "rz/" + missionId,
                    WorktreePath = path,
                    SourceRepoPath = root,
                },
            });
        }

        public Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct) =>
            Task.FromResult((true, ""));

        public Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct) => Task.CompletedTask;

        public Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct) => Task.FromResult(0);

        public Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct) => Task.FromResult("");

        public bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir) => false;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception) + (exception is null ? "" : " " + exception));

        public void Dispose()
        {
        }
    }

    private sealed class ChatHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly CapturingLoggerProvider _logs;

        public ChatHost(WebApplication app, Uri baseAddress, string token, FakeChatClient model, CapturingLoggerProvider logs)
        {
            _app = app;
            _logs = logs;
            Token = token;
            Model = model;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public FakeChatClient Model { get; }

        public IServiceProvider Services => _app.Services;

        public IReadOnlyCollection<string> LogLines => _logs.Lines;

        public IReadOnlyList<AuditRecord> Audit => _app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public string AuditPath => _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;

        public ICodingTaskStore CodingTasks => _app.Services.GetRequiredService<ICodingTaskStore>();

        public MissionStore Missions => _app.Services.GetRequiredService<MissionStore>();

        public ConversationStore Conversations => _app.Services.GetRequiredService<ConversationStore>();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true, string channel = "local_cli")
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, channel);
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
