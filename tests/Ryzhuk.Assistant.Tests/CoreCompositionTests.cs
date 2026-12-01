using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class CoreCompositionTests
{
    [Fact]
    public void Core_registration_resolves_inventory_and_infrastructure_without_external_calls()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-composition-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Resolving the coding-task runner builds IsolatedCloneManager, which needs an IExecutionSandbox; the real
            // registration probes the Docker daemon ('docker info'). The last registration wins: a denied sandbox keeps this
            // test free of any external process or daemon.
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root)
                .AddSingleton<IExecutionSandbox>(new DeniedSandbox("composition test: no sandbox probe"))
                .BuildServiceProvider(new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true
                });

            Assert.NotNull(provider.GetRequiredService<EnvironmentInventoryService>());

            // TASK-003c: the coding-task chain (service -> approvals, runner -> adapter seam, worker) is composed.
            Assert.IsType<CodingTaskRunner>(provider.GetRequiredService<ICodingTaskRunner>());
            Assert.NotNull(provider.GetRequiredService<CodingTaskService>());
            Assert.Contains(provider.GetServices<IHostedService>(), service => service is CodingTaskWorker);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Audit_ledger_resolved_from_the_container_stamps_At_from_the_registered_TimeProvider()
    {
        var instant = new DateTimeOffset(2031, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var root = Path.Combine(Path.GetTempPath(), "rz-composition-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root)
                .AddSingleton<IExecutionSandbox>(new DeniedSandbox("composition test: no sandbox probe"))
                .AddSingleton<TimeProvider>(new Chat.FixedTimeProvider(instant))
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            var record = provider.GetRequiredService<AuditLedger>().Write("owner", "composition.test", "allow");

            Assert.Equal(instant.ToString("O"), record.At);
        }
        finally
        {
            if (Directory.Exists(root)) TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public void Audit_ledger_resolved_from_the_container_without_override_uses_the_system_clock()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-composition-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root)
                .AddSingleton<IExecutionSandbox>(new DeniedSandbox("composition test: no sandbox probe"))
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            var record = provider.GetRequiredService<AuditLedger>().Write("owner", "composition.test", "allow");

            var at = DateTimeOffset.Parse(record.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
            Assert.True((DateTimeOffset.UtcNow - at).Duration() < TimeSpan.FromSeconds(30), "At was " + record.At);
        }
        finally
        {
            if (Directory.Exists(root)) TestDirectories.DeleteRecursive(root);
        }
    }
}
