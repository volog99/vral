using System.Globalization;
using Ryzhuk.Assistant.Core.Safety;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class UntrustedTextTests
{
    [Fact]
    public void Bound_TruncatesOnTextElementBoundary()
    {
        // 199 ASCII chars + a thumbs-up with skin-tone modifier (two surrogate pairs = 4 UTF-16 units, one text element).
        var text = "a" + new string('x', 199) + "\U0001F44D\U0001F3FD";

        var bounded = UntrustedText.Bound(text, 200);

        Assert.True(bounded.Length <= 200);
        Assert.False(bounded.Length > 0 && char.IsHighSurrogate(bounded[^1]), "must not end with a lone high surrogate");
        Assert.Equal(1 + 199, bounded.Length);
        Assert.Equal(bounded.Length, new StringInfo(bounded).LengthInTextElements);
    }

    [Fact]
    public void Bound_RejectsNegativeLimit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UntrustedText.Bound("text", -1));
    }

    [Fact]
    public void Bound_ReturnsShortTextUnchanged()
    {
        Assert.Equal("short", UntrustedText.Bound("short", 200));
    }

    [Fact]
    public void StripInvisible_RemovesBidiOverride()
    {
        Assert.Equal("ab", UntrustedText.StripInvisible("a\u202Eb"));
    }

    [Fact]
    public void StripInvisible_RemovesControlAndZeroWidthButKeepsVisibleSurrogatePairs()
    {
        Assert.Equal("a\U0001F44Db", UntrustedText.StripInvisible("a\u0007\u200B\U0001F44D\uD800b"));
    }
}
