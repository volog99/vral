using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Registries;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Service registry (SERVIZI1A): read-only GET /services lists every registered model with locality and price.
/// No write route; a broken price file is not a server error (default list, generic price_list_error).
/// </summary>
public static class ServicesEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/services", (ServiceCatalog catalog) => Results.Ok(catalog.Build()));
    }
}
