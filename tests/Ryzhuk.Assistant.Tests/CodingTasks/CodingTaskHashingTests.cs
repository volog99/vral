using System.Globalization;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 6, spec §8 #20/#23: the run hash binds every input the owner approved
/// (prompt, repository, base SHA, provider, limits incl. AllowBuildTest); the promotion hash
/// binds the exact patch bytes, the write-tree id and the base SHA.
/// </summary>
public sealed class CodingTaskHashingTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private const string OtherSha = "0123456789abcdef0123456789abcdef01234568";

    // SHA-256 of the canonical JSON documented on CodingTaskHashing.RunHash (computed independently of the implementation).
    private const string GoldenRunHash = "8cea3e9e2bd99ac997b4d196b86e46e60154a342c3b4041c60da4bdbc9f6fa53";

    // SHA-256 of the framed promotion payload documented on CodingTaskHashing.PromotionHash (computed independently).
    private const string GoldenPromotionHash = "ae0f1698da0ee4e8cbd5bcd8e7a1beed98a83585c2a4755e79362aff00334f9f";

    private static string Run(
        string prompt = "Fix the bug",
        string repositoryId = "repo-1",
        string baseSha = Sha,
        CodingAgentProvider provider = CodingAgentProvider.ClaudeCode,
        CodingTaskLimits? limits = null) =>
        CodingTaskHashing.RunHash(prompt, repositoryId, baseSha, provider, limits ?? CodingTaskLimits.Default);

    [Fact]
    public void Default_Limits_MatchSpec()
    {
        var limits = CodingTaskLimits.Default;

        Assert.Equal(TimeSpan.FromMinutes(10), limits.Timeout);
        Assert.Equal(40, limits.MaxTurns);
        Assert.Equal(2m, limits.MaxBudgetUsd);
        Assert.Equal(2_000_000, limits.MaxPatchBytes);
        Assert.Equal(200, limits.MaxFilesChanged);
        Assert.False(limits.AllowBuildTest);
    }

    [Fact]
    public void RunHash_StableAcrossCalls_AndPinnedToGoldenValue()
    {
        var first = Run();

        Assert.Equal(first, Run());
        Assert.Equal(GoldenRunHash, first);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void RunHash_WorkOrderId_IsBound_AndNullIsDistinctFromAnyValue()
    {
        string Linked(string? workOrderId) =>
            CodingTaskHashing.RunHash("Fix the bug", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, null, null, null, workOrderId);

        Assert.Equal(GoldenRunHash, Linked(null));
        var hashes = new[] { Linked("wo-1"), Linked("wo-2"), Linked("WO-1") };
        Assert.Equal(hashes.Length, hashes.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(GoldenRunHash, hashes);
        Assert.Equal(Linked("wo-1"), Linked("wo-1"));
        Assert.Throws<ArgumentException>(() => Linked(""));
    }

    [Fact]
    public void RunHash_PathScope_IsBound_AndNullIsNotEmpty()
    {
        string Scoped(string[]? allowed, string[]? forbidden) =>
            CodingTaskHashing.RunHash("Fix the bug", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, allowed, forbidden);

        Assert.Equal(GoldenRunHash, Scoped(null, null));
        var hashes = new[]
        {
            Scoped(["docs/**"], null),
            Scoped(null, ["docs/**"]),
            Scoped([], null),
            Scoped([], []),
            Scoped(["docs/**", "src"], null),
            Scoped(["src", "docs/**"], null),
            Scoped(["docs/**"], ["secrets"]),
        };
        Assert.Equal(hashes.Length, hashes.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(GoldenRunHash, hashes);
        Assert.Equal(Scoped(["docs/**"], ["secrets"]), Scoped(["docs/**"], ["secrets"]));
    }

    [Fact]
    public void RunHash_PathScope_UnpairedSurrogate_IsRefused()
    {
        Assert.Throws<ArgumentException>(() =>
            CodingTaskHashing.RunHash("Fix", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, ["a\ud800"], null));
    }

    [Fact]
    public void RunHash_ChangesWhen_AllowBuildTestFlips()
    {
        var off = Run(limits: CodingTaskLimits.Default with { AllowBuildTest = false });
        var on = Run(limits: CodingTaskLimits.Default with { AllowBuildTest = true });

        Assert.NotEqual(off, on);
    }

    [Fact]
    public void RunHash_ChangesWhen_BaseShaOrPromptChanges()
    {
        var baseline = Run();

        Assert.NotEqual(baseline, Run(baseSha: OtherSha));
        Assert.NotEqual(baseline, Run(prompt: "Fix the bug."));
        Assert.NotEqual(baseline, Run(prompt: "fix the bug"));
    }

    [Fact]
    public void RunHash_ChangesWhen_AnyOtherInputChanges()
    {
        var baseline = Run();
        var limits = CodingTaskLimits.Default;

        Assert.NotEqual(baseline, Run(repositoryId: "repo-2"));
        Assert.NotEqual(baseline, Run(provider: CodingAgentProvider.OpenAiCodex));
        Assert.NotEqual(baseline, Run(limits: limits with { Timeout = TimeSpan.FromMinutes(11) }));
        Assert.NotEqual(baseline, Run(limits: limits with { Timeout = limits.Timeout + TimeSpan.FromTicks(1) }));
        Assert.NotEqual(baseline, Run(limits: limits with { MaxTurns = 41 }));
        Assert.NotEqual(baseline, Run(limits: limits with { MaxBudgetUsd = 3m }));
        Assert.NotEqual(baseline, Run(limits: limits with { MaxBudgetUsd = null }));
        Assert.NotEqual(baseline, Run(limits: limits with { MaxPatchBytes = 2_000_001 }));
        Assert.NotEqual(baseline, Run(limits: limits with { MaxFilesChanged = 201 }));
    }

    [Fact]
    public void RunHash_FieldBoundaries_AreUnambiguous()
    {
        // Moving text across adjacent fields must not produce the same digest.
        Assert.NotEqual(Run(prompt: "ab", repositoryId: "c"), Run(prompt: "a", repositoryId: "bc"));
        Assert.NotEqual(Run(prompt: "a\",\"repositoryId\":\"b", repositoryId: "c"), Run(prompt: "a", repositoryId: "b\",\"repositoryId\":\"c"));
    }

    [Fact]
    public void RunHash_DecimalScale_DoesNotChangeHash()
    {
        Assert.Equal(
            Run(limits: CodingTaskLimits.Default with { MaxBudgetUsd = 2m }),
            Run(limits: CodingTaskLimits.Default with { MaxBudgetUsd = 2.00m }));
    }

    [Fact]
    public void RunHash_IsCultureInvariant()
    {
        var limits = CodingTaskLimits.Default with { MaxBudgetUsd = 2.5m };
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var invariant = Run(limits: limits);
            var invariantDefault = Run();

            CultureInfo.CurrentCulture = CommaDecimalCulture();
            Assert.Equal(invariant, Run(limits: limits));
            Assert.Equal(invariantDefault, Run());
            Assert.Equal(GoldenRunHash, Run());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // it-IT-like: comma decimal separator, dot group separator. Built from the invariant culture because CI may run in
    // globalization-invariant mode, where "it-IT" cannot be created.
    private static CultureInfo CommaDecimalCulture()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.NumberFormat.CurrencyDecimalSeparator = ",";
        return culture;
    }

    [Fact]
    public void RunHash_PromptIsHashedAsGiven_LineEndingsAreSignificant()
    {
        Assert.NotEqual(Run(prompt: "a\nb"), Run(prompt: "a\r\nb"));
    }

    [Theory]
    [InlineData("", "repo", Sha)]
    [InlineData("p", "", Sha)]
    [InlineData("p", "repo", "")]
    public void RunHash_EmptyInput_Throws(string prompt, string repositoryId, string baseSha)
    {
        Assert.Throws<ArgumentException>(() => Run(prompt, repositoryId, baseSha));
    }

    [Fact]
    public void RunHash_NonPositiveLimits_Throw()
    {
        var limits = CodingTaskLimits.Default;

        Assert.ThrowsAny<ArgumentException>(() => Run(limits: limits with { Timeout = TimeSpan.Zero }));
        Assert.ThrowsAny<ArgumentException>(() => Run(limits: limits with { MaxTurns = 0 }));
        Assert.ThrowsAny<ArgumentException>(() => Run(limits: limits with { MaxBudgetUsd = 0m }));
        Assert.ThrowsAny<ArgumentException>(() => Run(limits: limits with { MaxPatchBytes = -1 }));
        Assert.ThrowsAny<ArgumentException>(() => Run(limits: limits with { MaxFilesChanged = 0 }));
    }

    [Fact]
    public void LoneSurrogate_InAnyHashedText_ThrowsArgumentException()
    {
        // Lone surrogates cannot be encoded to UTF-8 faithfully (they would collapse to U+FFFD and collide): refuse, with a defined type.
        Assert.Throws<ArgumentException>(() => Run(prompt: "a\uD800b"));
        Assert.Throws<ArgumentException>(() => Run(prompt: "a\uDC00"));
        Assert.Throws<ArgumentException>(() => Run(repositoryId: "repo\uD800"));
        Assert.Throws<ArgumentException>(() => Run(baseSha: "\uD800"));
        Assert.Throws<ArgumentException>(() => CodingTaskHashing.PromotionHash([1], "tree\uD800", Sha));
        Assert.Throws<ArgumentException>(() => CodingTaskHashing.PromotionHash([1], "tree", "\uDFFF"));

        // A valid surrogate pair is fine.
        Assert.Matches("^[0-9a-f]{64}$", Run(prompt: "emoji 😀"));
    }

    [Fact]
    public void RunHash_UnknownProvider_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(provider: (CodingAgentProvider)99));
    }

    [Fact]
    public void PromotionHash_StableAndPinnedToGoldenValue()
    {
        byte[] patch = [1, 2, 3, 4];

        var first = CodingTaskHashing.PromotionHash(patch, "tree0123", Sha);

        Assert.Equal(first, CodingTaskHashing.PromotionHash(patch, "tree0123", Sha));
        Assert.Equal(GoldenPromotionHash, first);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void PromotionHash_ChangesWhenAnyPatchByteChanges()
    {
        byte[] patch = new byte[64];
        for (var i = 0; i < patch.Length; i++)
        {
            patch[i] = (byte)(i * 7);
        }

        var baseline = CodingTaskHashing.PromotionHash(patch, "tree", Sha);
        var seen = new HashSet<string> { baseline };
        for (var i = 0; i < patch.Length; i++)
        {
            var mutated = (byte[])patch.Clone();
            mutated[i] ^= 0x01;
            Assert.True(seen.Add(CodingTaskHashing.PromotionHash(mutated, "tree", Sha)), $"flipping byte {i} did not change the hash");
        }

        // Appending or removing bytes changes it too.
        Assert.NotEqual(baseline, CodingTaskHashing.PromotionHash([.. patch, 0], "tree", Sha));
        Assert.NotEqual(baseline, CodingTaskHashing.PromotionHash(patch.AsSpan(0, patch.Length - 1), "tree", Sha));
    }

    [Fact]
    public void PromotionHash_ChangesWhenTreeOrBaseChanges()
    {
        byte[] patch = [1, 2, 3];
        var baseline = CodingTaskHashing.PromotionHash(patch, "tree", Sha);

        Assert.NotEqual(baseline, CodingTaskHashing.PromotionHash(patch, "tree2", Sha));
        Assert.NotEqual(baseline, CodingTaskHashing.PromotionHash(patch, "tree", OtherSha));
    }

    [Fact]
    public void PromotionHash_BoundaryBetweenPatchAndTree_IsUnambiguous()
    {
        // Same concatenation "ab" + "c" vs "a" + "bc": the length framing must keep them apart.
        Assert.NotEqual(
            CodingTaskHashing.PromotionHash("ab"u8, "c", Sha),
            CodingTaskHashing.PromotionHash("a"u8, "bc", Sha));
    }

    [Fact]
    public void PromotionHash_EmptyPatch_AndEmptyBinding_AreRejected()
    {
        Assert.Throws<ArgumentException>(() => CodingTaskHashing.PromotionHash([], "tree", Sha));
        Assert.Throws<ArgumentException>(() => CodingTaskHashing.PromotionHash([1], "", Sha));
        Assert.Throws<ArgumentException>(() => CodingTaskHashing.PromotionHash([1], "tree", ""));
    }
}
