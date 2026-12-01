using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ryzhuk.PrivilegedBroker;

// The LocalSystem Broker (plan 2026-10-27 Task B2). Windows only: elsewhere it refuses to start.
if (!OperatingSystem.IsWindows())
{
    await Console.Error.WriteLineAsync("Ryzhuk.PrivilegedBroker runs only as a Windows service.").ConfigureAwait(false);
    return 2;
}

var host = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options => options.ServiceName = BrokerService.ServiceName)
    .ConfigureServices((context, services) =>
    {
        services.Configure<HostOptions>(options => options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.StopHost);
        services.AddSingleton<IAuditSink, LoggerAuditSink>();
        // A missing owner SID is refused by PipeServer as bad_owner: the service faults instead of opening a wider pipe.
        services.AddSingleton(provider => new PipeServer(
            BrokerService.PipeName,
            context.Configuration["Broker:OwnerSid"] ?? "",
            OperatingSystem.IsWindows() ? new WindowsPipeListenerFactory() : throw new PlatformNotSupportedException(),
            provider.GetRequiredService<IAuditSink>()));
        services.AddSingleton<BrokerWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<BrokerWorker>());
    })
    .Build();

// Resolved before RunAsync, which disposes the host. The worker marks itself faulted before it stops the host, so the
// exit code is already non-zero while the service lifetime reports the stop (UNVERIFIED on Windows: B7 install test).
var worker = host.Services.GetRequiredService<BrokerWorker>();
host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
{
    if (worker.Faulted)
    {
        Environment.ExitCode = 1;
    }
});
await host.RunAsync().ConfigureAwait(false);
return worker.Faulted ? 1 : 0;

namespace Ryzhuk.PrivilegedBroker
{
    public static class BrokerService
    {
        public const string ServiceName = "RyzhukPrivilegedBroker";
        public const string PipeName = "ryzhuk-privileged-broker";
    }

    /// <summary>
    /// Until the Broker's own ledger (B2b), audit records go to the host log (the Windows event log under the service).
    /// Action and outcome only: callers never pass secrets in <paramref name="detail"/>.
    /// </summary>
    internal sealed partial class LoggerAuditSink(ILogger<LoggerAuditSink> logger) : IAuditSink
    {
        public void Write(string action, string outcome, string detail) => Log(logger, action, outcome, detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "audit {Action} {Outcome} {Detail}")]
        private static partial void Log(ILogger logger, string action, string outcome, string detail);
    }
}
