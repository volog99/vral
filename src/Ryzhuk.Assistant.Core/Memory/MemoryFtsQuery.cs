using System.Text;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// MEMLOCAL1C1: builds the FTS5 <c>MATCH</c> string of a text search. The query is cut into runs of letters and digits and every run
/// becomes a double-quoted prefix term (<c>"run"*</c>, the FTS5 prefix form), so no character of the user's text ever reaches FTS5
/// syntax (operators, column filters, NEAR, quotes).
/// </summary>
internal static class MemoryFtsQuery
{
    public const int MinTermChars = 2;
    public const int MaxTerms = 12;

    private const string Joiner = " OR ";

    /// <summary>The MATCH string for <paramref name="q"/>, or null when no run of at least two letters or digits is left.</summary>
    public static string? Build(string? q)
    {
        if (string.IsNullOrEmpty(q))
        {
            return null;
        }

        var terms = new List<string>();
        var run = new StringBuilder();
        foreach (var c in q)
        {
            if (char.IsLetterOrDigit(c))
            {
                run.Append(c);
                continue;
            }

            Flush(run, terms);
            if (terms.Count >= MaxTerms)
            {
                break;
            }
        }

        Flush(run, terms);
        return terms.Count == 0 ? null : string.Join(Joiner, terms);
    }

    /// <summary>How many terms a string built by <see cref="Build"/> holds (0 for null).</summary>
    public static int TermCount(string? match) => string.IsNullOrEmpty(match) ? 0 : match.Split(Joiner, StringSplitOptions.None).Length;

    private static void Flush(StringBuilder run, List<string> terms)
    {
        if (run.Length >= MinTermChars && terms.Count < MaxTerms)
        {
            terms.Add("\"" + run + "\"*");
        }

        run.Clear();
    }
}
