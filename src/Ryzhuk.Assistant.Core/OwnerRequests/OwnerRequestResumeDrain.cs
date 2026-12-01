using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.OwnerRequests;

/// <summary>
/// Graceful shutdown for the background mission resumes of resolved owner requests (the read sweep and <c>MarkDone</c> hand them to a tracked task):
/// stopping the host waits for them, so a ticket committed as resolved never leaves its mission paused with no resume and no audit. The wait is bounded
/// by the stop token; when it is cancelled the host stops anyway.
/// </summary>
public sealed class OwnerRequestResumeDrain(OwnerRequestService requests) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await requests.WhenResumesIdleAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The host's shutdown budget ran out: it stops regardless.
        }
    }
}
