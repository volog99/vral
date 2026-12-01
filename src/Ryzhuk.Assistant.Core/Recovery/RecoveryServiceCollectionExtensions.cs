using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Recovery;

public static class RecoveryServiceCollectionExtensions
{
    /// <summary>
    /// Registers the recovery controller (TASK-032b). Resolving it is the start of the run: it reads the previous run marker and
    /// writes its own, so it must be resolved before <c>AssistantService</c>, which depends on it. Options registered earlier win.
    /// </summary>
    public static IServiceCollection AddRyzhukAssistantRecovery(this IServiceCollection services)
    {
        services.TryAddSingleton(_ => RecoveryOptions.FromEnvironment());
        services.TryAddSingleton(sp =>
        {
            var controller = new RecoveryController(
                sp.GetRequiredService<AssistantDataPaths>(),
                sp.GetRequiredService<RecoveryOptions>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<AuditLedger>(),
                sp.GetService<ILogger<RecoveryController>>());
            controller.BeginStartup();
            return controller;
        });
        services.AddHostedService(sp => new RecoveryHostedService(
            sp.GetRequiredService<RecoveryController>(),
            sp.GetRequiredService<SqliteAssistantStore>(),
            sp.GetRequiredService<RecoveryOptions>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ILogger<RecoveryHostedService>>()));
        return services;
    }
}
