using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-003c step 7, spec §4.2 / §8 #10, #22: the configured claude.exe is pinned by path shape and SHA-256.</summary>
public sealed class ClaudeCodeExecutablePinTests : IDisposable
{
    private static readonly byte[] FakeBinary = "not a real claude.exe, test fixture only"u8.ToArray();

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ryzhuk-pin-" + Guid.NewGuid().ToString("N"));

    public ClaudeCodeExecutablePinTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            TestDirectories.DeleteRecursive(_dir);
        }
        catch (IOException)
        {
        }
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private string WriteFake(string name = "claude.exe")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, FakeBinary);
        return path;
    }

    [Fact]
    public void Pin_MatchingSha_Succeeds_AndReturnsHeldHandle()
    {
        var path = WriteFake();

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);
        using (handle)
        {
            Assert.True(result.Ok);
            Assert.Null(result.ErrorCode);
            Assert.Equal(path, result.ExecutablePath);
            Assert.NotNull(handle);
        }
    }

    [Fact]
    public void Pin_UppercaseExpectedSha_Succeeds()
    {
        var path = WriteFake();

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary).ToUpperInvariant()), out var handle);
        using (handle)
        {
            Assert.True(result.Ok);
        }
    }

    [Fact]
    public void FromEnvironment_ReadsBothOwnerVariables_AndUnsetStaysNull()
    {
        var oldPath = Environment.GetEnvironmentVariable(ClaudeCodeExecutableOptions.PathEnvVar);
        var oldSha = Environment.GetEnvironmentVariable(ClaudeCodeExecutableOptions.Sha256EnvVar);
        try
        {
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.PathEnvVar, null);
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.Sha256EnvVar, null);
            var unset = ClaudeCodeExecutableOptions.FromEnvironment();
            Assert.Null(unset.ExecutablePath);
            Assert.Null(unset.ExpectedSha256);

            var path = Path.Combine(_dir, "claude.exe");
            var sha = Sha(FakeBinary);
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.PathEnvVar, path);
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.Sha256EnvVar, sha);
            var configured = ClaudeCodeExecutableOptions.FromEnvironment();
            Assert.Equal(path, configured.ExecutablePath);
            Assert.Equal(sha, configured.ExpectedSha256);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.PathEnvVar, oldPath);
            Environment.SetEnvironmentVariable(ClaudeCodeExecutableOptions.Sha256EnvVar, oldSha);
        }
    }

    [Fact]
    public void Pin_MissingFile_ExecutableNotFound()
    {
        var result = ClaudeCodeExecutablePin.Verify(
            new ClaudeCodeExecutableOptions(Path.Combine(_dir, "missing.exe"), Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.False(result.Ok);
        Assert.Equal("executable_not_found", result.ErrorCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Pin_UnconfiguredPath_ExecutableNotFound(string? path)
    {
        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("executable_not_found", result.ErrorCode);
    }

    [Fact]
    public void Pin_ShaMismatch_CliBinaryUntrusted()
    {
        var path = WriteFake();
        var wrong = Sha("something else"u8.ToArray());

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, wrong), out var handle);

        Assert.Null(handle);
        Assert.False(result.Ok);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
        // The failed verification must not leave the file locked.
        File.WriteAllBytes(path, FakeBinary);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zz00000000000000000000000000000000000000000000000000000000000000")]
    public void Pin_MissingOrMalformedExpectedSha_CliBinaryUntrusted(string? expected)
    {
        var path = WriteFake();

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, expected), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [Theory]
    [InlineData("claude.cmd")]
    [InlineData("claude.bat")]
    [InlineData("claude")]
    [InlineData("claude.ps1")]
    [InlineData("claude.exe.cmd")]
    public void Pin_CmdShimPath_Rejected(string name)
    {
        var path = WriteFake(name);

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [Theory]
    [InlineData("claude.exe")]
    [InlineData(@".\claude.exe")]
    [InlineData("tools/claude.exe")]
    [InlineData("../claude.exe")]
    public void Pin_RelativePath_Rejected(string path)
    {
        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [Theory]
    [InlineData(@"\\server\share\claude.exe")]
    [InlineData(@"\\?\C:\claude.exe")]
    [InlineData(@"\\.\C:\claude.exe")]
    public void Pin_UncAndDevicePaths_Rejected(string path)
    {
        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [SkippableFact]
    public void Pin_AlternateDataStreamSuffix_Rejected()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "alternate data streams only exist on NTFS");
        var path = WriteFake();

        var result = ClaudeCodeExecutablePin.Verify(
            new ClaudeCodeExecutableOptions(path + ":stream.exe", Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [Fact]
    public void Pin_PathWithDotDotSegments_Rejected()
    {
        var path = WriteFake();
        var traversal = Path.Combine(_dir, "sub", "..", "claude.exe");
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(traversal, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
        Assert.True(File.Exists(path));
    }

    [SkippableFact]
    public void Pin_SymlinkedAncestor_Rejected()
    {
        var real = Path.Combine(_dir, "real");
        Directory.CreateDirectory(real);
        File.WriteAllBytes(Path.Combine(real, "claude.exe"), FakeBinary);
        var link = Path.Combine(_dir, "link");
        try
        {
            Directory.CreateSymbolicLink(link, real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Skip.If(true, "Symbolic links are not available in this environment.");
        }

        var result = ClaudeCodeExecutablePin.Verify(
            new ClaudeCodeExecutableOptions(Path.Combine(link, "claude.exe"), Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [SkippableFact]
    public void Pin_SymlinkedFile_Rejected()
    {
        var real = WriteFake("real.exe");
        var link = Path.Combine(_dir, "claude.exe");
        try
        {
            File.CreateSymbolicLink(link, real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Skip.If(true, "Symbolic links are not available in this environment.");
        }

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(link, Sha(FakeBinary)), out var handle);

        Assert.Null(handle);
        Assert.Equal("cli_binary_untrusted", result.ErrorCode);
    }

    [SkippableFact]
    public void Pin_HeldHandle_BlocksConcurrentWrite()
    {
        // FileShare.Read is enforced as a mandatory lock on Windows only; Linux file locks are advisory.
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows-only file-sharing semantics");
        var path = WriteFake();

        var result = ClaudeCodeExecutablePin.Verify(new ClaudeCodeExecutableOptions(path, Sha(FakeBinary)), out var handle);
        using (handle)
        {
            Assert.True(result.Ok);
            Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None).Dispose());
            Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite).Dispose());
        }

        // Released once the caller disposes the handle.
        File.WriteAllBytes(path, FakeBinary);
    }
}
