using System.Collections.Frozen;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Seam for deterministic tests and alternative trusted process hosts.</summary>
public interface ICodingAgentProcessExecutor
{
    /// <param name="standardInput">Optional stdin payload (at most 20 000 chars, written as UTF-8 without BOM); null = immediate EOF.</param>
    /// <param name="extraEnvironment">Variables added after the probe environment (never secrets); override same-named probe variables.</param>
    /// <param name="requireJob">Run only inside a Job Object (4 GB / 64 processes) and terminate the whole tree before returning; otherwise the result is <c>Started=false, Error="job_assignment_failed"</c>.</param>
    Task<SafeProcessResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        int maxOutputCharacters,
        string userHomeDirectory,
        string? standardInput = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null,
        bool requireJob = false);
}

/// <summary>Resolves a CLI to an absolute, allowlisted file inside a PATH directory; never returns extensionless Windows shims.</summary>
public interface ICodingAgentExecutableLocator
{
    string? Resolve(string executableName);
}

/// <summary>
/// Extra environment applied ONLY to coding-agent probes (never the shared broker/mission allowlist).
/// NoDefaultCurrentDirectoryInExePath=1 stops cmd.exe from resolving bare executables (the npm shim
/// runs <c>node</c>) from the current directory first. APPDATA is intentionally absent: the shim
/// does not need it. If a real probe ever does, add it here only (from
/// <c>Environment.GetFolderPath</c>), with a test that broker/mission env lacks it.
/// </summary>
public static class CodingAgentProbeEnvironment
{
    public static readonly IReadOnlyDictionary<string, string> ExtraEnvironment =
        new Dictionary<string, string> { ["NoDefaultCurrentDirectoryInExePath"] = "1" }
            .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}

internal sealed class SafeCodingAgentProcessExecutor : ICodingAgentProcessExecutor
{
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
        bool requireJob = false) =>
        SafeProcessRunner.RunAsync(
            executable,
            arguments,
            workingDirectory,
            timeout,
            cancellationToken,
            maxOutputChars: maxOutputCharacters,
            extraEnv: MergeEnvironment(extraEnvironment),
            missionHomeDirectory: userHomeDirectory,
            standardInput: standardInput,
            requireJob: requireJob,
            jobLimits: requireJob ? ProcessJobLimits.CodingTask : null);

    private static IReadOnlyDictionary<string, string> MergeEnvironment(IReadOnlyDictionary<string, string>? extraEnvironment)
    {
        if (extraEnvironment is null || extraEnvironment.Count == 0)
        {
            return CodingAgentProbeEnvironment.ExtraEnvironment;
        }

        var merged = new Dictionary<string, string>(CodingAgentProbeEnvironment.ExtraEnvironment, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in extraEnvironment)
        {
            merged[key] = value;
        }

        return merged;
    }
}

internal sealed class PathCodingAgentExecutableLocator : ICodingAgentExecutableLocator
{
    public string? Resolve(string executableName) =>
        CodingAgentExecutableResolver.Resolve(
            executableName,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATHEXT"),
            OperatingSystem.IsWindows(),
            fullPath =>
            {
                try
                {
                    return File.Exists(fullPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return false;
                }
            });
}
