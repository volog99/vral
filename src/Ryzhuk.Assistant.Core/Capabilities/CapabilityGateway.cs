using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed class CapabilityGateway
{
    private readonly CapabilityRegistry _registry;
    private readonly ICapabilityPolicy _policy;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _emergencyStop;

    public CapabilityGateway(
        CapabilityRegistry registry,
        ICapabilityPolicy policy,
        AuditLedger audit,
        CapabilityEmergencyStop emergencyStop)
    {
        _registry = registry;
        _policy = policy;
        _audit = audit;
        _emergencyStop = emergencyStop;
    }

    public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            _emergencyStop.ThrowIfActive();

            if (!_registry.TryGet(request.CapabilityId, out var capability) || capability is null)
            {
                _audit.Write(request.RequestedBy, "capability.execute", "rejected",
                    "unknown capability", request.CapabilityId);
                throw new InvalidOperationException($"Unknown capability: {request.CapabilityId}");
            }

            var decision = _policy.Evaluate(request, capability.Descriptor);
            if (decision.Kind != CapabilityDecisionKind.Allowed)
            {
                _audit.Write(request.RequestedBy, "capability.execute", "approval_required",
                    decision.Reason, capability.Descriptor.Id, capability.Descriptor.Risk.ToString());
                throw new UnauthorizedAccessException(decision.Reason);
            }

            // A-005: the stop engaging while the capability runs cancels it (process/git/powershell), not only the next call.
            using var stopLink = _emergencyStop.LinkTo(cancellationToken);
            var result = await capability.ExecuteAsync(request, stopLink.Token);
            _audit.Write(request.RequestedBy, "capability.execute", "success",
                request.Reason, capability.Descriptor.Id, capability.Descriptor.Risk.ToString());
            return result;
        }
        catch (CapabilityEmergencyStopException ex)
        {
            _audit.Write(request.RequestedBy, "capability.execute", "emergency_stop",
                ex.Message, request.CapabilityId);
            throw;
        }
        catch (OperationCanceledException) when (_emergencyStop.IsActive && !cancellationToken.IsCancellationRequested)
        {
            _audit.Write(request.RequestedBy, "capability.execute", "emergency_stop",
                "cancelled by the emergency stop", request.CapabilityId);
            throw;
        }
        catch (OperationCanceledException)
        {
            _audit.Write(request.RequestedBy, "capability.execute", "cancelled",
                request.Reason, request.CapabilityId);
            throw;
        }
        catch (Exception ex)
        {
            _audit.Write(request.RequestedBy, "capability.execute", "failed",
                ex.Message, request.CapabilityId);
            throw;
        }
    }
}
