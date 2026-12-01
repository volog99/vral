using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Benchmarks;

namespace Ryzhuk.Assistant.Api.Endpoints;

public static class SelfAssessmentEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // Authenticated local endpoint. Probes are bounded and read-only; no tool or
        // infrastructure capability is invoked as a side effect of assessment.
        group.MapGet("/self-assessment", async (SelfAssessmentRunner runner, CancellationToken cancellationToken) =>
            Results.Ok(await runner.RunAllAsync(cancellationToken)));

        // Scan is on-demand, read-only, bounded, and runs behind the owner auth middleware.
        group.MapGet("/environment-inventory", async (EnvironmentInventoryService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.ScanAsync(cancellationToken)));

        // rz.data.hardware_profile 1.0: read-only; the stored profile is rewritten only when the fingerprint changes.
        group.MapGet("/hardware-profile", async (HardwareProfileService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.GetCurrentAsync(cancellationToken)));
    }
}
