using System.Text.Json;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>
/// BROKERSVC1A (spec 2026-10-27 §4 "Vincolo all'istanza" point 4): the Core process disables .NET startup hooks in its
/// generated runtimeconfig, so DOTNET_STARTUP_HOOKS cannot inject code into it even if the Broker check is bypassed.
/// </summary>
public sealed class StartupHookSupportTests
{
    [Fact]
    public void CoreHostRuntimeConfig_DisablesStartupHooks()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Ryzhuk.Assistant.Host.runtimeconfig.json");
        Assert.True(File.Exists(path), "runtimeconfig not found next to the tests: " + path);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var found = doc.RootElement.GetProperty("runtimeOptions").TryGetProperty("configProperties", out var properties)
            && properties.TryGetProperty("System.StartupHookProvider.IsSupported", out var value)
            && value.ValueKind == JsonValueKind.False;

        Assert.True(found, "System.StartupHookProvider.IsSupported is not false in " + path);
    }
}
