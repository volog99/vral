using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Capabilities;

public sealed class WindowsCapabilityTests
{
    [Fact]
    public void Factory_registers_expected_local_capabilities()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-capabilities-" + Guid.NewGuid().ToString("N"));
        var ids = WindowsCapabilityFactory.CreateDefaults(new CapabilityScope(new AssistantDataPaths(root)))
            .Select(x => x.Descriptor.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(CapabilityIds.ReadSystemStatus, ids);
        Assert.Contains(CapabilityIds.FilesRead, ids);
        Assert.Contains(CapabilityIds.FilesWrite, ids);
        Assert.Contains(CapabilityIds.ProcessStart, ids);
        Assert.Contains(CapabilityIds.ProcessStop, ids);
        Assert.Contains(CapabilityIds.TerminalExecute, ids);
        Assert.Contains(CapabilityIds.GitOperate, ids);
    }

    [Fact]
    public async Task System_status_returns_basic_runtime_information()
    {
        var capability = new WindowsSystemStatusCapability();

        var result = await capability.ExecuteAsync(
            new CapabilityRequest(
                CapabilityIds.ReadSystemStatus,
                "test",
                "diagnostic"));

        Assert.NotNull(result);
        Assert.Contains("isWindows", result!.ToString()!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task File_write_and_read_round_trip()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-assistant-capability-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "sample.txt");

        try
        {
            var scope = new CapabilityScope(new AssistantDataPaths(root));
            var write = new WindowsFileWriteCapability(scope);
            await write.ExecuteAsync(new CapabilityRequest(
                CapabilityIds.FilesWrite,
                "test",
                "write test",
                new Dictionary<string, string>
                {
                    ["path"] = path,
                    ["content"] = "hello assistant"
                }));

            var read = new WindowsFileReadCapability(scope);
            var result = await read.ExecuteAsync(new CapabilityRequest(
                CapabilityIds.FilesRead,
                "test",
                "read test",
                new Dictionary<string, string> { ["path"] = path }));

            Assert.Contains("hello assistant", result!.ToString()!);
        }
        finally
        {
            if (Directory.Exists(root))
                TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public async Task Default_policy_blocks_terminal_without_approval()
    {
        var registry = new CapabilityRegistry();
        registry.Register(new WindowsPowerShellCapability());
        var root = Path.Combine(Path.GetTempPath(), "rz-policy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AssistantDataPaths(root);
            var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), new AuditLedger(paths), new CapabilityEmergencyStop());

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                gateway.ExecuteAsync(new CapabilityRequest(
                    CapabilityIds.TerminalExecute,
                    "test",
                    "policy test",
                    new Dictionary<string, string> { ["command"] = "Get-Date" })));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
