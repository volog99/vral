using System.Text;

namespace Ryzhuk.Assistant.Core.Chat;

public enum ModelRouteKind
{
    Local,
    Strong,
}

/// <summary>Where a question is answered and why. The reason is a short Italian label of the rule that fired, never the question.</summary>
public sealed record ModelRouteDecision(ModelRouteKind Kind, string Reason);

/// <summary>
/// TASK-042b: the deterministic router of owner questions. No model decides how hard a question is: a fixed list of rules does,
/// so the same text always takes the same route and routing itself never costs anything. Pure: no I/O, no state.
/// </summary>
public static class ModelRouter
{
    /// <summary>The route of everything that does not come from the owner: its content must never trigger a spend.</summary>
    public static ModelRouteDecision NotOwner { get; } = new(ModelRouteKind.Local, RouteReasons.NotOwner);

    /// <summary>Decides the route of a question the OWNER asked (the caller applies <see cref="NotOwner"/> to any other origin).</summary>
    public static ModelRouteDecision Decide(string text, ModelRoutingSettings settings)
    {
        if (!settings.IsEnabled)
        {
            return new ModelRouteDecision(ModelRouteKind.Local, RouteReasons.StrongNotConfigured);
        }

        var trimmed = text.Trim();
        var normalized = Normalize(trimmed);
        if (ContainsAny(normalized, settings.EffectiveLocalHints, wholeWord: false))
        {
            return new ModelRouteDecision(ModelRouteKind.Local, RouteReasons.OwnerAskedLocal);
        }

        if (ContainsAny(normalized, settings.EffectiveStrongHints, wholeWord: false))
        {
            return new ModelRouteDecision(ModelRouteKind.Strong, RouteReasons.OwnerAskedStrong);
        }

        if (trimmed.Length >= settings.HardMinChars)
        {
            return new ModelRouteDecision(ModelRouteKind.Strong, RouteReasons.LongQuestion);
        }

        if (ContainsAny(normalized, settings.EffectiveHardKeywords, wholeWord: true))
        {
            return new ModelRouteDecision(ModelRouteKind.Strong, RouteReasons.HardKeyword);
        }

        return new ModelRouteDecision(ModelRouteKind.Local, RouteReasons.SimpleQuestion);
    }

    /// <summary>
    /// Lower case without diacritics, so "Perché", "PERCHE" and "perche" are the same word. Done by hand on purpose: the host runs with
    /// invariant globalization, where <c>string.Normalize</c> cannot be relied on for non-ASCII text.
    /// </summary>
    internal static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is >= '̀' and <= 'ͯ')
            {
                continue; // a combining accent written as a separate character
            }

            builder.Append(Fold(char.ToLowerInvariant(c)));
        }

        return builder.ToString();
    }

    private static char Fold(char c) => c switch
    {
        'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' => 'a',
        'è' or 'é' or 'ê' or 'ë' => 'e',
        'ì' or 'í' or 'î' or 'ï' => 'i',
        'ò' or 'ó' or 'ô' or 'õ' or 'ö' => 'o',
        'ù' or 'ú' or 'û' or 'ü' => 'u',
        'ý' or 'ÿ' => 'y',
        'ç' => 'c',
        'ñ' => 'n',
        _ => c,
    };

    private static bool ContainsAny(string normalizedText, IReadOnlyList<string> needles, bool wholeWord)
    {
        foreach (var needle in needles)
        {
            var normalizedNeedle = Normalize(needle.Trim());
            if (normalizedNeedle.Length > 0 && Contains(normalizedText, normalizedNeedle, wholeWord))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool Contains(string text, string needle, bool wholeWord)
    {
        var from = 0;
        while (from <= text.Length - needle.Length)
        {
            var at = text.IndexOf(needle, from, StringComparison.Ordinal);
            if (at < 0)
            {
                return false;
            }

            if (!wholeWord || (!IsWordChar(text, at - 1) && !IsWordChar(text, at + needle.Length)))
            {
                return true;
            }

            from = at + 1;
        }

        return false;
    }

    private static bool IsWordChar(string text, int index) => index >= 0 && index < text.Length && char.IsLetterOrDigit(text[index]);
}
