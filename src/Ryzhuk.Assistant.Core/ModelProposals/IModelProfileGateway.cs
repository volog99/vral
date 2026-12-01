using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Core.ModelProposals;

/// <summary>
/// What is known of the local model profile behind a role. <see cref="Profile"/> is null (with a fixed <see cref="NotApplicableReason"/>)
/// when the role has no local model or Ryzhuk OS knows no profile for it. <see cref="Stale"/> is true when the profile comes from the
/// read-only local copy because Ryzhuk OS did not answer: it is shown, but never written over.
/// <see cref="RawProfile"/> is the profile exactly as Ryzhuk OS sent it (every member, known or not): the only thing a write may be
/// built from, because Ryzhuk OS replaces the whole profile. It is null for a stale profile, which is never written.
/// </summary>
public sealed record ModelProfileLookup(
    ModelRole Role,
    string? ModelId,
    RyzhukOsLocalModelProfile? Profile,
    bool Stale,
    string? NotApplicableReason,
    JsonObject? RawProfile = null);

/// <summary>Outcome of a profile write: <see cref="ErrorCode"/> is one of the fixed <see cref="ModelProfilePutErrors"/> values when not ok.</summary>
public sealed record ModelProfilePutResult(bool Ok, string? ErrorCode)
{
    public static ModelProfilePutResult Success { get; } = new(true, null);

    public static ModelProfilePutResult Failure(string code) => new(false, code);
}

public static class ModelProfilePutErrors
{
    /// <summary>Ryzhuk OS holds a newer revision than the one the body was built from: the profile changed meanwhile.</summary>
    public const string RevisionConflict = "revision_conflict";

    public const string Unavailable = "adapter_unavailable";
    public const string Blocked = "adapter_blocked";
    public const string Rejected = "adapter_rejected";
}

/// <summary>Fixed reasons a role has no writable profile.</summary>
public static class ModelProfileLookupReasons
{
    public const string RoleHasNoModel = "role_has_no_model";
    public const string RoleModelNotLocal = "role_model_not_local";
    public const string ProfileNotFound = "profile_not_found";
    public const string ProfileSourceUnavailable = "profile_source_unavailable";
}

/// <summary>
/// The only way the model proposals reach the local model profiles (TASK-021): reads resolve a role to its profile, the single write
/// forwards a whole profile body to Ryzhuk OS through the Adapter (the one writable source). Tests replace it with a fake.
/// </summary>
public interface IModelProfileGateway
{
    /// <summary>Read-only. One entry per requested role, in the same order, from one read of the profiles.</summary>
    Task<IReadOnlyList<ModelProfileLookup>> LookupRolesAsync(IReadOnlyList<ModelRole> roles, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="body"/> (a profile plus <c>expectedRevision</c>) as the owner's approved action. Never throws for an
    /// unreachable or refusing Ryzhuk OS: that is a failed result.
    /// </summary>
    Task<ModelProfilePutResult> PutAsync(string profileId, JsonElement body, string commandId, CancellationToken cancellationToken);
}

/// <summary>
/// Role -&gt; primary (else fallback) model of the registry -&gt; the Ryzhuk OS profile whose <c>ollama_tag</c> is that model id
/// (the same link <see cref="ModelRegistry.ResolveGenerationParametersAsync"/> uses). The profiles are read raw from the live source
/// (so nothing the typed record does not model is lost); when Ryzhuk OS does not answer, the read-only
/// <see cref="LocalModelProfileCache"/> copy is shown as stale.
/// </summary>
public sealed class RyzhukOsModelProfileGateway : IModelProfileGateway
{
    public const string PutChannel = "model_proposal";

    /// <summary>A profile is a few KiB; anything bigger than this is not read (and so never written back).</summary>
    internal const int MaxProfileChars = 512 * 1024;

    internal const int MaxProfiles = 256;

    /// <summary>Duplicate member names make the meaning of a profile ambiguous (readers disagree on which one wins): rejected, at any depth.</summary>
    private static readonly JsonDocumentOptions StrictDocument = new() { AllowDuplicateProperties = false };

    private readonly ModelRegistry _models;
    private readonly LocalModelProfileCache _profiles;
    private readonly RyzhukOsAdapterClient _adapter;

