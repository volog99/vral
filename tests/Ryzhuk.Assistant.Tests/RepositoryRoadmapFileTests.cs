using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Roadmap;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Guards the real <c>docs/ROADMAP.json</c> that agents edit by hand.</summary>
public sealed class RepositoryRoadmapFileTests
{
    [SkippableFact]
    public void RepositoryRoadmap_ParsesWithoutWarnings()
    {
        var located = RepositoryRootLocator.Resolve(new RepositorySelfInspectionOptions());
        Skip.If(located.Root is null, "repository root not found next to the test binaries");

        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        var result = new RoadmapReader(new RepositorySelfInspectionOptions(), redactor).ReadFile(located.Root!);

        Assert.Null(result.Error);
        Assert.NotNull(result.Roadmap);
        Assert.Empty(result.Warnings);
    }
}
