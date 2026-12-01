using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Diagnostics;

/// <summary>
/// STAB6: a trace for errors that background code swallows on purpose (a failed best-effort audit write after a state transition,
/// an exception that escapes one round of a send loop). It stores codes only: a count, the time of the last error and a constant
/// site id. An exception message or any other free text is never stored; a site id that is not a plain code becomes
/// <see cref="InvalidSite"/>.
/// </summary>
public sealed partial class BackgroundErrorCounter
{
    internal const string InvalidSite = "invalid_site";

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private long _count;
    private DateTimeOffset? _lastAt;
    private string? _lastSite;

    public BackgroundErrorCounter(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>Counts one swallowed error at <paramref name="siteId"/> (a constant code matching <c>^[a-z0-9_.]{1,64}$</c>). Never throws.</summary>
    public void Record(string siteId)
    {
        var site = siteId is not null && SitePattern().IsMatch(siteId) ? siteId : InvalidSite;
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            _count++;
            _lastAt = now;
            _lastSite = site;
        }
    }

    public BackgroundErrorSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new BackgroundErrorSnapshot(_count, _lastAt, _lastSite);
        }
    }

    // \z, not $: a trailing newline must not pass.
    [GeneratedRegex(@"\A[a-z0-9_.]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SitePattern();
}

/// <summary>Point-in-time reading of a <see cref="BackgroundErrorCounter"/>: codes only, never an exception text.</summary>
public sealed record BackgroundErrorSnapshot(long Count, DateTimeOffset? LastAt, string? LastSite);

/// <summary>The two process-wide counters of swallowed background errors (read by the health doctor in STAB6 slice 2).</summary>
public static class BackgroundErrors
{
    /// <summary>Best-effort audit writes that failed after a state transition was already final.</summary>
    public static BackgroundErrorCounter AuditGaps { get; } = new();

    /// <summary>Exceptions that escaped one round of a background send loop.</summary>
    public static BackgroundErrorCounter SendLoops { get; } = new();
}
