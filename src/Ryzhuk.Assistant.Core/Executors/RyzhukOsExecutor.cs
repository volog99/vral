using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The paid model behind Ryzhuk OS as an executor: it wraps <see cref="StrongModelGateway"/>, the only path to that model, so the call
/// carries the approved amount as its <c>budget_eur</c> cap and the gateway books the cost itself (<see cref="ExecutorOutput.SpendBooked"/>).
/// </summary>
public sealed class RyzhukOsExecutor(StrongModelGateway gateway) : IExecutor
{
    public const string ExecutorId = "ryzhuk-os";

    public string Id => ExecutorId;

    public string DisplayName => "Ryzhuk OS (modello forte)";

    public ExecutorKind Kind => ExecutorKind.Gateway;

    public ExecutorCapabilities Capabilities => ExecutorCapabilities.Research | ExecutorCapabilities.Writing | ExecutorCapabilities.Planning | ExecutorCapabilities.Review;

    public ExecutorCostModel CostModel => ExecutorCostModel.PerUse;

    public string PolicyCapability => "model_route";

    public RiskClass Risk => RiskClass.G1SafeOptimization;

    public bool ApprovesItself => false;

    public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) =>
        Task.FromResult(gateway.Settings.IsEnabled ? ExecutorAvailability.Yes : ExecutorAvailability.No("modello forte non configurato"));

    public decimal EstimateCostEur(TaskPackage package) => gateway.Settings.EstimatedCostPerCallEur;

    public string? RejectPackage(TaskPackage package) => null;

    public async Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
    {
        if (!gateway.Settings.IsEnabled)
        {
            return ExecutorOutput.Fail("not_configured");
        }

        // The gateway audits a failure itself (refused, or a charge that cannot be excluded) and answers null: nothing to book here.
        var reply = await gateway.CompleteAsync([new ChatMessage(ChatRole.User, package.RenderPrompt())], context.ApprovedEur, context.CorrelationId, ct).ConfigureAwait(false);
        if (reply is null)
        {
            return ExecutorOutput.Fail("model_unavailable", spendBooked: true);
        }

        return string.IsNullOrWhiteSpace(reply.Text)
            ? ExecutorOutput.Fail("empty_reply", reply.CostEur, spendBooked: true)
            : ExecutorOutput.Done(reply.Text, reply.CostEur, spendBooked: true);
    }
}
