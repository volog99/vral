using System.Text;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b1: the owner-controlled global caps file. There is NO built-in default: a missing, empty, corrupt, oversize or
/// non-positive file means "unavailable", which denies level 4.
/// </summary>
public sealed class MissionLimitsStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-limits-" + Guid.NewGuid().ToString("n"));

    public MissionLimitsStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private MissionLimitsStore NewStore() => new(new AssistantDataPaths(_root));

    private string FilePath => new AssistantDataPaths(_root).MissionLimitsPath;

    [Fact]
    public void FreshStoreIsUnavailable()
    {
        Assert.False(NewStore().TryRead(out var caps));
        Assert.Null(caps);
        Assert.False(File.Exists(FilePath)); // reading never creates a default file
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200}""")] // one cap missing
    [InlineData("""{"max_budget_eur":"abc","max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""")]
    [InlineData("""{"max_budget_eur":79228162514264337593543950336000,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""")] // decimal overflow
    [InlineData("""{"max_budget_eur":100,"max_duration_hours":24.5,"max_steps":200,"max_review_cycles":3}""")] // hours must be an integer
    [InlineData("""{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3""")] // truncated
    public void CorruptFileIsUnavailable(string content)
    {
        File.WriteAllText(FilePath, content);

        Assert.False(NewStore().TryRead(out var caps));
        Assert.Null(caps);
    }

    [Fact]
    public void BinaryAndOversizeFilesAreUnavailable()
    {
        File.WriteAllBytes(FilePath, [0x00, 0xFF, 0xFE, 0x00, 0x7B, 0x00]);
        Assert.False(NewStore().TryRead(out _));

        File.WriteAllText(FilePath, new string('x', 1024 * 1024));
        Assert.False(NewStore().TryRead(out _));

        // A valid document padded past the size ceiling is refused too: the file is read with a hard cap, never in full.
        File.WriteAllText(FilePath, """{"max_budget_eur":100,"max_duration_hours":24,"max_steps":200,"max_review_cycles":3}""" + new string(' ', 64 * 1024));
        Assert.False(NewStore().TryRead(out _));
    }

    [Fact]
    public void DirectoryWhereTheFileShouldBeIsUnavailableNotAnError()
    {
        Directory.CreateDirectory(FilePath);

        Assert.False(NewStore().TryRead(out _));
    }

    [Theory]
    [InlineData(0, 24, 200, 3)]
    [InlineData(-1, 24, 200, 3)]
    [InlineData(100, 0, 200, 3)]
    [InlineData(100, -5, 200, 3)]
    [InlineData(100, 24, 0, 3)]
    [InlineData(100, 24, -1, 3)]
    [InlineData(100, 24, 200, 0)]
    [InlineData(100, 24, 200, -3)]
    public void NonPositiveRejected(int budget, int hours, int steps, int cycles)
    {
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Save(new GlobalMissionCaps(budget, hours, steps, cycles)));
        Assert.False(File.Exists(FilePath)); // nothing is written
        Assert.False(store.TryRead(out _));

        // A hand edited file with the same values is unavailable as well, never a clamp or a default.
        File.WriteAllText(FilePath, $$"""{"max_budget_eur":{{budget}},"max_duration_hours":{{hours}},"max_steps":{{steps}},"max_review_cycles":{{cycles}}}""");
        Assert.False(store.TryRead(out _));
    }

    [Fact]
    public void SaveRoundTripsAndOverwritesWithoutLeavingTemporaryFiles()
    {
        var store = NewStore();

        store.Save(new GlobalMissionCaps(100m, 24, 200, 3));
        Assert.True(store.TryRead(out var first));
        Assert.Equal(new GlobalMissionCaps(100m, 24, 200, 3), first);

        store.Save(new GlobalMissionCaps(12.5m, 6, 50, 2));
        Assert.True(NewStore().TryRead(out var second)); // a fresh instance sees it: nothing is cached across restarts
        Assert.Equal(new GlobalMissionCaps(12.5m, 6, 50, 2), second);
        Assert.Single(Directory.GetFiles(_root, "mission-limits*"));
    }

    [Fact]
    public void ReadSeesAnExternalCorruptionImmediately()
    {
        var store = NewStore();
        store.Save(new GlobalMissionCaps(100m, 24, 200, 3));
        Assert.True(store.TryRead(out _));

        File.WriteAllText(FilePath, "garbage");

        Assert.False(store.TryRead(out _)); // fail closed on the very next read, no stale cache
    }

    [Fact]
    public void Utf8BomAndCrlfDocumentIsAccepted()
    {
        var json = "{\r\n  \"max_budget_eur\": 100,\r\n  \"max_duration_hours\": 24,\r\n  \"max_steps\": 200,\r\n  \"max_review_cycles\": 3\r\n}\r\n";
        File.WriteAllBytes(FilePath, [.. new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble(), .. Encoding.UTF8.GetBytes(json)]);

        Assert.True(NewStore().TryRead(out var caps));
        Assert.Equal(new GlobalMissionCaps(100m, 24, 200, 3), caps);
    }

    [Fact]
    public void FileHoldsOnlyTheNumbers()
    {
        var store = NewStore();
        store.Save(new GlobalMissionCaps(100m, 24, 200, 3));

        var text = File.ReadAllText(FilePath);
        Assert.Contains("max_budget_eur", text);
        Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase);
    }
}
