using Ryzhuk.Assistant.Core.Identity;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityDiffTests
{
    private static IdentityEntry E(string id, string text = "Risponde in modo calmo", EpistemicLevel level = EpistemicLevel.Observed) =>
        Hashed(Entry(text: text, id: id, level: level));

    [Fact]
    public void ANewEntry_IsAdded()
    {
        var item = Assert.Single(IdentityDiff.Between([E("a")], [E("a"), E("b")]));
        Assert.Equal((DiffKind.Added, "b"), (item.Kind, item.EntryId));
        Assert.Null(item.From);
        Assert.NotNull(item.To);
    }

    [Fact]
    public void AnEntryMissingFromTheNewSet_IsRetired()
    {
        var item = Assert.Single(IdentityDiff.Between([E("a"), E("b")], [E("a")]));
        Assert.Equal((DiffKind.Retired, "b"), (item.Kind, item.EntryId));
        Assert.Null(item.To);
    }

    [Fact]
    public void AChangedText_IsUpdated()
    {
        var item = Assert.Single(IdentityDiff.Between([E("a")], [E("a", "Risponde in modo breve")]));
        Assert.Equal(DiffKind.Updated, item.Kind);
        Assert.Equal("Risponde in modo breve", item.To!.Text);
    }

    [Fact]
    public void ALevelUp_IsPromoted_AndALevelDown_IsDemoted()
    {
        Assert.Equal(DiffKind.Promoted, Assert.Single(IdentityDiff.Between([E("a")], [E("a", level: EpistemicLevel.Theory)])).Kind);
        Assert.Equal(DiffKind.Demoted, Assert.Single(IdentityDiff.Between([E("a", level: EpistemicLevel.Procedure)], [E("a", level: EpistemicLevel.Theory)])).Kind);
    }

    [Fact]
    public void AnUnchangedEntry_HasNoItem() => Assert.Empty(IdentityDiff.Between([E("a"), E("b")], [E("b"), E("a")]));
}
