using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>
/// Initial read-only bridge for installed coding-agent CLIs. Status probes use fixed
/// argument lists, bounded process execution, the existing environment allowlist, and
/// never return raw CLI output. Code-changing task execution intentionally remains
/// blocked until the trusted approval/worktree runner is connected.
/// </summary>
public abstract class CodingAgentCliAdapter : ICodingAgentProviderAdapter
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);
    private const int ProbeOutputLimit = 16_000;
    private readonly string _executableName;
    private readonly string _authCommand;
    private readonly string[] _authArguments;
    private readonly bool _authRequiresJsonLoggedIn;
    private readonly Func<string, string?> _versionParser;
    private readonly ICodingAgentProcessExecutor _processExecutor;
    private readonly ICodingAgentExecutableLocator _executableLocator;
    private readonly bool _isWindows;
    private readonly string _systemDirectory;
    private readonly ICodingTaskRunner? _taskRunner;

    protected CodingAgentCliAdapter(
        CodingAgentProvider provider,
        string executableName,
        string authCommand,
        string[] authArguments,
        bool authRequiresJsonLoggedIn,
        Func<string, string?> versionParser,
        ICodingAgentProcessExecutor processExecutor,
        ICodingAgentExecutableLocator executableLocator,
        bool? isWindows = null,
        string? systemDirectory = null,
        ICodingTaskRunner? taskRunner = null)
    {
        Provider = provider;
        _taskRunner = taskRunner;
        _executableName = executableName;
        _authCommand = authCommand;
        _authArguments = authArguments;
        _authRequiresJsonLoggedIn = authRequiresJsonLoggedIn;
        _versionParser = versionParser;
        _processExecutor = processExecutor;
        _executableLocator = executableLocator;
        _isWindows = isWindows ?? OperatingSystem.IsWindows();
        _systemDirectory = systemDirectory ?? Environment.SystemDirectory;
    }

    public CodingAgentProvider Provider { get; }

    /// <summary>
    /// Neutral working directory. The user-writable app base directory must not be the cwd: cmd.exe
    /// and the npm shim's bare <c>node</c> lookup search the cwd first, so a planted node.exe there
    /// would run. On Windows this is the system directory (see also NoDefaultCurrentDirectoryInExePath
    /// in <see cref="CodingAgentProbeEnvironment"/>).
    /// </summary>
    private string WorkingDirectory =>
        _isWindows && Directory.Exists(_systemDirectory) ? _systemDirectory : AppContext.BaseDirectory;

    public async Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var executable = _executableLocator.Resolve(_executableName);
        if (executable is null)
            return CodingAgentProviderStatus.Missing(Provider);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home) || !Directory.Exists(home))
            return CodingAgentProviderStatus.Error(Provider);

        // Fixed, code-constant argument lists only; nothing here is derived from request input.
        var versionLaunch = CodingAgentLaunchPlanner.Plan(executable, ["--version"], _isWindows, _systemDirectory);
        var authLaunch = CodingAgentLaunchPlanner.Plan(
            executable, new[] { _authCommand }.Concat(_authArguments).ToArray(), _isWindows, _systemDirectory);
        if (versionLaunch is null || authLaunch is null)
            return CodingAgentProviderStatus.Error(Provider); // unlaunchable/unsafe target: fail closed

        var versionResult = await _processExecutor.RunAsync(
            versionLaunch.Executable,
            versionLaunch.Arguments,
            WorkingDirectory,
            ProbeTimeout,
            cancellationToken,
            ProbeOutputLimit,
            home).ConfigureAwait(false);

        // ExitCode is null on timeout/cancellation; output at the cap may have been truncated.
        if (!versionResult.Started || versionResult.ExitCode != 0 || IsOversized(versionResult))
            return CodingAgentProviderStatus.Error(Provider);

        var version = _versionParser(versionResult.Stdout);
        if (string.IsNullOrWhiteSpace(version))
            return CodingAgentProviderStatus.Unsupported(Provider);

        // Auth output is deliberately parsed in memory and never included in a status,
        // exception, audit message, or log. Environment API keys are removed by the
        // existing process allowlist; this probe checks the CLI's persisted sign-in.
        var authResult = await _processExecutor.RunAsync(
            authLaunch.Executable,
            authLaunch.Arguments,
            WorkingDirectory,
            ProbeTimeout,
            cancellationToken,
            ProbeOutputLimit,
            home).ConfigureAwait(false);

        if (!authResult.Started || authResult.ExitCode is null || IsOversized(authResult))
            return CodingAgentProviderStatus.Error(Provider);

        if (_authRequiresJsonLoggedIn)
        {
            if (authResult.ExitCode != 0)
                return CodingAgentProviderStatus.AuthRequired(Provider);

            return MapClaudeAuthJson(authResult.Stdout, version);
        }

        return authResult.ExitCode switch
        {
            0 => new CodingAgentProviderStatus(Provider, CodingAgentAvailability.Available, version),
            1 => CodingAgentProviderStatus.AuthRequired(Provider),
            _ => CodingAgentProviderStatus.Unsupported(Provider)
        };
    }

    private static bool IsOversized(SafeProcessResult result) =>
        result.Stdout.Length >= ProbeOutputLimit || result.Stderr.Length >= ProbeOutputLimit;

    /// <summary>
    /// Claude Code 2.1.x <c>auth status --json</c> emits loggedIn, authMethod, apiProvider,
    /// analyticsDisabled, projectsDirectory, configDirectory, email, orgId, orgName and
    /// subscriptionType. Only loggedIn plus the three non-identifying fields are read; the
    /// identifying ones (email, orgId, orgName, directories) are never touched or kept.
    /// </summary>
    private CodingAgentProviderStatus MapClaudeAuthJson(string json, string version)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("loggedIn", out var loggedIn) ||
                loggedIn.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return CodingAgentProviderStatus.AuthUnknown(Provider);

            if (!loggedIn.GetBoolean())
                return CodingAgentProviderStatus.AuthRequired(Provider);

            return new CodingAgentProviderStatus(
                Provider,
                CodingAgentAvailability.Available,
                version,
                AuthMethod: SafeLabel(root, "authMethod"),
                ApiProvider: SafeLabel(root, "apiProvider"),
                SubscriptionType: SafeLabel(root, "subscriptionType"));
        }
        catch (JsonException)
        {
            return CodingAgentProviderStatus.AuthUnknown(Provider);
        }
    }

    private static string? SafeLabel(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
            return null;
        var value = element.GetString();
        return value is { Length: > 0 and <= 64 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '-')
            ? value
            : null;
    }

    public Task<CodingAgentTaskResult> RunTaskAsync(
        CodingAgentTaskRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // This fail-closed response is intentional: provider presence is not permission
        // to read/write a repository. Without a trusted runner (owner approval, repository scope,
        // disposable clone) no prompt is executed; with one, only a validated request is delegated.
        var valid = CodingAgentTaskRequestValidator.TryValidate(request, out var validationError);
        if (valid && _taskRunner is not null)
            return _taskRunner.RunTaskAsync(request, cancellationToken);

        var errorCode = valid ? "approved_worktree_runner_not_configured" : validationError;

        return Task.FromResult(new CodingAgentTaskResult(
            request?.TaskId ?? string.Empty,
            Provider,
            Started: false,
            Completed: false,
            Cancelled: false,
            ExitCode: null,
            Output: string.Empty,
            ErrorCode: errorCode,
            Duration: TimeSpan.Zero));
    }

    protected static string? ParseFirstLine(string output)
    {
        var line = output.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        // Version is surfaced to the API/UI: keep only a short plain banner such as
        // "2.1.287 (Claude Code)"; path-like or otherwise odd lines are treated as unsupported.
        return line is { Length: > 0 and <= 64 } && line.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '(' or ')' or '+' or '-')
            ? line
            : null;
    }

    public sealed class ClaudeCodeAdapter : CodingAgentCliAdapter
    {
        public ClaudeCodeAdapter()
            : this(new SafeCodingAgentProcessExecutor(), new PathCodingAgentExecutableLocator()) { }

        public ClaudeCodeAdapter(ICodingAgentProcessExecutor processExecutor, ICodingAgentExecutableLocator executableLocator,
            bool? isWindows = null, string? systemDirectory = null, ICodingTaskRunner? taskRunner = null)
            : base(CodingAgentProvider.ClaudeCode, "claude", "auth", ["status", "--json"], true,
                ParseFirstLine, processExecutor, executableLocator, isWindows, systemDirectory, taskRunner) { }
    }

    public sealed class OpenAiCodexAdapter : CodingAgentCliAdapter
    {
        public OpenAiCodexAdapter()
            : this(new SafeCodingAgentProcessExecutor(), new PathCodingAgentExecutableLocator()) { }

        public OpenAiCodexAdapter(ICodingAgentProcessExecutor processExecutor, ICodingAgentExecutableLocator executableLocator,
            bool? isWindows = null, string? systemDirectory = null)
            : base(CodingAgentProvider.OpenAiCodex, "codex", "login", ["status"], false,
                ParseFirstLine, processExecutor, executableLocator, isWindows, systemDirectory) { }
    }
}
