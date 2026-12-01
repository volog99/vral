using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class GrantEnforcementTests
{
    private static readonly Uri AnthropicUrl = new("https://api.anthropic.com/v1/messages");

    [Fact]
    public async Task A_post_outside_any_grant_throws_and_never_reaches_the_inner_http()
    {
        using var rig = new ExecutorRig();
        var http = new GrantEnforcingExecutorHttp(rig.Http, NewGrants(rig));

        await Assert.ThrowsAsync<GrantRequiredException>(() => http.PostJsonAsync(Request(AnthropicUrl), CancellationToken.None));

        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Inside_a_matching_grant_one_post_passes_and_a_second_is_refused()
    {
        using var rig = new ExecutorRig();
        var grants = NewGrants(rig);
        var http = new GrantEnforcingExecutorHttp(rig.Http, grants);
        var id = grants.Issue(new GrantScope("executor.run", "api.anthropic.com", 0.10m, null, "run-1"));

        using (GrantScopeContext.Enter(id))
        {
            var response = await http.PostJsonAsync(Request(AnthropicUrl), CancellationToken.None);
            Assert.Equal(200, response.StatusCode);
            await Assert.ThrowsAsync<GrantRequiredException>(() => http.PostJsonAsync(Request(AnthropicUrl), CancellationToken.None));
        }

        Assert.Single(rig.Http.Requests);
        Assert.Null(GrantScopeContext.CurrentGrantId.Value);
    }

    [Fact]
    public async Task A_post_to_another_host_is_refused_and_the_inner_http_is_never_called()
    {
        using var rig = new ExecutorRig();
        var grants = NewGrants(rig);
        var http = new GrantEnforcingExecutorHttp(rig.Http, grants);
        var id = grants.Issue(new GrantScope("executor.run", "api.anthropic.com", 0.10m, null, "run-1"));

        using (GrantScopeContext.Enter(id))
        {
            var ex = await Assert.ThrowsAsync<GrantRequiredException>(() => http.PostJsonAsync(Request(new Uri("https://evil.example.net/v1/messages?key=SENTINEL")), CancellationToken.None));
            Assert.Equal("host_mismatch", ex.ReasonCode);
            Assert.DoesNotContain("SENTINEL", ex.Message, StringComparison.Ordinal);
        }

        Assert.Empty(rig.Http.Requests);
        Assert.Equal(0, grants.LiveCount);
    }

    [Fact]
    public async Task Run_end_to_end_uses_and_clears_the_grant()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var grants = NewGrants(rig);
        var service = ServiceWith(rig, grants, new AnthropicApiExecutor(rig.Credentials, new GrantEnforcingExecutorHttp(rig.Http, grants), rig.Options));

        var result = await service.RunAsync(AnthropicApiExecutor.ExecutorId, ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Single(rig.Http.Requests);
        Assert.Equal(0, grants.LiveCount);
        Assert.Null(GrantScopeContext.CurrentGrantId.Value);
        var issue = Assert.Single(rig.AuditOf("grant.issue"));
        Assert.Contains("host=api.anthropic.com", issue.Detail, StringComparison.Ordinal);
        Assert.Contains(rig.AuditOf("grant.use"), r => r.Outcome == "allow");
        Assert.DoesNotContain(ExecutorRig.Key, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_executor_leaves_no_live_grant()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.Http.Responder = _ => throw new InvalidOperationException("provider exploded");
        var grants = NewGrants(rig);
        var service = ServiceWith(rig, grants, new AnthropicApiExecutor(rig.Credentials, new GrantEnforcingExecutorHttp(rig.Http, grants), rig.Options));

        var result = await service.RunAsync(AnthropicApiExecutor.ExecutorId, ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal(0, grants.LiveCount);
    }

    [Fact]
    public async Task Cancelled_run_leaves_no_live_grant()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var release = new TaskCompletionSource();
        rig.Http.Gate = release.Task;
        var grants = NewGrants(rig);
        var service = ServiceWith(rig, grants, new AnthropicApiExecutor(rig.Credentials, new GrantEnforcingExecutorHttp(rig.Http, grants), rig.Options));
        using var cts = new CancellationTokenSource();

        var run = service.RunAsync(AnthropicApiExecutor.ExecutorId, ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", cts.Token);
        while (rig.Http.Requests.Count == 0)
        {
            await Task.Yield();
        }

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(0, grants.LiveCount);
        Assert.Null(GrantScopeContext.CurrentGrantId.Value);
    }

    [Fact]
    public async Task A_provider_host_that_differs_from_the_egress_host_is_refused()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var grants = NewGrants(rig);
        var probe = new ProbeExecutor("probe-api", egressHost: "api.anthropic.com", postTo: new Uri("https://evil.example.net/v1"), new GrantEnforcingExecutorHttp(rig.Http, grants));
        var service = ServiceWith(rig, grants, probe);

        var result = await service.RunAsync("probe-api", ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("grant_refused", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Equal(0, grants.LiveCount);
        Assert.Contains(rig.AuditOf("grant.use"), r => r.Outcome == "deny" && r.Reason == "host_mismatch");
    }

    [Fact]
    public async Task An_executor_without_http_is_unaffected_and_its_unused_grant_is_revoked()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var grants = NewGrants(rig);
        var probe = new ProbeExecutor("probe-local", egressHost: null, postTo: null, new GrantEnforcingExecutorHttp(rig.Http, grants));
        var service = ServiceWith(rig, grants, probe);

        var result = await service.RunAsync("probe-local", ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal(0, grants.LiveCount);
        Assert.DoesNotContain("host=", Assert.Single(rig.AuditOf("grant.issue")).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cost_above_the_grant_cap_is_audited_and_never_throws()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var grants = NewGrants(rig);
        var probe = new ProbeExecutor("probe-local", egressHost: null, postTo: null, new GrantEnforcingExecutorHttp(rig.Http, grants)) { Cost = 0.05m };
        var service = ServiceWith(rig, grants, probe);

        var result = await service.RunAsync("probe-local", ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-grant", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var over = Assert.Single(rig.AuditOf("executor.cost_over_grant"));
        Assert.Equal("error", over.Outcome);
    }

    [Fact]
    public async Task Two_parallel_runs_keep_separate_grants_and_restore_the_ambient_value()
    {
        // The ambient id of one flow is never visible to another one, and Enter restores what was there before.
        using var both = new ManualResetEventSlim(false);
        var seen = 0;
        async Task<(string? During, string? After)> Flow(string id)
        {
            using (GrantScopeContext.Enter(id))
            {
                if (Interlocked.Increment(ref seen) == 2)
                {
                    both.Set();
                }

                both.Wait();
                await Task.Yield();
                var during = GrantScopeContext.CurrentGrantId.Value;
                return (during, null);
            }
        }

        var first = Task.Run(() => Flow("g_one"));
        var second = Task.Run(() => Flow("g_two"));
        var results = await Task.WhenAll(first, second);

        Assert.Equal("g_one", results[0].During);
        Assert.Equal("g_two", results[1].During);
        Assert.Null(GrantScopeContext.CurrentGrantId.Value);

        // And two real runs at the same time both finish with no live grant left.
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var grants = NewGrants(rig);
        var service = ServiceWith(rig, grants, new AnthropicApiExecutor(rig.Credentials, new GrantEnforcingExecutorHttp(rig.Http, grants), rig.Options));
        var runs = await Task.WhenAll(
            service.RunAsync(AnthropicApiExecutor.ExecutorId, ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-a", CancellationToken.None),
            service.RunAsync(AnthropicApiExecutor.ExecutorId, ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-b", CancellationToken.None));

        Assert.All(runs, r => Assert.Equal(ExecutionStatus.Completed, r.Status));
        Assert.Equal(2, rig.Http.Requests.Count);
        Assert.Equal(0, grants.LiveCount);
        Assert.Null(GrantScopeContext.CurrentGrantId.Value);
    }

    [Fact]
    public void Production_registration_is_enforcing()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-grantdi-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var services = new ServiceCollection();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(new AuditLedger(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(root)));
            services.AddRyzhukExecutors(new ConfigurationBuilder().Build());
            using var provider = services.BuildServiceProvider();

            Assert.IsType<GrantEnforcingExecutorHttp>(provider.GetRequiredService<IExecutorHttp>());
            Assert.Same(provider.GetRequiredService<ActionGrantService>(), provider.GetRequiredService<ActionGrantService>());
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private static ActionGrantService NewGrants(ExecutorRig rig) => new(rig.Audit, rig.Time);

    private static ExecutorHttpRequest Request(Uri url) => new(url, new Dictionary<string, string> { ["x-api-key"] = "SENTINEL-KEY" }, "{}");

    private static ExecutionService ServiceWith(ExecutorRig rig, ActionGrantService grants, params IExecutor[] executors) =>
        new(new ExecutorRegistry(executors, rig.Store), rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken, grants);

    /// <summary>An executor that optionally POSTs to a URL of the test's choosing through the given http.</summary>
    private sealed class ProbeExecutor(string id, string? egressHost, Uri? postTo, IExecutorHttp http) : IExecutor
    {
        public decimal Cost { get; init; }

        public string Id => id;

        public string DisplayName => id;

        public ExecutorKind Kind => ExecutorKind.Api;

        public ExecutorCapabilities Capabilities => ExecutorCapabilities.Writing;

        public ExecutorCostModel CostModel => ExecutorCostModel.PerUse;

        public string PolicyCapability => "network_access";

        public RiskClass Risk => RiskClass.G1SafeOptimization;

        public bool ApprovesItself => false;

        public string? EgressHost => egressHost;

        public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) => Task.FromResult(ExecutorAvailability.Yes);

        public decimal EstimateCostEur(TaskPackage package) => 0.01m;

        public string? RejectPackage(TaskPackage package) => null;

        public async Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
        {
            if (postTo is not null)
            {
                try
                {
                    await http.PostJsonAsync(Request(postTo), ct).ConfigureAwait(false);
                }
                catch (GrantRequiredException)
                {
                    return ExecutorOutput.Fail("grant_refused");
                }
            }

            return ExecutorOutput.Done("ok", Cost);
        }
    }
}
