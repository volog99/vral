// DEC-040 punto 8: radice del worktree ammessa per scelta del titolare.
// GAP-S4: the owner keeps today's behaviour, the '<path>' matcher admits the worktree root itself ('git add .'),
// while anything outside it (parent, other dirs, a sibling sharing the root's name as a prefix) stays refused.
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security;

public sealed class CommandAllowlistWorktreeRootTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-wtroot-" + Guid.NewGuid().ToString("n"));
    private readonly string _root;
    private readonly string _sibling;
    private readonly string _other;

    public CommandAllowlistWorktreeRootTests()
    {
        _root = Path.Combine(_base, "wt");
        _sibling = _root + "-x";
        _other = Path.Combine(_base, "altro");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_sibling);
        Directory.CreateDirectory(_other);
        File.WriteAllText(Path.Combine(_root, "hello.txt"), "x");
        File.WriteAllText(Path.Combine(_sibling, "secret.txt"), "x");
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_base);

    private static CommandAllowlistRepository GitAddRepo() =>
        new() { RepositoryId = "r", Commands = [new CommandAllowlistEntry { Program = "git", Args = ["add", "<path>"], Sandbox = "container" }] };

    public static TheoryData<string> RootForms() => new() { ".", "ROOT" };

    // Criterion 1: '.' and the absolute root are admitted and resolve to the real root.
    [Theory]
    [MemberData(nameof(RootForms))]
    public void Worktree_root_is_admitted_and_resolves_to_the_real_root(string form)
    {
        var arg = form == "ROOT" ? _root : form;
        var allowed = CommandAllowlistMatcher.IsAllowed(GitAddRepo(), "git", ["add", arg], _root, out var reason, out var resolved);
        Assert.True(allowed, reason);
        Assert.Equal(Path.GetFullPath(_root), Assert.Single(resolved));
    }

    // Criterion 2: parent, a relative path to another dir, an absolute path outside and the prefix-sharing sibling are refused.
    [Theory]
    [InlineData("..")]
    [InlineData("../altro")]
    [InlineData("OTHER_ABS")]
    [InlineData("SIBLING_ABS")]
    [InlineData("SIBLING_FILE")]
    [InlineData("../wt-x")]
    public void Paths_outside_the_worktree_are_refused(string form)
    {
        var arg = form switch
        {
            "OTHER_ABS" => _other,
            "SIBLING_ABS" => _sibling,
            "SIBLING_FILE" => Path.Combine(_sibling, "secret.txt"),
            _ => form,
        };
        Assert.False(PathScope.IsDangerousRawPath(arg)); // the refusal must come from the scope boundary, not the raw-path filter
        var allowed = CommandAllowlistMatcher.IsAllowed(GitAddRepo(), "git", ["add", arg], _root, out var reason, out var resolved);
        Assert.False(allowed);
        Assert.Contains("fuori dal worktree", reason);
        Assert.Empty(resolved);
    }

    // Criterion 2: a root given with a trailing separator must not turn the sibling '<root>-x' into an inside path.
    [Theory]
    [InlineData("SIBLING_ABS")]
    [InlineData("SIBLING_FILE")]
    public void Root_with_trailing_separator_still_refuses_the_prefix_sibling(string form)
    {
        var rootWithSeparator = _root + Path.DirectorySeparatorChar;
        var arg = form == "SIBLING_ABS" ? _sibling : Path.Combine(_sibling, "secret.txt");
        var allowed = CommandAllowlistMatcher.IsAllowed(GitAddRepo(), "git", ["add", arg], rootWithSeparator, out var reason, out _);
        Assert.False(allowed);
        Assert.Contains("fuori dal worktree", reason);
    }

    // Control: a file inside the worktree stays admitted with a root given with a trailing separator.
    [Fact]
    public void Root_with_trailing_separator_still_admits_an_inside_file()
    {
        var rootWithSeparator = _root + Path.DirectorySeparatorChar;
        Assert.True(CommandAllowlistMatcher.IsAllowed(GitAddRepo(), "git", ["add", "hello.txt"], rootWithSeparator, out var reason, out var resolved), reason);
        Assert.Equal(Path.Combine(Path.GetFullPath(_root), "hello.txt"), Assert.Single(resolved));
    }
}
