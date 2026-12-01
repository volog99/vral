namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>
/// On-demand status aggregator for the local UI/API. Probes are not run at startup;
/// asking for status is the explicit trigger. Provider failures are reduced to safe
/// status codes so one broken CLI cannot prevent reporting the other provider.
/// </summary>
public sealed class CodingAgentStatusService(IEnumerable<ICodingAgentProviderAdapter> adapters, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private volatile CodingAgentProbeResult? _lastProbe;

    private readonly ICodingAgentProviderAdapter[] _adapters = adapters
        .OrderBy(adapter => adapter.Provider)
        .ToArray();

    public async Task<IReadOnlyList<CodingAgentProviderStatus>> GetStatusesAsync(
        CancellationToken cancellationToken = default)
    {
        var results = new List<CodingAgentProviderStatus>(_adapters.Length);

        foreach (var adapter in _adapters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                results.Add(await adapter.GetStatusAsync(cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Never expose raw exception text: process/CLI errors can contain
                // user-specific paths or credential-related details.
                results.Add(CodingAgentProviderStatus.Error(adapter.Provider));
            }
        }

        _lastProbe = new CodingAgentProbeResult(_clock.GetUtcNow(), results);
        return results;
    }

    /// <summary>The statuses returned by the latest completed probe of this process, or null before the first one. Never probes.</summary>
    public CodingAgentProbeResult? LastProbe => _lastProbe;
}

/// <summary>Statuses of one completed probe round and when it finished.</summary>
public sealed record CodingAgentProbeResult(DateTimeOffset CheckedAt, IReadOnlyList<CodingAgentProviderStatus> Statuses);
