using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// QUALFIX1-fix1 F1 (audit R8): the cap on <c>fs.list</c> must hold on the PRODUCTION path (<see cref="MissionRunner"/> tool dispatch),
/// not only in the <see cref="MissionFileTools.ListDirectory"/> helper. In-process host with the production defaults.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionRunnerFsListCapTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    private static MissionRecord Seed(string workingFolder) => new()
    {
        Id = "m-fslist-cap",
        Goal = "seeded for the fs.list cap tests",
        WorkingFolder = workingFolder,
        Branch = "rz/fslist-test",
        RepositoryId = "test-repo",
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Running,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
    };

    private static RyzhukOsToolCall FsList(string path) => new()
    {
        Id = "call-1",
        Function = new RyzhukOsToolCallFunction { Name = "fs.list", Arguments = System.Text.Json.JsonSerializer.Serialize(new { path }) },
    };

    private static async Task WithRunner(Func<MissionRunner, string, Task> body)
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        var work = Path.Combine(dataRoot, "work");
        Directory.CreateDirectory(work);
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "test-peer-token-fslist-cap");
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", "http://127.0.0.1:1");
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            await body(host.App.Services.GetRequiredService<MissionRunner>(), work);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Runner_fs_list_on_5000_files_returns_500_entries_plus_the_truncated_marker()
    {
        await WithRunner(async (runner, work) =>
        {
            for (var i = 0; i < 5000; i++)
            {
                File.WriteAllBytes(Path.Combine(work, $"f{i:D5}.txt"), []);
            }

            var (ok, detail) = await runner.ExecuteToolCallAsync(Seed(work), FsList("."), CancellationToken.None);

            Assert.True(ok);
            var lines = detail.Split('\n');
            Assert.Equal(MissionFileTools.MaxListEntries + 1, lines.Length);
            Assert.Contains("troncato", lines[^1], StringComparison.OrdinalIgnoreCase);
            Assert.Contains("5000", lines[^1], StringComparison.Ordinal);
            Assert.DoesNotContain("f04999.txt", lines);
        });
    }

    [Fact]
    public async Task Runner_fs_list_of_a_small_directory_is_unchanged_and_has_no_marker()
    {
        await WithRunner(async (runner, work) =>
        {
            File.WriteAllBytes(Path.Combine(work, "b.txt"), []);
            File.WriteAllBytes(Path.Combine(work, "a.txt"), []);

            var (ok, detail) = await runner.ExecuteToolCallAsync(Seed(work), FsList("."), CancellationToken.None);

            Assert.True(ok);
            Assert.Equal("a.txt\nb.txt", detail);
        });
    }

    [Fact]
    public async Task Runner_fs_list_outside_the_scope_is_still_denied_before_any_listing()
    {
        await WithRunner(async (runner, work) =>
        {
            var (ok, detail) = await runner.ExecuteToolCallAsync(Seed(work), FsList("../.."), CancellationToken.None);

            Assert.False(ok);
            Assert.Contains("fuori dallo scope", detail, StringComparison.Ordinal);
        });
    }
}
