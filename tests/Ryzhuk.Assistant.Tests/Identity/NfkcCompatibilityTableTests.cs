using System.Text;
using Ryzhuk.Assistant.Core.Profile;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

public sealed class NfkcCompatibilityTableTests
{
    [Fact]
    public void Ranges_AreSortedAndDisjoint_AndSkipSurrogates()
    {
        var ranges = NfkcCompatibilityTable.Ranges;
        Assert.NotEmpty(ranges);
        for (var i = 0; i < ranges.Length; i++)
        {
            Assert.True(ranges[i].Start <= ranges[i].End, $"range {i} is inverted");
            Assert.False(ranges[i].Start <= 0xDFFF && ranges[i].End >= 0xD800, $"range {i} touches the surrogates");
            if (i > 0)
            {
                Assert.True(ranges[i].Start > ranges[i - 1].End + 1, $"range {i} overlaps or touches the previous one (not merged)");
            }
        }
    }

    [Theory]
    [InlineData(0xFF21, true)] // full-width A
    [InlineData(0x33B1, true)] // square ns
    [InlineData(0x1F16B, true)]
    [InlineData(0x20A8, true)] // rupee sign
    [InlineData(0x0133, true)]
    [InlineData(0x01C6, true)]
    [InlineData(0x00A0, true)]
    [InlineData(0x00E0, false)]
    [InlineData(0x00C8, false)]
    [InlineData(0x2019, false)]
    [InlineData(0x20AC, false)]
    [InlineData(0x2026, false)] // allow-listed ellipsis
    [InlineData(0x0041, false)]
    public void Contains_MatchesTheTable(int codePoint, bool expected) =>
        Assert.Equal(expected, NfkcCompatibilityTable.Contains(codePoint));

    [Fact]
    public void Table_NeverHoldsOrdinaryItalianPunctuationAndLetters()
    {
        // Ordinary Italian letters, typographic quotes, the euro sign and the ellipsis (allow-listed) are never in the table.
        foreach (var c in "àèéìòùÀÈÉÌÒÙáíóúÁÍÓÚçÇ’‘“”«»€…–—")
        {
            Assert.False(NfkcCompatibilityTable.Contains(c), $"U+{(int)c:X4} must not be in the table");
        }
    }

    [Theory]
    [InlineData(0x33B1)]
    [InlineData(0x1F16B)]
    [InlineData(0x1F14D)]
    [InlineData(0x20A8)]
    [InlineData(0x0133)]
    [InlineData(0x01C6)]
    [InlineData(0x00A0)]
    [InlineData(0x2C7C)]
    public void SharedGate_RefusesTheCompatibilityForm(int codePoint) =>
        Assert.True(ProfileRules.IsInvisibleOrUnsafe(new Rune(codePoint)));

    [Theory]
    [InlineData(0xFF21)] // folded by hand to ASCII, so the word lists see it
    [InlineData(0x1D41A)]
    [InlineData(0x24D0)]
    [InlineData(0x00AA)]
    [InlineData(0x00BA)]
    [InlineData(0x017F)]
    [InlineData(0x2026)]
    [InlineData(0x00E0)]
    public void SharedGate_AcceptsTheFoldedAndAllowListedForms(int codePoint) =>
        Assert.False(ProfileRules.IsInvisibleOrUnsafe(new Rune(codePoint)));

    [Theory]
    [InlineData(0x1CCD6)] // outlined letter, Unicode 16 (unknown to the Unicode 15.1 generator tables)
    [InlineData(0x1CCE2)]
    [InlineData(0x1CCF0)] // outlined digit
    public void SharedGate_RefusesCodePointsUnassignedInTheGeneratorVersion(int codePoint)
    {
        Assert.True(NfkcCompatibilityTable.IsUnassigned(codePoint));
        Assert.True(ProfileRules.IsInvisibleOrUnsafe(new Rune(codePoint)));
    }

    [Fact]
    public void Sweep_EveryRuntimeAssignedCodePoint_IsTabled_FoldedByHand_OrKnownToTheGenerator_OrRefused()
    {
        for (var cp = 0; cp <= 0x10FFFF; cp++)
        {
            if (!Rune.IsValid(cp))
            {
                continue;
            }

            var rune = new Rune(cp);
            if (Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.OtherNotAssigned)
            {
                continue;
            }

            if (NfkcCompatibilityTable.Contains(cp) || TextFolding.IsFoldedByHand(rune) || !NfkcCompatibilityTable.IsUnassigned(cp))
            {
                continue; // tabled, folded by hand, or in the generator's assigned set (its table is authoritative there)
            }

            Assert.True(ProfileRules.IsInvisibleOrUnsafe(rune), $"U+{cp:X4} is assigned at runtime but unknown to the generator and not refused");
        }
    }
}
