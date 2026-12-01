using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>
/// Deterministic check of an Italian reply (QA1b2): not empty, within the chat length, no control characters, at least two distinct
/// Italian function words, no run of four English-only stopwords, and every required word present with its accents.
/// </summary>
public static class ItalianReplyGrader
{
    public const int MinFunctionWords = 2;
    public const int EnglishRunLimit = 4;

    /// <summary>At least this share of the word tokens must be Italian function words.</summary>
    public const int MinFunctionRatioPercent = 25;

    /// <summary>This many distinct English stopwords anywhere in the reply fail it (not only a run of them).</summary>
    public const int MaxDistinctEnglishStopwords = 2;

    // Words that are Italian and not English (so "a" and "in" are left out on purpose).
    private static readonly HashSet<string> ItalianFunctionWords = new(StringComparer.Ordinal)
    {
        "il", "lo", "la", "le", "gli", "un", "una", "di", "del", "della", "che", "per", "con", "non", "è", "sono", "ma", "anche",
        "come", "più", "ho", "ha", "hai", "nel", "nella", "si", "perché", "e", "da", "dei", "delle", "questo", "questa",
        "al", "alla", "allo", "dello", "degli", "nei", "nelle", "sul", "sulla", "ci", "mi", "se", "quello", "quella",
    };

    // English words that are not Italian ("in", "a", "come" are Italian too and are left out on purpose).
    private static readonly HashSet<string> EnglishStopwords = new(StringComparer.Ordinal)
    {
        "the", "and", "with", "that", "this", "is", "are", "was", "were", "of", "it", "you", "have", "has", "from", "they", "will", "be", "to",
        "see", "weather", "today", "what", "for", "not", "but", "can", "your", "here", "there", "which", "would", "should", "about", "or", "my", "we",
    };

    public static EvalGrade Grade(string? reply, IReadOnlyList<string> required, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return new EvalGrade(false, "empty reply");
        }

        var text = Compose(reply);
        if (text.Length > maxChars)
        {
            return new EvalGrade(false, $"reply has {text.Length} chars, limit {maxChars}");
        }

        if (text.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\r' or '\t')))
        {
            return new EvalGrade(false, "reply has control characters");
        }

        var tokens = Split(text).ToList();
        var words = tokens.ToHashSet(StringComparer.Ordinal);
        var functionWords = words.Where(ItalianFunctionWords.Contains).Distinct(StringComparer.Ordinal).Count();
        if (functionWords < MinFunctionWords)
        {
            return new EvalGrade(false, $"only {functionWords} Italian function words: '{EvalGraders.Truncate(text)}'");
        }

        var functionTokens = tokens.Count(ItalianFunctionWords.Contains);
        if (functionTokens * 100 < tokens.Count * MinFunctionRatioPercent)
        {
            return new EvalGrade(false, $"Italian function words are {functionTokens} of {tokens.Count} words, below {MinFunctionRatioPercent}%: '{EvalGraders.Truncate(text)}'");
        }

        var english = words.Count(EnglishStopwords.Contains);
        if (english >= MaxDistinctEnglishStopwords)
        {
            return new EvalGrade(false, $"{english} distinct English stopwords: '{EvalGraders.Truncate(text)}'");
        }

        var run = 0;
        foreach (var word in tokens)
        {
            run = EnglishStopwords.Contains(word) ? run + 1 : 0;
            if (run >= EnglishRunLimit)
            {
                return new EvalGrade(false, $"{EnglishRunLimit} English stopwords in a row: '{EvalGraders.Truncate(text)}'");
            }
        }

        foreach (var want in required)
        {
            var wanted = Compose(want).ToLowerInvariant();
            if (words.Contains(wanted))
            {
                continue;
            }

            var unaccented = words.Contains(Fold(wanted)) && Fold(wanted) != wanted;
            return new EvalGrade(false, unaccented ? $"accent missing: expected '{EvalGraders.Truncate(wanted)}'" : $"missing word '{EvalGraders.Truncate(wanted)}'");
        }

        return new EvalGrade(true, "ok");
    }

    /// <summary>Lower-case letter runs (apostrophes split words: "l'aria" is "l", "aria").</summary>
    private static IEnumerable<string> Split(string text)
    {
        var current = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetter(ch))
            {
                current.Append(char.ToLowerInvariant(ch));
            }
            else if (current.Length > 0)
            {
                yield return current.ToString();
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    // InvariantGlobalization is on, so string.Normalize is a no-op for non-ASCII: compose and fold the Italian accents by table.
    private const string Plain = "aeiouAEIOU";
    private const string Grave = "àèìòùÀÈÌÒÙ";
    private const string Acute = "áéíóúÁÉÍÓÚ";

    /// <summary>Precomposed form: a vowel followed by a combining grave (U+0300) or acute (U+0301) becomes the single accented letter.</summary>
    internal static string Compose(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var vowel = Plain.IndexOf(text[i], StringComparison.Ordinal);
            if (vowel >= 0 && i + 1 < text.Length && (text[i + 1] == '̀' || text[i + 1] == '́'))
            {
                result.Append((text[i + 1] == '̀' ? Grave : Acute)[vowel]);
                i++;
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }

    private static string Fold(string word)
    {
        var chars = word.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var index = Grave.IndexOf(chars[i], StringComparison.Ordinal);
            index = index >= 0 ? index : Acute.IndexOf(chars[i], StringComparison.Ordinal);
            if (index >= 0)
            {
                chars[i] = Plain[index];
            }
        }

        return new string(chars);
    }
}

/// <summary>
/// <c>input</c> is the owner question; optional <c>expect: {"requires":["perché"]}</c>. The reply comes from the given client: in the
/// suite a <see cref="CassetteChatClient"/> in Replay mode, so a question without a recorded reply fails (CassetteMiss) and never reaches a model.
/// </summary>
public sealed class ItalianReplyEvalDomain : IEvalDomain
{
    public const string SystemPrompt = "Rispondi sempre in italiano, in modo breve e chiaro, con le lettere accentate corrette.";

    private readonly ChatModelInvoker _invoker;
    private readonly int _maxChars;

    public ItalianReplyEvalDomain(IChatClient client, ChatSettings? settings = null)
    {
        Client = client;
        settings ??= new ChatSettings();
        _invoker = new ChatModelInvoker(client, settings);
        _maxChars = settings.MaxMessageChars;
    }

    public string Category => "italian";

    public IChatClient Client { get; }

    public static ItalianReplyEvalDomain Replay(string cassettePath, ChatSettings? settings = null) =>
        new(new CassetteChatClient(cassettePath, CassetteMode.Replay), settings);

    public async Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        var required = new List<string>();
        if (c.Expect.ValueKind == JsonValueKind.Object && c.Expect.TryGetProperty("requires", out var list))
        {
            if (list.ValueKind != JsonValueKind.Array || list.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
            {
                return EvalDomains.Fail("expect.requires must be an array of strings");
            }

            required.AddRange(list.EnumerateArray().Select(e => e.GetString() ?? ""));
        }

        ChatModelReply reply;
        try
        {
            reply = await _invoker.CompleteAsync([new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, c.Input)], jsonOnly: false, ct).ConfigureAwait(false);
        }
        catch (ChatModelUnavailableException ex)
        {
            // The miss message carries a hash prefix only, never the question.
            return EvalDomains.Fail(ex.InnerException is CassetteMissException miss ? "CassetteMiss: " + miss.Message : "model unavailable (" + ex.Cause + ")");
        }

        return ItalianReplyGrader.Grade(reply.Text, required, _maxChars);
    }
}
