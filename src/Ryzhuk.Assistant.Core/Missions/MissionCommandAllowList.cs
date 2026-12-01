namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Elenco consentito dei comandi che una missione puo' lanciare (T-019b requisito 3,
/// RFC-008 §7): build/test/lint e un sottoinsieme di git su branch dedicato. Whitelist,
/// non blacklist (stesso principio di <c>PermissionCatalog</c>): qualunque comando o
/// sottocomando git non elencato qui e' negato, motivo esplicito nell'audit. `git push`,
/// `git merge` e qualunque comando di deploy non compaiono MAI in questo elenco: sono
/// negati anche se qualcuno li aggiungesse per errore altrove (difesa in profondita' —
/// vedi anche <see cref="MissionGitTools"/>, che li rifiuta a priori indipendentemente
/// da questo elenco).
/// </summary>
public static class MissionCommandAllowList
{
    private static readonly HashSet<string> ForbiddenGitSubcommands = new(StringComparer.Ordinal)
    {
        "push", "merge", "remote", "fetch", "pull", "submodule", "clone",
    };

    private static readonly HashSet<string> AllowedGitSubcommands = new(StringComparer.Ordinal)
    {
        "checkout", "add", "commit", "status", "diff", "log", "branch", "show",
    };

    /// <summary>Comandi di build/test/lint consentiti (T-019b requisito 3): elenco chiuso, per nome eseguibile.</summary>
    private static readonly HashSet<string> AllowedToolingCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "dotnet", "npm", "npx", "pnpm", "yarn", "pytest", "python", "python3", "make",
    };

    public static bool IsAllowed(string command, IReadOnlyList<string>? args, out string reason)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            reason = "comando vuoto";
            return false;
        }

        if (string.Equals(command, "git", StringComparison.Ordinal))
        {
            var sub = args is { Count: > 0 } ? args[0] : "";
            if (ForbiddenGitSubcommands.Contains(sub))
            {
                reason = $"git {sub}: mai consentito a una missione (push/merge/remoto vietati, RFC-008 §7)";
                return false;
            }

            if (!AllowedGitSubcommands.Contains(sub))
            {
                reason = $"git {sub}: comando fuori elenco, negato";
                return false;
            }

            reason = "";
            return true;
        }

        if (AllowedToolingCommands.Contains(command))
        {
            reason = "";
            return true;
        }

        reason = $"comando fuori elenco consentito alla missione: {command}";
        return false;
    }
}
