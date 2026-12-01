using Ryzhuk.Assistant.Core.Safety;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class LocalPathGuardTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-pathguard-" + Guid.NewGuid().ToString("n"));

    public LocalPathGuardTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [SkippableTheory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"\\.\C:\x")]
    [InlineData(@"/\server\share")]
    [InlineData("//server/share")]
    public void LocalPathGuard_RejectsUncAndDeviceForms(string candidate)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "UNC and device forms only exist on Windows (elsewhere they are ordinary file names)");

        Assert.Null(LocalPathGuard.TryGetLocalFullPath(candidate));
    }

    [SkippableTheory]
    [InlineData(@"C:\repo", @"C:\repo2", null)]
    [InlineData(@"C:\repo", @"C:\repo", null)]
    [InlineData(@"C:\repo\", @"C:\repo\a\b.txt", "a/b.txt")]
    [InlineData(@"C:\Repo", @"c:\REPO\a\b.txt", "a/b.txt")]
    [InlineData(@"C:\repo", @"C:\repo\..foo", "..foo")]
    [InlineData(@"C:\repo", @"C:\repo\..\x", null)]
    [InlineData(@"C:\repo", @"D:\repo\a.txt", null)]
    public void LocalPathGuard_RelativeUnderRoot_DrivePaths(string root, string fullPath, string? expected)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "drive-letter paths only exist on Windows");

        Assert.Equal(expected, LocalPathGuard.RelativeUnderRoot(root, fullPath));
    }

    [Fact]
    public void LocalPathGuard_RelativeUnderRoot_HandlesSiblingPrefixEqualRootAndDotDotNamedChild()
    {
        var root = Path.Combine(_base, "repo");

        Assert.Null(LocalPathGuard.RelativeUnderRoot(root, root + "2"));
        Assert.Null(LocalPathGuard.RelativeUnderRoot(root, root));
        Assert.Null(LocalPathGuard.RelativeUnderRoot(root, Path.Combine(root, "..", "x")));
        Assert.Equal("a/b.txt", LocalPathGuard.RelativeUnderRoot(root + Path.DirectorySeparatorChar, Path.Combine(root, "a", "b.txt")));
        Assert.Equal("..foo", LocalPathGuard.RelativeUnderRoot(root, Path.Combine(root, "..foo")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void LocalPathGuard_RejectsNullOrBlank(string? candidate)
    {
        Assert.Null(LocalPathGuard.TryGetLocalFullPath(candidate));
    }

    [Fact]
    public void LocalPathGuard_AcceptsLocalAbsolutePathAndRejectsNul()
    {
        Assert.Equal(Path.GetFullPath(_base), LocalPathGuard.TryGetLocalFullPath(_base));
        Assert.Null(LocalPathGuard.TryGetLocalFullPath(_base + "\0x"));
    }

    [Fact]
    public void LocalPathGuard_IsReparsePoint_FailsClosedForMissingPath()
    {
        Assert.True(LocalPathGuard.IsReparsePoint(Path.Combine(_base, "does-not-exist")));
    }

    [Fact]
    public void LocalPathGuard_HasLinkedAncestor_TrueWhenPathIsOutsideBase()
    {
        var other = Path.Combine(Path.GetTempPath(), "rz-pathguard-other", "f.txt");
        Assert.True(LocalPathGuard.HasLinkedAncestor(_base, other));
    }

    [Fact]
    public void LocalPathGuard_HasLinkedAncestor_FalseForPlainDirectories()
    {
        var dir = Path.Combine(_base, "a", "b");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "f.txt");
        File.WriteAllText(file, "x");

        Assert.False(LocalPathGuard.HasLinkedAncestor(_base, file));
    }

    [SkippableFact]
    public void LocalPathGuard_DetectsJunctionAncestor()
    {
        var outside = Path.Combine(_base, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "f.txt"), "x");
        var root = Path.Combine(_base, "root");
        var link = Path.Combine(root, "linked");
        Skip.IfNot(TryCreateDirectoryLink(link, outside), "directory links cannot be created in this environment");
        try
        {
            Assert.True(LocalPathGuard.IsReparsePoint(link));
            Assert.True(LocalPathGuard.HasLinkedAncestor(root, Path.Combine(link, "f.txt")));
        }
        finally
        {
            try { Directory.Delete(link, recursive: false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
                {
                    psi.ArgumentList.Add(argument);
                }

                using var process = System.Diagnostics.Process.Start(psi);
                if (process is null)
                {
                    return false;
                }

                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 && Directory.Exists(link);
            }

            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
