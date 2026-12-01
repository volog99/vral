using System.Globalization;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Install;

/// <summary>
/// Owner-configured allow-list of package hashes (<c>SHA256SUMS</c> format: 64 hex, two spaces, plain file name; <c>#</c> comments).
/// When configured, a package whose name is absent or whose hash differs is refused (fail-closed). Not a signature scheme (no Cosign/TUF, owner decision 15/10).
/// </summary>
public sealed class UpdateHashList
{
    private static readonly Regex Line = new(@"^([0-9a-fA-F]{64}) [ *]([A-Za-z0-9][A-Za-z0-9._-]{0,127})\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly Dictionary<string, string> _hashes;

    private UpdateHashList(Dictionary<string, string>? hashes)
    {
        _hashes = hashes ?? [];
        IsConfigured = hashes is not null;
    }

    /// <summary>No hash list configured: hash checking is off.</summary>
    public static UpdateHashList NotConfigured { get; } = new(null);

    public bool IsConfigured { get; }

    /// <summary>Upper bound of the list file; a real list has a few lines.</summary>
    public const long MaxFileBytes = 64 * 1024;

    /// <summary>
    /// Loads the owner's list from <paramref name="path"/>, which must be absolute, outside <paramref name="feedDir"/> and not a link.
    /// Every failure throws (<see cref="InvalidOperationException"/> location, <see cref="IOException"/> unreadable/missing,
    /// <see cref="FormatException"/> content): a missing or broken list never degrades to <see cref="NotConfigured"/>.
    /// </summary>
    public static UpdateHashList Load(string path, string feedDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(feedDir);
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(feedDir))
        {
            throw new InvalidOperationException("Hash list and feed paths must be absolute.");
        }

        var full = Path.GetFullPath(path);
        var feed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(feedDir)) + Path.DirectorySeparatorChar;
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (full.StartsWith(feed, cmp))
        {
            throw new InvalidOperationException("Hash list must live outside the feed folder.");
        }

        if (Directory.Exists(full))
        {
            throw new IOException("Hash list path is a directory.");
        }

        var info = new FileInfo(full);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Hash list not found.");
        }

        if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidOperationException("Hash list must not be a link.");
        }

        byte[] bytes;
        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = new byte[MaxFileBytes + 1];
            int total = 0;
            int read;
            while (total < bytes.Length && (read = stream.Read(bytes, total, bytes.Length - total)) > 0)
            {
                total += read;
            }

            if (total > MaxFileBytes)
            {
                throw new FormatException("Hash list too large.");
            }

            Array.Resize(ref bytes, total);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException("Hash list unreadable.", ex);
        }

        if (bytes.AsSpan().IndexOf((byte)0) >= 0 || bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
        {
            throw new FormatException("Hash list contains NUL or a BOM.");
        }

        string text;
        try
        {
            text = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (System.Text.DecoderFallbackException)
        {
            throw new FormatException("Hash list is not valid UTF-8.");
        }

        return Parse(text);
    }

    /// <summary>Throws <see cref="FormatException"/> on any malformed line: a broken list never degrades to "not configured".</summary>
    public static UpdateHashList Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var m = Line.Match(line);
            if (!m.Success)
            {
                throw new FormatException("Malformed hash list line.");
            }

            if (!map.TryAdd(m.Groups[2].Value, m.Groups[1].Value.ToLowerInvariant()))
            {
                throw new FormatException("Duplicate file name in hash list.");
            }
        }

        return new UpdateHashList(map);
    }

    public bool TryGetExpected(string fileName, out string sha256Hex) => _hashes.TryGetValue(fileName, out sha256Hex!);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"UpdateHashList(configured={IsConfigured}, entries={_hashes.Count})");
}
