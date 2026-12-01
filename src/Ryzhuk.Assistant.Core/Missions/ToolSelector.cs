using Microsoft.Extensions.AI;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>EXEC2b: how many tool declarations one step may carry. The shipped default is a starting point; the owner sets it in <c>Missions:ToolSelection:MaxTools</c>.</summary>
public sealed class ToolSelectionSettings
{
    public const string SectionName = "Missions:ToolSelection";

    /// <summary>Shipped default: the four tools most steps use (read, edit, list, run) out of six.</summary>
    public const int DefaultMaxTools = 4;

    public int MaxTools { get; set; } = DefaultMaxTools;
}

/// <summary>
/// EXEC2b: passes only the tools a step can need to the model, so every call carries fewer tool definitions (fewer tokens, fewer wrong
/// calls). Ranking is deterministic and local: keywords of the step text and the tool used by the previous call. A tool the step names
/// literally, or that the previous call used, is always kept, even over the maximum; the result is never empty for a non-empty list.
/// This only shapes what is DECLARED: policy, scope and the broker still judge every call that arrives.
/// Known limit: when no keyword matches (a step in a wording the lists do not know) the base order decides, so a tool the step needs can be left out
/// of the declaration; the model then works with the tools it was given. Not a security gap (it only narrows what is offered); a semantic ranker is a later task.
/// </summary>
public sealed class ToolSelector(ToolSelectionSettings settings)
{
    private static readonly string[] BaseOrder = ["fs.read", "fs.list", "fs.edit", "shell.run", "fs.search", "fs.write"];

    private static readonly (string Tool, string[] Keywords)[] Keywords =
    [
        ("fs.write", ["crea", "nuovo", "nuova", "scrivi", "genera", "create", "new file", "write", "aggiungi un file"]),
        ("fs.edit", ["modifica", "cambia", "correggi", "sostituisci", "aggiorna", "rinomina", "fix", "edit", "change", "replace", "update", "refactor", "bug"]),
        ("shell.run", ["esegui", "test", "build", "compila", "lint", "git", "commit", "comando", "run", "install"]),
        ("fs.search", ["cerca", "trova", "dove", "usa", "uso", "riferiment", "search", "find", "grep", "usage"]),
        ("fs.list", ["elenca", "cartella", "directory", "struttura", "contenuto", "list", "folder"]),
        ("fs.read", ["leggi", "apri", "mostra", "read", "show", "open", "controlla"]),
    ];

    public ToolSelector() : this(new ToolSelectionSettings())
    {
    }

    public int MaxTools => settings.MaxTools;

    /// <summary>The tools to declare for a step. <paramref name="context"/> is the step text (goal, latest messages); <paramref name="recentToolNames"/> the tools the previous call used.</summary>
    public IReadOnlyList<string> Select(IReadOnlyList<string> names, string context, IReadOnlyCollection<string> recentToolNames)
    {
        if (names.Count == 0)
        {
            return names;
        }

        var max = Math.Max(1, settings.MaxTools);
        if (max >= names.Count)
        {
            return names;
        }

        var lower = context.ToLowerInvariant();
        var required = names.Where(n => recentToolNames.Contains(n, StringComparer.Ordinal) || lower.Contains(n, StringComparison.Ordinal)).ToList();
        var ranked = names
            .Except(required, StringComparer.Ordinal)
            .Select(n => (Name: n, Score: ScoreOf(n, lower), Base: BaseRank(n)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Base)
            .Select(x => x.Name);

        var chosen = new HashSet<string>(required, StringComparer.Ordinal);
        foreach (var name in ranked)
        {
            if (chosen.Count >= max)
            {
                break;
            }

            chosen.Add(name);
        }

        // Keep the declaration order of the full list: a stable prefix for the provider's cache.
        return names.Where(chosen.Contains).ToList();
    }

    /// <summary>Same selection over framework tool declarations.</summary>
    public IReadOnlyList<AITool> Select(IReadOnlyList<AITool> tools, string context, IReadOnlyCollection<string> recentToolNames)
    {
        var picked = Select(tools.Select(t => t.Name).ToList(), context, recentToolNames);
        return tools.Where(t => picked.Contains(t.Name, StringComparer.Ordinal)).ToList();
    }

    private static int ScoreOf(string tool, string lowerContext)
    {
        var entry = Keywords.FirstOrDefault(k => k.Tool == tool);
        return entry.Keywords is null ? 0 : entry.Keywords.Count(k => lowerContext.Contains(k, StringComparison.Ordinal));
    }

    private static int BaseRank(string tool)
    {
        var at = Array.IndexOf(BaseOrder, tool);
        return at < 0 ? BaseOrder.Length : at;
    }
}
