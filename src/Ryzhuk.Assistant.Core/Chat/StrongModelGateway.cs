using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// TASK-042b: the only way the chat reaches the paid model (Ryzhuk OS, never a provider key). Every paid call is checked against the
/// owner's spend limits BEFORE it (<see cref="Evaluate"/>) or is owner-approved, carries the amount that was evaluated as its
/// <c>budget_eur</c> cap, and is booked in the budget AFTER it: the booking happens as soon as a response was received, before anything
/// else looks at the answer, so no later failure can skip it. Local models are not routed here and stay ungated. Audit lines carry
/// the model, amounts and ids, never a question or an answer.
/// </summary>
public sealed class StrongModelGateway
{
    public const string ApprovalActionKind = "chat.strong_answer";

    private const decimal MicroPerUnit = 1_000_000m;

    private readonly IChatClient _client;
    private readonly BudgetService _budget;
    private readonly ApprovalsService _approvals;
    private readonly AuditLedger _audit;
    private readonly AgentPriceList _prices;
    private readonly SemaphoreSlim _spendGate = new(1, 1);

    public StrongModelGateway(IChatClient client, BudgetService budget, ApprovalsService approvals, AuditLedger audit, ChatSettings settings, AgentPriceList? prices = null)
    {
        _client = client;
        _budget = budget;
        _approvals = approvals;
        _audit = audit;
        Settings = settings.Routing;
        _prices = prices ?? AgentPriceList.Default;
    }

    public ModelRoutingSettings Settings { get; }

