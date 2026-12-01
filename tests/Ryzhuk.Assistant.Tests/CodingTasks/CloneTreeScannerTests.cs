using System.Diagnostics;
using System.Runtime.InteropServices;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c Task 8 (spec §3.6 step 2, §8 #12): the clone is scanned without following links; reparse points and hard links
/// are <c>path_escape</c>, every spelling of <c>.git</c>, gitfiles and <c>.gitmodules</c> are <c>nested_repository</c>, a
/// huge tree is <c>scan_limit_exceeded</c>. Windows-specific tests skip with a reason elsewhere.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CloneTreeScannerTests : IDisposable
{
    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(30);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rzt-scan-" + Guid.NewGuid().ToString("N"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "rzt-scan-out-" + Guid.NewGuid().ToString("N"));
    private readonly string _clone;

    public CloneTreeScannerTests()
    {
        _clone = Path.Combine(_root, "repo");
        Directory.CreateDirectory(_clone);
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "secret.txt"), "outside");
    }

    public void Dispose()
    {
        // Entries named with a trailing dot/space only exist through the extended-length prefix.
        TryDeleteExtended(_root);
        TestDirectories.DeleteRecursive(_outside);
    }

    private void CleanTreeFiles()
    {
        Directory.CreateDirectory(Path.Combine(_clone, ".git", "objects"));
        File.WriteAllText(Path.Combine(_clone, ".git", "HEAD"), "ref: refs/heads/main\n");
        Directory.CreateDirectory(Path.Combine(_clone, "src", "deep"));
        File.WriteAllText(Path.Combine(_clone, "src", "deep", "a.cs"), "class A {}");
        File.WriteAllText(Path.Combine(_clone, "README.md"), "x");
    }

    [Fact]
    public void CleanTree_Ok()
    {
        CleanTreeFiles();

        var result = CloneTreeScanner.Scan(_clone, 1_000, Plenty);

        Assert.Null(result.ErrorCode);
        Assert.True(result.EntriesScanned >= 5);
    }

    [Fact]
    public void LookAlikeNames_AreNotGitDirectories()
    {
        CleanTreeFiles();
        Directory.CreateDirectory(Path.Combine(_clone, ".github", "workflows"));
        File.WriteAllText(Path.Combine(_clone, ".gitignore"), "bin/");
        File.WriteAllText(Path.Combine(_clone, ".gitattributes"), "* text=auto");
        Directory.CreateDirectory(Path.Combine(_clone, "lib.git"));
        File.WriteAllText(Path.Combine(_clone, "src", "gitignore.txt"), "x");
        File.WriteAllText(Path.Combine(_clone, "src", "git"), "x");

        Assert.Null(CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Fact]
    public void TooManyEntries_ScanLimitExceeded()
    {
        for (var i = 0; i < 12; i++)
        {
            File.WriteAllText(Path.Combine(_clone, $"f{i}.txt"), "x");
        }

        Assert.Equal("scan_limit_exceeded", CloneTreeScanner.Scan(_clone, 10, Plenty).ErrorCode);
    }

    [Fact]
    public void ExactlyMaxEntries_IsStillOk()
    {
        for (var i = 0; i < 10; i++)
        {
            File.WriteAllText(Path.Combine(_clone, $"f{i}.txt"), "x");
        }

        Assert.Null(CloneTreeScanner.Scan(_clone, 10, Plenty).ErrorCode);
    }

    [Fact]
    public void TimeBudgetExhausted_ScanLimitExceeded()
    {
        for (var i = 0; i < 200; i++)
        {
            File.WriteAllText(Path.Combine(_clone, $"f{i}.txt"), "x");
        }

        Assert.Equal("scan_limit_exceeded", CloneTreeScanner.Scan(_clone, 100_000, TimeSpan.FromTicks(1)).ErrorCode);
    }

    private void WriteFiles(string directory, int count)
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; i < count; i++)
        {
            File.WriteAllText(Path.Combine(directory, $"f{i}.txt"), "x");
        }
    }

    // One virtual tick per clock read: entry k is checked at k ticks, so a budget of N ticks is exceeded by entry N+1 and by none before.
    [Fact]
    public void Scan_ElapsedEqualToBudget_IsNotExceeded()
    {
        WriteFiles(_clone, 3);

        var result = CloneTreeScanner.Scan(_clone, 100_000, TimeSpan.FromTicks(3), new VirtualTimestampClock(stepTicks: 1));

        Assert.Null(result.ErrorCode);
        Assert.Equal(3, result.EntriesScanned);
    }

    [Fact]
    public void Scan_ElapsedOneTickOverBudget_IsExceeded()
    {
        WriteFiles(_clone, 4);

        var result = CloneTreeScanner.Scan(_clone, 100_000, TimeSpan.FromTicks(3), new VirtualTimestampClock(stepTicks: 1));

        Assert.Equal("scan_limit_exceeded", result.ErrorCode);
        Assert.Equal(3, result.EntriesScanned);
    }

    [Fact]
    public void Scan_FrozenClock_NeverTimesOut()
    {
        WriteFiles(_clone, 500);

        var result = CloneTreeScanner.Scan(_clone, 100_000, TimeSpan.FromTicks(1), new VirtualTimestampClock());

        Assert.Null(result.ErrorCode);
        Assert.Equal(500, result.EntriesScanned);
    }

    [Fact]
    public void ScanGitDirectory_ElapsedEqualToBudget_IsNotExceeded()
    {
        var git = Path.Combine(_clone, ".git");
        WriteFiles(git, 3);

        var result = CloneTreeScanner.ScanGitDirectory(git, 100_000, TimeSpan.FromTicks(3), new VirtualTimestampClock(stepTicks: 1));

        Assert.Null(result.ErrorCode);
        Assert.Equal(3, result.EntriesScanned);
    }

    [Fact]
    public void ScanGitDirectory_ElapsedOneTickOverBudget_IsExceeded()
    {
        var git = Path.Combine(_clone, ".git");
        WriteFiles(git, 4);

        var result = CloneTreeScanner.ScanGitDirectory(git, 100_000, TimeSpan.FromTicks(3), new VirtualTimestampClock(stepTicks: 1));

        Assert.Equal("scan_limit_exceeded", result.ErrorCode);
        Assert.Equal(3, result.EntriesScanned);
    }

    [Fact]
    public void ScanGitDirectory_FrozenClock_NeverTimesOut()
    {
        var git = Path.Combine(_clone, ".git");
        WriteFiles(git, 500);

        var result = CloneTreeScanner.ScanGitDirectory(git, 100_000, TimeSpan.FromTicks(1), new VirtualTimestampClock());

        Assert.Null(result.ErrorCode);
        Assert.Equal(500, result.EntriesScanned);
    }

    [Fact]
    public void MissingRoot_ScanFailed_NeverClean()
    {
        Assert.Equal("scan_failed", CloneTreeScanner.Scan(Path.Combine(_root, "nope"), 10, Plenty).ErrorCode);
    }

    [Fact]
    public void NestedDotGit_NestedRepository()
    {
        CleanTreeFiles();
        Directory.CreateDirectory(Path.Combine(_clone, "src", ".git"));

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Theory]
    [InlineData(".GIT")]
    [InlineData(".Git")]
    [InlineData("git~1")]
    [InlineData("GIT~1")]
    [InlineData(".git.")]
    [InlineData(".git ")]
    [InlineData(".git. .")]
    [InlineData(".g\u200cit")]
    public void DotGitVariants_NestedRepository(string name)
    {
        CleanTreeFiles();
        CreateDirectoryExact(Path.Combine(_clone, "sub", name));

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".GIT")]
    [InlineData("git~1")]
    [InlineData(".git.")]
    public void Gitfile_NestedRepository(string name)
    {
        CleanTreeFiles();
        Directory.CreateDirectory(Path.Combine(_clone, "sub"));
        WriteFileExact(Path.Combine(_clone, "sub", name), "gitdir: ../elsewhere\n");

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Fact]
    public void RootGitIsAFile_Gitfile_NestedRepository()
    {
        File.WriteAllText(Path.Combine(_clone, ".git"), "gitdir: /somewhere/else\n");

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Fact]
    public void RootGitWithDifferentCase_NestedRepository()
    {
        // Only the exact, real '.git' directory of the clone is exempt.
        Directory.CreateDirectory(Path.Combine(_clone, ".GIT"));

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Theory]
    [InlineData(".gitmodules")]
    [InlineData(".GITMODULES")]
    [InlineData(".gitmodules.")]
    [InlineData("gitmod~1")]
    public void Gitmodules_NestedRepository(string name)
    {
        CleanTreeFiles();
        WriteFileExact(Path.Combine(_clone, name), "[submodule \"x\"]\n\tpath = x\n\turl = https://example.invalid/x\n");

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableTheory]
    [InlineData("foo.")]
    [InlineData("foo ")]
    public void NestedGitInsideDirectoryWithTrailingDotOrSpace_IsScannedAsItself(string directoryName)
    {
        // Win32 strips the trailing dot/space of 'foo.' when it is opened without the extended-length prefix, which would
        // make the scanner enumerate a different (or missing) directory and never see the '.git' inside.
        Skip.IfNot(OperatingSystem.IsWindows(), "Trailing dots and spaces in names are an NTFS/Win32 behaviour.");
        CleanTreeFiles();
        Directory.CreateDirectory(@"\\?\" + Path.Combine(_clone, directoryName, ".git"));

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void Junction_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        CleanTreeFiles();
        CreateJunction(Path.Combine(_clone, "src", "link"), _outside);

        var result = CloneTreeScanner.Scan(_clone, 1_000, Plenty);

        Assert.Equal("path_escape", result.ErrorCode);
        // The scanner never entered the target: the file behind the junction is untouched and was not counted.
        Assert.True(File.Exists(Path.Combine(_outside, "secret.txt")));
    }

    [SkippableFact]
    public void Junction_AsRootGitDirectory_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        CreateJunction(Path.Combine(_clone, ".git"), _outside);

        Assert.Equal("path_escape", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void CloneRootItselfAJunction_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        var linkedClone = Path.Combine(_root, "linked");
        CreateJunction(linkedClone, _outside);

        Assert.Equal("path_escape", CloneTreeScanner.Scan(linkedClone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void Symlink_PathEscape()
    {
        CleanTreeFiles();
        var link = Path.Combine(_clone, "src", "symlink");
        try
        {
            Directory.CreateSymbolicLink(link, _outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "Creating a symbolic link needs a privilege (Windows) this environment lacks: " + ex.GetType().Name);
        }

        Assert.Equal("path_escape", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void FileSymlink_PathEscape()
    {
        CleanTreeFiles();
        var link = Path.Combine(_clone, "src", "filelink.txt");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(_outside, "secret.txt"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "Creating a symbolic link needs a privilege (Windows) this environment lacks: " + ex.GetType().Name);
        }

        Assert.Equal("path_escape", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void HardLink_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Hard-link detection uses GetFileInformationByHandle (Windows only); there is no portable link-count API in .NET.");
        CleanTreeFiles();
        var original = Path.Combine(_outside, "secret.txt");
        Assert.True(NativeMethods.CreateHardLink(Path.Combine(_clone, "src", "hard.txt"), original, IntPtr.Zero), "CreateHardLink failed: " + Marshal.GetLastWin32Error());

        Assert.Equal("path_escape", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void HardLinkBetweenTwoFilesInsideTheClone_AlsoPathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Hard-link detection uses GetFileInformationByHandle (Windows only).");
        CleanTreeFiles();
        Assert.True(NativeMethods.CreateHardLink(Path.Combine(_clone, "twin.cs"), Path.Combine(_clone, "src", "deep", "a.cs"), IntPtr.Zero));

        Assert.Equal("path_escape", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void HardLinksInsideRootGitDirectory_AreNotScanned()
    {
        // 'git clone' may hard-link objects; the clone's own .git is never used, so its contents are out of scope.
        Skip.IfNot(OperatingSystem.IsWindows(), "Needs CreateHardLink (Windows).");
        CleanTreeFiles();
        File.WriteAllText(Path.Combine(_clone, ".git", "objects", "a"), "x");
        Assert.True(NativeMethods.CreateHardLink(Path.Combine(_clone, ".git", "objects", "b"), Path.Combine(_clone, ".git", "objects", "a"), IntPtr.Zero));

        Assert.Null(CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    [Fact]
    public void HiddenAndSystemEntries_AreScannedToo()
    {
        CleanTreeFiles();
        var hiddenDir = Directory.CreateDirectory(Path.Combine(_clone, "hidden"));
        hiddenDir.Attributes |= FileAttributes.Hidden;
        var nested = Directory.CreateDirectory(Path.Combine(hiddenDir.FullName, ".git"));
        nested.Attributes |= FileAttributes.Hidden;

        Assert.Equal("nested_repository", CloneTreeScanner.Scan(_clone, 1_000, Plenty).ErrorCode);
    }

    // ---------------------------------------------------------------- the clone's own .git directory (TASK-009: mounted into the check container)

    private string GitDirectory => Path.Combine(_clone, ".git");

    [Fact]
    public void GitDirectory_Clean_Ok_NamesAreNotJudged()
    {
        CleanTreeFiles();
        // Names that make the tree scan report nested_repository are ordinary inside a git directory.
        Directory.CreateDirectory(Path.Combine(GitDirectory, "modules", "sub", ".git"));
        File.WriteAllText(Path.Combine(GitDirectory, "objects", "a"), "x");

        var result = CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty);

        Assert.Null(result.ErrorCode);
        Assert.True(result.EntriesScanned >= 4);
    }

    [Fact]
    public void GitDirectory_Missing_ScanFailed()
    {
        Assert.Equal("scan_failed", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
    }

    [Fact]
    public void GitDirectory_OverTheEntryLimit_ScanLimitExceeded()
    {
        CleanTreeFiles();
        for (var i = 0; i < 20; i++)
        {
            File.WriteAllText(Path.Combine(GitDirectory, "objects", "f" + i), "x");
        }

        Assert.Equal("scan_limit_exceeded", CloneTreeScanner.ScanGitDirectory(GitDirectory, 5, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void GitDirectory_HardLinkInside_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Hard-link detection uses GetFileInformationByHandle (Windows only).");
        CleanTreeFiles();
        Assert.True(NativeMethods.CreateHardLink(Path.Combine(GitDirectory, "objects", "stolen"), Path.Combine(_outside, "secret.txt"), IntPtr.Zero), "CreateHardLink failed: " + Marshal.GetLastWin32Error());

        Assert.Equal("path_escape", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void GitDirectory_HardLinkBetweenTwoFilesInside_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Needs CreateHardLink (Windows).");
        CleanTreeFiles();
        File.WriteAllText(Path.Combine(GitDirectory, "objects", "a"), "x");
        Assert.True(NativeMethods.CreateHardLink(Path.Combine(GitDirectory, "objects", "b"), Path.Combine(GitDirectory, "objects", "a"), IntPtr.Zero));

        Assert.Equal("path_escape", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void GitDirectory_JunctionInside_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        CleanTreeFiles();
        CreateJunction(Path.Combine(GitDirectory, "objects", "link"), _outside);

        Assert.Equal("path_escape", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
        Assert.True(File.Exists(Path.Combine(_outside, "secret.txt")));
    }

    [SkippableFact]
    public void GitDirectory_SymlinkInside_PathEscape()
    {
        CleanTreeFiles();
        try
        {
            File.CreateSymbolicLink(Path.Combine(GitDirectory, "objects", "filelink"), Path.Combine(_outside, "secret.txt"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "Creating a symbolic link needs a privilege (Windows) this environment lacks: " + ex.GetType().Name);
        }

        Assert.Equal("path_escape", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
    }

    [SkippableFact]
    public void GitDirectory_ItselfAJunction_PathEscape()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        CreateJunction(GitDirectory, _outside);

        Assert.Equal("path_escape", CloneTreeScanner.ScanGitDirectory(GitDirectory, 1_000, Plenty).ErrorCode);
    }

    private static void CreateDirectoryExact(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // The extended-length prefix keeps trailing dots/spaces, which Win32 would otherwise strip.
            Directory.CreateDirectory(@"\\?\" + path);
        }
        else
        {
            Directory.CreateDirectory(path);
        }
    }

    private static void WriteFileExact(string path, string content) =>
        File.WriteAllText(OperatingSystem.IsWindows() ? @"\\?\" + path : path, content);

    private static void CreateJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "mklink /J failed: " + output);
    }

    private static void TryDeleteExtended(string path)
    {
        // Removes links as links (targets untouched) and handles names that only exist with the extended-length prefix.
        SafeTreeDeleter.TryDelete(OperatingSystem.IsWindows() ? @"\\?\" + path : path);
        TestDirectories.DeleteRecursive(path);
    }

    private static class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
    }
}
