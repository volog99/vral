using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Capabilities;

public sealed class CapabilityScopeTests
{
    [Fact]
    public void DefaultScope_AllowsOnlyAssistantDataRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-scope-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AssistantDataPaths(root);
            var scope = new CapabilityScope(paths);
            var file = Path.Combine(root, "safe.txt");

            Assert.Equal(Path.GetFullPath(file), scope.RequirePath(file));
            Assert.Throws<UnauthorizedAccessException>(() =>
                scope.RequirePath(Path.Combine(root, "..", "outside.txt")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void ProcessAllowlist_RejectsRelativeExecutable()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-process-" + Guid.NewGuid().ToString("N"));
        try
        {
            var scope = new CapabilityScope(new AssistantDataPaths(root));
            Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess("notepad.exe"));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void EmergencyStop_BlocksUntilReset()
    {
        var stop = new CapabilityEmergencyStop();
        Assert.False(stop.IsActive);
        stop.Engage();
        Assert.True(stop.IsActive);
        Assert.Throws<CapabilityEmergencyStopException>(stop.ThrowIfActive);
        stop.Reset();
        Assert.False(stop.IsActive);
    }
}
