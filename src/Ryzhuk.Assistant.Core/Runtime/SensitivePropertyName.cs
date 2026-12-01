namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Decides whether a JSON property name denotes a credential, so that the whole value behind it is replaced (TASK-013a).
/// Names are split into lower-case segments on <c>_ - .</c>, whitespace, camelCase and acronym boundaries
/// (<c>maxTokens</c>, <c>X-Api-Key</c>, <c>APIKey</c>). Fail closed: anything that is not explicitly a counter is sensitive.
/// </summary>
internal static class SensitivePropertyName
{
    /// <summary>Fragments that mark a name as sensitive wherever they appear once separators are removed.</summary>
    private static readonly string[] Fragments =
    [
        "apikey", "secret", "password", "passwd", "passphrase", "pwd", "authorization", "credential", "cookie", "privatekey",
        "sshkey", "signature", "sessionid", "bearer", "jwt",
    ];

    /// <summary>Words too short to match as a fragment (<c>otp</c> sits inside <c>rootpath</c>): sensitive only as a whole segment.</summary>
    private static readonly HashSet<string> SensitiveSegments = new(StringComparer.Ordinal) { "otp" };

    /// <summary>Segments next to the plural <c>tokens</c> that say the property counts tokens (<c>max_tokens</c>, <c>cached_tokens</c>, <c>tokens_used</c>).</summary>
    private static readonly HashSet<string> CountSegments = new(StringComparer.Ordinal)
    {
        "max", "min", "total", "input", "output", "prompt", "completion", "used", "count", "limit", "budget",
        "remaining", "num", "usage", "cached", "reasoning", "estimated", "avg", "length", "len", "size", "per",
    };

    /// <summary>Segments that, right AFTER a singular <c>token</c>, make it a counter (<c>token_count</c>); a word before it never does (<c>cachedToken</c> is a credential).</summary>
    private static readonly HashSet<string> SingularFollowers = new(StringComparer.Ordinal)
    {
        "count", "limit", "budget", "length", "len", "size", "num", "usage",
    };

    /// <summary>Segments that make a <c>token</c> a credential; they veto the counter reading (<c>access_tokens_count</c> stays sensitive).</summary>
    private static readonly HashSet<string> CredentialQualifiers = new(StringComparer.Ordinal)
    {
        "access", "refresh", "id", "auth", "api", "bearer", "session", "client", "csrf", "xsrf", "oauth", "jwt", "secret",
    };

    /// <summary>Words built on "token" that never carry a credential.</summary>
    private static readonly HashSet<string> NonCredentialWords = new(StringComparer.Ordinal)
    {
        "tokenizer", "tokenizers", "tokenization", "tokenized",
    };

    private const string TokenWord = "token";

    public static bool IsSensitive(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;

        var segments = Split(name);
        var joined = string.Concat(segments);
        foreach (var fragment in Fragments)
        {
            if (joined.Contains(fragment, StringComparison.Ordinal)) return true;
        }

        if (segments.Any(static s => SensitiveSegments.Contains(s))) return true;

        // Every occurrence of "token" in the separator-stripped name (so "to_ken" and "accessToken" count) must be explained
        // by a tokenizer word or a counter reading, otherwise the name is a credential.
        var occurrences = CountOccurrences(joined, TokenWord);
        if (occurrences == 0) return false;

        var explained = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            if (NonCredentialWords.Contains(segments[i]) || IsCounter(segments, i)) explained++;
        }

        return occurrences > explained;
    }

    /// <summary>True for a bare <c>tokens</c> next to a count word, or a bare <c>token</c> followed by one; any credential qualifier in the name vetoes it.</summary>
    private static bool IsCounter(List<string> segments, int index)
    {
        var segment = segments[index];
        if (segment is not (TokenWord or "tokens")) return false;
        if (segments.Any(static s => CredentialQualifiers.Contains(s))) return false;

        var after = index + 1 < segments.Count ? segments[index + 1] : null;
        if (segment == TokenWord) return after is not null && SingularFollowers.Contains(after);

        var before = index > 0 ? segments[index - 1] : null;
        return (before is not null && CountSegments.Contains(before)) || (after is not null && CountSegments.Contains(after));
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>Lower-case segments; splits on separators, lower-to-upper, letter/digit and acronym-to-word (<c>APIKey</c> becomes api, key) boundaries.</summary>
    internal static List<string> Split(string name)
    {
        var segments = new List<string>();
        var current = new System.Text.StringBuilder();

        void Flush()
        {
            if (current.Length == 0) return;
            segments.Add(current.ToString().ToLowerInvariant());
            current.Clear();
        }

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!char.IsLetterOrDigit(c))
            {
                Flush();
                continue;
            }

            if (current.Length > 0)
            {
                var previous = name[i - 1];
                var boundary =
                    (char.IsLower(previous) && char.IsUpper(c))
                    || (char.IsDigit(previous) != char.IsDigit(c))
                    || (char.IsUpper(previous) && char.IsUpper(c) && i + 1 < name.Length && char.IsLower(name[i + 1]));
                if (boundary) Flush();
            }

            current.Append(c);
        }

        Flush();
        return segments;
    }
}
