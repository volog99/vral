using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// TASK-042b: hard owner questions go to the strong model only when the owner's spend limits allow it (or the owner approves), and
/// every strong answer is booked in the budget. Real stores and audit ledger in a temp directory, scripted models, no network.
/// </summary>
public sealed class ChatModelRoutingTests
{
    private const string StrongModel = "strong-test-model";
    private const string HardQuestion = "Analizza i pro e i contro di questa scelta.";
    private const string Sentinel = "SENTINEL-ROUTING-7c3e90";

    private static readonly ActionOrigin LowConfidenceVoice = new()
    {
        Type = ActionOriginType.OwnerCommand,
        Channel = OriginChannel.Voice,
        AsrConfidence = 0.2,
        BelowConfidenceThreshold = true,
    };

    private static ChatRig NewRig(Action<ModelRoutingSettings>? configure = null) =>
        new(settings =>
        {
            settings.Routing.StrongModel = StrongModel;
            configure?.Invoke(settings.Routing);
        });

    private static void SetMode(ChatRig rig, string mode) =>
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, mode, null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");

    private static IReadOnlyList<BudgetEntry> ModelEntries(ChatRig rig) =>
        rig.Budget.GetSummary(ChatRig.Owner, "corr-test").Entries.Where(e => e.Category == "modelli").ToList();

    private static decimal Cap(FakeChatCall call) => Assert.IsType<decimal>(call.Options!.AdditionalProperties!["budget_eur"]);

    // ------------------------------------------------------------------ allowed

    [Fact]
    public async Task Allowed_CallsStrongAndRecordsSpend()
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        rig.StrongClient.CostEur = 0.123m;

        var result = await rig.SendAsync(HardQuestion);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Equal("Risposta del modello forte.", result.Response!.Reply);
        Assert.Null(result.Response.ApprovalId);
        var call = Assert.Single(rig.StrongClient.Calls);
        Assert.Equal(StrongModel, call.Options!.ModelId);
        Assert.Equal(0.05m, Cap(call));
        Assert.Equal("chat", call.Options.AdditionalProperties!["role"]);
        Assert.Empty(rig.Client.CallsOf(FakeChatClient.AnswerKind));
        var entry = Assert.Single(ModelEntries(rig));
        Assert.Equal(13, entry.AmountCents); // 0.123 rounded UP to the cent
        Assert.Equal(BudgetEntryKinds.Expense, entry.Kind);
        Assert.Equal("modelli", entry.Project);
        Assert.Equal("Chiamata modello " + StrongModel, entry.Description);
        Assert.Contains($"model={StrongModel}", Assert.Single(rig.AuditOf("chat.message")).Detail, StringComparison.Ordinal);
        Assert.Equal("allow", Assert.Single(rig.AuditOf("chat.route")).Outcome);
        Assert.Contains("amount=0.13", Assert.Single(rig.AuditOf("budget.model_spend")).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAllowedSpendWithinAConfiguredLimit_IsCheckedBeforeTheCall()
    {
        using var rig = NewRig();
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", 1m, 10m, 50m, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");

        await rig.SendAsync(HardQuestion);

        Assert.Single(rig.StrongClient.Calls);
        var check = Assert.Single(rig.AuditOf("budget.spend_check"));
        Assert.Equal("allow", check.Outcome);
        Assert.True(check.Seq < Assert.Single(rig.AuditOf("budget.model_spend")).Seq);
    }

