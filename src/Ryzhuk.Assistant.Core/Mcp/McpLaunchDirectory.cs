namespace Ryzhuk.Assistant.Core.Mcp;

/// <summary>The dedicated launch directory cannot be used (cannot be created, root is a reparse point, or not configured): the package launcher is not started.</summary>
public sealed class McpLaunchDirectoryException(string message) : InvalidOperationException(message);

/// <summary>One entry found while listing a launch directory. A reparse point (junction, symlink) is never followed.</summary>
public readonly record struct McpLaunchEntry(string Path, bool IsDirectory, bool IsReparsePoint, DateTime LastWriteUtc);

/// <summary>File-system seam of <see cref="McpLaunchDirectoryProvider"/> (tests inject a fake; production uses <see cref="RealMcpLaunchFileSystem"/>).</summary>
public interface IMcpLaunchFileSystem
{
    bool DirectoryExists(string path);

    bool IsReparsePoint(string path);

    /// <summary>Idempotent: creates the directory and its parents when absent.</summary>
    void CreateDirectory(string path);

    /// <summary>Creates a directory that must not exist yet; throws <see cref="IOException"/> when it does.</summary>
    void CreateExclusive(string path);

    /// <summary>Direct children of <paramref name="directory"/> with their attributes, taken without following reparse points.</summary>
    IReadOnlyList<McpLaunchEntry> Enumerate(string directory);

    void DeleteFile(string path);

    /// <summary>Removes an empty directory, or the link itself when it is a directory reparse point (the target is never touched).</summary>
    void DeleteEmptyDirectory(string path);
}

public sealed class RealMcpLaunchFileSystem : IMcpLaunchFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsReparsePoint(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void CreateExclusive(string path)
    {
        if (Directory.Exists(path) || File.Exists(path))
        {
            throw new IOException("the launch directory already exists");
        }

        Directory.CreateDirectory(path);
    }

    public IReadOnlyList<McpLaunchEntry> Enumerate(string directory)
    {
        var result = new List<McpLaunchEntry>();
        foreach (var info in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            var reparse = info.Attributes.HasFlag(FileAttributes.ReparsePoint);
            result.Add(new McpLaunchEntry(info.FullName, info.Attributes.HasFlag(FileAttributes.Directory), reparse, info.LastWriteTimeUtc));
        }

        return result;
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void DeleteEmptyDirectory(string path) => Directory.Delete(path, recursive: false);
}

/// <summary>
/// MCP1AFIX12: every package-launcher start (npx, uvx, dnx) gets its OWN fresh, empty working directory <c>&lt;data&gt;/mcp-launch-cwd/&lt;random-guid&gt;</c>.
/// A package launcher reads project configuration (.npmrc, nuget.config, uv.toml, node_modules/.bin) from its cwd, so the host cwd is never used; one directory
/// per launch also means a file a running server writes there can neither refuse the next launch (DoS) nor reach another launch between its check and its
/// read (race). The directory is removed (recursive, best effort, reparse points never followed) when the process tree has exited; directories left by an
/// earlier host run and older than <see cref="StaleAge"/> are removed at the first use of the provider.
/// </summary>
public sealed class McpLaunchDirectoryProvider
{
    /// <summary>Folder name inside the data root.</summary>
    public const string FolderName = "mcp-launch-cwd";

    /// <summary>Stale directories (left by a crashed host) older than this are removed at first use.</summary>
    public static readonly TimeSpan StaleAge = TimeSpan.FromDays(1);

    private const int MaxDepth = 32;

    private readonly string _root;
    private readonly IMcpLaunchFileSystem _fs;
    private readonly TimeProvider _time;
    private int _staleCleaned;

    public McpLaunchDirectoryProvider(string dataRoot, IMcpLaunchFileSystem? fileSystem = null, TimeProvider? time = null)
    {
        _root = Path.Combine(dataRoot, FolderName);
        _fs = fileSystem ?? new RealMcpLaunchFileSystem();
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Creates and returns a fresh unique empty directory; throws <see cref="McpLaunchDirectoryException"/> (launch refused) on any failure.</summary>
    public string Acquire()
    {
        try
        {
            _fs.CreateDirectory(_root);
            if (_fs.IsReparsePoint(_root))
            {
                throw new McpLaunchDirectoryException("the MCP launch root is a reparse point: launch refused");
            }

            if (Interlocked.Exchange(ref _staleCleaned, 1) == 0)
            {
                CleanStale();
            }

            var directory = Path.Combine(_root, Guid.NewGuid().ToString("n"));
            _fs.CreateExclusive(directory);
            if (_fs.IsReparsePoint(directory) || _fs.Enumerate(directory).Count != 0)
            {
                RemoveTree(directory, 0);
                throw new McpLaunchDirectoryException("the fresh MCP launch directory is not empty or is a link: launch refused");
            }

            return directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpLaunchDirectoryException("the MCP launch directory cannot be created: launch refused");
        }
    }

    /// <summary>Removes a directory returned by <see cref="Acquire"/> once its process tree has exited. Best effort; never throws; refuses any path outside the launch root.</summary>
    public void Release(string directory)
    {
        try
        {
            if (!string.Equals(Path.GetDirectoryName(directory), _root, StringComparison.Ordinal))
            {
                return;
            }

            RemoveTree(directory, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the directory is swept as stale by a later host run.
        }
    }

    /// <summary>Removes sibling directories older than <see cref="StaleAge"/>. Reparse points and plain files are skipped, never followed or deleted.</summary>
    internal void CleanStale()
    {
        try
        {
            var limit = _time.GetUtcNow().UtcDateTime - StaleAge;
            foreach (var entry in _fs.Enumerate(_root))
            {
                if (entry.IsDirectory && !entry.IsReparsePoint && entry.LastWriteUtc < limit)
                {
                    try
                    {
                        RemoveTree(entry.Path, 0);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Best effort: sweep the other stale directories.
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    // A link inside the tree is removed as a link (DeleteFile / DeleteEmptyDirectory on the entry itself), its target is never listed or touched.
    private void RemoveTree(string directory, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        // MCP1FIX-A LOW-5: checked right before listing, not only on the entry seen by the parent: a directory swapped for a link while the server ran
        // (or between the parent's listing and this call) is removed as a link and its target is neither listed nor touched.
        if (_fs.IsReparsePoint(directory))
        {
            _fs.DeleteEmptyDirectory(directory);
            return;
        }

        foreach (var entry in _fs.Enumerate(directory))
        {
            try
            {
                if (entry.IsReparsePoint)
                {
                    if (entry.IsDirectory)
                    {
                        _fs.DeleteEmptyDirectory(entry.Path);
                    }
                    else
                    {
                        _fs.DeleteFile(entry.Path);
                    }
                }
                else if (entry.IsDirectory)
                {
                    RemoveTree(entry.Path, depth + 1);
                }
                else
                {
                    _fs.DeleteFile(entry.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: keep removing the other entries.
            }
        }

        _fs.DeleteEmptyDirectory(directory);
    }
}
