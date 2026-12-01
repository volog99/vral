using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public static class InfrastructurePreflightCli
{
    public static async Task<int> RunAsync(AssistantDataPaths paths, CancellationToken cancellationToken = default)
    {
        using var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddRyzhukAssistantCore(paths.RootDirectory)
            .BuildServiceProvider();

        var preflight = services.GetRequiredService<InfrastructurePreflight>();
        var result = await preflight.RunAsync("owner", cancellationToken);

        Console.WriteLine(result.Summary);
        foreach (var item in result.Items)
        {
            Console.WriteLine($"{(item.Success && item.Verified ? "OK" : "FAIL")}  {item.TargetId,-28} {item.Operation}");
            Console.WriteLine($"      {item.Summary}");
        }

        return result.Success ? 0 : 2;
    }
}
