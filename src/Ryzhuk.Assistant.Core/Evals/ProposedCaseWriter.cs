using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>
/// FEATE1 S1: writes an accepted draft as ONE proposed eval case file <c>&lt;data&gt;/evals/proposed/&lt;draftId&gt;.json</c> (same format as
/// <c>evals/cases</c>). The stored draft is validated again here (the review file on disk may have been altered); an invalid draft writes nothing.
/// The file name comes only from the validated id, an existing file is never overwritten and the folder holds at most <see cref="MaxFiles"/> cases.
/// </summary>
internal static class ProposedCaseWriter
{
    public const int MaxFiles = 200;

    /// <summary>The Italian reason the draft cannot be proposed, or null when it is valid.</summary>
    public static string? Validate(EvalDraft draft)
    {
        if (!FailureReviewService.IsSafeId(draft.Id))
        {
            return "identificativo non valido";
        }

        if (!FailureReviewService.IsKnownCategory(draft.Category))
        {
            return "categoria sconosciuta";
        }

        if (FailureReviewService.IsModelOnlyCategory(draft.Category))
        {
            return "categoria non ancora verificabile in automatico";
        }

        if (string.IsNullOrWhiteSpace(draft.Input) || draft.Input.Length > FailureReviewService.MaxInputLength || draft.Input.Any(char.IsControl))
        {
            return "testo di prova vuoto o troppo lungo";
        }

        return draft.Expect.ValueKind != JsonValueKind.Object || FailureReviewService.ExpectLength(draft.Expect) > FailureReviewService.MaxExpectLength
            ? "risultato atteso non valido o troppo lungo"
            : null;
    }

    /// <summary>Validates and writes the case; returns null on success, otherwise the Italian reason (nothing is left on disk).</summary>
    public static string? Write(string directory, EvalDraft draft)
    {
        draft = draft with { Category = FailureReviewService.DomainCategory(draft.Category) };
        if (Validate(draft) is { } invalid)
        {
            return invalid;
        }

        Directory.CreateDirectory(directory);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var path = Path.GetFullPath(Path.Combine(folder, draft.Id + ".json"));
        if (!string.Equals(Path.GetDirectoryName(path), folder, StringComparison.Ordinal))
        {
            return "identificativo non valido";
        }

        if (File.Exists(path))
        {
            return "caso già proposto";
        }

        if (Directory.EnumerateFiles(folder, "*.json").Take(MaxFiles).Count() >= MaxFiles)
        {
            return "troppi casi proposti (massimo 200)";
        }

        var content = JsonSerializer.Serialize(
            new { version = 1, cases = new[] { new { id = draft.Id, category = draft.Category, input = draft.Input, expect = draft.Expect } } },
            new JsonSerializerOptions { WriteIndented = true });
        var temp = path + "." + Guid.NewGuid().ToString("n") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: false);
            return null;
        }
        catch (IOException) when (File.Exists(path))
        {
            return "caso già proposto"; // lost a race with another writer: never overwrite
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
