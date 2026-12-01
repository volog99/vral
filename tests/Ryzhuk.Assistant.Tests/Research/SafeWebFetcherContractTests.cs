using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>
/// Platform-independent contract checks of <see cref="SafeWebFetcher"/> that need no socket: construction, option validation,
/// argument guards and the capability pre-check. Every connection attempt would fail the test (the resolver throws).
/// </summary>
public sealed class SafeWebFetcherContractTests : IDisposable
{
    private const string Actor = "research-contract-test";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-contract-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly CapabilityEmergencyStop _emergencyStop = new();

    public SafeWebFetcherContractTests()
    {
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                TestDirectories.DeleteRecursive(_root);
        }
        catch (IOException)
        {
            // Best effort: a lingering handle on a temp folder must not fail the test.
        }
    }

    private SafeWebFetcher NewFetcher(WebFetchOptions? options = null) => new(
        options ?? new WebFetchOptions(),
        new PersistentCapabilityPolicy(_approvals),
        _emergencyStop,
        new AuditLedger(_paths),
        _paths,
        new ScriptedResolver((host, _) => throw new InvalidOperationException("DNS must not be reached: " + host)),
        new FakeLocalAddresses(_ => []));

    private void Approve(string actor)
    {
        var approval = _approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, actor, SafeWebFetcher.ApprovalReason));
        Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
    }

    [Fact]
    public void Production_default_options_are_valid()
    {
        new WebFetchOptions().Validate();

        Assert.NotNull(NewFetcher());
    }

    public static TheoryData<WebFetchOptions> InvalidOptions() => new()
    {
        new WebFetchOptions { MaxBytes = 0 },
        new WebFetchOptions { MaxBytes = -1 },
        new WebFetchOptions { Timeout = TimeSpan.Zero },
        new WebFetchOptions { Timeout = Timeout.InfiniteTimeSpan },
        new WebFetchOptions { MaxRedirects = -1 },
        new WebFetchOptions { MaxRedirects = 11 },
        new WebFetchOptions { AllowedContentTypes = [] },
        new WebFetchOptions { AllowedContentTypes = ["text/html", " "] },
        new WebFetchOptions { AllowedPorts = [] },
        new WebFetchOptions { AllowedPorts = [0] },
        new WebFetchOptions { AllowedPorts = [65536] },
        new WebFetchOptions { UserAgent = " " },
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void Invalid_options_are_rejected_at_construction(WebFetchOptions options)
    {
        Assert.Throws<ArgumentException>(() => NewFetcher(options));
    }

    [Fact]
    public void Null_options_are_rejected_at_construction()
    {
        Assert.Throws<ArgumentNullException>(() => new SafeWebFetcher(
            null!,
            new PersistentCapabilityPolicy(_approvals),
            _emergencyStop,
            new AuditLedger(_paths),
            _paths,
            new ScriptedResolver((_, _) => []),
            new FakeLocalAddresses(_ => [])));
    }

    [Fact]
    public async Task FetchAsync_guards_its_arguments_before_any_audit_or_io()
    {
        var fetcher = NewFetcher();

        await Assert.ThrowsAsync<ArgumentNullException>(() => fetcher.FetchAsync(null!, Actor));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => fetcher.FetchAsync(new Uri("http://research.test/x"), " "));
        Assert.False(File.Exists(_paths.AuditLogPath));
    }

    [Fact]
    public void IsResearchAllowed_is_false_by_default_and_rejects_a_blank_actor()
    {
        var fetcher = NewFetcher();

        Assert.False(fetcher.IsResearchAllowed(Actor));
        Assert.ThrowsAny<ArgumentException>(() => fetcher.IsResearchAllowed(""));
    }

    [Fact]
    public void IsResearchAllowed_follows_the_approval_of_that_actor_only()
    {
        var fetcher = NewFetcher();
        Approve(Actor);

        Assert.True(fetcher.IsResearchAllowed(Actor));
        Assert.False(fetcher.IsResearchAllowed("someone-else"));
    }

    [Fact]
    public void IsResearchAllowed_is_false_while_the_emergency_stop_is_engaged()
    {
        var fetcher = NewFetcher();
        Approve(Actor);
        _emergencyStop.Engage();

        Assert.False(fetcher.IsResearchAllowed(Actor));
    }

    [Fact]
    public async Task A_refused_fetch_with_the_capability_off_never_reaches_dns()
    {
        var fetcher = NewFetcher();

        var ex = await Assert.ThrowsAsync<WebFetchRefusedException>(() => fetcher.FetchAsync(new Uri("http://research.test/x"), Actor));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.False(Directory.Exists(Path.Combine(_root, "quarantine", "research")) && Directory.GetFiles(Path.Combine(_root, "quarantine", "research")).Length > 0);
    }
}
