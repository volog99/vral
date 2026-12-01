using System.Text.Json;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// The result of reading <c>profile.json</c>: no file = (null, null, null, false); an unreadable or invalid file = (null, null,
/// <see cref="ProfileCodes.FileInvalid"/>, true). <see cref="Exists"/> tells "first run" (no file) from "a file with empty slots".
/// A slot stored before the compatibility-form rule (e.g. a trait with a superscript or a no-break space) is still returned: it fails
/// only that rule, which guards what is WRITTEN and what the chat reads (<see cref="ProfileService.ActiveProfile"/>), not what is shown.
/// </summary>
public sealed record ProfileLoad(AssistantProfile? Active, AssistantProfile? Proposal, string? Error, bool Exists)
{
    public ProfileSlots Slots => new(Active, Proposal);
}

public sealed class ProfileStore
{
    private const long MaxFileBytes = 16 * 1024;

    private readonly string _path;
    private readonly SecretRedactor _redactor;
    private readonly Lock _lock = new();

    public ProfileStore(AssistantDataPaths paths, SecretRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(redactor);
        _path = paths.ProfilePath;
        _redactor = redactor;
    }

    public SecretRedactor Redactor => _redactor;

    public ProfileLoad Load()
    {
        lock (_lock)
        {
            return LoadLocked();
        }
    }

    /// <summary>
    /// Runs <paramref name="change"/> on the current file content under the store lock, writes the result atomically, then runs
    /// <paramref name="afterWrite"/> (the audit). When that throws, the previous file (or its absence) is restored and the exception propagates.
    /// <paramref name="change"/> returns null to leave the file untouched. Only a slot that <paramref name="change"/> writes takes the strict
    /// gate; a slot it carries over (the very instance the load returned, in the same slot) was already checked when it was read, so an
    /// older stored slot never blocks a write of the other one.
    /// </summary>
    public ProfileSlots? Replace(Func<ProfileLoad, ProfileSlots?> change, Action<ProfileSlots, ProfileSlots> afterWrite)
    {
        lock (_lock)
        {
            var current = LoadLocked();
            if (change(current) is not { } next)
            {
                return null;
            }

            if (SlotsInvalid(next, carriedFrom: current.Slots) is { } invalid)
            {
                throw new ProfileException(invalid);
            }

            var previous = File.Exists(_path) ? File.ReadAllBytes(_path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            WriteAtomic(JsonSerializer.SerializeToUtf8Bytes(ToWire(next), RyzhukJson.Options));
            try
            {
                afterWrite(current.Slots, next);
            }
            catch
            {
                Restore(previous);
                throw;
            }

            return next;
        }
    }

    /// <summary>The first invalid slot's code. With <paramref name="carriedFrom"/> null every slot is stored content (a load); otherwise a slot is stored content only when it is the same instance as the loaded one.</summary>
    private string? SlotsInvalid(ProfileSlots slots, ProfileSlots? carriedFrom) =>
        SlotInvalid(slots.Active, ProfileStatuses.Active, stored: carriedFrom is null || ReferenceEquals(slots.Active, carriedFrom.Active))
        ?? SlotInvalid(slots.Proposal, ProfileStatuses.Proposed, stored: carriedFrom is null || ReferenceEquals(slots.Proposal, carriedFrom.Proposal));

    private string? SlotInvalid(AssistantProfile? slot, string status, bool stored) =>
        slot is null ? null : slot.Status != status ? ProfileCodes.InvalidStatus : ProfileRules.FirstInvalid(slot, _redactor, stored);

    private ProfileLoad LoadLocked()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new ProfileLoad(null, null, null, false);
            }

            if (new FileInfo(_path).Length <= MaxFileBytes && ParseSlots(File.ReadAllText(_path)) is { } slots && SlotsInvalid(slots, carriedFrom: null) is null)
            {
                return new ProfileLoad(slots.Active, slots.Proposal, null, true);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // Falls through to the fixed error code below.
        }

        return new ProfileLoad(null, null, ProfileCodes.FileInvalid, true);
    }

    /// <summary>The two-slot format, or the first single-profile format (read as the slot its status names); null for anything else.</summary>
    private static ProfileSlots? ParseSlots(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var root = document.RootElement;
        if (root.TryGetProperty("name", out _))
        {
            var legacy = root.Deserialize<Wire>(RyzhukJson.Options)?.ToProfile();
            return legacy is null ? null : legacy.Status == ProfileStatuses.Active ? new ProfileSlots(legacy, null) : new ProfileSlots(null, legacy);
        }

        if (!root.TryGetProperty("active", out _) && !root.TryGetProperty("proposal", out _))
        {
            return null;
        }

        var file = root.Deserialize<SlotsWire>(RyzhukJson.Options);
        if (file is null || (file.Active is not null && file.Active.ToProfile() is null) || (file.Proposal is not null && file.Proposal.ToProfile() is null))
        {
            return null;
        }

        return new ProfileSlots(file.Active?.ToProfile(), file.Proposal?.ToProfile());
    }

    private void WriteAtomic(byte[] content)
    {
        var temporary = _path + ".tmp-" + Guid.NewGuid().ToString("n");
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, _path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private void Restore(byte[]? previous)
    {
        try
        {
            if (previous is null)
            {
                File.Delete(_path);
            }
            else
            {
                WriteAtomic(previous);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original exception (the failed audit) is the one the caller must see.
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static SlotsWire ToWire(ProfileSlots slots) => new(slots.Active is null ? null : ToWire(slots.Active), slots.Proposal is null ? null : ToWire(slots.Proposal));

    private static Wire ToWire(AssistantProfile p) => new(p.Name, p.Address, p.Tone, p.Style, [.. p.Traits], p.Status, p.UpdatedAt, p.UpdatedBy);

    private sealed record SlotsWire(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Wire? Active,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Wire? Proposal);

    private sealed record Wire(string? Name, string? Address, string? Tone, string? Style, List<string?>? Traits, string? Status, DateTimeOffset? UpdatedAt, string? UpdatedBy)
    {
        public AssistantProfile? ToProfile() =>
            Name is null || Address is null || Tone is null || Style is null || Traits is null || Traits.Any(t => t is null) || Status is null || UpdatedAt is null || UpdatedBy is null
                ? null
                : new AssistantProfile(Name, Address, Tone, Style, Traits!.Select(t => t!).ToList(), Status, UpdatedAt.Value, UpdatedBy);
    }
}