    /// <summary>
    /// Checks the estimated cost of one strong answer against the owner's mode and limits (audited as <c>budget.spend_check</c>). Null
    /// when the check itself failed: the caller must then NOT spend (fail closed). <paramref name="estimateTokens"/> is the prompt size the
    /// owner's token caps are checked with (see <see cref="UsageGuard.EstimateTokens"/>).
    /// </summary>
    public SpendEvaluation? Evaluate(ActionOrigin origin, string correlationId, long estimateTokens = 0)
    {
        try
        {
            return _budget.EvaluateSpend(Settings.EstimatedCostPerCallEur, Settings.BudgetProject, now: null, origin, correlationId, estimateTokens, Settings.StrongModel?.Trim());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: AssistantService.ActorLabelFor(origin), action: "chat.strong_call", outcome: "error", detail: $"correlation={correlationId} stage=spend_check cause={ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// Calls the strong model with <paramref name="approvedEur"/> as the cap Ryzhuk OS may charge. Returns the reply, or null when the
    /// call failed (unreachable, over the cap (402), kill switch (423), any other error); the caller then answers locally. A received
    /// response is booked in the budget even if its text is empty. A failure after the request may have been sent is audited as
    /// <c>budget.model_spend_unknown</c>: nothing can be booked, but the owner can see a charge may exist.
    /// </summary>
    public async Task<ChatModelReply?> CompleteAsync(IReadOnlyList<ChatMessage> messages, decimal approvedEur, string correlationId, CancellationToken ct)
    {
        var model = Settings.StrongModel!.Trim();
        using var span = AssistantTelemetry.Start(SpanKinds.ModelCall);
        AssistantTelemetry.Set(span, SpanAttributes.GenAiSystem, "ryzhuk-os");
        AssistantTelemetry.Set(span, SpanAttributes.RequestModel, model);
        ChatResponse response;
        try
        {
            var options = new ChatOptions
            {
                ModelId = model,
                Temperature = 0.4f,
                AdditionalProperties = new AdditionalPropertiesDictionary { ["role"] = Settings.StrongRole, ["budget_eur"] = approvedEur },
            };
            response = await _client.GetResponseAsync(messages, options, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is RyzhukOsChatBudgetExceededException or RyzhukOsChatKillSwitchException)
        {
            // Ryzhuk OS refused before calling the provider: nothing was charged.
            AssistantTelemetry.Set(span, SpanAttributes.Outcome, "refused");
            _audit.Write(actor: "assistant", action: "chat.strong_call", outcome: "refused", detail: $"correlation={correlationId} model={model} cause={ex.GetType().Name}");
            return null;
        }
        catch (Exception ex)
        {
            // Network error, timeout, server error: the request may have reached the provider, so a charge cannot be excluded.
            AssistantTelemetry.Set(span, SpanAttributes.Outcome, ex is OperationCanceledException ? "cancelled" : "error");
            _audit.Write(actor: "assistant", action: "budget.model_spend_unknown", outcome: "error", detail: $"correlation={correlationId} model={model} cause={ex.GetType().Name}");
            if (ex is OperationCanceledException && ct.IsCancellationRequested)
            {
                throw;
            }

            return null;
        }

        var cost = RecordSpend(model, response, approvedEur, correlationId);
        AssistantTelemetry.Set(span, SpanAttributes.InputTokens, response.Usage?.InputTokenCount ?? 0L);
        AssistantTelemetry.Set(span, SpanAttributes.OutputTokens, response.Usage?.OutputTokenCount ?? 0L);
        AssistantTelemetry.Set(span, SpanAttributes.CostEur, cost);
        AssistantTelemetry.Set(span, SpanAttributes.Outcome, "ok");
        return new ChatModelReply(response.Text ?? "", model, cost);
    }

    /// <summary>Queues the owner's approval of one strong answer. The reason is Italian and carries amounts only, never the question.</summary>
    public ApprovalItemDto RequestApproval(string conversationId, string question, decimal estimateEur, string reason, ActionOrigin origin) =>
        _approvals.Enqueue(
            ApprovalKind.Cost,
            "chat_answer:" + conversationId,
            resourceHash: "",
            AssistantService.ActorLabelFor(origin),
            reason,
            ApprovalActionKind,
            JsonSerializer.Serialize(new StrongAnswerRequest(conversationId, question, estimateEur), RyzhukJson.Options),
            snapshotRequired: false);

    /// <summary>
    /// Registers what runs when the owner approves a request: the handler gets the approval id and the stored request. The approval is
    /// claimed (Pending -> Approved) BEFORE the handler runs and the handler's token is not the HTTP request's, so a paid call runs at
    /// most once per approval: a disconnecting client, a failure after the call or a restart cannot make the owner pay twice.
    /// </summary>
    public void RegisterApprovalHandler(Func<string, StrongAnswerRequest, CancellationToken, Task<object?>> handler) =>
        _approvals.RegisterIdentifiedHandler(
            ApprovalActionKind,
            (approvalId, payloadJson, ct) =>
            {
                var request = JsonSerializer.Deserialize<StrongAnswerRequest>(payloadJson, RyzhukJson.Options);
                return request is null || string.IsNullOrWhiteSpace(request.Question) || request.EstimateEur <= 0
                    ? throw new InvalidOperationException("richiesta di risposta con il modello forte non valida")
                    : handler(approvalId, request, ct);
            },
            claimBeforeExecute: true);

    /// <summary>
    /// Serializes "check the spend, call the model, book the spend": while one strong answer is in flight no other one is evaluated, so
    /// the next evaluation always sees the previous booking and N concurrent questions cannot all pass the same limit. Held by the
    /// caller across <see cref="Evaluate"/>, <see cref="CompleteAsync"/> and the booking (<see cref="CompleteAsync"/> books before it
    /// returns); not reentrant.
    /// </summary>
    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        await _spendGate.WaitAsync(ct).ConfigureAwait(false);
        return new GateRelease(_spendGate);
    }

    private sealed class GateRelease(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// Books the spend of a received response and returns the amount; a failure to book is audited as unknown and never hides the
    /// answer the owner paid for.
    /// </summary>
    private decimal RecordSpend(string model, ChatResponse response, decimal estimateEur, string correlationId)
    {
        var cost = estimateEur;
        try
        {
            cost = CostEur(model, response, estimateEur);
            _budget.RecordModelSpend(model, cost, Settings.BudgetProject, Settings.BudgetCategory, correlationId, inputTokens: response.Usage?.InputTokenCount ?? 0L, outputTokens: response.Usage?.OutputTokenCount ?? 0L);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: "assistant", action: "budget.model_spend_unknown", outcome: "error", detail: $"correlation={correlationId} model={model} cause={ex.GetType().Name} stage=record");
        }

        return cost;
    }

    /// <summary>The cost reported by Ryzhuk OS, else the price list for the reported usage, else the evaluated estimate. Never zero or negative.</summary>
    private decimal CostEur(string model, ChatResponse response, decimal estimateEur)
    {
        if (response.AdditionalProperties?.TryGetValue("cost_eur", out var reported) == true && ToDecimal(reported) is { } cost and > 0)
        {
            return cost;
        }

        if (response.Usage is { } usage && (usage.InputTokenCount is not null || usage.OutputTokenCount is not null))
        {
            var micro = _prices.EstimateCostMicroUsd(response.ModelId ?? model, new TokenUsage(usage.InputTokenCount, usage.OutputTokenCount, null, null, null, null))
                ?? _prices.EstimateCostMicroUsd(model, new TokenUsage(usage.InputTokenCount, usage.OutputTokenCount, null, null, null, null));
            if (micro is > 0)
            {
                return micro.Value / MicroPerUnit * Settings.UsdToEurRate;
            }
        }

        return estimateEur;
    }

    private static decimal? ToDecimal(object? value)
    {
        try
        {
            return value switch
            {
                decimal d => d,
                double d when double.IsFinite(d) => (decimal)d,
                float f when float.IsFinite(f) => (decimal)f,
                int i => i,
                long l => l,
                JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetDecimal(out var d) => d,
                string s when decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
                _ => null,
            };
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}

/// <summary>What an approval of <c>chat.strong_answer</c> stores: the conversation, the question to answer and the amount the owner approves.</summary>
public sealed record StrongAnswerRequest(string ConversationId, string Question, decimal EstimateEur);
