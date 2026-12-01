using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>
/// The owner's global mission caps (TASK-044b1), persisted as <c>mission-limits.json</c> in the data directory with an atomic write
/// (temporary file in the same folder, then a move over the target). There is NO built-in default: a missing, empty, unreadable,
/// oversize, malformed or non-positive file is "unavailable" (<see cref="TryRead"/> returns false), which denies level 4. Every
/// read goes to the disk (no cache), so an edit or a corruption is seen by the very next mission step and a restart changes
/// nothing. Only the four numbers are stored. The only writers are <see cref="Save"/> and <see cref="Reset"/>, which the owner-only
/// <c>MissionLimitsAdmin</c> of 044b2 calls (and audits); nothing in the engine raises or writes a cap.
/// </summary>
public sealed class MissionLimitsStore
{
    /// <summary>The valid file is a few dozen bytes; anything bigger is garbage and is never read in full.</summary>
    private const int MaxFileBytes = 4096;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _path;
    private readonly Lock _lock = new();

    public MissionLimitsStore(AssistantDataPaths paths)
        : this(RequirePaths(paths).MissionLimitsPath)
    {
    }

    public MissionLimitsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>
    /// True and the caps when the file holds four positive numbers. False for EVERYTHING else, including any exception while
    /// reading: the caller treats false as "level 4 denied".
    /// </summary>
    public bool TryRead([NotNullWhen(true)] out GlobalMissionCaps? caps)
    {
        caps = null;
        try
        {
            var bytes = ReadBounded();
            if (bytes is null)
            {
                return false;
            }

            var json = bytes.AsMemory();
            if (json.Span.StartsWith(Utf8Bom))
            {
                json = json[Utf8Bom.Length..];
            }

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryNumber(root, "max_budget_eur", out var budget)
                || !TryInteger(root, "max_duration_hours", out var hours)
                || !TryInteger(root, "max_steps", out var steps)
                || !TryInteger(root, "max_review_cycles", out var cycles))
            {
                return false;
            }

            var read = new GlobalMissionCaps(budget, hours, steps, cycles);
            if (!read.IsValid)
            {
                return false;
            }

            caps = read;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or ArgumentException or NotSupportedException or FormatException or OverflowException)
        {
            caps = null;
            return false;
        }
    }

    /// <summary>Validates, then writes atomically. Nothing is written when a value is not positive.</summary>
    /// <exception cref="ArgumentException">A value is not positive; the message is a fixed code.</exception>
    public void Save(GlobalMissionCaps caps)
    {
        ArgumentNullException.ThrowIfNull(caps);
        if (!caps.IsValid)
        {
            throw new ArgumentException(MissionLimitCodes.MissionLimitInvalid, nameof(caps));
        }

        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var temporary = _path + ".tmp-" + Guid.NewGuid().ToString("n");
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(caps, RyzhukJson.Options));
                File.Move(temporary, _path, overwrite: true);
            }
            catch
            {
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    /// <summary>
    /// Puts the caps back as they were before a change that could not be audited (044b2): the previous caps, or no file at all when
    /// there were none (level 4 denied again). Only <c>MissionLimitsAdmin</c> calls it, and only to undo its own <see cref="Save"/>.
    /// </summary>
    public void Reset(GlobalMissionCaps? previous)
    {
        if (previous is not null)
        {
            Save(previous);
            return;
        }

        lock (_lock)
        {
            File.Delete(_path);
        }
    }

    /// <summary>The file content, or null when there is no file or it is bigger than the ceiling.</summary>
    private byte[]? ReadBounded()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length is 0 or > MaxFileBytes)
        {
            return null;
        }

        var buffer = new byte[(int)stream.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static bool TryNumber(JsonElement root, string name, out decimal value)
    {
        value = 0m;
        return root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out value);
    }

    private static bool TryInteger(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static AssistantDataPaths RequirePaths(AssistantDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return paths;
    }
}
