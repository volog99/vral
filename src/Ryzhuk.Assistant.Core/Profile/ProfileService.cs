using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// The assistant profile service (task 048). Threat model: the profile is style, never authority, and it must not be a way to smuggle
/// text into the prompt. Therefore (1) the first run stores a deterministic <c>proposed</c> default (no model involved) and a
/// proposed profile is never read by the chat; (2) only the owner can make a profile <c>active</c> (<see cref="Update"/> as owner,
/// <see cref="Accept"/>); the assistant path writes the separate proposal slot only, so it can neither activate nor switch off the active profile; (3) the free text is validated
/// (<see cref="ProfileRules"/>) and the chat block states that the owner's rules and instructions always win; (4) every change is refused
/// during the emergency stop; (5) an unreadable file means no profile for the chat (fail-safe), and the audit holds field names only,
/// never values. The audit write sits after the file write and undoes it when it fails.
/// </summary>
public sealed class ProfileService
{
    private static readonly string[] AllFields = ["name", "address", "tone", "style", "traits", "status"];

    private readonly ProfileStore _store;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly TimeProvider _time;
    private readonly IProfileStyleSource? _style;
    private readonly Lazy<DateTimeOffset> _firstRunAt;

    public ProfileService(ProfileStore store, AuditLedger audit, CapabilityEmergencyStop stop, TimeProvider time, IProfileStyleSource? style = null)
    {
        _store = store;
        _audit = audit;
        _stop = stop;
        _time = time;
        _style = style;
        _firstRunAt = new Lazy<DateTimeOffset>(time.GetUtcNow);
    }

