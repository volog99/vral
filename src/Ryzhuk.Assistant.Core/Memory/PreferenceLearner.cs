using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// TASK-043b: deterministic extraction of owner preferences from a chat message: no model, no network. A sentence is a preference
/// when it opens (or follows a comma) with an Italian cue phrase such as "d'ora in poi" or "ricorda che". Questions are ignored, and so is text that
/// looks relayed or pasted (a sentence with a quote character, or reported speech such as "mi ha scritto"/"ha detto"/"dice"),
/// because the owner may forward someone else's words. The caller decides whether the text may be learned at all (owner origin
/// only): this class only reads text.
/// </summary>
public static partial class PreferenceLearner
{
    /// <summary>At most this many preferences are taken from one message.</summary>
    public const int MaxItemsPerMessage = 3;

    // The cue is anchored at the start of the sentence (the text start or right after . ! ? or a line break, where the sentence
    // split cuts) or right after a comma, so "il collega preferisco..." is not one and neither is a cue after a colon, parenthesis,
    // dash or quote: that is where relayed or pasted text sits.
    // [''] covers the typewriter and the typographic apostrophe. The sentence needs something after the cue.
    private const string CuePattern =
        @"(?:^|,\s*)(?:ricorda\s+che|ricordati\s+che|d['’]ora\s+in\s+poi|da\s+ora\s+in\s+poi|d['’]ora\s+in\s+avanti|preferisco|non\s+voglio\s+che|voglio\s+sempre|non\s+usare\s+mai|usa\s+sempre)(?!\p{L})[\s\p{P}]*\p{L}";

    // A sentence runs up to . ! ? or a line break; the closing punctuation is kept to tell a question from a statement.
    private const string SentencePattern = @"[^.!?\r\n]+[.!?]*";

    // Reported speech: someone else said or wrote it ("mi ha scritto", "ha detto", "dice", "scrive").
    private const string ReportedSpeechPattern = @"(?<!\p{L})(?:ha\s+(?:scritto|detto)|(?:dice|dicono|scrive|scrivono))(?!\p{L})";

    // Quote characters: typewriter, typographic and guillemets. Text inside them is quoted, not the owner's own statement.
    private static readonly char[] QuoteCharacters = ['"', '“', '”', '«', '»', '‘', '’'];

    [GeneratedRegex(CuePattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Cue();

    [GeneratedRegex(ReportedSpeechPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ReportedSpeech();

    [GeneratedRegex(SentencePattern, RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Sentence();

    /// <summary>The sentences of <paramref name="ownerText"/> that state a preference, trimmed, in order, without duplicates.</summary>
    public static IReadOnlyList<string> Extract(string? ownerText)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(ownerText))
        {
            return items;
        }

        foreach (Match match in Sentence().Matches(ownerText))
        {
            var sentence = match.Value.Trim();
            if (sentence.Length == 0 || IsQuestion(sentence) || IsQuotedOrRelayed(sentence) || !Cue().IsMatch(sentence))
            {
                continue;
            }

            var item = sentence.Length <= MemoryService.MaxTextChars ? sentence : sentence[..MemoryService.MaxTextChars];
            if (items.Exists(existing => string.Equals(Normalize(existing), Normalize(item), StringComparison.Ordinal)))
            {
                continue;
            }

            items.Add(item);
            if (items.Count == MaxItemsPerMessage)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>Case- and whitespace-insensitive form of a preference, used to recognise one that is already stored.</summary>
    internal static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    // The typographic apostrophe U+2019 is also a closing single quote: it only counts as a quote when it is not inside a word
    // ("d’ora in poi" is a cue, "‘usa sempre il tu’" is quoted text).
    private static bool IsQuotedOrRelayed(string sentence) => HasQuote(sentence) || ReportedSpeech().IsMatch(sentence);

    private static bool HasQuote(string sentence)
    {
        for (var i = 0; i < sentence.Length; i++)
        {
            var c = sentence[i];
            if (Array.IndexOf(QuoteCharacters, c) < 0)
            {
                continue;
            }

            var insideWord = c == '’' && i > 0 && i < sentence.Length - 1 && char.IsLetter(sentence[i - 1]) && char.IsLetter(sentence[i + 1]);
            if (!insideWord)
            {
                return true;
            }
        }

        return false;
    }

    // "Preferisco il tè?!" and "Preferisco il tè?" are questions: the closing punctuation run contains a question mark.
    private static bool IsQuestion(string sentence) => sentence[sentence.TrimEnd('.', '!', '?').Length..].Contains('?', StringComparison.Ordinal);
}
