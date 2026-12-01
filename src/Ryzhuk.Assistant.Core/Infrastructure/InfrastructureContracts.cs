namespace Ryzhuk.Assistant.Core.Infrastructure;

public enum InfrastructureProvider
{
    GitHub,
    Cloudflare,
    HetznerSsh,
}

public enum InfrastructureRisk
{
    ReadOnly,
    Reversible,
    Controlled,
    Critical,
}

public sealed record InfrastructureTarget(
    string Id,
    InfrastructureProvider Provider,
    string Environment,
    string Endpoint,
    string CredentialReference,
    InfrastructureRisk DefaultRisk);

public sealed record InfrastructureOperation(
    string TargetId,
    string Operation,
    InfrastructureRisk Risk,
    bool RequiresApproval,
    string Reason);

public sealed record InfrastructureOperationResult(
    string TargetId,
    string Operation,
    bool Success,
    bool Verified,
    string Summary,
    string CorrelationId);

public interface IInfrastructureProvider
{
    InfrastructureProvider Provider { get; }

    Task<InfrastructureOperationResult> ExecuteAsync(
        InfrastructureOperation operation,
        CancellationToken cancellationToken = default);
}
