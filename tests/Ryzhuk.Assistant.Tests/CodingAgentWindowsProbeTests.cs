using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-003a: Windows executable resolution, cmd.exe wrapping of npm .cmd shims, real
/// `claude auth status --json` schema handling and fail-closed probe behaviour. Everything
/// runs on fakes; no test starts a real claude/codex process.
/// </summary>
public sealed class CodingAgentWindowsProbeTests
{
    private const string Root = @"C:\fake";
    private const string NpmDir = @"C:\fake\npm";
    private const string SysDir = @"C:\fake\sys32";
    private const string CmdExe = @"C:\fake\sys32\cmd.exe";
    private const string ClaudeCmd = @"C:\fake\npm\claude.cmd";

    // Fake identifying values; they must never reach a status, serialized payload or assertion text.
    private const string PiiEmail = "pii-email-marker@example.invalid";
    private const string PiiOrgId = "pii-org-id-marker";
    private const string PiiOrgName = "pii-org-name-marker";
    private const string PiiDir = "pii-dir-marker";

    private const string RealSchemaJson =
        "{\"loggedIn\":true,\"authMethod\":\"claude.ai\",\"apiProvider\":\"firstParty\",\"analyticsDisabled\":false," +
        "\"projectsDirectory\":\"/" + PiiDir + "/projects\",\"configDirectory\":\"/" + PiiDir + "/config\"," +
        "\"email\":\"" + PiiEmail + "\",\"orgId\":\"" + PiiOrgId + "\",\"orgName\":\"" + PiiOrgName + "\"," +
        "\"subscriptionType\":\"max\"}";

    private static string P(string dir, string name) => dir + @"\" + name;

    private static SafeProcessResult Ok(string stdout) => new(true, 0, stdout, string.Empty, TimeSpan.Zero, null);

    // ---- resolver -----------------------------------------------------------------------

    private static string? Resolve(string name, string? path, string? pathExt, bool windows, params string[] existing)
    {
        var files = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        return CodingAgentExecutableResolver.Resolve(name, path, pathExt, windows, files.Contains);
    }

    [Fact]
    public void Windows_resolver_ignores_extensionless_shim_and_ps1_and_picks_cmd()
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        var resolved = Resolve("claude", NpmDir, ".COM;.EXE;.BAT;.CMD;.PS1", true,
            P(NpmDir, "claude"), P(NpmDir, "claude.cmd"), P(NpmDir, "claude.ps1"));

