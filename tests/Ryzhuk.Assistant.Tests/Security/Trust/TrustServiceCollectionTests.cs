using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TrustServiceCollectionTests : IDisposable
{
    private readonly string _root = TrustTestPaths.NewRoot();

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    /// <summary>The three services AddTrust takes from the host composition, then AddTrust with its production defaults.</summary>
    private ServiceCollection Services(bool enforceCapable = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AssistantDataPaths(_root));
        services.AddSingleton<AuditLedger>();
        services.AddSingleton(new AssistantEventBus());
        services.AddSingleton(TimeProvider.System);
        services.AddTrust();
        if (enforceCapable)
        {
            // Production has no user-presence signer and no anchor yet (sub-plans 2 and 3): Enforce can only be saved with fakes.
            services.AddSingleton<IRuleSetSigner>(new FakeRuleSetSigner(SignerAssurance.UserPresence, "up-key"));
            services.RemoveAll<IRuleVersionAnchor>();
            services.AddSingleton<IRuleVersionAnchor>(new FakeRuleVersionAnchor());
        }

        return services;
    }

    private static async Task StartHostedAsync(ServiceProvider provider)
    {
        foreach (var hosted in provider.GetServices<IHostedService>().OfType<TrustRulesStartup>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }
    }

    private static object? Field(object instance, string name) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance);

    [Fact]
    public void AddTrust_ResolvesOneEngineInstance()
    {
        using var provider = Services().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var engine = provider.GetRequiredService<TrustEngine>();
        Assert.Same(engine, provider.GetRequiredService<ITrustEngine>());
        Assert.Same(engine, provider.GetRequiredService<IIdentitySuspicion>());
        var rules = provider.GetRequiredService<ZoneRuleSetProvider>();
        Assert.Same(rules, provider.GetRequiredService<ITrustSettingsSource>());
        var alarms = provider.GetRequiredService<TrustAlarms>();
        Assert.Same(alarms, provider.GetRequiredService<IRedAlarm>());
        Assert.Same(alarms, provider.GetRequiredService<IDuressSignal>());
        Assert.Same(engine, Field(alarms, "_engine"));
        Assert.Same(engine, Field(provider.GetRequiredService<RuleChangeService>(), "_engine"));
        Assert.Same(provider.GetRequiredService<PendingChangeQueue>(), provider.GetRequiredService<IPendingChangeQueue>());
        Assert.Same(provider.GetRequiredService<DuressPhraseMatcher>(), provider.GetRequiredService<DuressPhraseMatcher>());
    }

    [Fact]
    public void AddTrust_DefaultRequestContext_IsUnknownAndEphemeral()
    {
        using var provider = Services().BuildServiceProvider();

        var context = provider.GetRequiredService<ITrustRequestContext>();

        Assert.Equal(Place.Sconosciuto, context.Place);
        Assert.True(context.IsEphemeral);
        Assert.Null(context.RequestId);
    }

    [Fact]
    public void AddTrust_ProbesAndHostedServices_AreInTheDocumentedOrder()
    {
        using var provider = Services().BuildServiceProvider();

        var probes = provider.GetServices<ITrustComponentProbe>().ToList();
        Assert.IsType<EngineTrustProbe>(probes.Single(p => p.Component == TrustComponent.Engine));
        Assert.All(probes.Where(p => p.Component != TrustComponent.Engine), p => Assert.False(p.IsAvailable()));
        Assert.Equal(3, probes.Count);
        Assert.Equal([typeof(TrustRulesStartup), typeof(PendingChangeTicker)], provider.GetServices<IHostedService>().Select(h => h.GetType()).ToArray());
        Assert.IsType<NoScopeResolver>(provider.GetRequiredService<IScopeResolver>());
    }

    [Fact]
    public async Task AddTrust_RevokeFactorThroughDI_DisablesFactor()
    {
        var services = Services();
        services.RemoveAll<IFactorVerifier>();
        services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.A));
        services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.B));
        services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(FactorId.C));
        using var provider = services.BuildServiceProvider();
        await StartHostedAsync(provider);
        var rules = provider.GetRequiredService<ZoneRuleSetProvider>();
        rules.Save(rules.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C) }, null);
        rules.Reload();
        var engine = provider.GetRequiredService<ITrustEngine>();
        var challenge = engine.IssueChallenge(RuleChangeService.RevokeTextFor(FactorId.A));
        ProofResult? last = null;
        foreach (var factor in new[] { FactorId.B, FactorId.C })
        {
            last = await engine.SubmitProofAsync(new FactorProof(factor, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);
        }

        Assert.True(provider.GetRequiredService<RuleChangeService>().RevokeFactor(FactorId.A, last!.Operation!));

        var next = await engine.SubmitProofAsync(new FactorProof(FactorId.A, engine.IssueChallenge("Pay 42.90 EUR to ACME").ChallengeId, new byte[] { 1 }), CancellationToken.None);
        Assert.Equal(FactorOutcome.Disabled, next.Results.Single().Outcome);
    }

    [Fact]
    public async Task CorruptRules_AtStartup_RaisesRedAlarm_ViaHostedService()
    {
        using (var first = Services(enforceCapable: true).BuildServiceProvider())
        {
            await StartHostedAsync(first);
            var rules = first.GetRequiredService<ZoneRuleSetProvider>();
            rules.Save(rules.Active with { Enforcement = TrustEnforcement.Enforce }, null);
        }

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_root).TrustDatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE rule_versions SET body_json = replace(body_json, 'chat', 'chaT') WHERE seq = (SELECT MAX(seq) FROM rule_versions)";
            command.ExecuteNonQuery();
        }

        using var second = Services(enforceCapable: true).BuildServiceProvider();
        Assert.Equal(LockdownKind.None, second.GetRequiredService<IRedAlarm>().Current);
        await StartHostedAsync(second);

        Assert.Equal(LockdownKind.RedAlarm, second.GetRequiredService<IRedAlarm>().Current);
        Assert.Contains(second.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "trust.alarm.red" && r.Detail.Contains("rules_signature_invalid", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Host_RegistersEveryQueueHandlerBeforeTheTickersFirstTick()
    {
        var paths = new AssistantDataPaths(_root);
        var store = new TrustStore(paths, TimeProvider.System);
        var now = DateTimeOffset.UtcNow;
        var seeded = new List<string>();
        foreach (var kind in new[] { RuleChangeService.ApplyKind, DuressPhraseMatcher.ReplaceKind })
        {
            var payload = "{\"seed\":\"" + kind + "\"}";
            var id = "pc-" + Guid.NewGuid().ToString("N");
            store.InsertPending(new PendingChange(id, kind, "due while the host was down", payload, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload))), now.AddHours(-2), now.AddHours(-1), PendingState.Waiting, false));
            // The halfway notice was given before the host went down: the first tick may apply it.
            Assert.True(store.MarkHalfwayNotified(id));
            seeded.Add(id);
        }

        using var host = new HostBuilder().ConfigureServices(s =>
        {
            s.AddSingleton(new AssistantDataPaths(_root));
            s.AddSingleton<AuditLedger>();
            s.AddSingleton(new AssistantEventBus());
            s.AddSingleton(TimeProvider.System);
            s.AddTrust();
        }).Build();
        await host.StartAsync();
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (store.ListPending(PendingState.Waiting).Count > 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }
        }
        finally
        {
            await host.StopAsync();
        }

        var records = host.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("trust.pending.", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(records, r => r.Detail.Contains("no_handler", StringComparison.Ordinal));
        Assert.All(seeded, id => Assert.Contains(records, r => r.Action == "trust.pending.applied" && r.Detail.Contains(id, StringComparison.Ordinal)));
    }
}