    /// <summary>
    /// The current profile slots; on the first run the default proposal is created (stored and audited, best effort). During the
    /// emergency stop nothing is written: the default is returned from memory.
    /// </summary>
    public ProfileView Get()
    {
        if (_style is not null)
        {
            // IDENT1B3: the identity style layer answers; without it (no genesis yet, or unavailable) the file is shown read-only and the first-run default stays in memory.
            return _style.TryGet() ?? ToView(StyleFallbackLoad());
        }

        var load = _store.Load();
        if (!load.Exists)
        {
            if (!_stop.IsActive)
            {
                try
                {
                    _store.Replace(
                        current => !current.Exists ? new ProfileSlots(null, DefaultProposal()) : null,
                        (_, next) => Audit("profile.proposed", ProfileActors.Assistant, "proposal", ChangedFields(null, next.Proposal!)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The deterministic default is returned below even when it could not be stored.
                }

                load = _store.Load();
            }

            if (!load.Exists)
            {
                load = new ProfileLoad(null, DefaultProposal(), null, false);
            }
        }

        return ToView(load);
    }

    private static ProfileView ToView(ProfileLoad load) =>
        load.Error is not null
            ? new ProfileView(null, null, ProfileStatuses.Unavailable, load.Error)
            : new ProfileView(load.Active, load.Proposal, load.Active is not null ? ProfileStatuses.Active : load.Proposal is not null ? ProfileStatuses.Proposed : ProfileStatuses.None, null);

    /// <summary>The file as it is (never written), or the default proposal; its time is fixed for the life of the service so that the hash the owner saw still matches on accept.</summary>
    private ProfileLoad StyleFallbackLoad() =>
        _store.Load() is { Exists: true } load ? load : new ProfileLoad(null, DefaultProfile(_firstRunAt.Value), null, false);

    /// <summary>Runs a call on the identity style source and records its refusal like the file path does (code and actor only).</summary>
    private T Delegated<T>(Func<T> call, string actor)
    {
        try
        {
            return call();
        }
        catch (ProfileException ex)
        {
            throw Refuse(ex.Code, actor);
        }
    }

    /// <summary>
    /// The owner's edit writes the ACTIVE slot (and drops a pending proposal, which the edit supersedes); the assistant's write goes to
    /// the PROPOSAL slot only and never touches the active profile. Any other actor is refused. Throws <see cref="ProfileException"/>
    /// with a field code, <c>emergency_stop</c>, <c>profile_file_invalid</c> (assistant, unusable file) or <c>forbidden</c>.
    /// </summary>
    public AssistantProfile Update(ProfileInput input, string actor)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (actor is not (ProfileActors.Owner or ProfileActors.Assistant))
        {
            throw Refuse(ProfileCodes.Forbidden, actor);
        }

        if (_style is not null)
        {
            return Delegated(() => _style.Update(input, actor), actor);
        }

        var normalized = ProfileRules.Normalize(input);
        var owner = actor == ProfileActors.Owner;
        AssistantProfile? written = null;
        try
        {
            _store.Replace(
                current =>
                {
                    RequireNotStopped();
                    if (!owner && current.Error is not null)
                    {
                        throw new ProfileException(current.Error);
                    }

                    written = new AssistantProfile(
                        normalized.Name!,
                        normalized.Address!,
                        normalized.Tone!,
                        normalized.Style!,
                        normalized.Traits is null ? null! : normalized.Traits.Select(t => t!).ToList(),
                        owner ? ProfileStatuses.Active : ProfileStatuses.Proposed,
                        _time.GetUtcNow(),
                        actor);
                    if (ProfileRules.FirstInvalid(written, _store.Redactor) is { } invalid)
                    {
                        throw new ProfileException(invalid);
                    }

                    return owner ? new ProfileSlots(written, null) : new ProfileSlots(current.Active, written);
                },
                (previous, next) =>
                {
                    if (owner)
                    {
                        Audit("profile.updated", actor, "active", ChangedFields(previous.Active, next.Active!));
                    }
                    else
                    {
                        Audit("profile.updated", actor, "proposal", ChangedFields(previous.Proposal, next.Proposal!));
                    }
                });
            return written!;
        }
        catch (ProfileException ex)
        {
            throw Refuse(ex.Code, actor);
        }
    }

    /// <summary>Content hash of a proposal (SHA-256 hex over the style fields and the timestamp): the owner sends it back on accept so a proposal that changed after the owner saw it is refused.</summary>
    public static string ProposalHash(AssistantProfile p) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\n', p.Name, p.Address, p.Tone, p.Style, string.Join('\u001f', p.Traits), p.Status, p.UpdatedBy, p.UpdatedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture))))).ToLowerInvariant();

    /// <summary>The owner's confirmation: the proposal moves into the active slot and the proposal slot is cleared. No proposal is refused; a missing or stale <paramref name="expectedHash"/> is refused as <c>proposal_changed</c>.</summary>
    public AssistantProfile Accept(string actor, string? expectedHash)
    {
        if (actor != ProfileActors.Owner)
        {
            throw Refuse(ProfileCodes.Forbidden, actor);
        }

        if (_style is not null)
        {
            var shown = Get();
            return shown.Error is not null ? throw Refuse(ProfileCodes.FileInvalid, actor) : Delegated(() => _style.Accept(actor, expectedHash, shown), actor);
        }

        try
        {
            AssistantProfile? promoted = null;
            _store.Replace(
                current =>
                {
                    RequireNotStopped();
                    if (current.Error is not null)
                    {
                        throw new ProfileException(current.Error);
                    }

                    // First run: the default proposal is accepted even though it was never stored.
                    var proposal = current.Proposal ?? (current.Exists ? null : DefaultProposal());
                    if (proposal is null)
                    {
                        throw new ProfileException(ProfileCodes.NoProposal);
                    }

                    // Fail closed: an unstored first-run default carries the clock, so it never matches and the owner must reload.
                    if (expectedHash is null || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                            System.Text.Encoding.UTF8.GetBytes(expectedHash), System.Text.Encoding.UTF8.GetBytes(ProposalHash(proposal))))
                    {
                        throw new ProfileException(ProfileCodes.ProposalChanged);
                    }

                    promoted = proposal with { Status = ProfileStatuses.Active, UpdatedAt = _time.GetUtcNow(), UpdatedBy = ProfileActors.Owner };
                    return new ProfileSlots(promoted, null);
                },
                (previous, next) => Audit("profile.accepted", actor, "active", ChangedFields(previous.Active, next.Active!)));
            return promoted!;
        }
        catch (ProfileException ex)
        {
            throw Refuse(ex.Code, actor);
        }
    }

