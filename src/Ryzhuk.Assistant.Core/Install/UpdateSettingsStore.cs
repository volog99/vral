using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Install;

/// <summary>Owner update settings (TASK033FIXA); an unknown key (a mistyped `auto`) makes the file invalid. Without <see cref="FeedFolder"/> and <see cref="HashListPath"/> updating is not configured.</summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateSettings(bool Auto = true, string? FeedFolder = null, string? HashListPath = null)
{
    /// <summary>Used when <c>update.json</c> cannot be read: nothing is checked or applied.</summary>
    public static UpdateSettings Safe { get; } = new(Auto: false);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(FeedFolder) && !string.IsNullOrWhiteSpace(HashListPath);
}

/// <summary>
/// <c>update.json</c> in the data directory, same scheme as <see cref="Retention.RetentionSettingsStore"/>: atomic write, a missing file
/// means the defaults, a file that cannot be read gives <see cref="UpdateSettings.Safe"/> and <see cref="LoadError"/>. Read on every
/// check, so an owner edit applies without a restart. The feed and hash list paths come only from this file, never from a request.
/// </summary>
public sealed class UpdateSettingsStore
{
    public const string FileInvalidCode = "update_file_invalid";

    private readonly string _path;
    private readonly Lock _lock = new();

    public UpdateSettingsStore(AssistantDataPaths paths)
        : this(paths?.UpdateSettingsPath ?? throw new ArgumentNullException(nameof(paths)))
    {
    }

    public UpdateSettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>A fixed code when the last <see cref="Load"/> ignored the file; null otherwise.</summary>
    public string? LoadError { get; private set; }

    public UpdateSettings Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    LoadError = null;
                    return new UpdateSettings();
                }

                if (JsonSerializer.Deserialize<UpdateSettings>(File.ReadAllText(_path), RyzhukJson.Options) is { } loaded)
                {
                    LoadError = null;
                    return loaded;
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Falls through to the safe settings below.
            }

            LoadError = FileInvalidCode;
            return UpdateSettings.Safe;
        }
    }

    public void Save(UpdateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var temporary = _path + ".tmp-" + Guid.NewGuid().ToString("n");
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(settings, RyzhukJson.Options));
                File.Move(temporary, _path, overwrite: true);
            }
            catch
            {
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}
