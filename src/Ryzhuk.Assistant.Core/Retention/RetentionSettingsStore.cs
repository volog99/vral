using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Retention;

/// <summary>The effective retention configuration; the stores read it on every use, so a change applies without a restart.</summary>
public interface IRetentionSettingsProvider
{
    RetentionSettings Current { get; }
}

/// <summary>
/// The one retention configuration (TASK-031), persisted as <c>retention.json</c> in the data directory with an atomic write
/// (temporary file in the same folder, then a move over the target). A missing file means the defaults. A file that cannot be
/// read or holds an out-of-range value is ignored fail-safe: the most conservative configuration applies
/// (<see cref="RetentionSettings.Conservative"/>: nothing is deleted earlier than the upper bounds allow) until the owner saves a
/// new one, and <see cref="LoadError"/> carries a fixed code. Only the numbers of <see cref="RetentionSettings"/> are stored.
/// </summary>
public sealed class RetentionSettingsStore : IRetentionSettingsProvider
{
    public const string FileInvalidCode = "retention_file_invalid";

    private readonly string _path;
    private readonly Lock _lock = new();
    private volatile RetentionSettings _current;
    private volatile string? _loadError;

    public RetentionSettingsStore(AssistantDataPaths paths)
        : this(RequirePaths(paths).RetentionSettingsPath)
    {
    }

    public RetentionSettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _current = Load(out var error);
        _loadError = error;
    }

    public RetentionSettings Current => _current;

    /// <summary>A fixed code when the file on disk was ignored at start (until the next save); null otherwise.</summary>
    public string? LoadError => _loadError;

    /// <summary>Validates, writes atomically, then publishes the new configuration. Nothing changes when the write fails.</summary>
    /// <exception cref="ArgumentException">A value is out of range; <see cref="ArgumentException.Message"/> is the field id.</exception>
    public void Save(RetentionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (RetentionBounds.FirstInvalidField(settings) is { } invalid)
        {
            throw new ArgumentException(invalid, nameof(settings));
        }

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

            _current = settings;
            _loadError = null;
        }
    }

    private RetentionSettings Load(out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(_path))
            {
                return RetentionSettings.Defaults;
            }

            var loaded = JsonSerializer.Deserialize<RetentionSettings>(File.ReadAllText(_path), RyzhukJson.Options);
            if (loaded is { Events: not null, AgentActivity: not null, FailureMemory: not null, CodingTasks: not null })
            {
                // A file written before the working memory or the agent-message registry existed lacks that section: it gets the default.
                loaded = loaded.WithMissingSectionDefaults();
                if (RetentionBounds.FirstInvalidField(loaded) is null)
                {
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Falls through to the conservative configuration below.
        }

        error = FileInvalidCode;
        return RetentionSettings.Conservative;
    }

    private static AssistantDataPaths RequirePaths(AssistantDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return paths;
    }
}
