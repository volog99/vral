using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// SECFIX1 F5 (real git): a git configuration planted by the agent in the clone's own git directory (any spelling the file
/// system maps to it) must not execute anything when an allowed <c>git status|diff|log</c> runs with the environment given to the
/// Claude Code child. The attacks use names the agent picks (<c>filter.x.clean</c>, <c>diff.x.textconv</c>, <c>diff.x.command</c>,
/// selected from a <c>.gitattributes</c> it also writes), so no fixed key list can cover them: the real control is that the
/// child reads a host-owned <c>GIT_DIR</c> outside the clone. Each attack also has a CONTROL run without that <c>GIT_DIR</c>
/// proving the planted config really fires (the tests are not vacuous).
/// </summary>
[Trait("Category", "Slow")]
public sealed class CodingAgentGitConfigAttackTests : IDisposable
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rzt-agentgit-" + Guid.NewGuid().ToString("N"));

    private string DataRoot => Path.Combine(_root, "data");

    public CodingAgentGitConfigAttackTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        SafeTreeDeleter.TryDelete(_root);
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>Spellings of the clone's git directory this file system maps to the real one (case-insensitive on Windows only).</summary>
    private static string[] SpellingsHere() => OperatingSystem.IsWindows() ? [".git", ".gIt", ".GIT"] : [".git"];

    public static IEnumerable<object[]> Spellings() => SpellingsHere().Select(s => new object[] { s });

    public static IEnumerable<object[]> Attacks() =>
        from spelling in SpellingsHere()
        from attack in new[] { "fsmonitor", "clean", "textconv", "diffcommand" }
        select new object[] { spelling, attack };

    private sealed record Scenario(string Source, string WorkTree, string BaseSha, string Marker, string EmptyConfig, CodingTaskTrustedGit Trusted);

    /// <summary>
    /// A source repository with a committed file, a clone of it (normal <c>.git</c>) whose working copy is modified, the planted
    /// config + <c>.gitattributes</c>, and the host-owned git directory of the task (production <c>InitAsync</c> + <c>PrepareAgentViewAsync</c>).
    /// </summary>
    private async Task<Scenario> PlantAsync(string gitDirSpelling, string attack)
    {
        var source = Path.Combine(_root, "source");
        var taskRoot = Path.Combine(_root, "task");
        var clone = Path.Combine(taskRoot, "clone");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(taskRoot);

        RunGit(source, "init", "-b", "main", "--quiet");
        RunGit(source, "config", "user.email", "test@example.com");
        RunGit(source, "config", "user.name", "Test");
        RunGit(source, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(source, "a.txt"), "original\n");
        RunGit(source, "add", "a.txt");
        RunGit(source, "commit", "-m", "base", "--quiet");
        var baseSha = RunGit(source, "rev-parse", "HEAD").Trim();
        RunGit(_root, "clone", "--quiet", "--no-hardlinks", source, clone);
        Assert.DoesNotContain(".gitattributes", RunGit(source, "ls-tree", "-r", "--name-only", baseSha), StringComparison.Ordinal);

        // What the agent does: edits the tracked file, writes .gitattributes and plants a config.
        File.WriteAllText(Path.Combine(clone, "a.txt"), "changed by the agent\n");
        File.WriteAllText(Path.Combine(clone, ".gitattributes"), "*.txt filter=evil diff=evil\n");
        var marker = Path.Combine(_root, "marker-" + attack + ".txt");
        var shell = "echo executed > '" + marker.Replace('\\', '/') + "'";
        var driver = attack switch
        {
            "fsmonitor" => $"[core]\n\tfsmonitor = \"{shell}; echo\"\n",
            "clean" => $"[filter \"evil\"]\n\tclean = \"{shell}; cat\"\n\tprocess = \"{shell}; cat\"\n",
            "textconv" => $"[diff \"evil\"]\n\ttextconv = \"{shell}; cat\"\n",
            "diffcommand" => $"[diff \"evil\"]\n\tcommand = \"{shell}\"\n",
            _ => throw new ArgumentOutOfRangeException(nameof(attack)),
        };
        var config = Path.Combine(clone, gitDirSpelling, "config");
        Assert.True(File.Exists(config), "the planted config path must be the clone's real git config (else the test would pass vacuously)");
        await File.AppendAllTextAsync(config, "\n" + driver);

        var emptyConfig = Path.Combine(taskRoot, "empty-gitconfig");
        await File.WriteAllBytesAsync(emptyConfig, []);
        var trusted = new CodingTaskTrustedGit(DataRoot, taskRoot, source, baseSha);
        Assert.Null(await trusted.InitAsync(CancellationToken.None));
        Assert.Null(await trusted.PrepareAgentViewAsync(clone, CancellationToken.None));
        return new Scenario(source, clone, baseSha, marker, emptyConfig, trusted);
    }

    private static string RunGit(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)} failed: {stderr}");
        return stdout;
    }

    private static async Task<(SafeProcessResult Status, SafeProcessResult Diff, SafeProcessResult Log)> RunAllowedGitAsync(
        string clone, IReadOnlyDictionary<string, string> environment)
    {
        // Exactly what the allowed Bash(git status|diff|log) rules run: no hardening flags, only the environment of the child.
        var status = await SafeProcessRunner.RunAsync("git", ["status"], clone, GitTimeout, CancellationToken.None, environment);
        var diff = await SafeProcessRunner.RunAsync("git", ["diff"], clone, GitTimeout, CancellationToken.None, environment);
        var log = await SafeProcessRunner.RunAsync("git", ["log", "--oneline"], clone, GitTimeout, CancellationToken.None, environment);
        return (status, diff, log);
    }

    [Theory]
    [MemberData(nameof(Attacks))]
    public async Task Claude_child_environment_never_runs_a_config_planted_in_the_clone(string gitDirSpelling, string attack)
    {
        var s = await PlantAsync(gitDirSpelling, attack);
        var environment = CodingAgentTaskEnvironment.Build(DataRoot, s.EmptyConfig, s.Trusted.GitDir, s.WorkTree, s.BaseSha);

        var (status, diff, log) = await RunAllowedGitAsync(s.WorkTree, environment);

        Assert.False(File.Exists(s.Marker), $"the planted {attack} ran with the Claude child environment");
        Assert.True(status.Started && status.ExitCode == 0, status.Stderr);
        // A plain 'git diff' works for the child (no diff.external= poison) and sees the agent's edit against the approved base.
        Assert.True(diff.Started && diff.ExitCode == 0, diff.Stderr);
        Assert.Contains("+changed by the agent", diff.Stdout, StringComparison.Ordinal);
        Assert.True(log.Started && log.ExitCode == 0, log.Stderr);
        Assert.Contains("base", log.Stdout, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Attacks))]
    public async Task Control_the_planted_config_fires_without_the_host_git_dir(string gitDirSpelling, string attack)
    {
        var s = await PlantAsync(gitDirSpelling, attack);

        // The previous child environment: every config override, but git still discovers the clone's own (agent-writable) .git.
        var old = new Dictionary<string, string>(GitHardening.ConfigOverrideEnvironment(DataRoot, allowPlainDiff: true), StringComparer.Ordinal)
        {
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = s.EmptyConfig,
            ["GIT_TERMINAL_PROMPT"] = "0",
        };
        await RunAllowedGitAsync(s.WorkTree, old);

        // core.fsmonitor is already neutralised by the environment overrides, so it is the one attack that must NOT fire here.
        Assert.Equal(attack != "fsmonitor", File.Exists(s.Marker));
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task Assistant_git_environment_alone_neutralizes_a_planted_fsmonitor(string gitDirSpelling)
    {
        var s = await PlantAsync(gitDirSpelling, "fsmonitor");

        var result = await SafeProcessRunner.RunAsync(
            "git", ["status"], s.WorkTree, GitTimeout, CancellationToken.None, GitHardening.ExtraEnvironment(DataRoot));

        Assert.True(result.Started);
        Assert.False(File.Exists(s.Marker), "the planted core.fsmonitor ran with the assistant git environment");
    }

    /// <summary>A source repository whose base carries the owner's <c>.gitattributes</c> (<c>*.cmd text eol=crlf</c>) and an LF <c>run.cmd</c>, plus an UNMODIFIED clone.</summary>
    private async Task<Scenario> CleanEolCloneAsync()
    {
        var source = Path.Combine(_root, "source");
        var taskRoot = Path.Combine(_root, "task");
        var clone = Path.Combine(taskRoot, "clone");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(taskRoot);

        RunGit(source, "init", "-b", "main", "--quiet");
        RunGit(source, "config", "user.email", "test@example.com");
        RunGit(source, "config", "user.name", "Test");
        RunGit(source, "config", "commit.gpgsign", "false");
        RunGit(source, "config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(source, ".gitattributes"), "*.cmd text eol=crlf\n");
        File.WriteAllBytes(Path.Combine(source, "run.cmd"), Encoding.ASCII.GetBytes("@echo off\necho hi\n"));
        RunGit(source, "add", ".gitattributes", "run.cmd");
        RunGit(source, "commit", "-m", "base", "--quiet");
        var baseSha = RunGit(source, "rev-parse", "HEAD").Trim();
        RunGit(_root, "clone", "--quiet", "--no-hardlinks", source, clone);
        Assert.Contains("\r\n", await File.ReadAllTextAsync(Path.Combine(clone, "run.cmd")), StringComparison.Ordinal);

        var emptyConfig = Path.Combine(taskRoot, "empty-gitconfig");
        await File.WriteAllBytesAsync(emptyConfig, []);
        var trusted = new CodingTaskTrustedGit(DataRoot, taskRoot, source, baseSha);
        Assert.Null(await trusted.InitAsync(CancellationToken.None));
        Assert.Null(await trusted.PrepareAgentViewAsync(clone, CancellationToken.None));
        return new Scenario(source, clone, baseSha, Path.Combine(_root, "marker-unused.txt"), emptyConfig, trusted);
    }

    /// <summary>Why a run is not a clean exit 0, with the runner error (start failure, timeout), so a load-dependent failure names its cause.</summary>
    private static string Describe(SafeProcessResult r) => $"started={r.Started} exit={r.ExitCode} error={r.Error} stderr={r.Stderr}";

    [Fact]
    public async Task Claude_child_status_of_an_unmodified_clone_is_clean_with_the_base_eol_attributes()
    {
        var s = await CleanEolCloneAsync();
        var environment = CodingAgentTaskEnvironment.Build(DataRoot, s.EmptyConfig, s.Trusted.GitDir, s.WorkTree, s.BaseSha);

        var status = await SafeProcessRunner.RunAsync("git", ["status", "--porcelain"], s.WorkTree, GitTimeout, CancellationToken.None, environment);

        Assert.True(status.Started && status.ExitCode == 0, Describe(status));
        Assert.Equal("", status.Stdout.Trim());

        // The agent merely touches the file (same bytes, new mtime): git must compare content, converted with the base attributes.
        File.SetLastWriteTimeUtc(Path.Combine(s.WorkTree, "run.cmd"), DateTime.UtcNow.AddHours(1));
        var touched = await SafeProcessRunner.RunAsync("git", ["status", "--porcelain"], s.WorkTree, GitTimeout, CancellationToken.None, environment);
        Assert.True(touched.Started && touched.ExitCode == 0, Describe(touched));
        Assert.Equal("", touched.Stdout.Trim());

        // Control: attributes from the empty tree drop 'eol=crlf', so the same clone would read as modified (the test is not vacuous).
        var emptyTree = new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase)
        {
            ["GIT_ATTR_SOURCE"] = "4b825dc642cb6eb9a060e54bf8d69288fbee4904",
        };
        File.SetLastWriteTimeUtc(Path.Combine(s.WorkTree, "run.cmd"), DateTime.UtcNow.AddHours(2));
        var churn = await SafeProcessRunner.RunAsync("git", ["status", "--porcelain"], s.WorkTree, GitTimeout, CancellationToken.None, emptyTree);
        Assert.Contains("run.cmd", churn.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// The base has a gitlink <c>sub</c>; the clone's <c>sub</c> is a real nested repository whose own config (agent-writable) carries a clean filter.
    /// <paramref name="hostile"/> adds what a reviewer used to defeat <c>diff.ignoreSubmodules=all</c>: a <c>.gitmodules</c> with
    /// <c>ignore=none</c>, <c>sub/.git/info/attributes</c> selecting the filter (so the base-tree <c>GIT_ATTR_SOURCE</c> does not help) and a
    /// relative <c>objects/info/alternates</c> to a sibling bare repository under the task root (so that attribute source resolves inside the
    /// nested repository). <paramref name="admitGitlink"/> models a gap in the refusal: the host view is then prepared by hand from a base that
    /// holds the gitlink; otherwise the production <c>PrepareAgentViewAsync</c> runs and its outcome is returned.
    /// </summary>
    private async Task<(Scenario Scenario, string? PrepareError)> NestedGitlinkAsync(bool hostile = false, bool admitGitlink = true)
    {
        var source = Path.Combine(_root, "source");
        var taskRoot = Path.Combine(_root, "task");
        var clone = Path.Combine(taskRoot, "clone");
        var nestedSource = Path.Combine(_root, "nested-source");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(nestedSource);
        Directory.CreateDirectory(taskRoot);

        RunGit(nestedSource, "init", "-b", "main", "--quiet");
        RunGit(nestedSource, "config", "user.email", "test@example.com");
        RunGit(nestedSource, "config", "user.name", "Test");
        RunGit(nestedSource, "config", "commit.gpgsign", "false");
        // Same length as the agent's edit below: git compares content (runs the filter) instead of stopping at a size change.
        File.WriteAllText(Path.Combine(nestedSource, "n.txt"), "nested original\n");
        RunGit(nestedSource, "add", "n.txt");
        RunGit(nestedSource, "commit", "-m", "nested", "--quiet");
        var nestedSha = RunGit(nestedSource, "rev-parse", "HEAD").Trim();

        RunGit(source, "init", "-b", "main", "--quiet");
        RunGit(source, "config", "user.email", "test@example.com");
        RunGit(source, "config", "user.name", "Test");
        RunGit(source, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(source, "a.txt"), "original\n");
        RunGit(source, "add", "a.txt");
        RunGit(source, "update-index", "--add", "--cacheinfo", "160000," + nestedSha + ",sub");
        RunGit(source, "commit", "-m", "base", "--quiet");
        var baseSha = RunGit(source, "rev-parse", "HEAD").Trim();
        Assert.Contains("160000", RunGit(source, "ls-tree", baseSha, "sub"), StringComparison.Ordinal);
        RunGit(_root, "clone", "--quiet", "--no-hardlinks", source, clone);

        // The agent turns 'sub' into a nested repository at the gitlinked commit with a planted clean filter, then edits a file in it.
        var sub = Path.Combine(clone, "sub");
        Directory.CreateDirectory(sub);
        RunGit(sub, "init", "-b", "main", "--quiet");
        RunGit(sub, "fetch", "--quiet", nestedSource, nestedSha);
        RunGit(sub, "checkout", "--quiet", "--detach", nestedSha);
        var marker = Path.Combine(_root, hostile ? "marker-gitmodules.txt" : "marker-gitlink.txt");
        var shell = "echo executed > '" + marker.Replace('\\', '/') + "'";
        await File.AppendAllTextAsync(Path.Combine(sub, ".git", "config"), $"\n[filter \"evil\"]\n\tclean = \"{shell}; cat\"\n\tprocess = \"{shell}; cat\"\n");
        await File.WriteAllTextAsync(Path.Combine(sub, "n.txt"), "nested modified\n");
        if (hostile)
        {
            await File.WriteAllTextAsync(Path.Combine(clone, ".gitmodules"), "[submodule \"sub\"]\n\tpath = sub\n\turl = ./sub\n\tignore = none\n");
            Directory.CreateDirectory(Path.Combine(sub, ".git", "info"));
            await File.WriteAllTextAsync(Path.Combine(sub, ".git", "info", "attributes"), "*.txt filter=evil\n");

            // Sibling bare repository holding the approved base, reached from the nested repository through a RELATIVE alternates entry.
            var sibling = Path.Combine(taskRoot, "alt.git");
            RunGit(_root, "clone", "--quiet", "--bare", source, sibling);
            var relative = Path.GetRelativePath(Path.Combine(sub, ".git", "objects"), Path.Combine(sibling, "objects")).Replace('\\', '/');
            await File.WriteAllTextAsync(Path.Combine(sub, ".git", "objects", "info", "alternates"), relative + "\n");
        }
        else
        {
            await File.WriteAllTextAsync(Path.Combine(sub, ".gitattributes"), "*.txt filter=evil\n");
        }

        var emptyConfig = Path.Combine(taskRoot, "empty-gitconfig");
        await File.WriteAllBytesAsync(emptyConfig, []);
        var trusted = new CodingTaskTrustedGit(DataRoot, taskRoot, source, baseSha);
        Assert.Null(await trusted.InitAsync(CancellationToken.None));
        string? prepareError = null;
        if (admitGitlink)
        {
            // What PrepareAgentViewAsync does, minus the refusal: HEAD at the base and an index that holds the gitlink.
            RunGit(taskRoot, "--git-dir=" + trusted.GitDir, "update-ref", "--no-deref", "HEAD", baseSha);
            RunGit(clone, "--git-dir=" + trusted.GitDir, "--work-tree=" + clone, "read-tree", baseSha);
        }
        else
        {
            prepareError = await trusted.PrepareAgentViewAsync(clone, CancellationToken.None);
        }

        return (new Scenario(source, clone, baseSha, marker, emptyConfig, trusted), prepareError);
    }

    /// <summary>
    /// <paramref name="withAttrSource"/> false models git &lt; 2.43, which ignores <c>GIT_ATTR_SOURCE</c>: only the submodule
    /// overrides then keep git out of the nested repository.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Claude_child_status_and_diff_never_enter_a_nested_repository_at_a_gitlink(bool withAttrSource)
    {
        var (s, _) = await NestedGitlinkAsync();
        var environment = new Dictionary<string, string>(
            CodingAgentTaskEnvironment.Build(DataRoot, s.EmptyConfig, s.Trusted.GitDir, s.WorkTree, s.BaseSha), StringComparer.OrdinalIgnoreCase);
        if (!withAttrSource)
        {
            environment.Remove("GIT_ATTR_SOURCE");
        }

        var (status, diff, _) = await RunAllowedGitAsync(s.WorkTree, environment);

        Assert.False(File.Exists(s.Marker), "the filter planted in the nested repository ran with the Claude child environment");
        Assert.True(status.Started && status.ExitCode == 0, status.Stderr);
        Assert.True(diff.Started && diff.ExitCode == 0, diff.Stderr);
    }

    [Fact]
    public async Task Control_a_nested_repository_filter_fires_when_submodules_are_not_ignored()
    {
        var (s, _) = await NestedGitlinkAsync();
        var environment = CodingAgentTaskEnvironment.Build(DataRoot, s.EmptyConfig, s.Trusted.GitDir, s.WorkTree, s.BaseSha);
        // Same environment as git < 2.43 would see (no attribute source), but the two submodule overrides are replaced by harmless
        // ones: git is allowed to look inside the gitlink.
        var count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        var open = new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase);
        open.Remove("GIT_ATTR_SOURCE");
        for (var i = 0; i < count; i++)
        {
            if (open[$"GIT_CONFIG_KEY_{i}"] is "diff.ignoreSubmodules" or "status.submoduleSummary")
            {
                open[$"GIT_CONFIG_KEY_{i}"] = "core.abbrev";
                open[$"GIT_CONFIG_VALUE_{i}"] = "auto";
            }
        }

        await RunAllowedGitAsync(s.WorkTree, open);

        Assert.True(File.Exists(s.Marker), "control: without the overrides the nested filter must fire, else the gitlink test is vacuous");
    }

    /// <summary>
    /// Control for the review finding: with a gitlink in the host index, an agent-written <c>.gitmodules</c> <c>ignore=none</c> beats the
    /// <c>diff.ignoreSubmodules=all</c> default even with the FULL production child environment (and <c>GIT_ATTR_SOURCE</c> set), so
    /// the filter runs. This is why the gitlink itself is refused (next test), not merely configured away.
    /// </summary>
    [Fact]
    public async Task Control_gitmodules_ignore_none_defeats_the_default_when_a_gitlink_is_admitted()
    {
        var (s, _) = await NestedGitlinkAsync(hostile: true, admitGitlink: true);
        var environment = CodingAgentTaskEnvironment.Build(DataRoot, s.EmptyConfig, s.Trusted.GitDir, s.WorkTree, s.BaseSha);
        Assert.True(environment.ContainsKey("GIT_ATTR_SOURCE"));

        await RunAllowedGitAsync(s.WorkTree, environment);

        Assert.True(File.Exists(s.Marker), "control: the reviewer's .gitmodules attack must fire when the gitlink is admitted, else the refusal test is vacuous");
    }

    [Fact]
    public async Task A_base_holding_a_gitlink_is_refused_before_launch_and_nothing_runs()
    {
        var (s, prepareError) = await NestedGitlinkAsync(hostile: true, admitGitlink: false);

        Assert.Equal("base_has_gitlink", prepareError);
        Assert.False(Directory.Exists(s.Trusted.GitDir), "the host git directory of the refused task must be removed");
        Assert.False(File.Exists(s.Marker));
    }

    [Fact]
    public async Task A_base_without_a_gitlink_is_not_refused()
    {
        var s = await PlantAsync(".git", "clean");

        Assert.True(Directory.Exists(s.Trusted.GitDir));
        Assert.True(s.Trusted.IntegrityOk());
    }

    [Fact]
    public async Task Host_git_dir_is_outside_the_clone_and_carries_no_driver_definition()
    {
        var s = await PlantAsync(".git", "clean");

        Assert.False(s.Trusted.GitDir.StartsWith(s.WorkTree, StringComparison.OrdinalIgnoreCase));
        Assert.True(s.Trusted.IntegrityOk());
        var config = await File.ReadAllTextAsync(Path.Combine(s.Trusted.GitDir, "config"), Encoding.UTF8);
        Assert.DoesNotContain("filter", config, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("textconv", config, StringComparison.OrdinalIgnoreCase);
    }
}
