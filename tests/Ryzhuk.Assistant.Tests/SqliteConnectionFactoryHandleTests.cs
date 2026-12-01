using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

public sealed class SqliteConnectionFactoryHandleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-sqlite-handle-" + Guid.NewGuid().ToString("N"));

    public SqliteConnectionFactoryHandleTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    // A file that is not a database makes the first pragma throw after the native handle is already open. On Windows a handle left behind
    // keeps the file locked ("being used by another process") for the caller that then deletes or repairs it (CI windows-latest, 2026-12-01).
    [Fact]
    public void Open_on_a_file_that_is_not_a_database_throws_and_leaves_no_open_handle_on_it()
    {
        var path = Path.Combine(_dir, "garbage.db");
        File.WriteAllText(path, "this is not a sqlite database, at all");

        Assert.ThrowsAny<SqliteException>(() => SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate }.ToString()));

        Assert.True(Directory.Exists("/proc/self/fd") || OperatingSystem.IsWindows(), "no handle listing available on this OS");
        Assert.Empty(OpenHandlesOn(path));
    }

    private static List<string> OpenHandlesOn(string path)
    {
        var open = new List<string>();
        if (!Directory.Exists("/proc/self/fd"))
        {
            return open; // no portable handle listing: the Windows sharing violation is covered by the Windows CI run only
        }

        foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            var target = new FileInfo(fd).LinkTarget;
            if (target is not null && target.StartsWith(path, StringComparison.Ordinal))
            {
                open.Add(target);
            }
        }

        return open;
    }
}
