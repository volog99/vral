using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class HtmlTextExtractorTests
{
    private const int Max = 100_000;
    private readonly HtmlTextExtractor _extractor = new();

    private ExtractedText? Extract(string content, string contentType = "text/html", int maxChars = Max) =>
        _extractor.Extract(new MemoryStream(Encoding.UTF8.GetBytes(content)), contentType, maxChars);

    [Fact]
    public void StripsScriptsStylesAndDecodesEntities()
    {
        const string html = "<!DOCTYPE html><html><head><title> Hello &amp; Bye </title><style>.a{color:red}</style>"
            + "<script>var hiddenScript = 1;</script></head><body><!-- hiddenComment -->"
            + "<h1>Titolo</h1><p>Caff&egrave; &lt;tag&gt; &amp; pi&#249;</p>"
            + "<noscript>hiddenNoscript</noscript><svg><text>hiddenSvg</text></svg><template>hiddenTemplate</template>"
            + "<p>fine</p></body></html>";

        var result = Extract(html);

        Assert.NotNull(result);
        Assert.Equal("Hello & Bye", result.Title);
        Assert.Contains("Titolo\nCaffè <tag> & più\nfine", result.Text);
        foreach (var hidden in new[] { "hiddenScript", "color:red", "hiddenComment", "hiddenNoscript", "hiddenSvg", "hiddenTemplate", "Hello" })
            Assert.DoesNotContain(hidden, result.Text);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void PlainTextKeepsLineBreaksAndCollapsesBlanks()
    {
        var result = Extract("one   two\n\n\n  three\t\tfour", "text/plain; charset=utf-8");

        Assert.NotNull(result);
        Assert.Null(result.Title);
        Assert.Equal("one two\nthree four", result.Text);
    }

    [Theory]
    [InlineData("lt")]
    [InlineData("unclosed-tag")]
    [InlineData("script")]
    [InlineData("comment")]
    [InlineData("quote")]
    [InlineData("title")]
    public void PathologicalInputIsLinear(string kind)
    {
        var html = kind switch
        {
            "lt" => new string('<', 1_000_000),
            "unclosed-tag" => string.Concat(Enumerable.Repeat("<a ", 333_000)),
            "script" => string.Concat(Enumerable.Repeat("<script>", 125_000)),
            "comment" => string.Concat(Enumerable.Repeat("<!--", 250_000)),
            "quote" => string.Concat(Enumerable.Repeat("<a b=\"", 160_000)),
            _ => string.Concat(Enumerable.Repeat("<title>", 140_000)),
        };

        var watch = Stopwatch.StartNew();
        var result = Extract(html, maxChars: Max);
        watch.Stop();

        Assert.NotNull(result);
        Assert.True(result.Text.Length <= Max);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{kind} took {watch.Elapsed}");
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/html")]
    public void TruncatesAtMaxChars(string contentType)
    {
        var body = contentType == "text/html"
            ? "<p>" + string.Concat(Enumerable.Repeat("parola ", 1000)) + "</p>"
            : string.Concat(Enumerable.Repeat("parola ", 1000));

        var result = Extract(body, contentType, maxChars: 100);

        Assert.NotNull(result);
        Assert.True(result.Truncated);
        Assert.True(result.Text.Length <= 100);
        Assert.StartsWith("parola parola", result.Text);
    }

    [Fact]
    public void TextExactlyAtMaxCharsIsNotTruncated()
    {
        var result = Extract("abcde", "text/plain", maxChars: 5);

        Assert.NotNull(result);
        Assert.Equal("abcde", result.Text);
        Assert.False(result.Truncated);
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("application/json")]
    [InlineData("")]
    public void UnsupportedTypeReturnsNull(string contentType) =>
        Assert.Null(Extract("%PDF-1.4", contentType));

    [Fact]
    public void XhtmlIsSupported()
    {
        var result = Extract("<html><body><p>ciao</p></body></html>", "application/xhtml+xml");

        Assert.NotNull(result);
        Assert.Equal("ciao", result.Text);
    }

    [Fact]
    public void CharsetFromContentTypeIsHonouredAndUnknownCharsetFallsBackToUtf8()
    {
        var latin1 = new MemoryStream([0x63, 0x61, 0x66, 0x66, 0xE8]);
        var decoded = _extractor.Extract(latin1, "text/plain; charset=ISO-8859-1", Max);
        Assert.Equal("caffè", decoded?.Text);

        var utf8 = new MemoryStream(Encoding.UTF8.GetBytes("caffè"));
        var fallback = _extractor.Extract(utf8, "text/plain; charset=x-no-such-charset", Max);
        Assert.Equal("caffè", fallback?.Text);
    }

    [Theory]
    [InlineData("utf-7")]
    [InlineData("UTF-7")]
    [InlineData("unicode-1-1-utf-7")]
    public void Utf7CharsetFallsBackToUtf8InsteadOfFailing(string charset)
    {
        var body = new MemoryStream(Encoding.UTF8.GetBytes("<html><body><p>caffè</p></body></html>"));

        var result = _extractor.Extract(body, "text/html; charset=" + charset, Max);

        Assert.NotNull(result);
        Assert.Equal("caffè", result.Text);
    }

    [Fact]
    public void EmptyBodyGivesEmptyText()
    {
        var result = Extract("<html><body><script>x</script></body></html>");

        Assert.NotNull(result);
        Assert.Equal(string.Empty, result.Text);
    }
}
