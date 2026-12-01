using Ryzhuk.Assistant.Core.Identity;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class IdentityHashingTests
{
    private static string Hash(IdentityEntry e) => IdentityHashing.ContentHash(e);

    [Fact]
    public void VersionId_IsOrderIndependent()
    {
        string[] hashes = ["c3", "a1", "b2", "d4"];

        Assert.Equal(IdentityHashing.VersionId("p", hashes), IdentityHashing.VersionId("p", hashes.Reverse()));
        Assert.Equal(IdentityHashing.VersionId(null, hashes), IdentityHashing.VersionId(null, [hashes[2], hashes[0], hashes[3], hashes[1]]));
    }

    [Fact]
    public void VersionId_ChangesWithParent_AndWithTheEntries()
    {
        string[] hashes = ["a1", "b2"];

        Assert.NotEqual(IdentityHashing.VersionId("p1", hashes), IdentityHashing.VersionId("p2", hashes));
        Assert.NotEqual(IdentityHashing.VersionId(null, hashes), IdentityHashing.VersionId("p1", hashes));
        Assert.NotEqual(IdentityHashing.VersionId("p1", hashes), IdentityHashing.VersionId("p1", ["a1"]));
    }

    public static TheoryData<IdentityEntry> Variants() => new()
    {
        Entry(text: "Altro testo"),
        Entry(why: "Altro motivo"),
        Entry(level: EpistemicLevel.Tested),
        Entry(scope: ["altro"]),
        Entry(provenance: new Provenance(ProvenanceKind.Owner, null, null, true)),
        Entry(layer: IdentityLayer.Values),
        Entry(id: "e2"),
        Entry(evidence: [new EvidenceRef("commit", "abc", false)]),
        Entry(provenance: new Provenance(ProvenanceKind.Import, "src", "h", false)),
        Entry() with { Supersedes = "old" },
        Entry() with { CreatedAt = At.AddSeconds(1) },
    };

    [Theory]
    [MemberData(nameof(Variants))]
    public void ContentHash_ChangesWhenAnyFieldChanges(IdentityEntry changed) =>
        Assert.NotEqual(Hash(Entry()), Hash(changed));

    [Fact]
    public void ContentHash_IgnoresScopeAndEvidenceOrder_AndTheStoredHash()
    {
        var a = new EvidenceRef("commit", "1", false);
        var b = new EvidenceRef("task", "2", true);

        Assert.Equal(Hash(Entry(scope: ["x", "y", "z"], evidence: [a, b])), Hash(Entry(scope: ["z", "x", "y"], evidence: [b, a])));
        Assert.Equal(Hash(Entry()), Hash(Entry() with { ContentHash = "anything" }));
    }

    [Fact]
    public void ContentHash_IsStableForNonAsciiAndCrlfText()
    {
        var e = Entry(text: "Àdà 名前\r\nsecondo rigo\r\n😀");

        Assert.Equal(Hash(e), Hash(e with { Text = e.Text }));
        Assert.Equal("425736f31893ca20758b07c3759d03ceda956c69350962dcda26b19c22c93207", Hash(e));
        Assert.Equal("17a60f5056e74028e25fdce03a135fa09f98ba435435c9ad80a1d59d7066f19c", IdentityHashing.VersionId("parent", ["h2", "h1"]));
    }

    [Fact]
    public void ContentHash_DoesNotThrowOnAnEntryWithNullParts_AndKeepsThemApartFromEmptyOnes()
    {
        var empty = Hash(Entry(scope: [], evidence: []));

        Assert.NotEqual(empty, Hash(Entry() with { Scope = null! }));
        Assert.NotEqual(empty, Hash(Entry() with { Evidence = null! }));
        Assert.NotEqual(empty, Hash(Entry() with { Provenance = null! }));
    }

    [Fact]
    public void ContentHash_DoesNotThrowOnANullEvidenceItem_AndKeepsItApartFromOtherEvidence()
    {
        var withNull = Hash(Entry(evidence: [null!]));

        Assert.NotEqual(Hash(Entry(evidence: [])), withNull);
        Assert.NotEqual(Hash(Entry(evidence: [new EvidenceRef("commit", "x", false)])), withNull);
        Assert.Equal(withNull, Hash(Entry(evidence: [null!])));
        Assert.NotEqual(withNull, Hash(Entry(evidence: [null!, null!])));
    }

    [Fact]
    public void Verify_ReturnsFalse_OnNullPartsInsteadOfThrowing()
    {
        var (version, entries) = Snapshot();

        Assert.False(IdentityHashing.Verify(version, [.. entries.Skip(1), entries[0] with { Scope = null! }]));
        Assert.False(IdentityHashing.Verify(version, [.. entries.Skip(1), entries[0] with { Evidence = null! }]));
        Assert.False(IdentityHashing.Verify(version, [.. entries.Skip(1), entries[0] with { Provenance = null! }]));
        Assert.False(IdentityHashing.Verify(version, [.. entries.Skip(1), null!]));
        Assert.False(IdentityHashing.Verify(version with { EntryHashes = null! }, entries));
        Assert.False(IdentityHashing.Verify(version, null!));
    }

    private static (IdentityVersion Version, List<IdentityEntry> Entries) Snapshot()
    {
        var entries = new List<IdentityEntry> { Hashed(Entry(id: "e1")), Hashed(Entry(text: "Secondo", id: "e2")) };
        var hashes = entries.Select(e => e.ContentHash).ToList();
        return (new IdentityVersion(IdentityHashing.VersionId("p", hashes), "p", 2, hashes, "m", IdentityActors.Owner, At, null, null), entries);
    }

    [Fact]
    public void Verify_AcceptsAnIntactVersion_InAnyEntryOrder()
    {
        var (version, entries) = Snapshot();

        Assert.True(IdentityHashing.Verify(version, entries));
        Assert.True(IdentityHashing.Verify(version, entries.AsEnumerable().Reverse().ToList()));
    }

    [Fact]
    public void Verify_DetectsATamperedEntry()
    {
        var (version, entries) = Snapshot();
        entries[0] = entries[0] with { Text = "Manomesso" };

        Assert.False(IdentityHashing.Verify(version, entries));
    }

    [Fact]
    public void Verify_DetectsAMissingEntry_AnExtraEntry_AndATamperedVersionId()
    {
        var (version, entries) = Snapshot();

        Assert.False(IdentityHashing.Verify(version, entries.Take(1).ToList()));
        Assert.False(IdentityHashing.Verify(version, [.. entries, Hashed(Entry(text: "Extra", id: "e3"))]));
        Assert.False(IdentityHashing.Verify(version with { VersionId = "forged" }, entries));
        Assert.False(IdentityHashing.Verify(version with { ParentId = "other" }, entries));
    }
}
