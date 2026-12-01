using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.ModelProposals;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>
/// Counts the proposals of <see cref="ModelProposalService"/> that could be applied now. A pure read; when Ryzhuk OS or the
/// hardware profile cannot answer the summary must not fail, so the count is then unknown (<c>null</c>, never a misleading 0) and
/// only the exception type is logged (cancellation still propagates).
/// </summary>
internal sealed class ModelProposalCountSource(Func<CancellationToken, Task<int>> count, ILogger<ModelProposalCountSource> logger) : IPendingModelProposalSource
{
    public async Task<int?> CountApplicableAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await count(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the exception type: its message may carry a remote payload.
            logger.LogWarning("Model proposal count unavailable for the morning summary ({ExceptionType})", ex.GetType().Name);
            return null;
        }
    }
}