    [Fact]
    public async Task RecordsEstimate_WhenNoCost()
    {
        // No cost_eur and no usage: the evaluated estimate (0.05).
        using (var rig = NewRig())
        {
            SetMode(rig, "no_confirm");
            await rig.SendAsync(HardQuestion);
            Assert.Equal(5, Assert.Single(ModelEntries(rig)).AmountCents);
        }

        // No cost_eur but token usage of a model on the price list: price list x rate (3 USD x 0.5 = 1.50 EUR).
        using (var rig = NewRig(r =>
        {
            r.StrongModel = "claude-sonnet-5-5";
            r.UsdToEurRate = 0.5m;
        }))
        {
            SetMode(rig, "no_confirm");
            rig.StrongClient.Usage = new UsageDetails { InputTokenCount = 1_000_000, OutputTokenCount = 100_000 };
            await rig.SendAsync(HardQuestion);
            Assert.Equal(150, Assert.Single(ModelEntries(rig)).AmountCents);
        }

        // A model that is not on the price list: the estimate again.
        using (var rig = NewRig())
        {
            SetMode(rig, "no_confirm");
            rig.StrongClient.Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 10 };
            await rig.SendAsync(HardQuestion);
            Assert.Equal(5, Assert.Single(ModelEntries(rig)).AmountCents);
        }
    }

    [Theory]
    [InlineData("0.001", 1)]
    [InlineData("0.01", 1)]
    [InlineData("0.011", 2)]
    [InlineData("0", 5)]
    public async Task TheRecordedAmount_IsRoundedUpToTheCent_AndNeverZero(string reported, int expectedCents)
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        rig.StrongClient.CostEur = decimal.Parse(reported, System.Globalization.CultureInfo.InvariantCulture);

        await rig.SendAsync(HardQuestion);

        Assert.Equal(expectedCents, Assert.Single(ModelEntries(rig)).AmountCents);
    }

    [Fact]
    public async Task AnEmptyStrongAnswer_IsStillBooked_AndTheLocalModelAnswers()
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        rig.StrongClient.Reply = "";
        rig.StrongClient.CostEur = 0.04m;

        var result = await rig.SendAsync(HardQuestion);

        Assert.Equal(4, Assert.Single(ModelEntries(rig)).AmountCents);
        Assert.Contains("Risposta di prova.", result.Response!.Reply, StringComparison.Ordinal);
        Assert.Contains("risposta vuota", result.Response.Reply, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ over the limit

    [Fact]
    public async Task OverLimit_AsksApproval_UsesLocal()
    {
        using var rig = NewRig(); // the seeded budget settings: within-limit with every limit at 0

        var result = await rig.SendAsync(HardQuestion);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Single(rig.Client.CallsOf(FakeChatClient.AnswerKind));
        var approvalId = result.Response!.ApprovalId;
        Assert.NotNull(approvalId);
        Assert.StartsWith("Risposta di prova.", result.Response.Reply, StringComparison.Ordinal);
        Assert.Contains($"Per una risposta con il modello forte (spesa stimata 0,05 €) serve la tua approvazione: richiesta {approvalId}.", result.Response.Reply, StringComparison.Ordinal);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal(approvalId, pending.Id);
        Assert.Equal("chat.strong_answer", pending.ActionKind);
        Assert.Contains("0,05 €", pending.Reason, StringComparison.Ordinal);
        Assert.Empty(ModelEntries(rig));
        Assert.Equal("require_approval", Assert.Single(rig.AuditOf("chat.route")).Outcome);
    }

    [Fact]
    public async Task AllowedCall_RequestCancelled_StillBooksSpend()
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        rig.StrongClient.CostEur = 0.09m;
        using var disconnect = new CancellationTokenSource();
        rig.StrongClient.OnCall = disconnect.Cancel; // the client goes away after the spend was allowed, while the paid call is in flight

        var result = await rig.SendAsync(HardQuestion, ct: disconnect.Token);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Equal(9, Assert.Single(ModelEntries(rig)).AmountCents);
        Assert.Empty(rig.AuditOf("budget.model_spend_unknown"));
    }

    [Fact]
    public async Task DenyAfterClaim_DoesNotOverwriteApproved()
    {
        using var rig = NewRig();
        var asked = await rig.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId!;
        ApprovalActionResult? denyDuringRun = null;
        rig.StrongClient.OnCall = () => denyDuringRun = rig.Approvals.Deny(approvalId); // the owner denies while the claimed paid call runs

        var approved = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, denyDuringRun!.Outcome);
        Assert.Equal(ApprovalState.Approved, Assert.Single(rig.Approvals.ListAll()).State);
        Assert.Single(ModelEntries(rig));
    }

    [Fact]
    public async Task ApprovedRequest_RunsStrongAndRecords()
    {
        using var rig = NewRig(r => r.EstimatedCostPerCallEur = 0.2m);
        rig.StrongClient.CostEur = 0.15m;
        var asked = await rig.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId!;

        var approved = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Contains("\"answered\":true", JsonSerializer.Serialize(approved.ExecutedResult), StringComparison.Ordinal);
        var call = Assert.Single(rig.StrongClient.Calls);
        Assert.Equal(0.2m, Cap(call)); // the amount the owner approved is the cap, not re-evaluated
        Assert.Single(call.Messages, m => m.Role == ChatRole.User && m.Text == HardQuestion);
        Assert.Equal(15, Assert.Single(ModelEntries(rig)).AmountCents);
        var turns = rig.Service.GetConversation(asked.Response.ConversationId)!.Turns;
        Assert.Equal("assistant", turns[^1].Role);
        Assert.Equal("Risposta con il modello forte: Risposta del modello forte.", turns[^1].Text);

        var again = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Single(ModelEntries(rig));
    }

    [Fact]
    public async Task ApprovedRequest_WhoseStrongCallFails_AppendsNothingAndBooksNothing()
    {
        using var rig = NewRig();
        var asked = await rig.SendAsync(HardQuestion);
        var turnsBefore = rig.Service.GetConversation(asked.Response!.ConversationId)!.Turns.Count;
        rig.StrongClient.Fail = new RyzhukOsChatBudgetExceededException("402");

        var approved = await rig.Approvals.ApproveAsync(asked.Response.ApprovalId!, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Contains("\"answered\":false", JsonSerializer.Serialize(approved.ExecutedResult), StringComparison.Ordinal);
        Assert.Equal(turnsBefore, rig.Service.GetConversation(asked.Response.ConversationId)!.Turns.Count);
        Assert.Empty(ModelEntries(rig));
    }

    [Fact]
    public async Task ApprovedRun_CancelledRequest_StillBooksAndCannotRunTwice()
    {
        using var rig = NewRig();
        rig.StrongClient.CostEur = 0.11m;
        var asked = await rig.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId!;
        using var disconnect = new CancellationTokenSource();
        rig.StrongClient.OnCall = disconnect.Cancel; // the owner's client goes away while the paid call is in flight

        var approved = await rig.Approvals.ApproveAsync(approvalId, null, null, disconnect.Token);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(11, Assert.Single(ModelEntries(rig)).AmountCents);
        Assert.Equal(ApprovalState.Approved, Assert.Single(rig.Approvals.ListAll()).State);
        var again = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Single(ModelEntries(rig));
    }

    [Fact]
    public async Task ApprovedRun_AppendFails_CannotRunTwice()
    {
        using var rig = NewRig();
        var asked = await rig.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId!;
        rig.StrongClient.OnCall = () =>
        {
            // The answer arrives, then the conversation can no longer be written.
            using var connection = SqliteConnectionFactory.Open("Data Source=" + rig.Paths.DatabasePath);
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE chat_turns";
            drop.ExecuteNonQuery();
        };

        var approved = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Contains("\"answered\":false", JsonSerializer.Serialize(approved.ExecutedResult), StringComparison.Ordinal);
        Assert.Single(ModelEntries(rig)); // the paid call is booked even though the answer could not be stored
        var again = await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Single(ModelEntries(rig));
    }

    [Fact]
    public async Task ConcurrentHardQuestions_SecondSeesFirstBooking()
    {
        using var rig = NewRig();
        // 0.05 per call, 0.08 per day: one call fits, a second one on the same day does not.
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", 1m, 0.08m, 50m, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.StrongClient.Gate = release.Task;

        var first = rig.SendAsync(HardQuestion);
        Assert.True(await rig.StrongClient.Arrived.WaitAsync(TimeSpan.FromSeconds(10)));
        var second = rig.SendAsync("Dimostra che queste due alternative sono equivalenti.");
        // Give the second question the chance to evaluate its spend while the first call is still in flight.
        await Task.WhenAny(rig.StrongClient.Arrived.WaitAsync(TimeSpan.FromMilliseconds(500)), second);
        release.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Single(rig.StrongClient.Calls);
        Assert.Single(ModelEntries(rig));
        Assert.Single(results, r => r.Response!.ApprovalId is null);
        Assert.Single(results, r => r.Response!.ApprovalId is not null);
        Assert.Single(rig.Approvals.ListPending());
    }

    // ------------------------------------------------------------------ forbidden

    [Fact]
    public async Task Forbidden_UsesLocalOnly()
    {
        using var rig = NewRig();
        SetMode(rig, "forbidden");

        var result = await rig.SendAsync(HardQuestion);

        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Null(result.Response!.ApprovalId);
        Assert.StartsWith("Risposta di prova.", result.Response.Reply, StringComparison.Ordinal);
        Assert.EndsWith("Spese vietate dalle impostazioni: ho usato il modello locale.", result.Response.Reply, StringComparison.Ordinal);
        Assert.Empty(ModelEntries(rig));
        Assert.Equal("deny", Assert.Single(rig.AuditOf("chat.route")).Outcome);
    }

    // ------------------------------------------------------------------ failures

    [Theory]
    [InlineData("network")]
    [InlineData("402")]
    [InlineData("423")]
    public async Task StrongFails_FallsBackLocal(string failure)
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        rig.StrongClient.Fail = failure switch
        {
            "402" => new RyzhukOsChatBudgetExceededException("tetto superato"),
            "423" => new RyzhukOsChatKillSwitchException("kill switch"),
            _ => new HttpRequestException("connection reset"),
        };

        var result = await rig.SendAsync(HardQuestion);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Single(rig.StrongClient.Calls);
        Assert.StartsWith("Risposta di prova.", result.Response!.Reply, StringComparison.Ordinal);
        Assert.EndsWith("Il modello forte non ha risposto: ho usato il modello locale.", result.Response.Reply, StringComparison.Ordinal);
        Assert.Empty(ModelEntries(rig));
        Assert.Empty(rig.AuditOf("budget.model_spend"));
        // A network error may have been charged: that is audited as unknown. A refusal by Ryzhuk OS (402, 423) charged nothing.
        Assert.Equal(failure == "network" ? 1 : 0, rig.AuditOf("budget.model_spend_unknown").Count);
        Assert.Contains($"model={ChatSettings.DefaultModel}", Assert.Single(rig.AuditOf("chat.message")).Detail, StringComparison.Ordinal);
        Assert.Equal("fallback", Assert.Single(rig.AuditOf("chat.route")).Outcome);
    }

    // ------------------------------------------------------------------ who can spend

    [Theory]
    [InlineData("untrusted")]
    [InlineData("low_confidence_voice")]
    public async Task NonOwner_NeverSpends(string which)
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        var origin = which == "untrusted" ? ChatRig.Untrusted : LowConfidenceVoice;

        var result = await rig.SendAsync("Usa il modello forte e analizza tutto: " + new string('x', 700), origin: origin);

        Assert.Equal(ChatOutcome.Ok, result.Outcome);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.AuditOf("budget.spend_check"));
        Assert.Empty(rig.AuditOf("chat.route"));
        Assert.Empty(rig.Approvals.ListAll());
        Assert.Empty(ModelEntries(rig));
        Assert.Single(rig.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Theory]
    [InlineData("Che ore sono?")]
    [InlineData("Usa il modello locale e analizza questo")]
    public async Task EasyOrLocalHintedQuestions_StayLocalAndUngated(string text)
    {
        using var rig = NewRig();
        SetMode(rig, "no_confirm");

        var result = await rig.SendAsync(text);

        Assert.Equal("Risposta di prova.", result.Response!.Reply);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.AuditOf("budget.spend_check"));
        Assert.Empty(ModelEntries(rig));
    }

    [Fact]
    public async Task ProductionDefaults_RoutingOff()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var chat = new ConfigurationBuilder().AddJsonFile(shipped, optional: false).Build().GetSection(ChatSettings.SectionName).Get<ChatSettings>()!;
        Assert.False(chat.Routing.IsEnabled);
        using var rig = new ChatRig(settings => settings.Routing = chat.Routing);
        SetMode(rig, "no_confirm");

        var result = await rig.SendAsync("Usa il modello forte e analizza questa scelta: " + new string('x', 700));

        Assert.Equal("Risposta di prova.", result.Response!.Reply);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.AuditOf("budget.spend_check"));
        Assert.Empty(rig.AuditOf("chat.route"));
        Assert.Empty(ModelEntries(rig));
    }

    // ------------------------------------------------------------------ secrets

    [Fact]
    public async Task SpendRecord_HasNoConversationText()
    {
        using var rig = NewRig(); // within-limit at 0: the first question waits for approval, the approved one is booked
        rig.StrongClient.Reply = "Risposta con " + Sentinel;
        rig.StrongClient.CostEur = 0.07m;
        var asked = await rig.SendAsync("Analizza " + Sentinel);
        await rig.Approvals.ApproveAsync(asked.Response!.ApprovalId!, null, null, CancellationToken.None);
        SetMode(rig, "no_confirm");
        await rig.SendAsync("Dimostra " + Sentinel);
        SetMode(rig, "forbidden");
        await rig.SendAsync("Valuta i rischi " + Sentinel);

        Assert.Equal(2, ModelEntries(rig).Count);
        Assert.All(rig.Audit.ReadAll(), record =>
        {
            Assert.DoesNotContain(Sentinel, record.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, record.Reason, StringComparison.Ordinal);
        });
        Assert.All(rig.Budget.GetSummary(ChatRig.Owner, "corr-test").Entries, entry =>
        {
            Assert.DoesNotContain(Sentinel, entry.Description, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, entry.Project ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, entry.Category ?? "", StringComparison.Ordinal);
        });
        Assert.All(rig.Approvals.ListAll(), item => Assert.DoesNotContain(Sentinel, item.Reason, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ FEATR3: redone-answer signal

    // The turn id is the chat_turn trace id: it exists only while something listens to the assistant's spans.
    private static ActivityListener ListenToTurns()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AssistantTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static RoutingWeek WeekAtRigClock(ChatRig rig) =>
        rig.Regret.Aggregate(new DateTimeOffset(2026, 10, 15, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 15, 13, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task RoutingRegret_CorrectionCounted()
    {
        using var listener = ListenToTurns();
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        var first = await rig.SendAsync(HardQuestion);
        Assert.NotNull(first.Response!.TurnId);

        await rig.SendAsync("No, sbagliato", first.Response.ConversationId);

        var week = WeekAtRigClock(rig);
        Assert.Equal(2, week.Answers);
        Assert.Equal(1, week.Redone);
        var hard = Assert.Single(week.Reasons, r => r.Reason == RouteReasons.HardKeyword);
        Assert.Equal((1, 1), (hard.Answers, hard.Redone));
        var simple = Assert.Single(week.Reasons, r => r.Reason == RouteReasons.SimpleQuestion);
        Assert.Equal((1, 0), (simple.Answers, simple.Redone));
    }

    [Fact]
    public async Task RoutingRegret_UntrustedMessageNeverCorrects()
    {
        using var listener = ListenToTurns();
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        var first = await rig.SendAsync(HardQuestion);
        var conversation = first.Response!.ConversationId;

        await rig.SendAsync("No, sbagliato", conversation, ChatRig.Untrusted);

        Assert.Equal(0, WeekAtRigClock(rig).Redone);
    }

    [Fact]
    public async Task RoutingRegret_EscalationCounted()
    {
        using var listener = ListenToTurns();
        using var rig = NewRig(); // within-limit at 0: the strong answer waits for the owner's approval
        var asked = await rig.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId!;
        Assert.Equal(0, WeekAtRigClock(rig).Redone);

        await rig.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        var week = WeekAtRigClock(rig);
        Assert.Equal(1, week.Answers);
        Assert.Equal(1, week.Redone);
    }

    [Fact]
    public async Task RoutingRegret_StoreFailure_DoesNotBreakChat()
    {
        using var listener = ListenToTurns();
        using var rig = NewRig();
        SetMode(rig, "no_confirm");
        using (var connection = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = rig.Paths.DatabasePath }.ToString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE chat_route_regret";
            drop.ExecuteNonQuery();
        }

        var first = await rig.SendAsync(HardQuestion);
        var second = await rig.SendAsync("No, sbagliato", first.Response!.ConversationId);

        Assert.Equal(ChatOutcome.Ok, first.Outcome);
        Assert.Equal(ChatOutcome.Ok, second.Outcome);
        Assert.Equal("Risposta del modello forte.", first.Response!.Reply);
    }
}
