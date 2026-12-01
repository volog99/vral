using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The exact Claude Code CLI invocation for an approved coding task (spec §3.5, §4.1, §4.3, §4.5). Every token is a
/// constant or assistant-generated; nothing comes from the prompt, which travels on stdin only. The inline settings
/// document is the whole permission policy (no settings file exists that could be tampered with), and
/// <c>--restricted</c> makes Claude Code ignore user/project/local settings, so <c>--setting-sources</c> is never passed.
/// </summary>
public static class ClaudeCodeInvocation
{
    /// <summary>The only tools named to the CLI. PowerShell, WebFetch and friends are therefore absent under <c>--restricted</c>.</summary>
    private static readonly string[] Tools = ["Read", "Edit", "Write", "Glob", "Grep", "Bash"];

    private static readonly string[] BaseAllow =
    [
        "Read(./**)", "Edit(./**)", "Write(./**)", "Glob(./**)", "Grep(./**)",
        "Bash(git status)", "Bash(git diff)", "Bash(git log)",
    ];

    private static readonly string[] BaseDeny =
    [
        "WebFetch", "WebSearch", "Agent", "PowerShell", "Bash(git push*)",
        .. GitDirectoryDenyRules(),
        .. GitModulesDenyRules(),
        "Edit(./.claude/**)", "Write(./.claude/**)",
        "Read(~/.claude/**)", "Read(~/.ssh/**)",
    ];

    /// <summary>
    /// Defence in depth only: the REAL control is that the child's git reads a host-owned <c>GIT_DIR</c> outside the clone
    /// (<see cref="CodingAgentTaskEnvironment"/>), so nothing the agent writes under any name is ever read as git configuration.
    /// Rules match case-sensitively but the Windows filesystem does not: every one of the 8 case spellings of <c>.git</c>, the
    /// Win32 trailing-dot alias and the 8.3 short name are denied, as a directory and as a worktree '.git' file. A '.git*'
    /// sibling pattern is NOT used: it would also block .github/, .gitignore and .gitattributes, which are normal work files.
    /// </summary>
    internal static IEnumerable<string> GitDirectoryDenyRules()
    {
        var names = new List<string>();
        foreach (var mask in Enumerable.Range(0, 8))
        {
            names.Add("." + ((mask & 1) != 0 ? 'G' : 'g') + ((mask & 2) != 0 ? 'I' : 'i') + ((mask & 4) != 0 ? 'T' : 't'));
        }

        names.AddRange(names.Select(name => name + ".").ToArray());
        names.Add("GIT~1");
        foreach (var name in names)
        {
            foreach (var tool in new[] { "Edit", "Write" })
            {
                yield return $"{tool}(./{name}/**)";
                yield return $"{tool}(./{name})";
            }
        }
    }

    /// <summary>
    /// SECFIX1 (review): defence in depth against a per-submodule <c>ignore=none</c> written to <c>.gitmodules</c> (the real control
    /// is that the coding task is refused when the base holds a gitlink, see <see cref="CodingTaskTrustedGit"/>). Git reads only the
    /// work tree's top-level file, so only <c>./</c> is covered. The file system maps many spellings to it, and enumerating the 1024
    /// case variants would bloat the inline settings, so the rules use per-letter character classes (any case) and a trailing
    /// <c>*</c> that also covers the Win32 trailing dot/space and the NTFS <c>::$DATA</c> stream suffix; the 8.3 short name is
    /// <c>GITMOD~1</c>. A literal lowercase and uppercase rule is emitted too, in case the matcher does not support classes.
    /// </summary>
    internal static IEnumerable<string> GitModulesDenyRules()
    {
        var anyCase = string.Concat("gitmodules".Select(c => $"[{c}{char.ToUpperInvariant(c)}]"));
        var shortName = string.Concat("gitmod".Select(c => $"[{c}{char.ToUpperInvariant(c)}]")) + "~1";
        foreach (var tool in new[] { "Edit", "Write" })
        {
            yield return $"{tool}(./.gitmodules)";
            yield return $"{tool}(./.GITMODULES)";
            yield return $"{tool}(./.{anyCase})";
            yield return $"{tool}(./.{anyCase}*)";
            yield return $"{tool}(./{shortName}*)";
            yield return $"{tool}(./GITMOD~1*)";
        }
    }

    private const int MaxModelLength = 64;

    private static readonly JsonSerializerOptions SettingsJsonOptions = new() { WriteIndented = false };

