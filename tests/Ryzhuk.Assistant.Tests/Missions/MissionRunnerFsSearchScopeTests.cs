using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>A-013: fs.search never follows a link out of the mission scope.</summary>
public sealed class MissionRunnerFsSearchScopeTests
{
    [Fact]
    public async Task Fs_search_does_not_follow_a_symlink_out_of_the_mission_scope()
    {
        await using var host = RunnerHost.Create(null);
        var outside = Path.Combine(host.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "OUTSIDE-SCOPE-MARKER-7f3a\n");
        File.WriteAllText(Path.Combine(host.Work, "inside.txt"), "INSIDE-MARKER-1c2d\n");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(host.Work, "linked"), outside);
            File.CreateSymbolicLink(Path.Combine(host.Work, "linked-file.txt"), Path.Combine(outside, "secret.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        var mission = host.Seed("mission-fssearch-scope");
        var outsideDetail = await Search(host, mission, "OUTSIDE-SCOPE-MARKER");
        var insideDetail = await Search(host, mission, "INSIDE-MARKER");

        Assert.DoesNotContain("OUTSIDE-SCOPE-MARKER", outsideDetail, StringComparison.Ordinal);
        Assert.Contains("inside.txt", insideDetail, StringComparison.Ordinal);
    }

    private static async Task<string> Search(RunnerHost host, MissionRecord mission, string query)
    {
        var call = new RyzhukOsToolCall
        {
            Id = "call-1",
            Function = new RyzhukOsToolCallFunction { Name = "fs.search", Arguments = JsonSerializer.Serialize(new { query, path = "." }) },
        };
        var (_, detail) = await host.Service<MissionRunner>().ExecuteToolCallAsync(mission, call, CancellationToken.None);
        return detail;
    }
}
