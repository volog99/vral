using System.Globalization;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Limits and locations of the transcript collector (TASK-006). Invalid environment values fall back as documented on <see cref="FromEnvironment(AssistantDataPaths)"/>.</summary>
public sealed class AgentActivityOptions
{
    public const string ProjectsDirEnvVar = "RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR";
    public const string ProjectFilterEnvVar = "RYZHUK_ASSISTANT_ACTIVITY_PROJECT_FILTER";
    public const string RetentionDaysEnvVar = "RYZHUK_ASSISTANT_ACTIVITY_RETENTION_DAYS";

    public const string DefaultProjectFilter = "Ryzhuk-Assistant";
    public const int DefaultRetentionDays = 180;
    private const int MinRetentionDays = 1;
    private const int MaxRetentionDays = 3650;

    /// <summary>Directory holding one folder per Claude Code project. Null means the configured root is invalid: a scan fails and never falls back to the default.</summary>
    public string? ProjectsRoot { get; init; }

    /// <summary>A project folder is scanned only when its name contains this text (ordinal, ignoring case).</summary>
    public string ProjectFilter { get; init; } = DefaultProjectFilter;

    public long MaxFileBytes { get; init; } = 64L * 1024 * 1024;

    public int MaxLineBytes { get; init; } = 1024 * 1024;

    public int MaxFiles { get; init; } = 5000;

    public TimeSpan ScanTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>A run whose transcript was written within this window is shown as running; an older one as completed.</summary>
    public TimeSpan RunningThreshold { get; init; } = TimeSpan.FromMinutes(5);

    public int RetentionDays { get; init; } = DefaultRetentionDays;

    /// <summary>&lt;data root&gt;/agent-activity.db</summary>
    public required string DatabasePath { get; init; }

    /// <summary>&lt;data root&gt;/agent-pricing.json</summary>
    public required string PriceListPath { get; init; }

    /// <summary>
    /// Reads the process environment. <see cref="ProjectsDirEnvVar"/> set: must be fully qualified, free of ".." segments and a plain local
    /// path (no UNC or device path), otherwise <see cref="ProjectsRoot"/> is null (never the default). Unset: <c>%USERPROFILE%\.claude\projects</c>.
    /// Retention outside 1-3650 days or unparsable gives 180; a blank filter gives <see cref="DefaultProjectFilter"/>.
    /// </summary>
    public static AgentActivityOptions FromEnvironment(AssistantDataPaths paths) =>
        FromEnvironment(paths, Environment.GetEnvironmentVariable);

    /// <summary>Same as <see cref="FromEnvironment(AssistantDataPaths)"/> with an injectable variable source (tests do not touch the process environment).</summary>
    public static AgentActivityOptions FromEnvironment(AssistantDataPaths paths, Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(getVariable);

        var filter = getVariable(ProjectFilterEnvVar);
        return new AgentActivityOptions
        {
            ProjectsRoot = ResolveProjectsRoot(getVariable(ProjectsDirEnvVar)),
            ProjectFilter = string.IsNullOrWhiteSpace(filter) ? DefaultProjectFilter : filter.Trim(),
            RetentionDays = ParseRetentionDays(getVariable(RetentionDaysEnvVar)),
            DatabasePath = Path.Combine(paths.RootDirectory, "agent-activity.db"),
            PriceListPath = Path.Combine(paths.RootDirectory, "agent-pricing.json"),
        };
    }

    private static string? ResolveProjectsRoot(string? configured)
    {
        if (string.IsNullOrEmpty(configured))
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrWhiteSpace(profile) ? null : Path.Combine(profile, ".claude", "projects");
        }

        if (!Path.IsPathFullyQualified(configured)
            || configured.Split('/', '\\').Contains("..", StringComparer.Ordinal))
        {
            return null;
        }

        return LocalPathGuard.TryGetLocalFullPath(configured);
    }

    private static int ParseRetentionDays(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is >= MinRetentionDays and <= MaxRetentionDays
            ? days
            : DefaultRetentionDays;
}
