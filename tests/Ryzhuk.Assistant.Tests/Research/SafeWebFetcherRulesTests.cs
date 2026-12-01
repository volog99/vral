using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>Socket-free rules of the fetcher: redirect target resolution, catalog entry and the production composition.</summary>
public sealed class SafeWebFetcherRulesTests
{
    private static string ReasonOf(Uri current, string? location) =>
        Assert.Throws<WebFetchRefusedException>(() =>
            SafeWebFetcher.ResolveRedirectTarget(current, location is null ? null : new Uri(location, UriKind.RelativeOrAbsolute))).Reason;

    [Fact]
    public void Redirect_HttpsToHttp_Refused() =>
        Assert.Equal(WebFetchReasons.RedirectForbidden, ReasonOf(new Uri("https://example.com/a"), "http://example.com/b"));

    [Fact]
    public void Redirect_HttpsToHttpOnAnotherHost_Refused() =>
        Assert.Equal(WebFetchReasons.RedirectForbidden, ReasonOf(new Uri("https://example.com/a"), "http://other.example/"));

    [Fact]
    public void Redirect_WithoutLocation_IsAnHttpStatusRefusal() =>
        Assert.Equal(WebFetchReasons.HttpStatus, ReasonOf(new Uri("https://example.com/a"), null));

    [Fact]
    public void Redirect_HttpToHttpsAndRelativeTargetsAreResolved()
    {
        Assert.Equal(new Uri("https://example.com/b"), SafeWebFetcher.ResolveRedirectTarget(new Uri("http://example.com/a"), new Uri("https://example.com/b")));
        Assert.Equal(new Uri("https://example.com/x/y"), SafeWebFetcher.ResolveRedirectTarget(new Uri("https://example.com/x/a"), new Uri("y", UriKind.Relative)));
        Assert.Equal(new Uri("https://example.com/root"), SafeWebFetcher.ResolveRedirectTarget(new Uri("https://example.com/x/a"), new Uri("/root", UriKind.Relative)));
    }

    [Fact]
    public void CapabilityCatalog_ListsResearchWebAsSensitiveAndApprovalGated()
    {
        var descriptor = Assert.Single(CapabilityCatalog.CreateDefaults(), d => d.Id == "research.web");

        Assert.Equal("research.web", Ryzhuk.Assistant.Core.Capabilities.Capabilities.ResearchWeb);
        Assert.Equal("Web research and downloads", descriptor.Name);
        Assert.Equal(CapabilityRisk.Sensitive, descriptor.Risk);
        Assert.True(descriptor.RequiresExplicitApproval);
        Assert.Equal(CapabilityDecisionKind.RequiresApproval,
            new DefaultCapabilityPolicy().Evaluate(new CapabilityRequest(descriptor.Id, "test", "test"), descriptor).Kind);
    }

    [Fact]
    public async Task Composition_ResolvesTheFetcherAndKeepsTheCapabilityOffByDefault()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-research-di-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root)
                .AddSingleton<IExecutionSandbox>(new DeniedSandbox("research composition test: no sandbox probe"))
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            var fetcher = provider.GetRequiredService<SafeWebFetcher>();
            // The production default for "addresses of this machine" is the real network-interface reader, not a stub.
            Assert.IsType<NetworkInterfaceLocalAddressProvider>(provider.GetRequiredService<ILocalAddressProvider>());
            Assert.NotEmpty(provider.GetRequiredService<ILocalAddressProvider>().GetLocalAddresses());
            Assert.Equal(new WebFetchOptions().MaxBytes, provider.GetRequiredService<WebFetchOptions>().MaxBytes);

            // A fresh data directory holds no approval: the fetch is refused before DNS or any socket is touched.
            var ex = await Assert.ThrowsAsync<WebFetchRefusedException>(() => fetcher.FetchAsync(new Uri("http://example.com/"), "owner"));
            Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);

            // TASK-045b: the research runner reaches the fetcher through the same singleton, no search provider is configured,
            // the worker is hosted, and with the capability off a run is refused before anything is stored.
            Assert.Same(fetcher, provider.GetRequiredService<IWebFetcher>());
            Assert.IsType<NoSearchProvider>(provider.GetRequiredService<ISearchProvider>());
            Assert.IsType<HtmlTextExtractor>(provider.GetRequiredService<IContentExtractor>());
            Assert.Contains(provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), service => service is ResearchWorker);
            var refused = Assert.Throws<ResearchRequestException>(() =>
                provider.GetRequiredService<ResearchRunner>().Start(new ResearchRequest("domanda", ["https://example.com/"]), "owner"));
            Assert.Equal(ResearchRequestErrors.CapabilityDisabled, refused.Code);
        }
        finally
        {
            if (Directory.Exists(root))
                TestDirectories.DeleteRecursive(root);
        }
    }
}
