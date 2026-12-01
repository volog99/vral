using Ryzhuk.Assistant.Core.Backup;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Platform-independent contract checks of <see cref="BackupService"/>: argument and precondition guards, result values, passphrase handling.</summary>
public sealed class BackupServiceContractTests : IDisposable
{
    private readonly BackupWorkspace _ws = new();

    public void Dispose() => _ws.Dispose();

    [Fact]
    public void Create_of_a_missing_data_directory_is_a_precondition_failure_and_creates_no_backup()
    {
        var missing = Path.Combine(_ws.Data, "missing");

        Assert.Throws<BackupPreconditionException>(() => _ws.Service().Create(missing, _ws.Target, BackupWorkspace.Passphrase));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Target));
    }

    [Fact]
    public void Create_refuses_a_target_that_is_a_file()
    {
        _ws.Populate();
        var file = Path.Combine(_ws.Area, "not-a-folder");
        File.WriteAllText(file, "x");

        Assert.Throws<BackupPreconditionException>(() => _ws.Service().Create(_ws.Data, file, BackupWorkspace.Passphrase));
        Assert.Equal("x", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_a_blank_data_directory_or_target(string blank)
    {
        var service = _ws.Service();

        Assert.ThrowsAny<ArgumentException>(() => service.Create(blank, _ws.Target, BackupWorkspace.Passphrase));
        Assert.ThrowsAny<ArgumentException>(() => service.Create(_ws.Data, blank, BackupWorkspace.Passphrase));
    }

    [Fact]
    public void Restore_refuses_a_target_that_is_a_file_and_leaves_it_untouched()
    {
        _ws.Populate();
        var backup = _ws.Service().Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase).Path;
        var file = Path.Combine(_ws.Area, "restored");
        File.WriteAllText(file, "keep");

        Assert.Throws<BackupPreconditionException>(() => _ws.Service().Restore(backup, file, BackupWorkspace.Passphrase));
        Assert.Equal("keep", File.ReadAllText(file));
    }

    [SkippableTheory]
    [InlineData(@"C:\", true)]
    [InlineData("D:/", true)]
    [InlineData(@"\\server\share\", true)]
    [InlineData(@"C:\data", false)]
    [InlineData(@"\\server\share\data", false)]
    public void Windows_root_shaped_paths_are_recognised_as_filesystem_roots(string path, bool isRoot)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Drive and UNC path shapes are Windows-only.");

        Assert.Equal(isRoot, BackupService.IsFilesystemRoot(NormalizeLikeRestore(path)));
    }

    [SkippableFact]
    public void The_posix_root_is_recognised_as_a_filesystem_root_and_a_child_is_not()
    {
        Skip.If(OperatingSystem.IsWindows(), "The POSIX root shape is not a root on Windows.");

        Assert.True(BackupService.IsFilesystemRoot(NormalizeLikeRestore("/")));
        Assert.False(BackupService.IsFilesystemRoot(NormalizeLikeRestore("/data")));
    }

    [SkippableFact]
    public void Restore_refuses_a_root_of_an_absent_drive_before_writing_anything()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Drive-letter roots are Windows-only.");
        var absent = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c).Select(c => c + @":\").FirstOrDefault(r => !Directory.Exists(r));
        Skip.If(absent is null, "Every drive letter D-Z is mounted on this machine.");
        _ws.Populate();
        var backup = _ws.Service().Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase).Path;
        var before = Directory.GetFileSystemEntries(_ws.Area, "*", SearchOption.AllDirectories).Length;

        var ex = Assert.Throws<BackupPreconditionException>(() => _ws.Service().Restore(backup, absent!, BackupWorkspace.Passphrase));

        Assert.Contains("filesystem root", ex.Message);
        Assert.False(Directory.Exists(absent));
        Assert.Equal(before, Directory.GetFileSystemEntries(_ws.Area, "*", SearchOption.AllDirectories).Length);
    }

    private static string NormalizeLikeRestore(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    [Fact]
    public void Create_result_is_consistent_with_verify_and_restore()
    {
        _ws.Populate();
        var service = _ws.Service();

        var created = service.Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase);
        var verified = service.Verify(created.Path, BackupWorkspace.Passphrase);
        var restored = service.Restore(created.Path, _ws.Restored, BackupWorkspace.Passphrase);

        Assert.Equal(_ws.Target, Path.GetDirectoryName(created.Path));
        Assert.StartsWith(BackupFormat.FileNamePrefix, Path.GetFileName(created.Path));
        Assert.EndsWith(BackupFormat.FileExtension, created.Path);
        Assert.Equal(new FileInfo(created.Path).Length, created.SizeBytes);
        Assert.Equal(BackupWorkspace.Now, created.CreatedUtc);
        Assert.True(created.FileCount > 0);
        Assert.Equal(created.FileCount, verified.FileCount);
        Assert.Equal(created.FileCount, restored.FileCount);
        Assert.Equal(verified.TotalBytes, restored.TotalBytes);
        Assert.Equal(created.CreatedUtc, verified.CreatedUtc);
        Assert.Empty(Directory.GetFiles(_ws.Target, "*.tmp-*"));
    }

    [Fact]
    public void A_wrong_passphrase_is_an_integrity_failure_for_verify_and_restore_and_writes_nothing()
    {
        _ws.Populate();
        var service = _ws.Service();
        var backup = service.Create(_ws.Data, _ws.Target, BackupWorkspace.Passphrase).Path;
        const string wrong = "another long passphrase";

        Assert.Throws<BackupIntegrityException>(() => service.Verify(backup, wrong));
        Assert.Throws<BackupIntegrityException>(() => service.Restore(backup, _ws.Restored, wrong));
        Assert.False(Directory.Exists(_ws.Restored));
        Assert.Empty(Directory.GetFileSystemEntries(_ws.Area));
    }

    [Fact]
    public void The_minimum_passphrase_length_is_accepted_and_one_less_is_not()
    {
        _ws.Populate();
        var service = _ws.Service();

        var exact = new string('p', BackupService.MinPassphraseLength);
        var shorter = new string('p', BackupService.MinPassphraseLength - 1);

        var created = service.Create(_ws.Data, _ws.Target, exact);
        Assert.Equal(created.FileCount, service.Verify(created.Path, exact).FileCount);
        Assert.Throws<BackupPreconditionException>(() => service.Create(_ws.Data, _ws.Target, shorter));
    }
}
