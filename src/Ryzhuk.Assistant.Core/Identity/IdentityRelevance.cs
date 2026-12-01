using System.Globalization;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>Orders the tested procedures/lessons for one request; the compiler keeps only candidates, at most five, within the budget.</summary>
public interface IIdentityRelevance
{
    IReadOnlyList<IdentityEntry> Rank(IReadOnlyCollection<IdentityEntry> candidates, string question, IReadOnlyCollection<string> scope);
}

/// <summary>Phase 1 relevance without a model: request scope match first, then word overlap with the question, then newest; the entry id breaks every remaining tie.</summary>
internal sealed class LexicalIdentityRelevance : IIdentityRelevance
{
    private const int MinWordLength = 3;
    private const int MaxQuestionChars = 4000;

    public IReadOnlyList<IdentityEntry> Rank(IReadOnlyCollection<IdentityEntry> candidates, string question, IReadOnlyCollection<string> scope)
    {
        var words = Words(question.Length > MaxQuestionChars ? question[..MaxQuestionChars] : question);
        var inScope = new HashSet<string>(scope, StringComparer.Ordinal);
        return [.. candidates
            .OrderByDescending(e => e.Scope.Any(inScope.Contains))
            .ThenByDescending(e => Words(e.Text + " " + e.Why).Count(words.Contains))
            .ThenByDescending(e => e.CreatedAt)
            .ThenBy(e => e.EntryId, StringComparer.Ordinal)];
    }

    private static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0)
            {
                start = i;
            }
            else if (!inWord && start >= 0)
            {
                if (i - start >= MinWordLength)
                {
                    words.Add(text[start..i].ToLower(CultureInfo.InvariantCulture));
                }

                start = -1;
            }
        }

        return words;
    }
}
