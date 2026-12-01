using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Backup;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Recovery;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Health;

public static class HealthServiceCollectionExtensions
{
    /// <summary>
    /// Registers the doctor for the running host (<c>GET /health</c>): it reads the live emergency-stop state and event-log
    /// counters, and the port is by definition the one this host listens on. Call after <c>AddRyzhukAssistantCore</c>.
    /// </summary>
    public static IServiceCollection AddRyzhukAssistantHealth(this IServiceCollection services, int port)
    {
        services.TryAddSingleton<IHealthDoctor>(sp =>
        {
            var paths = sp.GetRequiredService<AssistantDataPaths>();
            var assistant = sp.GetRequiredService<AssistantService>();
            var eventLog = sp.GetRequiredService<EventLogStore>();
            var recovery = sp.GetRequiredService<RecoveryController>();
            var audit = sp.GetRequiredService<AuditLedger>();
            return new HealthDoctor(new HealthDoctorOptions
            {
                DataRoot = paths.RootDirectory,
                OwnerTokenPath = paths.OwnerTokenPath,
                EventsDirectory = paths.EventsDirectory,
                DatabasePath = paths.DatabasePath,
                Port = port,
                Mode = HealthRunMode.Service,
                Clock = sp.GetRequiredService<TimeProvider>(),
                Inventory = sp.GetRequiredService<IEnvironmentInventorySource>(),
                EmergencyStopProbe = () => assistant.GetConfig().AutonomyMode == AutonomyMode.EmergencyStop,
                EventLogLiveProbe = () => (eventLog.IsDegraded, eventLog.DroppedCount),
                RecoveryProbe = () => recovery.ActiveReasonLabels,
                RecoveryCopyFailedProbe = () => recovery.InvalidConfigCopyFailed,
                BackgroundErrorsProbe = () => (BackgroundErrors.AuditGaps.Snapshot(), BackgroundErrors.SendLoops.Snapshot()),
                LastBackupProbe = () => BackupRecordStore.ReadLastCompletedUtc(paths.RootDirectory),
                // ReadVerified reads with a shared handle: Verify (File.ReadLines, FileShare.Read) fails while the writer holds the file and can block its next append.
                AuditVerifyProbe = () => audit.ReadVerified().Result,
                AuditAnchorLaggingProbe = () => audit.AnchorLagging,
                SqliteDatabasePaths = HealthDataProbes.AssistantDatabasePaths(paths.RootDirectory),
                WaitingApprovalsProbe = () => HealthDataProbes.ReadWaitingItems(paths.DatabasePath),
            });
        });
        services.TryAddSingleton(sp => new HealthReportCache(sp.GetRequiredService<IHealthDoctor>(), sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}
