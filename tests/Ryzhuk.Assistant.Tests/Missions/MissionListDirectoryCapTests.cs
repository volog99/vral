using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>QUALFIX1 S6 (audit R8): <c>fs.list</c> returns at most <see cref="MissionFileTools.MaxListEntries"/> entries plus an explicit truncated marker.</summary>
public sealed class MissionListDirectoryCapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mis-list-" + Guid.NewGuid().ToString("n"));

    public MissionListDirectoryCapTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void Fill(int count)
    {
        for (var i = 0; i < count; i++)
        {
            File.WriteAllBytes(Path.Combine(_root, $"f{i:D5}.txt"), []);
        }
    }

    [Fact]
    public void Production_cap_is_500()
    {
        Assert.Equal(500, MissionFileTools.MaxListEntries);
    }

    [Fact]
    public void A_directory_of_exactly_500_entries_is_listed_in_full_without_a_marker()
    {
        Fill(500);
        var lines = MissionFileTools.ListDirectory(_root).Split('\n');
        Assert.Equal(500, lines.Length);
        Assert.Equal("f00000.txt", lines[0]);
        Assert.Equal("f00499.txt", lines[^1]);
        Assert.DoesNotContain(lines, l => l.Contains("troncato", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_directory_of_501_entries_is_cut_to_500_with_a_truncated_marker_naming_the_total()
    {
        Fill(501);
        var lines = MissionFileTools.ListDirectory(_root).Split('\n');
        Assert.Equal(501, lines.Length);
        Assert.Equal("f00499.txt", lines[499]);
        Assert.DoesNotContain("f00500.txt", lines);
        Assert.Contains("troncato", lines[^1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("501", lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_directory_of_5000_files_returns_500_entries_plus_the_marker()
    {
        Fill(5000);
        var lines = MissionFileTools.ListDirectory(_root).Split('\n');
        Assert.Equal(501, lines.Length);
        Assert.Contains("5000", lines[^1], StringComparison.Ordinal);
        Assert.Equal(500, lines.Take(500).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void An_empty_directory_lists_nothing()
    {
        Assert.Equal("", MissionFileTools.ListDirectory(_root));
    }
}
