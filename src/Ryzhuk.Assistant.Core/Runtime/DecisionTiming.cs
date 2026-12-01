namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>FEATS2-A: the single formatter of the decision-time token that approval and mission audit lines end with (the reader of slice B parses the same token).</summary>
public static class DecisionTiming
{
    public const string Token = "decide_ms";

    public const string Unknown = "unknown";

    public const long MaxMs = 365L * 24 * 60 * 60 * 1000;

    /// <summary>
    /// <c>decide_ms=&lt;n&gt;</c>: whole milliseconds between <paramref name="presented"/> and <paramref name="now"/>, clamped to <see cref="MaxMs"/>;
    /// <c>decide_ms=unknown</c> when the presentation time is missing or later than <paramref name="now"/>. Only a number, never owner text.
    /// </summary>
    public static string Format(DateTimeOffset? presented, DateTimeOffset now)
    {
        if (presented is not { } start || now < start)
        {
            return Token + "=" + Unknown;
        }

        var ms = (now.UtcTicks - start.UtcTicks) / TimeSpan.TicksPerMillisecond;
        return Token + "=" + Math.Min(ms, MaxMs).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Same as <see cref="Format(DateTimeOffset?, DateTimeOffset)"/> for a stored ISO-8601 text; an unparsable text is unknown.</summary>
    public static string FormatIso(string? presentedIso, DateTimeOffset now) =>
        Format(
            DateTimeOffset.TryParse(presentedIso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed) ? parsed : null,
            now);
}
