using System.Collections.Frozen;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Extra environment for the coding-task Claude Code process (spec §4.4), applied after
/// <c>ProcessEnvironmentAllowlist.Apply</c>: the allowlist already drops every API key/token variable, APPDATA and
/// LOCALAPPDATA, so the CLI authenticates only through the signed-in profile (<see cref="RealUserProfile"/> passed as
/// the home directory). Nothing here is a secret.
/// </summary>
public static class CodingAgentTaskEnvironment
{
    private const string TaskIdentityName = "Ryzhuk coding task";
    private const string TaskIdentityEmail = "coding-task@localhost";

    /// <remarks>
    /// Must be applied AFTER <c>ProcessEnvironmentAllowlist.Apply</c>, which removes every inherited <c>GIT_CONFIG_*</c> and
    /// non-allowlisted variable; <c>SafeProcessRunner</c> applies <c>extraEnv</c> in that order. The result carries
    /// <c>GIT_CONFIG_COUNT/KEY_i/VALUE_i</c> from <see cref="GitHardening.ConfigOverrideEnvironment"/>.
    /// </remarks>
    /// <param name="dataRoot">The data folder of the host that launches the child: the empty hooks directory of the overrides lives under it.</param>
    /// <param name="emptyGitConfigPath">An existing empty file; git reads it instead of the user's global config (no aliases, hooks, credential helpers).</param>
    /// <param name="agentGitDir">
    /// The host-owned git directory (<c>trusted.git</c>, outside the clone) the child's git uses as <c>GIT_DIR</c>. This is the real
    /// control: git never reads a config, hook, filter or attribute the agent can write, whatever spelling of <c>.git</c> it plants
    /// (the Edit/Write deny rules for the clone's <c>.git</c> are defence in depth only).
    /// </param>
    /// <param name="workTree">The clone, used as <c>GIT_WORK_TREE</c>.</param>
    /// <param name="approvedBaseSha">
    /// The approved base commit (full hex SHA, present in <paramref name="agentGitDir"/>). It is the ONLY source of gitattributes: the
    /// owner's own <c>.gitattributes</c> at the base (e.g. <c>*.cmd text eol=crlf</c>) keeps a clean clone clean for <c>git status</c>,
    /// while a <c>.gitattributes</c> the agent writes in the work tree is never read.
    /// </param>
    public static IReadOnlyDictionary<string, string> Build(string dataRoot, string emptyGitConfigPath, string agentGitDir, string workTree, string approvedBaseSha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(emptyGitConfigPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentGitDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(workTree);
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBaseSha);
        if (approvedBaseSha.Length != 40 || !approvedBaseSha.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The approved base must be a full hexadecimal commit SHA.", nameof(approvedBaseSha));
        }

        // SECFIX1 F5: the same environment overrides the assistant's own git gets (one source of truth), so a config planted in
        // the clone cannot execute on the next allowed 'git status|diff|log' of the agent; set first, the entries below win.
        return new Dictionary<string, string>(GitHardening.ConfigOverrideEnvironment(dataRoot, allowPlainDiff: true), StringComparer.OrdinalIgnoreCase)
        {
            ["GIT_DIR"] = agentGitDir,
            ["GIT_WORK_TREE"] = workTree,
            // Attributes only from the approved base commit (trusted owner attributes, correct eol): a '.gitattributes' the agent
            // writes in the work tree is never read, so it selects no filter/diff driver (git >= 2.43; older git ignores the
            // variable, and the host git directory defines no driver anyway).
            ["GIT_ATTR_SOURCE"] = approvedBaseSha,
            ["GIT_ATTR_NOSYSTEM"] = "1",
            ["GIT_NO_REPLACE_OBJECTS"] = "1",
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["NoDefaultCurrentDirectoryInExePath"] = "1",
            ["DISABLE_AUTOUPDATER"] = "1",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = emptyGitConfigPath,
            ["GIT_AUTHOR_NAME"] = TaskIdentityName,
            ["GIT_COMMITTER_NAME"] = TaskIdentityName,
            ["GIT_AUTHOR_EMAIL"] = TaskIdentityEmail,
            ["GIT_COMMITTER_EMAIL"] = TaskIdentityEmail,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The real user profile: Claude Code needs it for the normal subscription login (decision 1), unlike broker missions which get a temporary home.</summary>
    public static string RealUserProfile() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