    /// <summary>Argument list for <c>ArgumentList</c> (quoting is left to .NET). The prompt is deliberately not a parameter.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="CodingTaskLimits.MaxTurns"/> or the budget is not positive.</exception>
    /// <exception cref="ArgumentException">The settings are blank or the model is not a plain identifier (it could otherwise smuggle a flag).</exception>
    public static IReadOnlyList<string> BuildArguments(CodingTaskLimits limits, string settingsJson, string? model)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsJson);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxTurns, 1);

        var args = new List<string> { "-p", "--output-format", "json", "--restricted", "--tools" };
        args.AddRange(Tools);
        args.AddRange(
        [
            "--safe-mode", "--strict-mcp-config",
            "--permission-mode", "dontAsk",
            "--permission-prompts", "none",
            "--settings", settingsJson,
            "--max-turns", limits.MaxTurns.ToString(CultureInfo.InvariantCulture),
            "--no-session-persistence", "--disable-slash-commands",
        ]);

        if (limits.MaxBudgetUsd is { } budget)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budget, 0m);
            args.Add("--max-budget-usd");
            args.Add(budget.ToString(CultureInfo.InvariantCulture));
        }

        if (model is not null)
        {
            if (!IsPlainModelName(model))
                throw new ArgumentException("The model name is not a plain identifier.", nameof(model));
            args.Add("--model");
            args.Add(model);
        }

        return args;
    }

    /// <summary>
    /// The inline policy of spec §3.5, serialized from typed records. <paramref name="dataRoot"/> is the assistant data
    /// directory, denied for reads as <c>//</c> + the path with forward slashes (the Claude Code absolute-path syntax).
    /// </summary>
    /// <exception cref="ArgumentException">The data root is not a plain, fully qualified local path (relative, UNC, or containing glob characters).</exception>
    public static string BuildSettingsJson(CodingTaskLimits limits, string dataRoot)
    {
        ArgumentNullException.ThrowIfNull(limits);

        // SECFIX1 F4: AllowBuildTest (hashed, shown in the panel) adds NO host rule: build/test run only in the container check
        // runner, because a host build/test executes repository-controlled project files with network and the real profile.
        var allow = BaseAllow;
        var deny = BaseDeny.Concat(RenderDataRoots(dataRoot).Select(root => $"Read({root}/**)"));

        return JsonSerializer.Serialize(
            new SettingsDocument(new PermissionsDocument("dontAsk", allow, deny.ToArray())),
            SettingsJsonOptions);
    }

    /// <summary>
    /// Deny spellings of the data root. On Windows both <c>//C:/path</c> and the POSIX-style <c>//c/path</c> (lowercase
    /// drive, no colon) are emitted, because it is not known which form Claude Code matches after normalizing paths.
    /// </summary>
    private static IEnumerable<string> RenderDataRoots(string dataRoot)
    {
        var primary = RenderDataRoot(dataRoot);
        yield return primary;

        // "//C:/rest" => "//c/rest"
        if (OperatingSystem.IsWindows() && primary.Length >= 5 && char.IsAsciiLetter(primary[2]) && primary[3] == ':')
            yield return "//" + char.ToLowerInvariant(primary[2]) + primary[4..];
    }

    private static string RenderDataRoot(string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(dataRoot)
            || !Path.IsPathFullyQualified(dataRoot)
            || LocalPathGuard.TryGetLocalFullPath(dataRoot) is not { } full
            || full.IndexOfAny(['*', '?', '[', ']', '{', '}', '"']) >= 0
            || full.Any(char.IsControl))
        {
            throw new ArgumentException("The data root must be a plain, fully qualified local path.", nameof(dataRoot));
        }

        var trimmed = full.Replace('\\', '/').TrimEnd('/').TrimStart('/');
        if (trimmed.Length == 0)
            throw new ArgumentException("The data root must not be a filesystem root.", nameof(dataRoot));

        return "//" + trimmed;
    }

    private static bool IsPlainModelName(string model) =>
        model.Length is > 0 and <= MaxModelLength
        && char.IsAsciiLetterOrDigit(model[0])
        && model.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':' or '[' or ']');

    private sealed record SettingsDocument([property: JsonPropertyName("permissions")] PermissionsDocument Permissions);

    private sealed record PermissionsDocument(
        [property: JsonPropertyName("defaultMode")] string DefaultMode,
        [property: JsonPropertyName("allow")] string[] Allow,
        [property: JsonPropertyName("deny")] string[] Deny);
}
