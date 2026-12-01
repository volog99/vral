using System.Diagnostics;
using System.Text.Json;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 7, spec §8 #21/#22/#23/#26: the exact Claude Code argument list, the inline
/// permission policy, the hardened environment, and the fail-closed adapter seam.
/// </summary>
public sealed class ClaudeCodeInvocationTests
{
    private const string PromptSentinel = "PROMPT-SENTINEL-do-not-leak-7f3a";
    private const string DotnetBuildRule = "Bash(dotnet build --no-restore)";
    private const string DotnetTestRule = "Bash(dotnet test --no-build)";

    private static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "ryzhuk-assistant-data-root");

    private static CodingTaskLimits Limits(bool allowBuildTest = false, decimal? budget = 2m) =>
        CodingTaskLimits.Default with { AllowBuildTest = allowBuildTest, MaxBudgetUsd = budget };

    private static IReadOnlyList<string> Args(CodingTaskLimits? limits = null, string? model = null) =>
        ClaudeCodeInvocation.BuildArguments(
            limits ?? Limits(),
            ClaudeCodeInvocation.BuildSettingsJson(limits ?? Limits(), DataRoot),
            model);

    private static (List<string> Allow, List<string> Deny, string DefaultMode) Policy(CodingTaskLimits limits)
    {
        using var document = JsonDocument.Parse(ClaudeCodeInvocation.BuildSettingsJson(limits, DataRoot));
        var permissions = document.RootElement.GetProperty("permissions");
        return (
            permissions.GetProperty("allow").EnumerateArray().Select(e => e.GetString()!).ToList(),
            permissions.GetProperty("deny").EnumerateArray().Select(e => e.GetString()!).ToList(),
            permissions.GetProperty("defaultMode").GetString()!);
    }

    [Fact]
    public void Args_ContainRestrictedAndExactToolsSequence()
    {
        var args = Args();

        Assert.Contains("--restricted", args);
        var tools = args.ToList().IndexOf("--tools");
        Assert.True(tools >= 0);
        Assert.Equal(
            new[] { "Read", "Edit", "Write", "Glob", "Grep", "Bash", "--safe-mode" },
            args.Skip(tools + 1).Take(7).ToArray());
        Assert.Equal("-p", args[0]);
        Assert.Equal("--strict-mcp-config", args[args.ToList().IndexOf("--safe-mode") + 1]);
    }

    [Fact]
    public void Args_ContainDontAsk_PermissionPromptsNone()
    {
        var args = Args().ToList();

        Assert.Equal("dontAsk", args[args.IndexOf("--permission-mode") + 1]);
        Assert.Equal("none", args[args.IndexOf("--permission-prompts") + 1]);
        Assert.Equal("json", args[args.IndexOf("--output-format") + 1]);
        Assert.Contains("--no-session-persistence", args);
        Assert.Contains("--disable-slash-commands", args);
        Assert.Equal(ClaudeCodeInvocation.BuildSettingsJson(Limits(), DataRoot), args[args.IndexOf("--settings") + 1]);
        Assert.Equal("40", args[args.IndexOf("--max-turns") + 1]);
    }

    [Fact]
    public void Args_BudgetAndModelAreOptionalAndInvariant()
    {
        var withBoth = Args(Limits(budget: 1.5m), "claude-sonnet-4-5").ToList();
        Assert.Equal("1.5", withBoth[withBoth.IndexOf("--max-budget-usd") + 1]);
        Assert.Equal("claude-sonnet-4-5", withBoth[withBoth.IndexOf("--model") + 1]);

        var neither = Args(Limits(budget: null)).ToList();
        Assert.DoesNotContain("--max-budget-usd", neither);
        Assert.DoesNotContain("--model", neither);
    }

    [Theory]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("a b")]
    [InlineData("m\"odel")]
    [InlineData("m;odel")]
    public void Args_RejectModelThatCouldBeAnotherFlagOrInject(string model)
    {
        Assert.Throws<ArgumentException>(() => Args(model: model));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Args_RejectNonPositiveMaxTurns(int turns)
    {
        var limits = Limits() with { MaxTurns = turns };
        Assert.Throws<ArgumentOutOfRangeException>(() => ClaudeCodeInvocation.BuildArguments(limits, "{}", null));
    }

    [Fact]
    public void Args_NeverContain_SettingSources_Bare_DangerouslySkip_BypassPermissions()
    {
        foreach (var args in new[] { Args(), Args(Limits(allowBuildTest: true), "claude-opus-4-1") })
        {
            Assert.DoesNotContain("--setting-sources", args);
            Assert.DoesNotContain("--bare", args);
            Assert.DoesNotContain("--dangerously-skip-permissions", args);
            Assert.DoesNotContain("--allow-dangerously-skip-permissions", args);
            Assert.DoesNotContain(args, a => a.Contains("bypassPermissions", StringComparison.OrdinalIgnoreCase));
        }

        Assert.DoesNotContain("bypassPermissions", ClaudeCodeInvocation.BuildSettingsJson(Limits(true), DataRoot));
    }

    [Fact]
    public void Args_NeverContainPromptText()
    {
        // The prompt is stdin-only (spec §3.3): the builder has no prompt parameter, so nothing can leak.
        var settings = ClaudeCodeInvocation.BuildSettingsJson(Limits(true), DataRoot);
        var args = ClaudeCodeInvocation.BuildArguments(Limits(true), settings, "claude-sonnet-4-5");

        Assert.DoesNotContain(args, a => a.Contains(PromptSentinel, StringComparison.Ordinal));
        Assert.DoesNotContain(PromptSentinel, settings, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_DenyWebFetchWebSearchAgentPowerShellGitPush_AndHomeClaudeSshDataRoot()
    {
        var (_, deny, defaultMode) = Policy(Limits());

        Assert.Equal("dontAsk", defaultMode);
        foreach (var rule in new[]
        {
            "WebFetch", "WebSearch", "Agent", "PowerShell", "Bash(git push*)",
            "Edit(./.git/**)", "Write(./.git/**)", "Edit(./.claude/**)", "Write(./.claude/**)",
            "Read(~/.claude/**)", "Read(~/.ssh/**)",
        })
        {
            Assert.Contains(rule, deny);
        }

        var dataRootRules = deny.Where(r => r.StartsWith("Read(//", StringComparison.Ordinal)).ToList();
        Assert.Equal(OperatingSystem.IsWindows() ? 2 : 1, dataRootRules.Count);
        Assert.All(dataRootRules, rule =>
        {
            Assert.EndsWith("/ryzhuk-assistant-data-root/**)", rule, StringComparison.Ordinal);
            Assert.DoesNotContain('\\', rule);
        });
    }

    [SkippableFact]
    public void Settings_WindowsDataRoot_DeniedInBothDriveAndPosixForms()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "drive-letter paths only exist on Windows");

        using var document = JsonDocument.Parse(ClaudeCodeInvocation.BuildSettingsJson(Limits(), @"C:\Data\Ryzhuk"));
        var deny = document.RootElement.GetProperty("permissions").GetProperty("deny")
            .EnumerateArray().Select(e => e.GetString()!).ToList();

        Assert.Contains("Read(//C:/Data/Ryzhuk/**)", deny);
        Assert.Contains("Read(//c/Data/Ryzhuk/**)", deny);
        Assert.Equal(2, deny.Count(r => r.StartsWith("Read(//", StringComparison.Ordinal)));
    }

    [Fact]
    public void Settings_AllowIsExactlyTheSpecList_AndNoAllowRuleEndsWithStar()
    {
        var (allow, _, _) = Policy(Limits());

        Assert.Equal(
            new[]
            {
                "Read(./**)", "Edit(./**)", "Write(./**)", "Glob(./**)", "Grep(./**)",
                "Bash(git status)", "Bash(git diff)", "Bash(git log)",
            },
            allow);
        Assert.All(allow, rule => Assert.False(rule.EndsWith('*'), rule));
        Assert.All(allow.Where(r => r.StartsWith("Bash(", StringComparison.Ordinal)), rule => Assert.DoesNotContain('*', rule));
        Assert.All(Policy(Limits(true)).Allow.Where(r => r.StartsWith("Bash(", StringComparison.Ordinal)), rule => Assert.DoesNotContain('*', rule));
    }

    [Fact]
    public void Settings_NeverAllowHostBuildOrTest_EvenWhenAllowBuildTestIsSet()
    {
        // SECFIX1 F4: build/test run only in the container check runner; AllowBuildTest stays a hashed field but adds no host rule.
        foreach (var limits in new[] { Limits(allowBuildTest: false), Limits(allowBuildTest: true), CodingTaskLimits.Default, CodingTaskLimits.Default with { AllowBuildTest = true }, CodingTaskLimits.Default with { MaxBudgetUsd = null } })
        {
            var policy = Policy(limits);
            Assert.DoesNotContain(policy.Allow, r => r.StartsWith("Bash(dotnet", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(policy.Allow, r => r.Contains("dotnet", StringComparison.OrdinalIgnoreCase)
                || r.Contains("build", StringComparison.OrdinalIgnoreCase) || r.Contains("test", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(DotnetBuildRule, policy.Allow);
            Assert.DoesNotContain(DotnetTestRule, policy.Allow);
            Assert.DoesNotContain(policy.Allow, r => r.Contains("git add", StringComparison.Ordinal) || r.Contains("git commit", StringComparison.Ordinal));
        }

        Assert.Equal(Policy(Limits(allowBuildTest: false)).Allow, Policy(Limits(allowBuildTest: true)).Allow);
    }

    [Fact]
    public void Settings_DenyCoversGitDirectoryCaseVariants()
    {
        // SECFIX1 F5: the rules are matched case-sensitively while the Windows filesystem is not.
        foreach (var limits in new[] { Limits(), CodingTaskLimits.Default })
        {
            var (_, deny, _) = Policy(limits);
            var spellings = Enumerable.Range(0, 8)
                .Select(mask => "." + ((mask & 1) != 0 ? 'G' : 'g') + ((mask & 2) != 0 ? 'I' : 'i') + ((mask & 4) != 0 ? 'T' : 't'))
                .ToList();
            spellings.AddRange(spellings.Select(name => name + ".").ToArray());
            spellings.Add("GIT~1");
            Assert.Equal(8 + 8 + 1, spellings.Distinct(StringComparer.Ordinal).Count());
            foreach (var spelling in spellings)
            {
                Assert.Contains($"Edit(./{spelling}/**)", deny);
                Assert.Contains($"Write(./{spelling}/**)", deny);
                Assert.Contains($"Edit(./{spelling})", deny);
                Assert.Contains($"Write(./{spelling})", deny);
            }
        }
    }

    [Theory]
    [InlineData(".gitmodules")]
    [InlineData(".GITMODULES")]
    [InlineData(".GitModules")]
    [InlineData(".gItMoDuLeS")]
    [InlineData(".gitmodules.")]
    [InlineData(".gitmodules ")]
    [InlineData(".GitModules::$DATA")]
    [InlineData("GITMOD~1")]
    [InlineData("gitmod~1")]
    [InlineData("GitMod~1")]
    public void Settings_DenyEditAndWriteOfGitmodulesInEverySpelling(string spelling)
    {
        // SECFIX1 review: an agent-written .gitmodules ('ignore=none') overrides diff.ignoreSubmodules=all. Rules match case-sensitively.
        foreach (var limits in new[] { Limits(), CodingTaskLimits.Default })
        {
            var (_, deny, _) = Policy(limits);
            foreach (var tool in new[] { "Edit", "Write" })
            {
                Assert.Contains(deny, rule => RuleMatches(rule, tool, "./" + spelling));
            }
        }
    }

    [Fact]
    public void Settings_DenyOfGitmodulesDoesNotBlockOrdinaryGitFiles()
    {
        var (_, deny, _) = Policy(Limits());
        foreach (var name in new[] { ".gitignore", ".gitattributes", ".github/workflows/ci.yml", "gitmodules.md", "src/.gitmodules" })
        {
            foreach (var tool in new[] { "Edit", "Write" })
            {
                Assert.DoesNotContain(deny, rule => RuleMatches(rule, tool, "./" + name));
            }
        }
    }

    /// <summary>Minimal gitignore-style matcher for the rules under test: <c>[xX]</c> classes and <c>*</c> only, case-sensitive.</summary>
    private static bool RuleMatches(string rule, string tool, string path)
    {
        if (!rule.StartsWith(tool + "(", StringComparison.Ordinal) || !rule.EndsWith(')'))
        {
            return false;
        }

        var pattern = rule[(tool.Length + 1)..^1];
        var regex = new System.Text.StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '[')
            {
                var end = pattern.IndexOf(']', i);
                regex.Append(pattern, i, end - i + 1);
                i = end;
            }
            else if (pattern[i] == '*')
            {
                regex.Append(".*");
            }
            else
            {
                regex.Append(System.Text.RegularExpressions.Regex.Escape(pattern[i].ToString()));
            }
        }

        regex.Append('$');
        return System.Text.RegularExpressions.Regex.IsMatch(path, regex.ToString(), System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/data")]
    [InlineData("/data/with*glob")]
    [InlineData("/data/with[bracket")]
    [InlineData("/data/with?mark")]
    [InlineData("/data/with{brace")]
    public void Settings_RejectUnusableDataRoot(string dataRoot)
    {
        Assert.Throws<ArgumentException>(() => ClaudeCodeInvocation.BuildSettingsJson(Limits(), dataRoot));
    }

    [Fact]
    public void Environment_HasHardenedGitAndAutoupdaterOff_NoApiKeys()
    {
        var emptyGitConfig = Path.Combine(Path.GetTempPath(), "empty-gitconfig");
        var profile = CodingAgentTaskEnvironment.RealUserProfile();

        // Simulate an inherited environment that carries credentials; psi.Environment is a copy of the
        // process environment, so nothing in the test process itself is mutated.
        var psi = new ProcessStartInfo("claude");
        foreach (var (name, value) in new[]
        {
            ("ANTHROPIC_API_KEY", "x"), ("ANTHROPIC_AUTH_TOKEN", "x"), ("CLAUDE_CODE_OAUTH_TOKEN", "x"),
            ("APPDATA", "x"), ("LOCALAPPDATA", "x"), ("GIT_CONFIG_GLOBAL", "evil"), ("GIT_CONFIG_COUNT", "1"),
            ("DATABASE_URL", "x"), ("SSH_AUTH_SOCK", "x"),
        })
        {
            psi.Environment[name] = value;
        }

        ProcessEnvironmentAllowlist.Apply(psi, profile);
        foreach (var (name, value) in CodingAgentTaskEnvironment.Build(DataRoot, emptyGitConfig, AgentGitDir, AgentWorkTree, BaseSha))
        {
            psi.Environment[name] = value;
        }

        foreach (var forbidden in new[]
        {
            "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN", "APPDATA", "LOCALAPPDATA",
            "DATABASE_URL", "SSH_AUTH_SOCK",
        })
        {
            Assert.False(psi.Environment.ContainsKey(forbidden), forbidden);
        }

        Assert.Equal(profile, psi.Environment["USERPROFILE"]);
        Assert.Equal(profile, psi.Environment["HOME"]);
        Assert.Equal("1", psi.Environment["NoDefaultCurrentDirectoryInExePath"]);
        Assert.Equal("1", psi.Environment["DISABLE_AUTOUPDATER"]);
        Assert.Equal("1", psi.Environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal(emptyGitConfig, psi.Environment["GIT_CONFIG_GLOBAL"]);
        Assert.NotEqual("1", psi.Environment["GIT_CONFIG_COUNT"]); // the inherited "1" is replaced by the hardening overrides
        Assert.DoesNotContain("evil", psi.Environment.Values);
        Assert.Equal("Ryzhuk coding task", psi.Environment["GIT_AUTHOR_NAME"]);
        Assert.Equal("Ryzhuk coding task", psi.Environment["GIT_COMMITTER_NAME"]);
        Assert.Equal("coding-task@localhost", psi.Environment["GIT_AUTHOR_EMAIL"]);
        Assert.Equal("coding-task@localhost", psi.Environment["GIT_COMMITTER_EMAIL"]);
        // GIT_CONFIG_KEY_i names a git config key, not a credential.
        Assert.All(psi.Environment.Keys.Where(n => !n.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)), name => Assert.False(
            name.Contains("KEY", StringComparison.OrdinalIgnoreCase) || name.Contains("TOKEN", StringComparison.OrdinalIgnoreCase), name));
    }

    [Fact]
    public void Environment_CarriesEveryGitConfigOverride_ForTheClaudeChild()
    {
        // SECFIX1 F5: production values, no test double; the child's own 'git status|diff|log' must not obey a planted repo config.
        var environment = CodingAgentTaskEnvironment.Build(DataRoot, Path.Combine(Path.GetTempPath(), "empty-gitconfig"), AgentGitDir, AgentWorkTree, BaseSha);

        var count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        var configured = Enumerable.Range(0, count)
            .ToDictionary(i => environment[$"GIT_CONFIG_KEY_{i}"], i => environment[$"GIT_CONFIG_VALUE_{i}"], StringComparer.Ordinal);

        Assert.False(environment.ContainsKey($"GIT_CONFIG_KEY_{count}"), "no stray entry beyond GIT_CONFIG_COUNT");
        Assert.Equal("false", configured["core.fsmonitor"]);
        Assert.False(configured.ContainsKey("diff.external"), "diff.external= would make every plain 'git diff' of the child fail (exit 128)");
        Assert.Equal("false", configured["log.showSignature"]);
        Assert.Equal(AgentGitDir, environment["GIT_DIR"]);
        Assert.Equal(AgentWorkTree, environment["GIT_WORK_TREE"]);
        Assert.Equal(BaseSha, environment["GIT_ATTR_SOURCE"]);
        Assert.Equal("1", environment["GIT_ATTR_NOSYSTEM"]);
        Assert.Equal("", configured["core.sshCommand"]);
        Assert.Equal("cat", configured["core.pager"]);
        Assert.Equal("true", configured["core.editor"]);
        Assert.True(Directory.Exists(configured["core.hooksPath"]));
        Assert.Empty(Directory.EnumerateFileSystemEntries(configured["core.hooksPath"]));
        Assert.Equal("1", environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal("0", environment["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
    }

    [Fact]
    public void Environment_RejectsBlankGitConfigPathGitDirOrWorkTree()
    {
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, " ", AgentGitDir, AgentWorkTree, BaseSha));
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, "x", " ", AgentWorkTree, BaseSha));
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, "x", AgentGitDir, " ", BaseSha));
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, "x", AgentGitDir, AgentWorkTree, " "));
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, "x", AgentGitDir, AgentWorkTree, "main"));
        Assert.Throws<ArgumentException>(() => CodingAgentTaskEnvironment.Build(DataRoot, "x", AgentGitDir, AgentWorkTree, "4b825dc642cb6eb9a060e54bf8d69288fbee490"));
    }

    private const string BaseSha = "0123456789abcdef0123456789abcdef01234567";
    private static readonly string AgentGitDir = Path.Combine(Path.GetTempPath(), "task", "trusted.git");
    private static readonly string AgentWorkTree = Path.Combine(Path.GetTempPath(), "task", "clone");

    [Fact]
    public async Task ClaudeAdapter_WithRunner_DelegatesAfterValidation_NoRunner_StaysNotConfigured()
    {
        var runner = new RecordingRunner();
        ICodingAgentProviderAdapter configured = new CodingAgentCliAdapter.ClaudeCodeAdapter(
            new NeverExecutor(), new NullLocator(), taskRunner: runner);

        var ok = await configured.RunTaskAsync(ValidRequest(), CancellationToken.None);
        Assert.True(ok.Started);
        Assert.Equal(1, runner.Calls);

        var invalid = await configured.RunTaskAsync(ValidRequest() with { TaskId = "../escape" }, CancellationToken.None);
        Assert.Equal("task_id_invalid", invalid.ErrorCode);
        Assert.Equal(1, runner.Calls); // validation failed before the runner was reached

        ICodingAgentProviderAdapter unconfigured = new CodingAgentCliAdapter.ClaudeCodeAdapter();
        Assert.Equal("approved_worktree_runner_not_configured", (await unconfigured.RunTaskAsync(ValidRequest(), CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task CodexAdapter_RunTask_StillNotConfigured()
    {
        ICodingAgentProviderAdapter adapter = new CodingAgentCliAdapter.OpenAiCodexAdapter();
        var result = await adapter.RunTaskAsync(ValidRequest(), CancellationToken.None);

        Assert.False(result.Started);
        Assert.Equal("approved_worktree_runner_not_configured", result.ErrorCode);
    }

    private static CodingAgentTaskRequest ValidRequest() => new(
        "task-bridge-test",
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ryzhuk-assistant-test-worktree")),
        "Do a thing",
        CodingAgentTaskMode.ApprovedCodeChange,
        TimeSpan.FromMinutes(1),
        4_000);

    private sealed class RecordingRunner : ICodingTaskRunner
    {
        public int Calls { get; private set; }

        public Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new CodingAgentTaskResult(
                request.TaskId, CodingAgentProvider.ClaudeCode, true, true, false, 0, "", null, TimeSpan.Zero));
        }
    }

    private sealed class NeverExecutor : ICodingAgentProcessExecutor
    {
        public Task<Ryzhuk.Assistant.Core.Broker.SafeProcessResult> RunAsync(
            string executable, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout,
            CancellationToken cancellationToken, int maxOutputCharacters, string userHomeDirectory,
            string? standardInput = null, IReadOnlyDictionary<string, string>? extraEnvironment = null, bool requireJob = false) =>
            throw new InvalidOperationException("must not start a process");
    }

    private sealed class NullLocator : ICodingAgentExecutableLocator
    {
        public string? Resolve(string executableName) => null;
    }
}
