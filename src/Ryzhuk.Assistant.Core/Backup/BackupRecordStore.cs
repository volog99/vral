using System.Text.Json;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>The last successful backup as recorded in the data directory.</summary>
public sealed record BackupRecord(DateTimeOffset CompletedUtc, string Path, long SizeBytes);

/// <summary>
/// <c>backup-last.json</c> in the data directory (atomic write): the one fact the health doctor needs. It holds no secret and is never part
/// of a backup. A missing or unreadable file means "no backup recorded".
/// </summary>
public static class BackupRecordStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Write(string dataRoot, BackupRecord record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentNullException.ThrowIfNull(record);
        var path = Path.Combine(dataRoot, AssistantDataPaths.BackupRecordFileName);
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("n");
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(record, Json));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public static BackupRecord? Read(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        try
        {
            var path = Path.Combine(dataRoot, AssistantDataPaths.BackupRecordFileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<BackupRecord>(File.ReadAllBytes(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The probe behind the health check: when the last backup completed, null when none is recorded.</summary>
    public static DateTimeOffset? ReadLastCompletedUtc(string dataRoot) => Read(dataRoot)?.CompletedUtc;
}
