using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>A-001: a link whose target crosses a directory link is resolved component by component, not trusted as final.</summary>
public sealed class PathScopeSymlinkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-pathscope-sym-" + Guid.NewGuid().ToString("n"));

    public PathScopeSymlinkTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Link_through_a_directory_link_that_leaves_the_scope_is_refused()
    {
        var outside = Path.Combine(_root, "outside");
        var worktree = Path.Combine(_root, "wt");
        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(Path.Combine(worktree, "sub"));
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "x");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(worktree, "sub", "hop"), outside);
            File.CreateSymbolicLink(Path.Combine(worktree, "L"), Path.Combine(worktree, "sub", "hop", "secret.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        Assert.False(PathScope.IsWithin(worktree, worktree, "L", out _));
    }

    [Fact]
    public void Link_cycle_fails_closed()
    {
        var worktree = Path.Combine(_root, "wt2");
        Directory.CreateDirectory(worktree);
        try
        {
            File.CreateSymbolicLink(Path.Combine(worktree, "a"), Path.Combine(worktree, "b"));
            File.CreateSymbolicLink(Path.Combine(worktree, "b"), Path.Combine(worktree, "a"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        Assert.False(PathScope.IsWithin(worktree, worktree, "a", out _));
    }

    [Fact]
    public void Many_link_resolutions_in_one_path_exceed_the_global_step_budget_and_fail_closed()
    {
        // Acyclic chain: d0/n -> d1, d1/n -> d2, ... so d0/n/n/.../n costs one resolved link per segment at a recursion depth of only 1.
        const int Dirs = 300;
        var chainRoot = Path.Combine(_root, "wt3");
        string Dir(int i) => Path.Combine(chainRoot, "d" + i);
        try
        {
            for (var i = 0; i <= Dirs; i++)
            {
                Directory.CreateDirectory(Dir(i));
            }

            for (var i = 0; i < Dirs; i++)
            {
                Directory.CreateSymbolicLink(Path.Combine(Dir(i), "n"), Dir(i + 1));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        string Chain(int links) => Dir(0) + string.Concat(Enumerable.Repeat(Path.DirectorySeparatorChar + "n", links));

        Assert.True(PathScope.TryResolveRealPath(Chain(10), out var resolved));
        Assert.Equal(Dir(10), resolved);
        Assert.False(PathScope.TryResolveRealPath(Chain(Dirs), out _));
    }
}
