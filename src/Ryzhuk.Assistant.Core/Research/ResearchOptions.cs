namespace Ryzhuk.Assistant.Core.Research;

/// <summary>Limits of a research run (TASK-045b), bound from the <c>Research:Run</c> configuration section.</summary>
public sealed class ResearchOptions
{
    public const string SectionName = "Research:Run";

    /// <summary>Pages read by one run.</summary>
    public int MaxSources { get; init; } = 10;

    /// <summary>Characters of text kept from one page (the quarantine file is read up to four bytes per character).</summary>
    public int MaxExtractChars { get; init; } = 100_000;

    /// <summary>Characters of text stored and reported per page.</summary>
    public int ExcerptChars { get; init; } = 500;

    public int MaxQuestionChars { get; init; } = 2000;

    public int MaxUrlChars { get; init; } = 2048;

    /// <summary>Runs that may be queued or running at once; the next request is refused with <c>queue_full</c>.</summary>
    public int MaxActiveRuns { get; init; } = 20;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxSources, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxExtractChars, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(ExcerptChars, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxQuestionChars, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxUrlChars, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxActiveRuns, 1);
        // The byte cap of one quarantine read (four bytes per character) must fit a long without wrapping.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxExtractChars, 100_000_000);
    }
}
