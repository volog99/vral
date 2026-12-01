using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1C: shared <see cref="IPermissionCheck"/> doubles for tests that build a permission-gated site by hand (one helper, no per-test copies).</summary>
internal static class TestPermissionChecks
{
    /// <summary>Always allows (the permission is on): sites behave as before PERMREAL1C.</summary>
    public static IPermissionCheck Allow { get; } = new AllowAll();

    /// <summary>The production <see cref="PermissionCheck"/> over a policy whose answer the test flips; denials go to <paramref name="audit"/>.</summary>
    public static (IPermissionCheck Check, TogglePolicy Policy) Toggle(AuditLedger audit, bool allowed = true)
    {
        var policy = new TogglePolicy { Allowed = allowed };
        return (new PermissionCheck(policy, audit), policy);
    }

    private sealed class AllowAll : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            new(true, "test: allowed");
    }

    /// <summary>A policy that answers with the current <see cref="Allowed"/> flag and remembers every capability it was asked about.</summary>
    internal sealed class TogglePolicy : IPermissionPolicy
    {
        private readonly List<string> _asked = [];

        public volatile bool Allowed;

        /// <summary>When set, <see cref="Allowed"/> applies only to this capability; every other capability is allowed.</summary>
        public string? OnlyCapability { get; set; }

        public IReadOnlyList<string> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            lock (_asked)
            {
                _asked.Add(capability);
            }

            return Allowed || (OnlyCapability is not null && !string.Equals(OnlyCapability, capability, StringComparison.Ordinal))
                ? PolicyDecision.Allow(origin.Type, "test: allowed") with { Capability = capability, RiskClass = riskClass }
                : PolicyDecision.Deny(origin.Type, "test: permission off") with { Capability = capability, RiskClass = riskClass };
        }
    }
}
