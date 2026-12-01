using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1C: breaks the construction cycle AssistantService -> MissionService -> MissionRunner -> IPermissionCheck -> IPermissionPolicy
/// (AssistantService). The real policy is resolved on the first question, never while the graph is being built. A failure to resolve
/// it throws; <see cref="PermissionCheck"/> turns that into a denial (fail closed), so a broken composition never allows.
/// </summary>
public sealed class DeferredPermissionPolicy(Func<IPermissionPolicy> resolve) : IPermissionPolicy
{
    private readonly Lazy<IPermissionPolicy> _inner = new(resolve, LazyThreadSafetyMode.ExecutionAndPublication);

    public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope) =>
        _inner.Value.CheckPermission(origin, capability, riskClass, inScope);
}
