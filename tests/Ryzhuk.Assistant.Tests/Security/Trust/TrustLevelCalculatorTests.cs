using System.Text;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TrustLevelCalculatorTests
{
    private static readonly FactorId[] AllFactors = [FactorId.A, FactorId.B, FactorId.C];

    public static TheoryData<string, Place, TrustLevel> Table() => new()
    {
        { "", Place.Casa, TrustLevel.L0 }, { "", Place.Fuori, TrustLevel.L0 }, { "", Place.Sconosciuto, TrustLevel.L0 },
        { "C", Place.Casa, TrustLevel.L1 }, { "C", Place.Fuori, TrustLevel.L1 }, { "C", Place.Sconosciuto, TrustLevel.L1 },
        { "A", Place.Casa, TrustLevel.L2 }, { "A", Place.Fuori, TrustLevel.L2 }, { "A", Place.Sconosciuto, TrustLevel.L2 },
        { "A+C", Place.Casa, TrustLevel.L2 }, { "A+C", Place.Fuori, TrustLevel.L2 }, { "A+C", Place.Sconosciuto, TrustLevel.L2 },
        { "B", Place.Casa, TrustLevel.L2 }, { "B", Place.Fuori, TrustLevel.L0 }, { "B", Place.Sconosciuto, TrustLevel.L0 },
        { "A+B", Place.Casa, TrustLevel.L3 }, { "A+B", Place.Fuori, TrustLevel.L2 }, { "A+B", Place.Sconosciuto, TrustLevel.L2 },
        { "B+C", Place.Casa, TrustLevel.L2 }, { "B+C", Place.Fuori, TrustLevel.L1 }, { "B+C", Place.Sconosciuto, TrustLevel.L1 },
        { "A+B+C", Place.Casa, TrustLevel.L3 }, { "A+B+C", Place.Fuori, TrustLevel.L2 }, { "A+B+C", Place.Sconosciuto, TrustLevel.L2 },
        { "", (Place)3, TrustLevel.L0 }, { "", (Place)255, TrustLevel.L0 },
        { "C", (Place)3, TrustLevel.L1 }, { "C", (Place)255, TrustLevel.L1 },
        { "A", (Place)3, TrustLevel.L2 }, { "A", (Place)255, TrustLevel.L2 },
        { "A+C", (Place)3, TrustLevel.L2 }, { "A+C", (Place)255, TrustLevel.L2 },
        { "B", (Place)3, TrustLevel.L0 }, { "B", (Place)255, TrustLevel.L0 },
        { "A+B", (Place)3, TrustLevel.L2 }, { "A+B", (Place)255, TrustLevel.L2 },
        { "B+C", (Place)3, TrustLevel.L1 }, { "B+C", (Place)255, TrustLevel.L1 },
        { "A+B+C", (Place)3, TrustLevel.L2 }, { "A+B+C", (Place)255, TrustLevel.L2 },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void LevelFor_MatchesTheSpecTable(string factors, Place place, TrustLevel expected)
    {
        Assert.True(FactorSet.TryParse(factors, out var set));
        Assert.Equal(expected, TrustLevelCalculator.LevelFor(set, place));
    }

    [Fact]
    public void LevelFor_IsMonotonicInFactors()
    {
        foreach (var place in Enum.GetValues<Place>())
        {
            for (var mask = 0; mask < 8; mask++)
            {
                var subset = FactorSet.None;
                foreach (var f in AllFactors.Where(f => (mask & (1 << (int)f)) != 0))
                {
                    subset = subset.With(f);
                }

                foreach (var extra in AllFactors)
                {
                    Assert.True(
                        TrustLevelCalculator.LevelFor(subset.With(extra), place) >= TrustLevelCalculator.LevelFor(subset, place),
                        $"adding {extra} to '{subset}' lowered the level at {place}");
                }
            }
        }
    }

    [Fact]
    public void FactorSet_ToStringAndParse_RoundTrip()
    {
        foreach (var text in new[] { "A+B", "C", "" })
        {
            Assert.True(FactorSet.TryParse(text, out var set), text);
            Assert.Equal(text, set.ToString());
        }

        Assert.Equal("A+B+C", FactorSet.Of(FactorId.C, FactorId.A, FactorId.B).ToString());
    }

    [Theory]
    [InlineData("D")]
    [InlineData("birthdate")]
    [InlineData("A+A")]
    [InlineData("a")]
    [InlineData(" A")]
    public void FactorSet_TryParse_RejectsUnknown(string text)
    {
        Assert.False(FactorSet.TryParse(text, out _));
    }

    [Fact]
    public void FactorSet_TryParse_RejectsNull()
    {
        Assert.False(FactorSet.TryParse(null, out _));
    }

    [Fact]
    public void FactorSet_ContainsAndHas_Work()
    {
        var ab = FactorSet.Of(FactorId.A, FactorId.B);
        Assert.True(ab.Has(FactorId.A));
        Assert.False(ab.Has(FactorId.C));
        Assert.True(ab.Contains(FactorSet.Of(FactorId.B)));
        Assert.False(ab.Contains(FactorSet.Of(FactorId.C)));
        Assert.True(ab.Contains(FactorSet.None));
    }

    [Fact]
    public void TrustDurations_Default_MatchesTheConstraints()
    {
        var d = TrustDurations.Default;
        Assert.Equal(TimeSpan.FromMinutes(10), d.For(TrustLevel.L3));
        Assert.Equal(TimeSpan.FromMinutes(30), d.For(TrustLevel.L2));
        Assert.Equal(TimeSpan.FromHours(8), d.For(TrustLevel.L1));
        Assert.Equal(TimeSpan.Zero, d.For(TrustLevel.L0));
    }

    private static ProofChallenge Challenge(string text, string id = "ch-1", Place place = Place.Fuori, byte[]? nonce = null) =>
        new(id, text, nonce ?? new byte[] { 1, 2, 3, 4 }, place, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMinutes(2));

    [Fact]
    public void ChallengeDigest_ChangesWhenTextChangesByOneChar()
    {
        Assert.NotEqual(
            TrustCanonical.ChallengeDigest(Challenge("42,90 €")),
            TrustCanonical.ChallengeDigest(Challenge("42,91 €")));
    }

    [Fact]
    public void ChallengeDigest_IsStable()
    {
        var first = TrustCanonical.ChallengeDigest(Challenge("Pagamento « è » 42,90 €"));
        var second = TrustCanonical.ChallengeDigest(Challenge("Pagamento « è » 42,90 €"));
        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ChallengeDigest_IsLengthPrefixed_NoFieldBoundaryAmbiguity()
    {
        // Adjacent fields (nonce then text): "0x61" + "" and "" + "a" must not collide; every field carries a 4-byte big-endian length.
        Assert.NotEqual(
            TrustCanonical.ChallengeDigest(Challenge("", nonce: new byte[] { 1, 2, 3, 4, 0x61 })),
            TrustCanonical.ChallengeDigest(Challenge("a", nonce: new byte[] { 1, 2, 3, 4 })));
    }

    [Fact]
    public void ChallengeDigest_BindsPlaceAndExpiry()
    {
        var baseline = TrustCanonical.ChallengeDigest(Challenge("x", place: Place.Casa));
        Assert.NotEqual(baseline, TrustCanonical.ChallengeDigest(Challenge("x", place: Place.Fuori)));
        var later = new ProofChallenge("ch-1", "x", new byte[] { 1, 2, 3, 4 }, Place.Casa, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMinutes(3));
        Assert.NotEqual(baseline, TrustCanonical.ChallengeDigest(later));
    }

    [Fact]
    public void LevelFor_DefaultPlace_IsTheLeastPrivileged()
    {
        // An unset Place (zero) must never mean Casa.
        Assert.Equal(Place.Sconosciuto, default(Place));
        Assert.Equal(TrustLevel.L0, TrustLevelCalculator.LevelFor(FactorSet.Of(FactorId.B), default));
        Assert.Equal(TrustLevel.L2, TrustLevelCalculator.LevelFor(FactorSet.Of(FactorId.A, FactorId.B), default));
    }

    [Fact]
    public void Place_NamesAreFixed_BecauseTheDigestHashesTheName()
    {
        Assert.Equal(["Sconosciuto", "Casa", "Fuori"], Enum.GetNames<Place>());
    }

    [Fact]
    public void ChallengeDigest_FixedVector_ForThePhoneSide()
    {
        // All five fields literal: id "ch-1", nonce 01..08, text (ASCII), place name "Casa", expiry decimal Unix seconds 1790000000.
        var c = new ProofChallenge(
            "ch-1",
            "Pay 42.90 EUR to ACME",
            new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            Place.Casa,
            DateTimeOffset.FromUnixTimeSeconds(1789999880),
            DateTimeOffset.FromUnixTimeSeconds(1790000000));
        Assert.Equal(
            "7e3b4b3d86469a2168e2061d9385078db6901a29b7443eafc96e080b41b523c8",
            Convert.ToHexStringLower(TrustCanonical.ChallengeDigest(c)));
    }

    [Fact]
    public void ChallengeDigest_LoneSurrogate_ThrowsInsteadOfBeingReplaced()
    {
        Assert.ThrowsAny<ArgumentException>(() => TrustCanonical.ChallengeDigest(Challenge("x\uD800")));
        Assert.ThrowsAny<ArgumentException>(() => TrustCanonical.ChallengeDigest(Challenge("ok", id: "\uDC00")));
    }

    [Fact]
    public void ChallengeDigest_MatchesTheDocumentedLayout()
    {
        var c = Challenge("hi", id: "id", place: Place.Casa);
        using var ms = new MemoryStream();
        void Field(ReadOnlySpan<byte> b)
        {
            Span<byte> len = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, b.Length);
            ms.Write(len);
            ms.Write(b);
        }

        ms.Write("ryzhuk-trust-v1"u8);
        Field("id"u8);
        Field(new byte[] { 1, 2, 3, 4 });
        Field(Encoding.UTF8.GetBytes("hi"));
        Field(Encoding.UTF8.GetBytes("Casa"));
        Field(Encoding.UTF8.GetBytes(c.ExpiresAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(ms.ToArray()), TrustCanonical.ChallengeDigest(c));
    }
}
