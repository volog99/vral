using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>One file of the data directory as stored in the archive.</summary>
public sealed record BackupManifestFile(string Path, long Size, string Sha256);

/// <summary>How many items of one exclusion category were left out of the archive (the names are never recorded).</summary>
public sealed record BackupManifestExclusion(string Category, int Count);

/// <summary>The inventory stored as <c>manifest.json</c> inside the encrypted payload: restore and verify check every file against it.</summary>
public sealed record BackupManifest(
    int Version,
    DateTimeOffset CreatedUtc,
    IReadOnlyList<BackupManifestFile> Files,
    IReadOnlyList<BackupManifestExclusion> Excluded)
{
    public const int CurrentVersion = 1;

    /// <summary>Name of the manifest entry inside the zip.</summary>
    public const string EntryName = "manifest.json";

    /// <summary>The manifest is read with a hard cap: it is parsed before any of its numbers is trusted.</summary>
    public const int MaxBytes = 64 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public byte[] ToJsonBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    public static BackupManifest? TryParse(ReadOnlySpan<byte> utf8)
    {
        try
        {
            return JsonSerializer.Deserialize<BackupManifest>(utf8, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