    public RyzhukOsModelProfileGateway(ModelRegistry models, LocalModelProfileCache profiles, RyzhukOsAdapterClient adapter)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(adapter);
        _models = models;
        _profiles = profiles;
        _adapter = adapter;
    }

    public async Task<IReadOnlyList<ModelProfileLookup>> LookupRolesAsync(IReadOnlyList<ModelRole> roles, CancellationToken cancellationToken)
    {
        var live = await ReadLiveAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<(RyzhukOsLocalModelProfile Profile, JsonObject? Raw)> profiles;
        var stale = false;
        if (live is not null)
        {
            profiles = live;
        }
        else
        {
            var view = await _profiles.GetAsync(cancellationToken).ConfigureAwait(false);
            profiles = view.Profiles.Select(p => (p, (JsonObject?)null)).ToList();
            stale = view.Stale;
        }

        var lookups = new List<ModelProfileLookup>(roles.Count);
        foreach (var role in roles)
        {
            lookups.Add(Resolve(role, profiles, stale));
        }

        return lookups;
    }

    public async Task<ModelProfilePutResult> PutAsync(string profileId, JsonElement body, string commandId, CancellationToken cancellationToken)
    {
        var result = await _adapter.PutLocalModelProfileAsync(
            profileId, body, ActionOriginType.OwnerCommand, PutChannel, commandId, cancellationToken).ConfigureAwait(false);
        if (result.IsOk)
        {
            return ModelProfilePutResult.Success;
        }

        if (result.StatusCode == 409)
        {
            return ModelProfilePutResult.Failure(ModelProfilePutErrors.RevisionConflict);
        }

        return ModelProfilePutResult.Failure(result.Outcome switch
        {
            RyzhukOsAdapterOutcome.Unreachable => ModelProfilePutErrors.Unavailable,
            RyzhukOsAdapterOutcome.Blocked => ModelProfilePutErrors.Blocked,
            _ => ModelProfilePutErrors.Rejected,
        });
    }

    /// <summary>The live profiles, typed and raw, or null when Ryzhuk OS did not answer or answered something that cannot be forwarded safely (too many, too big, not an object).</summary>
    private async Task<List<(RyzhukOsLocalModelProfile Profile, JsonObject? Raw)>?> ReadLiveAsync(CancellationToken cancellationToken)
    {
        var result = await _adapter.GetLocalModelProfilesRawAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsOk
            || result.Value.ValueKind != JsonValueKind.Object
            || !result.Value.TryGetProperty("profiles", out var array)
            || array.ValueKind != JsonValueKind.Array
            || array.GetArrayLength() > MaxProfiles)
        {
            return null;
        }

        var profiles = new List<(RyzhukOsLocalModelProfile, JsonObject?)>();
        foreach (var element in array.EnumerateArray())
        {
            try
            {
                var text = element.GetRawText();
                if (text.Length > MaxProfileChars
                    || JsonNode.Parse(text, documentOptions: StrictDocument) is not JsonObject raw
                    || element.Deserialize<RyzhukOsLocalModelProfile>(RyzhukJson.Options) is not { } typed)
                {
                    return null;
                }

                profiles.Add((typed, raw));
            }
            catch (JsonException)
            {
                // A duplicate member name (or any malformed profile) is never forwarded.
                return null;
            }
        }

        return profiles;
    }

    private ModelProfileLookup Resolve(ModelRole role, IReadOnlyList<(RyzhukOsLocalModelProfile Profile, JsonObject? Raw)> profiles, bool stale)
    {
        if (_models.LocalRoute(role)?.SelectedModelId is not { } modelId)
        {
            return new ModelProfileLookup(role, null, null, false, ModelProfileLookupReasons.RoleHasNoModel);
        }

        if (_models.Get(modelId) is not { Provider: ModelProvider.Ollama })
        {
            return new ModelProfileLookup(role, modelId, null, false, ModelProfileLookupReasons.RoleModelNotLocal);
        }

        var match = profiles.FirstOrDefault(p => string.Equals(p.Profile.OllamaTag, modelId, StringComparison.Ordinal));
        if (match.Profile is null)
        {
            var reason = stale ? ModelProfileLookupReasons.ProfileSourceUnavailable : ModelProfileLookupReasons.ProfileNotFound;
            return new ModelProfileLookup(role, modelId, null, stale, reason);
        }

        return new ModelProfileLookup(role, modelId, match.Profile, stale, null, match.Raw);
    }
}
