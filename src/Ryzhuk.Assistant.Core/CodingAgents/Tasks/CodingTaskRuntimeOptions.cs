using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Tunables of the coding-task pipeline. The defaults are the production values; tests replace the platform probe and the
/// tripwire targets so the whole pipeline can run over temp directories without touching the real user profile.
/// </summary>
public sealed class CodingTaskRuntimeOptions
{
    /// <summary>The pinned Claude Code executable (path and SHA-256 chosen by the owner).</summary>
    public ClaudeCodeExecutableOptions Executable { get; init; } = new(null, null);

    /// <summary>Open tasks (awaiting approval, queued or running) allowed at once; also the capacity of the run queue.</summary>
    public int MaxOpenTasks { get; init; } = 5;

    public TimeSpan ExpirySweepInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How often the worker re-checks the gate while it holds an approved task back (assistant paused or offline).</summary>
    public TimeSpan GateWaitInterval { get; init; } = TimeSpan.FromSeconds(1);

    public int MaxScanEntries { get; init; } = 20_000;

    public TimeSpan MaxScanTime { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxOutputCharacters { get; init; } = CodingAgentTaskRequestValidator.MaxOutputCharacters;

    /// <summary>How long the owner has to answer a run or promotion approval.</summary>
    public TimeSpan ApprovalTtl { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Optional model override for the CLI (<c>--model</c>); null keeps the CLI default.</summary>
    public string? Model { get; init; }

    /// <summary>Limits stamped on every new task (and hashed into its run approval).</summary>
    public CodingTaskLimits Limits { get; init; } = CodingTaskLimits.Default;

    /// <summary>
    /// The Job Object host exists on Windows only; everywhere else the pipeline refuses to run (fail closed).
    /// Internal on purpose: only the tests (InternalsVisibleTo) can replace the probe, host configuration cannot.
    /// </summary>
    internal Func<bool> IsPlatformSupported { get; init; } = OperatingSystem.IsWindows;

    /// <summary>
    /// Builds the tripwire targets for one run from (data paths, source git dir, clone path). Null means
    /// <see cref="TripwireTargets.ForHost"/>, i.e. the real user profile. Internal on purpose: only the tests can redirect
    /// the guarded files, production code can never point the tripwire somewhere else.
    /// </summary>
    internal Func<AssistantDataPaths, string, string, TripwireTargets>? TripwireTargetsFactory { get; init; }
}
