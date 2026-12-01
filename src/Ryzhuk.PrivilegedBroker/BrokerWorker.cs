using Microsoft.Extensions.Hosting;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>
/// The Broker service body: starts the pipe server and keeps it until the service stops. When the pipe cannot be created
/// as the first instance of its name (a squatter got there first) or the owner is not one user, the worker audits
/// <c>broker.service.faulted</c>, stops the host and faults, so the service ends in error instead of running without
/// listening. Accepting connections and routing them to <see cref="KeyHandover"/> and <see cref="BrokerDispatcher"/>
/// waits for the client wire protocol (B5).
/// </summary>
public sealed class BrokerWorker : BackgroundService
{
    private readonly PipeServer _server;
    private readonly IAuditSink _audit;
    private readonly IHostApplicationLifetime _lifetime;

    public BrokerWorker(PipeServer server, IAuditSink audit, IHostApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(lifetime);
        _server = server;
        _audit = audit;
        _lifetime = lifetime;
    }

    /// <summary>True once the pipe failed to start; the host maps it to a non-zero exit code.</summary>
    public bool Faulted { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _server.Start();
        }
        catch (Exception)
        {
            // PipeServer already audited the precise code; this records that the service itself went down.
            Faulted = true;
            _audit.Write("broker.service.faulted", "failed", "");
            _lifetime.StopApplication();
            throw;
        }

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal service stop.
        }
        finally
        {
            _server.Dispose();
        }
    }
}
