using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Registries;

public sealed record ModelMutationError(string Message);

/// <summary>
/// Model Registry (T-016, requisito 3): CRUD, scoperta e test verso i provider,
/// promozione a stable. Le mutazioni vere (Apply*) non passano dal motore di regole:
/// lo fa il chiamante (endpoint o ApprovalsService dopo un'approvazione) tramite
/// ControlPlaneGate; questa classe e' solo lo stato e la sua validazione.
/// </summary>
public sealed class ModelRegistry
{
    private readonly ModelStore _store;
    private readonly ModelProviderClient _client;
    private readonly LocalModelProfileCache _profiles;

    public ModelRegistry(ModelStore store, ModelProviderClient client, ApprovalsService approvals, LocalModelProfileCache profiles)
    {
        _store = store;
        _client = client;
        _profiles = profiles;

        approvals.RegisterHashProvider("model", id => _store.Get(id) is { } row ? HashOf(row) : null);
        approvals.RegisterHandler("model.create", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ModelCreateRequest>(payloadJson, RyzhukJson.Options)!;
            return Task.FromResult<object?>(ApplyCreate(payload));
        });
        approvals.RegisterHandler("model.patch", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ModelPatchPayload>(payloadJson, RyzhukJson.Options)!;
            return (object?)ApplyPatch(payload.Id, payload.Request);
        });
        approvals.RegisterHandler("model.delete", (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ModelDeletePayload>(payloadJson, RyzhukJson.Options)!;
            ApplyDelete(payload.Id);
            return Task.FromResult<object?>(new { deleted = payload.Id });
        });
        approvals.RegisterHandler("model.test", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ModelTestPayload>(payloadJson, RyzhukJson.Options)!;
            return (object?)await TestAsync(payload.Id, ct).ConfigureAwait(false);
        });
        approvals.RegisterHandler("model.discover", async (payloadJson, ct) =>
        {
            var payload = JsonSerializer.Deserialize<ModelDiscoverRequest>(payloadJson, RyzhukJson.Options)!;
            var (success, discoveredModels, error) = await DiscoverAsync(payload, ct).ConfigureAwait(false);
            return (object?)new { success, models = discoveredModels, error };
        });
    }

    public sealed record ModelPatchPayload(string Id, ModelPatchRequest Request);

    public sealed record ModelDeletePayload(string Id);

    public sealed record ModelTestPayload(string Id);

    public IReadOnlyList<ModelConfig> List() => _store.ListAll().Select(ToDto).ToList();

    public ModelConfig? Get(string id) => _store.Get(id) is { } row ? ToDto(row) : null;

    /// <summary>Hash del contenuto rilevante per l'approvazione (esclude LastTest, telemetria volatile che non e' una modifica di configurazione).</summary>
    public static string HashOf(ModelRow row) => CanonicalJson.Sha256Hex(new
    {
        row.Id,
        row.Provider,
        row.Role,
        row.Status,
        row.IsPrimaryForRole,
        row.IsFallbackForRole,
        row.BaseUrl,
        row.Temperature,
        row.TopP,
        row.MaxTokens,
        row.ContextWindow,
        HasKey = row.ApiKeyProtected is { Length: > 0 },
    });

    public string? CurrentHash(string id) => _store.Get(id) is { } row ? HashOf(row) : null;

    /// <summary>
    /// Parametri di generazione EFFETTIVI per un modello (T-041b requisito 2, RFC-011
    /// §3.2): per un modello Ollama con un profilo di Ryzhuk OS (stessa
    /// <see cref="LocalModelProfileCache"/> dell'endpoint <c>GET
    /// /v1/assistant/models/local-profiles</c> - mai una seconda copia/chiamata),
    /// Temperature/NumCtx/MaxTokens vengono dal profilo, non dai campi
    /// <see cref="ModelRow.Temperature"/>/<see cref="ModelRow.MaxTokens"/> locali di
    /// questo registro, che restano il RIPIEGO quando nessun profilo di Ryzhuk OS
    /// corrisponde (modello non-Ollama, o Ollama ma Ryzhuk OS non lo conosce/e'
    /// irraggiungibile - <see cref="LocalModelProfilesView.Stale"/> non impedisce la
    /// risoluzione: una copia ferma resta meglio di nessun parametro, RFC-008 D7).
    /// Punto UNICO di risoluzione (non riscritto altrove): ogni chiamante che deve
    /// sapere i parametri di generazione effettivi di un modello passa da qui, mai da
    /// <c>row.Temperature</c>/<c>row.MaxTokens</c> direttamente.
    /// </summary>
    public async Task<ResolvedGenerationParameters?> ResolveGenerationParametersAsync(string id, CancellationToken ct)
    {
        var row = _store.Get(id);
        if (row is null)
        {
            return null;
        }

        if (row.Provider == ModelProvider.Ollama)
        {
            // ModelRow non ha un campo "tag" separato: per un modello Ollama, Id E' il
            // tag (stesso valore che DiscoverAsync legge da Ollama /api/tags "name" e
            // che l'utente conferma creando il modello) - la stessa chiave con cui
            // local_model_profile.py indicizza "ollama_tag" lato Ryzhuk OS, mai il suo
            // "id" di profilo (slug interno, un nome diverso per lo stesso modello).
            var view = await _profiles.GetAsync(ct).ConfigureAwait(false);
            var profile = view.Profiles.FirstOrDefault(p => p.OllamaTag == row.Id);
            var stale = view.Stale;
            if (profile is not null)
            {
                return new ResolvedGenerationParameters(
                    profile.Generation.Temperature ?? row.Temperature,
                    profile.Generation.NumPredict ?? row.MaxTokens,
                    profile.Generation.NumCtx,
                    FromProfile: true,
                    Stale: stale);
            }
        }

        return new ResolvedGenerationParameters(row.Temperature, row.MaxTokens, NumCtx: null, FromProfile: false, Stale: false);
    }

    /// <summary>Esito di <see cref="ResolveGenerationParametersAsync"/>: <see cref="FromProfile"/> dice se i valori vengono dal profilo di Ryzhuk OS o dal ripiego locale del registro.</summary>
    public sealed record ResolvedGenerationParameters(double? Temperature, int? MaxTokens, int? NumCtx, bool FromProfile, bool Stale);

    public (ModelConfig? Model, ModelMutationError? Error) ValidateCreate(ModelCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return (null, new ModelMutationError("id obbligatorio"));
        }

        if (_store.Get(request.Id) is not null)
        {
            return (null, new ModelMutationError($"modello gia' registrato: {request.Id}"));
        }

        return (null, null);
    }

    public ModelConfig ApplyCreate(ModelCreateRequest request)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var row = new ModelRow
        {
            Id = request.Id,
            Provider = request.Provider,
            Role = request.Role,
            Status = ModelStatus.Experimental,
            IsPrimaryForRole = false,
            IsFallbackForRole = false,
            BaseUrl = string.IsNullOrWhiteSpace(request.BaseUrl) ? ModelProviderClient.DefaultBaseUrl(request.Provider) : request.BaseUrl,
            Temperature = request.Temperature,
            TopP = request.TopP,
            MaxTokens = request.MaxTokens,
            ContextWindow = request.ContextWindow,
            ApiKeyProtected = Protect(request.ApiKey),
            CreatedAt = now,
            UpdatedAt = now,
        };
        _store.Upsert(row);
        return ToDto(row);
    }

    /// <summary>Vero se questa patch promuove il modello a stable (T-016 requisito 3: self_improve_stable/model_manage a rischio g3).</summary>
    public bool IsPromotionToStable(string id, ModelPatchRequest request)
    {
        if (request.Status != ModelStatus.Stable)
        {
            return false;
        }

        var current = _store.Get(id);
        return current is null || current.Status != ModelStatus.Stable;
    }

    /// <summary>
    /// DEC-040 p.5 (APIROLE1): API models do research, the local model decides. Every role except Researcher is a decision
    /// role, and so is any role this build does not know (fail closed).
    /// </summary>
    public static bool IsDecisionRole(ModelRole role) => role != ModelRole.Researcher;

    /// <summary>
    /// Refusal reason for a patch whose result would make a non-local service (API provider, unknown provider, remote or
    /// unparsable base URL: <see cref="ServiceCatalog.IsLocal"/>) the primary of a decision role; null when allowed or when
    /// the model does not exist (the caller answers 404). Checked before the gate and again in <see cref="ApplyPatch"/>.
    /// </summary>
    public string? ValidatePatch(string id, ModelPatchRequest request)
    {
        var current = _store.Get(id);
        return current is null ? null : PrimaryLocalityRefusal(Merge(current, request), request.IsPrimaryForRole == true);
    }

    // A disabled model is never routed, so disabling a legacy non-local primary stays possible; enabling it again, or a patch that sets the primary flag, is refused.
    private static string? PrimaryLocalityRefusal(ModelRow row, bool settingPrimary) =>
        row.IsPrimaryForRole && (settingPrimary || row.Status != ModelStatus.Disabled) && IsDecisionRole(row.Role) && !ServiceCatalog.IsLocal(row.ToDto(null))
            ? "un ruolo decisore accetta come primario solo un servizio locale (provider locale su indirizzo di loopback): i modelli API servono solo per la ricerca o come non primari"
            : null;

    public ModelConfig? ApplyPatch(string id, ModelPatchRequest request)
    {
        var current = _store.Get(id);
        if (current is null)
        {
            return null;
        }

        var updated = Merge(current, request);
        if (PrimaryLocalityRefusal(updated, request.IsPrimaryForRole == true) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        if (request.IsPrimaryForRole == true)
        {
            _store.ClearPrimaryForRole(current.Role, id);
        }

        _store.Upsert(updated);
        return ToDto(updated);
    }

    private static ModelRow Merge(ModelRow current, ModelPatchRequest request) =>
        current with
        {
            Status = request.Status ?? current.Status,
            IsPrimaryForRole = request.IsPrimaryForRole ?? current.IsPrimaryForRole,
            IsFallbackForRole = request.IsFallbackForRole ?? current.IsFallbackForRole,
            BaseUrl = request.BaseUrl ?? current.BaseUrl,
            Temperature = request.Temperature ?? current.Temperature,
            TopP = request.TopP ?? current.TopP,
            MaxTokens = request.MaxTokens ?? current.MaxTokens,
            ContextWindow = request.ContextWindow ?? current.ContextWindow,
            ApiKeyProtected = request.ApiKey is null ? current.ApiKeyProtected : Protect(request.ApiKey),
            UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
        };

    public bool ApplyDelete(string id) => _store.Delete(id);

    public async Task<(bool Success, IReadOnlyList<DiscoveredModel> Models, string? Error)> DiscoverAsync(ModelDiscoverRequest request, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(request.BaseUrl) ? ModelProviderClient.DefaultBaseUrl(request.Provider) : request.BaseUrl;
        return await _client.DiscoverAsync(request.Provider, baseUrl, request.ApiKey, ct).ConfigureAwait(false);
    }

    public async Task<ModelTestResult?> TestAsync(string id, CancellationToken ct)
    {
        var row = _store.Get(id);
        if (row is null)
        {
            return null;
        }

        var result = await _client.TestAsync(row.Provider, row.BaseUrl, row.DecryptApiKey(), id, ct).ConfigureAwait(false);
        var updated = row with { LastTestJson = JsonSerializer.Serialize(result, RyzhukJson.Options) };
        _store.Upsert(updated);
        return result;
    }

    /// <summary>Esito del fallback locale deterministico (T-018a2, RFC-009 §3.4): mai inventato - null quando nessun modello del ruolo e' idoneo (ne' primario ne' fallback), il chiamante lo trasforma in 409.</summary>
    public sealed record LocalRouteDecision(string SelectedModelId, string? FallbackModelId, string Reason);

    /// <summary>
    /// Modello primario del ruolo, poi il fallback del ruolo (nell'ordine, incarico
    /// T-018a2 requisito 2): usato SOLO quando Ryzhuk OS e' irraggiungibile o in 423,
    /// mai come sostituto silenzioso di una decisione reale dell'Adapter. I modelli
    /// disabilitati non sono mai idonei.
    /// </summary>
    public LocalRouteDecision? LocalRoute(ModelRole role) => LocalRoute(role, static _ => true);

    /// <summary>
    /// Fallback locale per una richiesta di routing (AUDITFIX1A, GAP-S1): solo i dati Public possono andare a un provider API;
    /// Internal, Confidential, Restricted e valori sconosciuti scelgono solo servizi davvero locali (provider locale E BaseUrl loopback,
    /// <see cref="ModelProviderLocality.IsLocalService"/>, AUDITFIX1D), sia come selezionato sia come fallback. Nessun locale idoneo =
    /// null (409 dal chiamante), mai un API ne' un vLLM/Ollama remoto.
    /// </summary>
    public LocalRouteDecision? LocalRoute(ModelRole role, ModelRouteDataClassification classification) =>
        LocalRoute(role, r => ModelProviderLocality.IsAllowedFor(r.Provider, r.BaseUrl, classification));

    private LocalRouteDecision? LocalRoute(ModelRole role, Func<ModelRow, bool> eligible)
    {
        var candidates = _store.ListAll().Where(r => r.Role == role && r.Status != ModelStatus.Disabled && eligible(r)).ToList();
        var primary = candidates.FirstOrDefault(r => r.IsPrimaryForRole);
        var fallback = candidates.FirstOrDefault(r => r.IsFallbackForRole);
        if (primary is not null)
        {
            return new LocalRouteDecision(
                primary.Id,
                fallback?.Id,
                $"nessun contatto con Ryzhuk OS: modello primario del ruolo {ToDto(primary).Role} dal registro locale dell'assistente");
        }

        if (fallback is not null)
        {
            return new LocalRouteDecision(
                fallback.Id,
                null,
                $"nessun contatto con Ryzhuk OS e nessun primario per il ruolo {ToDto(fallback).Role}: uso il fallback dal registro locale");
        }

        return null;
    }

    /// <summary>Id del modello primario di ruolo planner (usato per AssistantStatus.primary_model, T-016 requisito 3).</summary>
    public string? PrimaryModelId() =>
        _store.ListAll().FirstOrDefault(r => r.IsPrimaryForRole && r.Role == ModelRole.Planner)?.Id
        ?? _store.ListAll().FirstOrDefault(r => r.IsPrimaryForRole)?.Id;

    /// <summary>Ripristina da uno snapshot (SnapshotService): preserva la chiave dei modelli che esistono ancora, la perde per quelli ricreati (mai in chiaro nello snapshot).</summary>
    public void RestoreFrom(IReadOnlyList<ModelConfig> snapshotModels)
    {
        var currentIds = _store.ListAll().Select(r => r.Id).ToHashSet();
        var snapshotIds = snapshotModels.Select(m => m.Id).ToHashSet();

        foreach (var staleId in currentIds.Except(snapshotIds))
        {
            _store.Delete(staleId);
        }

        foreach (var model in snapshotModels)
        {
            var existing = _store.Get(model.Id);
            var restored = new ModelRow
            {
                Id = model.Id,
                Provider = model.Provider,
                Role = model.Role,
                Status = model.Status,
                IsPrimaryForRole = model.IsPrimaryForRole,
                IsFallbackForRole = model.IsFallbackForRole,
                BaseUrl = model.BaseUrl,
                Temperature = model.Temperature,
                TopP = model.TopP,
                MaxTokens = model.MaxTokens,
                ContextWindow = model.ContextWindow,
                ApiKeyProtected = existing?.ApiKeyProtected, // mai nello snapshot: si perde se il modello era stato eliminato
                CreatedAt = model.CreatedAt,
                UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
                LastTestJson = existing?.LastTestJson,
            };

            // DEC-040 p.5: a snapshot never brings back a non-local primary for a decision role; the model is restored as non-primary.
            _store.Upsert(PrimaryLocalityRefusal(restored, settingPrimary: true) is null ? restored : restored with { IsPrimaryForRole = false });
        }
    }

    private static byte[]? Protect(string? apiKey) =>
        string.IsNullOrEmpty(apiKey) ? null : LocalSecretBox.Protect(System.Text.Encoding.UTF8.GetBytes(apiKey));

    private static ModelConfig ToDto(ModelRow row)
    {
        ModelTestResult? lastTest = null;
        if (row.LastTestJson is { Length: > 0 })
        {
            lastTest = JsonSerializer.Deserialize<ModelTestResult>(row.LastTestJson, RyzhukJson.Options);
        }

        return row.ToDto(lastTest);
    }
}
