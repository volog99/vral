using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class SearchProviderOptionsTests
{
    [Fact]
    public void Default_IsNone()
    {
        var options = new SearchProviderOptions();

        options.Validate();

        Assert.Equal("none", options.Provider);
        Assert.False(options.IsSearxNg);
        Assert.Equal(("http://127.0.0.1:8888", 10, 10, 1_048_576), (options.BaseUrl, options.TimeoutSeconds, options.MaxResults, options.MaxResponseBytes));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8888")]
    [InlineData("http://localhost:8888")]
    [InlineData("http://LOCALHOST:8888/")]
    [InlineData("https://[::1]:8888")]
    [InlineData("http://[::1]:8888")]
    [InlineData("http://127.5.6.7:8888/searx")]
    public void LoopbackBaseUrlIsAccepted(string baseUrl) => new SearchProviderOptions { Provider = "SearxNG", BaseUrl = baseUrl }.Validate();

    [Theory]
    [InlineData("http://10.0.0.5:8888")]
    [InlineData("http://example.com")]
    [InlineData("http://169.254.169.254")]
    [InlineData("http://user:pw@127.0.0.1:8888")]
    [InlineData("ftp://127.0.0.1")]
    [InlineData("http://127.0.0.1:8888/?x=1")]
    [InlineData("http://127.0.0.1:8888/#frag")]
    [InlineData("http://localhost.evil.com")]
    [InlineData("http://localhost.:8888")]
    [InlineData("http://[::ffff:127.0.0.1]:8888")]
    [InlineData("http://0.0.0.0:8888")]
    [InlineData("http://128.0.0.1:8888")]
    [InlineData("/relative")]
    [InlineData("")]
    public void NonLoopbackBaseUrlIsRejected(string baseUrl) =>
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { Provider = "searxng", BaseUrl = baseUrl }.Validate());

    [Theory]
    [InlineData("http://searx.lan:8080", "searx.lan")]
    [InlineData("http://SEARX.lan:8080", "searx.LAN")]
    [InlineData("http://10.0.0.5:8888", "10.0.0.5")]
    public void OwnerAllowlistedHostIsAccepted(string baseUrl, string allowed) =>
        new SearchProviderOptions { Provider = "searxng", BaseUrl = baseUrl, AllowedHosts = [allowed] }.Validate();

    [Theory]
    [InlineData("http://other.lan:8080", "searx.lan")]
    [InlineData("http://searx.lan.evil.com", "searx.lan")]
    [InlineData("http://10.0.0.6:8888", "10.0.0.5")]
    public void HostOutsideTheAllowlistIsRejected(string baseUrl, string allowed) =>
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { Provider = "searxng", BaseUrl = baseUrl, AllowedHosts = [allowed] }.Validate());

    [Theory]
    [InlineData("http://169.254.169.254", "169.254.169.254")]
    [InlineData("http://169.254.1.1:8888", "169.254.1.1")]
    [InlineData("http://[fe80::1]:8888", "fe80::1")]
    [InlineData("http://0.0.0.0:8888", "0.0.0.0")]
    [InlineData("http://224.0.0.1:8888", "224.0.0.1")]
    [InlineData("http://metadata.google.internal", "metadata.google.internal")]
    [InlineData("http://metadata.google.internal./", "metadata.google.internal.")]
    [InlineData("http://metadata./", "metadata")]
    [InlineData("http://[fd00:ec2::254]/", "fd00:ec2::254")]
    [InlineData("http://100.100.100.200/", "100.100.100.200")]
    public void LinkLocalAndMetadataHostsAreRefusedEvenWhenAllowlisted(string baseUrl, string allowed) =>
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { Provider = "searxng", BaseUrl = baseUrl, AllowedHosts = [allowed] }.Validate());

    [Fact]
    public void AllowlistIsEmptyByDefault() => Assert.Empty(new SearchProviderOptions().AllowedHosts);

    [Theory]
    [InlineData("brave")]
    [InlineData("")]
    public void UnknownProviderIsRejected(string provider) => Assert.Throws<ArgumentException>(() => new SearchProviderOptions { Provider = provider }.Validate());

    [Fact]
    public void LimitsAreBounded()
    {
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { TimeoutSeconds = 0 }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { TimeoutSeconds = 61 }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { MaxResults = 0 }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { MaxResults = 21 }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { MaxResponseBytes = 1023 }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new SearchProviderOptions { MaxResponseBytes = 8 * 1024 * 1024 + 1 }.Validate());
        new SearchProviderOptions { TimeoutSeconds = 60, MaxResults = 20, MaxResponseBytes = 8 * 1024 * 1024 }.Validate();
    }

    [Fact]
    public void DiWithoutConfigurationUsesNoSearchProvider()
    {
        using var provider = Build(new Dictionary<string, string?>());

        var search = provider.GetRequiredService<ISearchProvider>();

        Assert.IsType<NoSearchProvider>(search);
        Assert.False(search.IsConfigured);
    }

    [Fact]
    public void DiWithSearxNgUsesTheLocalClientWithProductionDefaults()
    {
        using var provider = Build(new Dictionary<string, string?> { ["Research:Search:Provider"] = "searxng" });

        var search = provider.GetRequiredService<ISearchProvider>();
        var options = provider.GetRequiredService<SearchProviderOptions>();

        Assert.IsType<SearxNgSearchProvider>(search);
        Assert.Equal("searxng", search.Name);
        Assert.Equal(("http://127.0.0.1:8888", 10, 10), (options.BaseUrl, options.TimeoutSeconds, options.MaxResults));
    }

    [Theory]
    [InlineData("Research:Search:Provider", "brave")]
    [InlineData("Research:Search:BaseUrl", "http://example.com")]
    public void DiFailsWhenTheSectionIsInvalid(string key, string value)
    {
        using var provider = Build(new Dictionary<string, string?> { [key] = value, ["Research:Search:Provider"] = key.EndsWith("BaseUrl", StringComparison.Ordinal) ? "searxng" : value });

        Assert.ThrowsAny<ArgumentException>(() => provider.GetRequiredService<ISearchProvider>());
    }

    private static ServiceProvider Build(Dictionary<string, string?> values)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-search-options-" + Guid.NewGuid().ToString("N"));
        return new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build())
            .AddRyzhukAssistantCore(root)
            .BuildServiceProvider();
    }
}
