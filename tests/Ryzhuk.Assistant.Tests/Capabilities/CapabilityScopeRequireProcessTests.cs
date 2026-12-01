using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Capabilities;

/// <summary>SEC-AUDIT-1016 F8: <c>RequireProcess</c> compared a bare file name with allowlisted full paths and so never matched.</summary>
public sealed class CapabilityScopeRequireProcessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-proc-" + Guid.NewGuid().ToString("N"));
    private readonly string _dirA;
    private readonly string _dirB;

    public CapabilityScopeRequireProcessTests()
    {
        _dirA = Path.Combine(_root, "a");
        _dirB = Path.Combine(_root, "b");
        Directory.CreateDirectory(_dirA);
        Directory.CreateDirectory(_dirB);
        File.WriteAllText(Path.Combine(_dirA, "tool.exe"), "x");
        File.WriteAllText(Path.Combine(_dirB, "tool.exe"), "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private CapabilityScope Scope(params string[] allowed) =>
        new(new AssistantDataPaths(Path.Combine(_root, "data")), allowedPathsConfig: null, allowedProcessesConfig: string.Join(';', allowed));

    [Fact]
    public void SameFullPathIsAccepted_AndReturnedAsFullPath()
    {
        var tool = Path.Combine(_dirA, "tool.exe");

        Assert.Equal(Path.GetFullPath(tool), Scope(tool).RequireProcess(tool));
    }

    [Fact]
    public void FullPathWithDotDotSegmentsIsAccepted()
    {
        var tool = Path.Combine(_dirA, "tool.exe");
        var spelled = Path.Combine(_dirB, "..", "a", "tool.exe");

        Assert.Equal(Path.GetFullPath(tool), Scope(tool).RequireProcess(spelled));
    }

    [Fact]
    public void CaseVariantIsAcceptedOnWindowsOnly()
    {
        var tool = Path.Combine(_dirA, "tool.exe");
        var upper = Path.Combine(_dirA, "TOOL.EXE");

        if (OperatingSystem.IsWindows())
            Assert.Equal(Path.GetFullPath(tool), Scope(tool).RequireProcess(upper), ignoreCase: true);
        else
            Assert.Throws<UnauthorizedAccessException>(() => Scope(tool).RequireProcess(upper));
    }

    [Fact]
    public void SameFileNameInAnotherDirectoryIsRefused()
    {
        var scope = Scope(Path.Combine(_dirA, "tool.exe"));

        var ex = Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess(Path.Combine(_dirB, "tool.exe")));
        Assert.DoesNotContain("tool.exe'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BareFileNameIsRefusedEvenWhenAnAllowlistedPathHasThatName()
    {
        // Documented rule: a full path is required; a bare name would be resolved through PATH/cwd to an unlisted binary.
        var scope = Scope(Path.Combine(_dirA, "tool.exe"));

        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess("tool.exe"));
        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess(Path.Combine("a", "tool.exe")));
    }

    [Fact]
    public void FileNameOnlyAllowlistEntryIsIgnored()
    {
        var scope = Scope("tool.exe");

        Assert.Empty(scope.AllowedProcesses);
        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess("tool.exe"));
        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess(Path.Combine(_dirA, "tool.exe")));
    }

    [Fact]
    public void AllowlistEntryThatDoesNotExistIsIgnored()
    {
        var ghost = Path.Combine(_dirA, "ghost.exe");

        Assert.Throws<UnauthorizedAccessException>(() => Scope(ghost).RequireProcess(ghost));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NullOrEmptyFailsClosed(string? value)
    {
        var scope = Scope(Path.Combine(_dirA, "tool.exe"));

        Assert.Throws<ArgumentException>(() => scope.RequireProcess(value!));
    }

    [Theory]
    [InlineData("\0")]
    [InlineData("tool.exe\0.txt")]
    public void NulInNameFailsClosed(string suffix)
    {
        var scope = Scope(Path.Combine(_dirA, "tool.exe"));

        Assert.ThrowsAny<Exception>(() => scope.RequireProcess(Path.Combine(_dirA, "tool.exe") + suffix));
    }

    [Fact]
    public void VeryLongPathFailsClosed()
    {
        var scope = Scope(Path.Combine(_dirA, "tool.exe"));

        Assert.ThrowsAny<Exception>(() => scope.RequireProcess(Path.Combine(_dirA, new string('x', 70_000))));
    }

    [Fact]
    public void DefaultScopeFromProductionCtorRefusesEverythingWithoutConfiguredAllowlist()
    {
        var scope = new CapabilityScope(new AssistantDataPaths(Path.Combine(_root, "data")));

        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireProcess(Path.Combine(_dirA, "tool.exe")));
    }
}
