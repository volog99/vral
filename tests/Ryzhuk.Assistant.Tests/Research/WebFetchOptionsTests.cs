using Microsoft.Extensions.Configuration;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class WebFetchOptionsTests
{
    [Fact]
    public void Defaults()
    {
        var options = new WebFetchOptions();

        Assert.Equal(10L * 1024 * 1024, options.MaxBytes);
        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
        Assert.Equal(3, options.MaxRedirects);
        Assert.Equal(["text/html", "text/plain", "application/pdf", "application/json", "application/xml", "text/xml"], options.AllowedContentTypes);
        Assert.Equal([80, 443], options.AllowedPorts);
        Assert.False(string.IsNullOrWhiteSpace(options.UserAgent));
        options.Validate();
    }

    [Fact]
    public void BindsFromTheResearchFetchSection()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Research:Fetch:MaxBytes"] = "2048",
            ["Research:Fetch:Timeout"] = "00:00:05",
            ["Research:Fetch:MaxRedirects"] = "1"
        }).Build();

        var options = configuration.GetSection(WebFetchOptions.SectionName).Get<WebFetchOptions>()!;

        Assert.Equal("Research:Fetch", WebFetchOptions.SectionName);
        Assert.Equal(2048, options.MaxBytes);
        Assert.Equal(TimeSpan.FromSeconds(5), options.Timeout);
        Assert.Equal(1, options.MaxRedirects);
    }

    [Theory]
    [InlineData(0, 30, 3)]
    [InlineData(-1, 30, 3)]
    [InlineData(1024, 0, 3)]
    [InlineData(1024, 30, -1)]
    [InlineData(1024, 30, 11)]
    public void Validate_RejectsValuesThatWouldDisableALimit(long maxBytes, int timeoutSeconds, int maxRedirects)
    {
        var options = new WebFetchOptions { MaxBytes = maxBytes, Timeout = TimeSpan.FromSeconds(timeoutSeconds), MaxRedirects = maxRedirects };

        Assert.Throws<ArgumentException>(options.Validate);
    }

    [Fact]
    public void Validate_RejectsEmptyAllowLists()
    {
        Assert.Throws<ArgumentException>(new WebFetchOptions { AllowedPorts = [] }.Validate);
        Assert.Throws<ArgumentException>(new WebFetchOptions { AllowedPorts = [70000] }.Validate);
        Assert.Throws<ArgumentException>(new WebFetchOptions { AllowedContentTypes = [] }.Validate);
    }
}
