using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Maps a session's git branch to the task it belongs to. Branches that are not task branches map to null and are never guessed.</summary>
public static partial class TaskBranch
{
    /// <summary>"task/006-agent-activity" gives "TASK-006", "task/003b-self-inspection" gives "TASK-003b"; ordinal and case-sensitive.</summary>
    public static string? ToTaskId(string? gitBranch)
    {
        if (string.IsNullOrEmpty(gitBranch))
        {
            return null;
        }

        var match = TaskBranchPattern().Match(gitBranch);
        return match.Success ? "TASK-" + match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"^task/([0-9]{3}[a-z]?)(?:-|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex TaskBranchPattern();
}
