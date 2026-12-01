using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>
/// Read-only service catalog (SERVIZI1A): every registered model with its locality and price per million tokens.
/// Prices come from the owner-overridable <see cref="AgentPriceList"/>, read on every call so an edit shows up without a restart.
/// Fail closed: an unknown provider is external, and an external model without an exact price entry is "costo ignoto" (null), never 0.
/// </summary>
public sealed class ServiceCatalog(ModelRegistry models, AgentActivityOptions options)
{
    public ServiceCatalogDto Build() => Build(models.List(), options);

    public static ServiceCatalogDto Build(IReadOnlyList<ModelConfig> registered, AgentActivityOptions options)
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(options);

        var prices = AgentPriceList.Load(options.PriceListPath, out var error);
        var items = registered
            .Select(model => ToEntry(model, prices))
            .OrderBy(entry => entry.Locality == ServiceLocality.Local ? 0 : 1)
            .ThenBy(entry => entry.ModelId, StringComparer.Ordinal)
            .ToList();

        return new ServiceCatalogDto { Items = items, PriceListVersion = prices.Version, PriceListError = error };
    }

    /// <summary>
    /// Local only for a local provider kind whose base URL parses to a loopback host: a vLLM or Ollama on a remote GPU host is paid
    /// and sends prompts off the machine. The rule lives in <see cref="ModelProviderLocality.IsLocalService"/> (single source).
    /// </summary>
    public static bool IsLocal(ModelConfig model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return ModelProviderLocality.IsLocalService(model.Provider, model.BaseUrl);
    }

    private static ServiceEntryDto ToEntry(ModelConfig model, AgentPriceList prices)
    {
        var local = IsLocal(model);
        ModelPrice? price = null;
        if (!local && prices.Models.TryGetValue(model.Id, out var found))
        {
            price = found;
        }

        return new ServiceEntryDto
        {
            ModelId = model.Id,
            Provider = model.Provider,
            Role = model.Role,
            Status = model.Status,
            HasKey = model.HasKey,
            Locality = local ? ServiceLocality.Local : ServiceLocality.External,
            PriceInputUsdPerMtok = local ? 0m : price?.Input,
            PriceOutputUsdPerMtok = local ? 0m : price?.Output,
            CostKnown = local || price is not null,
        };
    }
}
