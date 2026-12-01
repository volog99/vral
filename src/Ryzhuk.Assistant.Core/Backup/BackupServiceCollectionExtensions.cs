using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Ryzhuk.Assistant.Core.Backup;

public static class BackupServiceCollectionExtensions
{
    /// <summary>Registers <see cref="BackupService"/> (TASK-032a). It only acts when the owner runs the <c>backup</c> command; nothing is scheduled.</summary>
    public static IServiceCollection AddRyzhukAssistantBackup(this IServiceCollection services)
    {
        services.TryAddSingleton(sp => new BackupService(new BackupOptions { Clock = sp.GetRequiredService<TimeProvider>() }));
        return services;
    }
}
