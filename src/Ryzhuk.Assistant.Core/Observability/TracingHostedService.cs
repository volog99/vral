using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Observability;

/// <summary>OBS1a: attaches the <see cref="SpanRecorder"/> at host start (when tracing is on) and detaches it at stop.</summary>
public sealed class TracingHostedService(TracingOptions options, SpanStore store) : IHostedService
{
    private SpanRecorder? _recorder;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _recorder = SpanRecorder.StartIfEnabled(options, store);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _recorder?.Dispose();
        _recorder = null;
        return Task.CompletedTask;
    }
}
