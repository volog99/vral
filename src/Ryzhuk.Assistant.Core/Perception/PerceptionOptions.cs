namespace Ryzhuk.Assistant.Core.Perception;

/// <summary>Bounds of the perception module (<c>Perception:*</c>). Every number must be positive and finite.</summary>
public sealed class PerceptionOptions
{
    public const string SectionName = "Perception";

    /// <summary>Which provider set backs the module: <c>fake</c> (default, touches nothing) or <c>system</c> (real OS calls).</summary>
    public string Provider { get; set; } = "fake";

    /// <summary>Entries kept per call; the rest are dropped and the result is flagged truncated.</summary>
    public int MaxItems { get; set; } = 200;

    /// <summary>Characters kept of one title or name after redaction.</summary>
    public int MaxTextChars { get; set; } = 120;

    /// <summary>Time budget of one provider call.</summary>
    public double ProviderTimeoutSeconds { get; set; } = 10;
}
