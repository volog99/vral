using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Roadmap;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>Body of <c>GET /v1/assistant/roadmap</c>: either the sanitized roadmap or a stable error code.</summary>
public sealed record RoadmapResponse(bool Available, string? Error, IReadOnlyList<string> Warnings, RoadmapDocument? Roadmap);

/// <summary>Owner-authenticated, read-only view of <c>docs/ROADMAP.json</c> for the "A che punto siamo" section.</summary>
public static class RoadmapEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // The reader never throws and returns structural codes only (no file text, no absolute paths), so an
        // unreadable or missing roadmap is an `available: false` body, not a server error. No cache: agents edit the file.
        group.MapGet("/roadmap", (RoadmapReader reader) =>
        {
            var result = reader.Read();
            return Results.Ok(new RoadmapResponse(result.Roadmap is not null, result.Error, result.Warnings, result.Roadmap));
        });
    }
}
