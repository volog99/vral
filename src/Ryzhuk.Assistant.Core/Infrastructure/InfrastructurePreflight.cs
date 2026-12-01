using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public sealed record InfrastructurePreflightItem(
    string TargetId,
    string Operation,
    bool Success,
    bool Verified,
    string Summary,
    string CorrelationId);

public sealed record InfrastructurePreflightResult(
    bool Success,
    IReadOnlyList<InfrastructurePreflightItem> Items,
    string Summary);

public sealed class InfrastructurePreflight
{
    private readonly CapabilityGateway _gateway;

    private static readonly (string TargetId, string Operation)[] Checks =
    [
        ("github", "github.auth.verify"),
        ("cloudflare", "cloudflare.token.verify"),
        ("hetzner-37-27-191-255", "server.inventory.read"),
        ("hetzner-65-109-225-114", "server.inventory.read")
    ];

    public InfrastructurePreflight(CapabilityGateway gateway) => _gateway = gateway;

    public async Task<InfrastructurePreflightResult> RunAsync(
        string requestedBy = "owner",
        CancellationToken cancellationToken = default)
    {
        var items = new List<InfrastructurePreflightItem>(Checks.Length);

        foreach (var (targetId, operation) in Checks)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = new CapabilityRequest(
                "infrastructure.read",
                requestedBy,
                $"Infrastructure preflight: {targetId}/{operation}",
                new Dictionary<string, string>
                {
                    ["target_id"] = targetId,
                    ["operation"] = operation
                });

            try
            {
                var result = await _gateway.ExecuteAsync(request, cancellationToken);
                if (result is not InfrastructureOperationResult normalized)
                    throw new InvalidOperationException("Infrastructure capability returned an unexpected result.");

                items.Add(new(targetId, operation, normalized.Success, normalized.Verified,
                    normalized.Summary, normalized.CorrelationId));
            }
            catch (Exception ex)
            {
                items.Add(new(targetId, operation, false, false, ex.Message, Guid.NewGuid().ToString("N")));
            }
        }

        var success = items.All(x => x.Success && x.Verified);
        var summary = success
            ? "Infrastructure preflight completato: tutti i controlli read-only sono riusciti."
            : $"Infrastructure preflight completato con {items.Count(x => !x.Success || !x.Verified)} controllo/i non riuscito/i.";

        return new InfrastructurePreflightResult(success, items, summary);
    }
}