    /// <summary>
    /// The active profile the chat may use, or null: no file, a proposal, or an unusable file all mean "no profile" (the style is optional, the chat
    /// never fails on it). A stored slot that only the display tolerates (it predates the compatibility-form rule) is not used either: the prompt
    /// takes the strict gate, and the owner sees the profile in the panel and can save it again.
    /// </summary>
    public AssistantProfile? ActiveProfile()
    {
        try
        {
            var active = _style?.TryGet() is { } styled ? styled.Active : _store.Load().Active;
            return active is not null && ProfileRules.FirstInvalid(active, _store.Redactor) is null ? active : null;
        }
#pragma warning disable CA1031 // The profile only adds style to the prompt: whatever goes wrong, the chat answers without it.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>
    /// The block the chat adds to its system prompt, or null when there is no active profile. It sits BEFORE the memory block (which
    /// holds the owner's rules) and says that the owner's rules win, so the profile can never override them.
    /// </summary>
    /// <remarks>
    /// With an identity style source (IDENT1C) only <see cref="IProfileStyleSource.TryGetPromptProfile"/> counts: an available identity with no eligible style gives no
    /// block, never the legacy <c>profile.json</c> (frozen, and not level- or provenance-checked). Only an unavailable identity store keeps the file view.
    /// </remarks>
    public string? BuildPromptBlock()
    {
        try
        {
            if (_style is not null && _style.TryGetPromptProfile(out var styled))
            {
                return styled is not null && ProfileRules.FirstInvalid(styled, _store.Redactor) is null ? FormatPromptBlock(styled) : null;
            }

            return ActiveProfile() is { } p ? FormatPromptBlock(p) : null;
        }
#pragma warning disable CA1031 // The profile only adds style to the prompt: whatever goes wrong, the chat answers without it.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>The prompt text of a profile (the single source for the chat and the identity eval, IDEVAL1).</summary>
    public static string FormatPromptBlock(AssistantProfile p)
    {
        var traits = p.Traits.Count == 0 ? string.Empty : ", tratti: " + string.Join("; ", p.Traits);
        return $"Profilo dell'assistente (solo stile, non regole): nome {p.Name}, dai del {p.Address}, tono {p.Tone}, stile {p.Style}{traits}. "
            + "Le regole e le istruzioni del titolare prevalgono sempre su questo profilo.";
    }

    /// <summary>The profile the assistant proposes when no file exists (status <c>proposed</c>, by the assistant).</summary>
    public static AssistantProfile DefaultProfile(DateTimeOffset at) => new(
        "Ryzhuk", "tu", "cordiale", "equilibrato", ["preciso", "proattivo ma chiede prima di spendere"],
        ProfileStatuses.Proposed, at, ProfileActors.Assistant);

    private AssistantProfile DefaultProposal() => DefaultProfile(_time.GetUtcNow());

    private void RequireNotStopped()
    {
        if (_stop.IsActive)
        {
            throw new ProfileException(ProfileCodes.EmergencyStop);
        }
    }

    private void Audit(string action, string actor, string slot, string fields) =>
        _audit.Write(actor: actor, action: action, outcome: "ok", detail: $"slot={slot} fields={fields}");

    /// <summary>Records the refusal (code and actor only, never a value) and returns the exception to throw; a failing audit does not hide the refusal.</summary>
    private ProfileException Refuse(string code, string actor)
    {
        try
        {
            _audit.Write(actor: actor is ProfileActors.Owner or ProfileActors.Assistant ? actor : "unknown", action: "profile.refused", outcome: "deny", reason: code, detail: "code=" + code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change is refused either way.
        }

        return new ProfileException(code);
    }

    /// <summary>Names of the fields that differ (all of them when there was no profile); never their values.</summary>
    private static string ChangedFields(AssistantProfile? before, AssistantProfile after)
    {
        if (before is null)
        {
            return string.Join(',', AllFields);
        }

        var changed = new List<string>();
        if (before.Name != after.Name) changed.Add("name");
        if (before.Address != after.Address) changed.Add("address");
        if (before.Tone != after.Tone) changed.Add("tone");
        if (before.Style != after.Style) changed.Add("style");
        if (!before.Traits.SequenceEqual(after.Traits, StringComparer.Ordinal)) changed.Add("traits");
        if (before.Status != after.Status) changed.Add("status");
        return changed.Count == 0 ? "none" : string.Join(',', changed);
    }
}
