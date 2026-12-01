using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tray;

public enum ModelCheckStatus
{
    Present,
    Missing,
    /// <summary>The configured name is blank or has characters an Ollama model name never has: no command is suggested.</summary>
    InvalidName,
}

/// <param name="Status">Outcome of the check.</param>
/// <param name="PullCommand">The exact line for the owner to run when <see cref="ModelCheckStatus.Missing"/>; otherwise null.</param>
public sealed record ModelCheckResult(ModelCheckStatus Status, string? PullCommand);

/// <summary>
/// Tells whether the configured chat model appears in the output of <c>ollama list</c> (USE1a). It only suggests the
/// <c>ollama pull &lt;model&gt;</c> line: the model is NEVER downloaded automatically (multi-GB, the owner decides). Mirrors the
/// matching in <c>scripts/start-assistant.ps1</c>.
/// </summary>
public static partial class ModelCheck
{
    private const int MaxNameLength = 128;

    public static ModelCheckResult Check(string? model, string? ollamaListOutput)
    {
        if (model is null || !ValidName().IsMatch(model) || model.Length > MaxNameLength)
        {
            return new ModelCheckResult(ModelCheckStatus.InvalidName, null);
        }

        var wanted = Normalize(model);
        foreach (var name in InstalledNames(ollamaListOutput))
        {
            if (string.Equals(Normalize(name), wanted, StringComparison.OrdinalIgnoreCase))
            {
                return new ModelCheckResult(ModelCheckStatus.Present, null);
            }
        }

        return new ModelCheckResult(ModelCheckStatus.Missing, $"ollama pull {model}");
    }

    /// <summary>First whitespace-separated column of every line after the NAME header (a BOM and CRLF are tolerated).</summary>
    private static IEnumerable<string> InstalledNames(string? output)
    {
        if (string.IsNullOrEmpty(output))
        {
            yield break;
        }

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim('﻿', '\r', ' ', '\t');
            if (line.Length == 0)
            {
                continue;
            }

            var end = line.IndexOfAny([' ', '\t']);
            var name = end < 0 ? line : line[..end];
            if (!string.Equals(name, "NAME", StringComparison.OrdinalIgnoreCase))
            {
                yield return name;
            }
        }
    }

    /// <summary>A name without a tag means <c>:latest</c>, exactly as Ollama resolves it.</summary>
    private static string Normalize(string name) => name.Contains(':') ? name : name + ":latest";

    // Letters, digits and the separators of registry paths and tags; never a space, quote, shell metacharacter or leading dash.
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._/:-]*\z")]
    private static partial Regex ValidName();
}
