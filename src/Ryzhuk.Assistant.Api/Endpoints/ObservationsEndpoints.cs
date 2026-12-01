using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Observations;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>Owner-authenticated, read-only catalog of everything the assistant observes (TASK-005 step 3).</summary>
public static class ObservationsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // Reports what the services already know: it never starts a scan, a probe or a process, so it is cheap to refresh.
        group.MapGet("/observations", (ObservationCatalog catalog) => Results.Ok(catalog.Build()));
    }
}