        Assert.Equal(ClaudeCmd, resolved);
    }

    [Fact]
    public void Windows_resolver_returns_null_when_only_extensionless_or_ps1_exist()
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        Assert.Null(Resolve("claude", NpmDir, null, true,
            P(NpmDir, "claude"), P(NpmDir, "claude.ps1")));
    }

    [Fact]
    public void Windows_resolver_prefers_exe_over_cmd_in_the_same_directory()
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        var resolved = Resolve("claude", NpmDir, ".CMD;.EXE", true,
            P(NpmDir, "claude.cmd"), P(NpmDir, "claude.exe"));
        // PATHEXT order wins inside the allowlist...
        Assert.Equal(ClaudeCmd, resolved);

        // ...and the default order (no PATHEXT) is .exe first.
        var defaultOrder = Resolve("claude", NpmDir, null, true,
            P(NpmDir, "claude.cmd"), P(NpmDir, "claude.exe"));
        Assert.Equal(P(NpmDir, "claude.exe"), defaultOrder);
    }

    [Fact]
    public void Resolver_skips_relative_and_parent_segment_path_entries()
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        var evil = Root + @"\a\..\npm";
        var path = string.Join(Path.PathSeparator, "relative-dir", ".", evil);

        Assert.Null(Resolve("claude", path, null, true, P(NpmDir, "claude.exe")));
    }

    [Theory]
    [InlineData("..\\claude")]
    [InlineData("../claude")]
    [InlineData("sub/claude")]
    [InlineData("claude.cmd")]
    [InlineData("")]
    public void Resolver_rejects_names_that_are_not_plain_identifiers(string name)
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        Assert.Null(Resolve(name, NpmDir, null, true, P(NpmDir, "claude.exe"), P(NpmDir, "claude.cmd")));
    }

    [Fact]
    public void Resolver_result_is_absolute_and_directly_inside_a_path_directory()
    {
        if (!OperatingSystem.IsWindows())
            return; // PATH semantics under test are Windows-specific

        var resolved = Resolve("claude", NpmDir + Path.DirectorySeparatorChar, null, true, P(NpmDir, "claude.exe"));

        Assert.NotNull(resolved);
        Assert.True(Path.IsPathFullyQualified(resolved));
        Assert.Equal(NpmDir, Path.GetDirectoryName(resolved));
    }

    [Fact]
    public void Non_windows_resolver_keeps_bare_name()
    {
        if (OperatingSystem.IsWindows())
            return; // file-name case/separator semantics differ; covered by the Windows tests above

        Assert.Equal("/fake/npm/claude", Resolve("claude", "/fake/npm", null, false, "/fake/npm/claude"));
    }

    // ---- launch planner -----------------------------------------------------------------

    [Fact]
    public void Cmd_wrapping_produces_exactly_the_expected_cmd_exe_argv()
    {
        var version = CodingAgentLaunchPlanner.Plan(ClaudeCmd, ["--version"], true, SysDir);
        var auth = CodingAgentLaunchPlanner.Plan(ClaudeCmd, ["auth", "status", "--json"], true, SysDir);

        Assert.NotNull(version);
        Assert.Equal(CmdExe, version.Executable);
        Assert.Equal(new[] { "/d", "/s", "/c", ClaudeCmd, "--version" }, version.Arguments);
        Assert.NotNull(auth);
        Assert.Equal(CmdExe, auth.Executable);
        Assert.Equal(new[] { "/d", "/s", "/c", ClaudeCmd, "auth", "status", "--json" }, auth.Arguments);
    }

    [Fact]
    public void Exe_target_is_launched_directly_without_a_shell()
    {
        var exe = P(NpmDir, "claude.exe");
        var launch = CodingAgentLaunchPlanner.Plan(exe, ["--version"], true, SysDir);

        Assert.NotNull(launch);
        Assert.Equal(exe, launch.Executable);
        Assert.Equal(new[] { "--version" }, launch.Arguments);
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("claude.ps1")]
    [InlineData("claude.vbs")]
    public void Windows_planner_refuses_extensionless_and_non_allowlisted_targets(string fileName)
    {
        Assert.Null(CodingAgentLaunchPlanner.Plan(P(NpmDir, fileName), ["--version"], true, SysDir));
    }

    [Theory]
    [InlineData("&")]
    [InlineData("|")]
    [InlineData("<")]
    [InlineData(">")]
    [InlineData("^")]
    [InlineData("%")]
    [InlineData("\"")]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData(" ")]
    [InlineData(",")]
    [InlineData(";")]
    [InlineData("=")]
    [InlineData("!")]
    [InlineData("(")]
    [InlineData(")")]
    [InlineData("é")]
    public void Cmd_metacharacters_in_script_path_are_rejected(string bad)
    {
        var path = P(NpmDir, "cl" + bad + "aude.cmd");
        Assert.Null(CodingAgentLaunchPlanner.Plan(path, ["--version"], true, SysDir));
    }

    [Theory]
    [InlineData("--version&calc")]
    [InlineData("a|b")]
    [InlineData("a>b")]
    [InlineData("%PATH%")]
    [InlineData("a\"b")]
    [InlineData("a\nb")]
    [InlineData("a,b")]
    [InlineData("a;b")]
    [InlineData("a=b")]
    [InlineData("a!b")]
    [InlineData("a(b")]
    [InlineData("a)b")]
    public void Cmd_metacharacters_in_arguments_are_rejected(string bad)
    {
        Assert.Null(CodingAgentLaunchPlanner.Plan(ClaudeCmd, [bad], true, SysDir));
    }

    [Theory]
    [InlineData(@"\\server\share\claude.cmd")]
    [InlineData(@"\\server\share\claude.exe")]
    [InlineData(@"\\?\C:\fake\npm\claude.cmd")]
    [InlineData(@"\\.\C:\fake\npm\claude.exe")]
    [InlineData("//server/share/claude.cmd")]
    [InlineData(@"\fake\npm\claude.cmd")]
    public void Planner_rejects_unc_device_and_non_drive_rooted_paths(string path)
    {
        Assert.Null(CodingAgentLaunchPlanner.Plan(path, ["--version"], true, SysDir));
    }

    [Fact]
    public void Resolver_skips_unc_and_device_path_entries()
    {
        if (!OperatingSystem.IsWindows())
            return;

        foreach (var entry in new[] { @"\\server\share", @"\\?\C:\fake\npm", @"\\.\C:\fake\npm", "//server/share" })
            Assert.Null(Resolve("claude", entry, null, true, entry + @"\claude.exe", entry + @"\claude.cmd"));
    }

    [Fact]
    public void Pathext_with_only_disallowed_extensions_falls_back_to_the_allowlist()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var resolved = Resolve("claude", NpmDir, ".PS1;.VBS;.JS;.COM", true, P(NpmDir, "claude.exe"), P(NpmDir, "claude.vbs"));
        Assert.Equal(P(NpmDir, "claude.exe"), resolved);
        Assert.Null(Resolve("claude", NpmDir, ".PS1;.VBS", true, P(NpmDir, "claude.vbs"), P(NpmDir, "claude.ps1")));
    }

    [Theory]
    [InlineData("C:\\Users\\someone\\bin\\claude 2.1.287")]
    [InlineData("/home/user/.claude/versions/2.1.287")]
    [InlineData("claude: error at C:\\Users\\x")]
    [InlineData("2.1.287 <script>")]
    public async Task Path_like_or_odd_version_banner_is_unsupported(string banner)
    {
        var executor = new RecordingExecutor(Ok(banner));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Unsupported, status.Availability);
        Assert.Null(status.Version);
        Assert.Single(executor.Calls);
    }

    [Fact]
    public async Task Probe_uses_system_directory_as_working_directory()
    {
        if (!OperatingSystem.IsWindows())
            return; // Environment.SystemDirectory is a Windows concept

        var systemDirectory = Environment.SystemDirectory;
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok("{\"loggedIn\":true}"));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, systemDirectory);

        await adapter.GetStatusAsync(CancellationToken.None);

        Assert.All(executor.WorkingDirectories, d => Assert.Equal(systemDirectory, d));
        Assert.NotEqual(AppContext.BaseDirectory, executor.WorkingDirectories[0]);
    }

    [Fact]
    public void Probe_extra_environment_disables_cwd_lookup_and_never_carries_appdata()
    {
        var env = CodingAgentProbeEnvironment.ExtraEnvironment;

        Assert.Equal("1", env["NoDefaultCurrentDirectoryInExePath"]);
        Assert.DoesNotContain(env.Keys, k => string.Equals(k, "APPDATA", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Planner_rejects_relative_and_parent_segment_paths()
    {
        Assert.Null(CodingAgentLaunchPlanner.Plan("claude.cmd", ["--version"], true, SysDir));
        Assert.Null(CodingAgentLaunchPlanner.Plan(Root + @"\x\..\claude.cmd", ["--version"], true, SysDir));
    }

    // ---- adapter ------------------------------------------------------------------------

    [Fact]
    public async Task Adapter_runs_cmd_shim_through_cmd_exe_with_fixed_arguments()
    {
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)\r\n"), Ok(RealSchemaJson));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Available, status.Availability);
        Assert.Equal("2.1.287 (Claude Code)", status.Version);
        Assert.Equal(2, executor.Calls.Count);
        Assert.All(executor.Calls, c => Assert.Equal(CmdExe, c.Executable));
        Assert.Equal(new[] { "/d", "/s", "/c", ClaudeCmd, "--version" }, executor.Calls[0].Arguments);
        Assert.Equal(new[] { "/d", "/s", "/c", ClaudeCmd, "auth", "status", "--json" }, executor.Calls[1].Arguments);
    }

    [Fact]
    public async Task Adapter_never_launches_an_extensionless_shim_on_windows()
    {
        var executor = new RecordingExecutor();
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(
            executor, new FixedLocator(P(NpmDir, "claude")), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Adapter_with_unsafe_cmd_path_fails_closed_without_starting_a_process()
    {
        var executor = new RecordingExecutor();
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(
            executor, new FixedLocator(P(NpmDir, "cl&ude.cmd")), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Real_claude_schema_surfaces_only_non_identifying_fields_and_drops_pii()
    {
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok(RealSchemaJson));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Available, status.Availability);
        Assert.Equal("claude.ai", status.AuthMethod);
        Assert.Equal("firstParty", status.ApiProvider);
        Assert.Equal("max", status.SubscriptionType);

        var serialized = JsonSerializer.Serialize(status) + status;
        foreach (var marker in new[] { PiiEmail, PiiOrgId, PiiOrgName, PiiDir })
            Assert.DoesNotContain(marker, serialized);

        var properties = typeof(CodingAgentProviderStatus).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToArray();
        foreach (var forbidden in new[] { "email", "orgid", "orgname", "projectsdirectory", "configdirectory" })
            Assert.DoesNotContain(forbidden, properties);
    }

    [Fact]
    public async Task Logged_out_real_schema_maps_to_auth_required_without_fields()
    {
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok("{\"loggedIn\":false,\"email\":\"" + PiiEmail + "\"}"));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.AuthRequired, status.Availability);
        Assert.Null(status.AuthMethod);
        Assert.DoesNotContain(PiiEmail, JsonSerializer.Serialize(status));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"loggedIn\"")]
    [InlineData("{\"loggedIn\":\"true\"}")]
    [InlineData("{\"loggedIn\":1}")]
    [InlineData("{\"loggedIn\":null}")]
    [InlineData("{not json")]
    [InlineData("")]
    public async Task Unknown_or_malformed_auth_json_is_never_authenticated(string authJson)
    {
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok(authJson));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.NotEqual(CodingAgentAvailability.Available, status.Availability);
        Assert.Equal(CodingAgentAvailability.Unsupported, status.Availability);
        Assert.Equal("auth_state_unknown", status.DetailCode);
    }

    [Fact]
    public async Task Auth_labels_with_unexpected_characters_are_dropped()
    {
        var json = "{\"loggedIn\":true,\"authMethod\":\"a@b.example\",\"apiProvider\":\"" + new string('x', 65) + "\",\"subscriptionType\":\"pro\"}";
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok(json));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Available, status.Availability);
        Assert.Null(status.AuthMethod);
        Assert.Null(status.ApiProvider);
        Assert.Equal("pro", status.SubscriptionType);
    }

    [Fact]
    public async Task Missing_codex_executable_reports_missing_without_probing_or_throwing()
    {
        var executor = new RecordingExecutor();
        var adapter = new CodingAgentCliAdapter.OpenAiCodexAdapter(executor, new FixedLocator(null), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Missing, status.Availability);
        Assert.Equal("executable_not_found", status.DetailCode);
        Assert.Null(status.Version);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Missing_executable_is_reported_through_status_service_for_both_providers()
    {
        var executor = new RecordingExecutor();
        var service = new CodingAgentStatusService(
        [
            new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(null)),
            new CodingAgentCliAdapter.OpenAiCodexAdapter(executor, new FixedLocator(null)),
        ]);

        var statuses = await service.GetStatusesAsync();

        Assert.All(statuses, s => Assert.Equal(CodingAgentAvailability.Missing, s.Availability));
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Version_timeout_is_an_error_and_auth_is_not_probed()
    {
        var timeout = new SafeProcessResult(true, null, string.Empty, string.Empty, TimeSpan.FromSeconds(8), "timeout (8s)");
        var executor = new RecordingExecutor(timeout);
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Single(executor.Calls);
        Assert.Equal(TimeSpan.FromSeconds(8), executor.Timeouts[0]);
    }

    [Fact]
    public async Task Auth_timeout_is_an_error_not_auth_required()
    {
        var timeout = new SafeProcessResult(true, null, "{\"loggedIn\":true}", string.Empty, TimeSpan.FromSeconds(8), "timeout (8s)");
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), timeout);
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Equal(TimeSpan.FromSeconds(8), executor.Timeouts[1]);
    }

    [Fact]
    public async Task Cancellation_is_propagated_to_the_executor_and_surfaces_as_cancellation()
    {
        var executor = new RecordingExecutor();
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.GetStatusAsync(cts.Token));
    }

    [Fact]
    public async Task Oversized_version_output_is_rejected_fail_closed()
    {
        var executor = new RecordingExecutor(Ok(new string('9', 16_000)));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Null(status.Version);
        Assert.Single(executor.Calls);
    }

    [Fact]
    public async Task Oversized_auth_output_is_rejected_even_if_it_starts_like_valid_json()
    {
        var padded = "{\"loggedIn\":true,\"x\":\"" + new string('a', 16_000) + "\"}";
        var executor = new RecordingExecutor(Ok("2.1.287 (Claude Code)"), Ok(padded[..16_000]));
        var adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter(executor, new FixedLocator(ClaudeCmd), true, SysDir);

        var status = await adapter.GetStatusAsync(CancellationToken.None);

        Assert.Equal(CodingAgentAvailability.Error, status.Availability);
        Assert.Equal(16_000, executor.MaxOutputs[1]);
    }

    private sealed class FixedLocator(string? path) : ICodingAgentExecutableLocator
    {
        public string? Resolve(string executableName) => path;
    }

    private sealed class RecordingExecutor(params SafeProcessResult[] results) : ICodingAgentProcessExecutor
    {
        private readonly Queue<SafeProcessResult> _results = new(results);
        public List<(string Executable, string[] Arguments)> Calls { get; } = [];
        public List<TimeSpan> Timeouts { get; } = [];
        public List<int> MaxOutputs { get; } = [];
        public List<string> WorkingDirectories { get; } = [];

        public Task<SafeProcessResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            int maxOutputCharacters,
            string userHomeDirectory,
            string? standardInput = null,
            IReadOnlyDictionary<string, string>? extraEnvironment = null,
            bool requireJob = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((executable, arguments.ToArray()));
            Timeouts.Add(timeout);
            WorkingDirectories.Add(workingDirectory);
            MaxOutputs.Add(maxOutputCharacters);
            return Task.FromResult(_results.Dequeue());
        }
    }
}
