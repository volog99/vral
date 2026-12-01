using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public sealed class InfrastructureReadCapability : ICapability
{
    private static readonly IReadOnlySet<string> AllowedOperations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "github.auth.verify",
        "cloudflare.token.verify",
        "server.inventory.read",
        "server.health.read",
        "server.disk.read",
        "server.memory.read",
        "server.containers.read"
    };

    private readonly IReadOnlyDictionary<InfrastructureProvider, IInfrastructureProvider> _providers;

    public InfrastructureReadCapability(IEnumerable<IInfrastructureProvider> providers)
    {
        _providers = providers.ToDictionary(x => x.Provider);
    }

    public CapabilityDescriptor Descriptor => new(
        "infrastructure.read",
        "Infrastructure read-only",
        CapabilityRisk.Safe,
        false,
        "Legge stato e preflight di GitHub, Cloudflare e server Hetzner senza modificare infrastruttura.");

    public async Task<object?> ExecuteAsync(
        CapabilityRequest request,
        CancellationToken cancellationToken = default)
    {
        var parameters = request.Parameters ?? new Dictionary<string, string>();
        if (!parameters.TryGetValue("target_id", out var targetId) || string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException("Parameter 'target_id' is required.");

        if (!parameters.TryGetValue("operation", out var operation) || !AllowedOperations.Contains(operation))
            throw new ArgumentException("Parameter 'operation' is missing or not allowlisted.");

        var provider = ResolveProvider(targetId);
        if (!_providers.TryGetValue(provider, out var adapter))
            throw new InvalidOperationException($"No adapter registered for provider '{provider}'.");

        var result = await adapter.ExecuteAsync(
            new InfrastructureOperation(
                targetId,
                operation,
                InfrastructureRisk.ReadOnly,
                false,
                request.Reason),
            cancellationToken);

        return result;
    }

    private static InfrastructureProvider ResolveProvider(string targetId)
    {
        if (targetId.StartsWith("hetzner-", StringComparison.OrdinalIgnoreCase))
            return InfrastructureProvider.HetznerSsh;
        if (targetId.Equals("github", StringComparison.OrdinalIgnoreCase))
            return InfrastructureProvider.GitHub;
        if (targetId.Equals("cloudflare", StringComparison.OrdinalIgnoreCase))
            return InfrastructureProvider.Cloudflare;

        throw new ArgumentException($"Unknown infrastructure target '{targetId}'.");
    }
}
