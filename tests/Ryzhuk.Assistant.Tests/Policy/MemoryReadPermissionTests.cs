using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Explain;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1D (spec permessi-reali 4.2 row memory_read): the toggle protects every public read of <see cref="MemoryService"/>, the prompt blocks, GET /memory/hygiene and the chat-turn explanation.</summary>
public sealed class MemoryReadPermissionTests : IDisposable
{
    private const string Sentinel = "SENTINEL-MEMORY-5e27b1";
    private const string Stamp = "2026-10-15T12:00:00.0000000+00:00";
    private const string RuleId = "mem-000000000001";
    private const string DecisionId = "mem-000000000002";
    private const string Capability = "memory_read";
    private const string PinnedOffText = "Il permesso di lettura della memoria è spento: riaccendilo nelle impostazioni per consultare la memoria."; // pinned, not read from the constant (N1 of PERMREAL1C)
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly MemoryQuery Active = new(null, null, MemoryStates.Active, 50, null);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-memory-read-" + Guid.NewGuid().ToString("n"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        _disposables.ForEach(d => d.Dispose());
        TestDirectories.DeleteRecursive(_root);
    }

    private static void Seed(MemoryStore store)
    {
        store.Insert(new MemoryItem(RuleId, MemoryKinds.Preference, Sentinel + " regola", null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp));
        store.Insert(new MemoryItem(DecisionId, MemoryKinds.Decision, "La serra usa Postgres " + Sentinel, Sentinel + " motivo", null, null, "owner", Stamp, Stamp));
        store.Insert(new MemoryItem("mem-000000000003", MemoryKinds.SessionSummary, Sentinel + " riassunto", Sentinel + " ripresa", null, null, "owner", Stamp, Stamp));
    }

    private ChatRig NewRig(Func<AuditLedger, IPermissionCheck> permissions)
    {
        var rig = new ChatRig(configureMemory: m => { m.MinRelevance = 0; m.RelevantItems = 6; }, permissions: permissions);
        _disposables.Add(rig);
        Seed(rig.MemoryStore);
        return rig;
    }

    private (ChatRig Rig, TestPermissionChecks.TogglePolicy Policy) NewToggleRig(bool allowed)
    {
        TestPermissionChecks.TogglePolicy? policy = null;
        var rig = NewRig(audit => { var (check, toggle) = TestPermissionChecks.Toggle(audit, allowed); policy = toggle; return check; });
        return (rig, policy!);
    }

    /// <summary>A real engine (<see cref="AssistantService"/>) behind a real <see cref="PermissionCheck"/>, plus a chat rig whose memory asks it.</summary>
    private (ChatRig Rig, AssistantService Assistant, AuditLedger EngineAudit) NewEngineRig()
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        var provider = new ServiceCollection().AddRyzhukAssistantCore(Path.Combine(_root, "engine")).AddSingleton<IExecutionSandbox>(new DeniedSandbox("memory read test: no sandbox probe")).BuildServiceProvider();
        _disposables.Add(provider);
        return (NewRig(_ => provider.GetRequiredService<IPermissionCheck>()), provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<AuditLedger>());
    }

    private static void Patch(AssistantService assistant, ConfigPatch patch) => Assert.NotNull(assistant.PatchConfig(patch, Owner, "memory-read-patch").UpdatedConfig);

    private static void SetMode(AssistantService assistant, AutonomyMode mode)
    {
        Patch(assistant, new ConfigPatch { AutonomyMode = mode });
        Assert.Equal(mode, assistant.GetConfig().AutonomyMode);
    }

    private static Task<object> T(object result) => Task.FromResult(result);

    /// <summary>Every public instance method of <see cref="MemoryService"/> that returns memory data, with a valid call for the owner.</summary>
    private static readonly IReadOnlyDictionary<string, Func<MemoryService, Task<object>>> Reads = new Dictionary<string, Func<MemoryService, Task<object>>>
    {
        [nameof(MemoryService.List)] = m => T(m.List(null, Owner)),
        [nameof(MemoryService.ListRecords)] = m => T(m.ListRecords(Active, Owner, "c-list-records")),
        [nameof(MemoryService.ListArchived)] = m => T(m.ListArchived(new MemoryArchiveQuery(50, null), Owner, "c-list-archived")),
        [nameof(MemoryService.Status)] = m => T(m.Status(Owner, "c-status")),
        [nameof(MemoryService.Usage)] = m => T(m.Usage(null, Owner, "c-usage")),
        [nameof(MemoryService.RestProposal)] = m => T(m.RestProposal(Owner, "c-rest-proposal")),
        [nameof(MemoryService.ListSnapshots)] = m => T(m.ListSnapshots(Owner, "c-snapshots")),
        [nameof(MemoryService.History)] = m => T(m.History(DecisionId, Owner, "c-history")),
        [nameof(MemoryService.GetRecord)] = m => T(m.GetRecord(DecisionId, Owner, "c-record")),
        [nameof(MemoryService.SearchRecordsAsync)] = async m => await m.SearchRecordsAsync("serra Postgres", null, null, Owner, "c-search-records", CancellationToken.None),
        [nameof(MemoryService.Galaxy)] = m => T(m.Galaxy(Owner, "c-galaxy")),
        [nameof(MemoryService.Versions)] = m => T(m.Versions(DecisionId, Owner, "c-versions")),
        [nameof(MemoryService.SearchAsync)] = async m => await m.SearchAsync("serra Postgres", null, Owner, "c-search", CancellationToken.None),
        [nameof(MemoryService.BuildPromptBlock)] = m => T(m.BuildPromptBlock()),
        [nameof(MemoryService.BuildPromptBlockAsync)] = async m => await m.BuildPromptBlockAsync("serra Postgres", CancellationToken.None),
        [nameof(MemoryService.BuildPromptBlockWithIdsAsync)] = async m => await m.BuildPromptBlockWithIdsAsync("serra Postgres", CancellationToken.None),
    };

    /// <summary>Public methods that change memory (PERMREAL1E) or are pure helpers: not reads.</summary>
    private static readonly string[] NotReads =
    [
        nameof(MemoryService.Create), nameof(MemoryService.Update), nameof(MemoryService.Promote), nameof(MemoryService.Archive),
        nameof(MemoryService.ArchiveConfirmed), nameof(MemoryService.RestoreSnapshot), nameof(MemoryService.RestoreArchived),
        nameof(MemoryService.Invalidate), nameof(MemoryService.RecordConfirmedProposal), nameof(MemoryService.SummarizeAsync),
        nameof(MemoryService.LearnFromOwnerMessage), nameof(MemoryService.LearnFromOwnerMessageChecked), nameof(MemoryService.RecordDecisionFromSink),
        nameof(MemoryService.ContainsUnverified), nameof(MemoryService.SplitUnverified),
    ];

    public static TheoryData<string> ReadNames() => [.. Reads.Keys];

    [Fact]
    public void Every_public_read_method_is_covered()
    {
        var methods = typeof(MemoryService).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
        var unclassified = methods.Where(n => !Reads.ContainsKey(n) && !NotReads.Contains(n, StringComparer.Ordinal)).ToList();
        var stale = Reads.Keys.Concat(NotReads).Where(n => !methods.Contains(n, StringComparer.Ordinal)).ToList();

        Assert.True(unclassified.Count == 0, "public MemoryService methods neither a covered read nor a listed non-read (add a Reads row or a NotReads entry): " + string.Join(", ", unclassified));
        Assert.True(stale.Count == 0, "listed methods that no longer exist: " + string.Join(", ", stale));
    }

    private static string Render(object result) => result as string ?? JsonSerializer.Serialize(result, result.GetType());

    [Theory]
    [MemberData(nameof(ReadNames))]
    public async Task Every_public_read_returns_nothing_when_memory_read_off(string method)
    {
        var (rig, policy) = NewToggleRig(allowed: false);

        var result = await Reads[method](rig.Memory);

        Assert.DoesNotContain(Sentinel, Render(result), StringComparison.Ordinal);
        if (result is string text)
        {
            Assert.Equal("", text);
        }
        else if (result is MemoryPromptBlock block)
        {
            Assert.Equal("", block.Text);
            Assert.Empty(block.ItemIds);
        }
        else
        {
            Assert.Equal(MemoryOutcome.Denied, (MemoryOutcome)result.GetType().GetProperty("Outcome")!.GetValue(result)!);
            // The toggle policy answers "test: permission off", not the engine's "switched off" reason, so the generic denied sentence is shown.
            Assert.Equal("La lettura della memoria è negata (test: permission off): riaccendere il permesso non basta, rimuovi la causa.", result.GetType().GetProperty("Message")!.GetValue(result));
        }

        var denied = rig.Audit.ReadAll().Where(r => r.Action == "permission.denied").ToList();
        Assert.True(denied.Count >= 1, $"{method}: no permission.denied audit record");
        Assert.All(denied, r => { Assert.Equal(Capability, r.Capability); Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal); Assert.Contains("action=memory.", r.Detail, StringComparison.Ordinal); });
        Assert.Contains(Capability, policy.Asked);
    }

    [Fact]
    public async Task Non_owner_never_reaches_the_permission_check_and_hostile_ids_are_denied_before_validation()
    {
        var (rig, policy) = NewToggleRig(allowed: true);
        var untrusted = ChatRig.Untrusted;
        var list = rig.Memory.List(null, untrusted);
        Assert.Equal(MemoryOutcome.Denied, rig.Memory.ListRecords(Active, untrusted, "c-untrusted").Outcome);
        Assert.Equal(MemoryOutcome.Denied, (await rig.Memory.SearchAsync("serra", null, untrusted, "c-untrusted-search", CancellationToken.None)).Outcome);
        Assert.Equal("Solo il titolare può consultare la memoria di lavoro.", list.Message);
        Assert.Empty(policy.Asked);

        var (off, _) = NewToggleRig(allowed: false);
        Assert.Equal(MemoryOutcome.Denied, off.Memory.History("mem-\0\r\n" + Sentinel + "‮", Owner, "c-hostile\r\nforged").Outcome);
        Assert.Equal(MemoryOutcome.Denied, off.Memory.GetRecord(new string('x', 5000), Owner, "c-long").Outcome);
        var denied = off.Audit.ReadAll().Where(r => r.Action == "permission.denied").ToList();
        Assert.Equal(2, denied.Count);
        Assert.All(denied, r => { Assert.DoesNotContain(Sentinel, r.Detail, StringComparison.Ordinal); Assert.DoesNotContain('\0', r.Detail); Assert.DoesNotContain("forged", r.Detail, StringComparison.Ordinal); });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_saved_memory_starts_the_background_conflict_check_only_when_memory_read_is_on(bool allowed)
    {
        var (rig, policy) = NewToggleRig(allowed);
        policy.OnlyCapability = Capability; // memory_write stays on: only the conflict read is under test

        var created = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "ufficio: martedì " + Sentinel, null, null, PreferenceClasses.Preferenza), Owner, "c-conflict");

        Assert.Equal(MemoryOutcome.Ok, created.Outcome);
        Assert.Equal(allowed, rig.Memory.LastConflictCheck is not null);
        Assert.Contains(Capability, policy.Asked);
        Assert.Equal(allowed ? 0 : 1, rig.Audit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability && r.Detail.Contains("action=memory.conflict_read", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Sixteen_concurrent_reads_are_denied_with_one_audit_each_and_a_throwing_check_or_failing_audit_still_denies()
    {
        var (rig, _) = NewToggleRig(allowed: false);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => rig.Memory.GetRecord(DecisionId, Owner, "c-par-" + i))));
        Assert.All(results, r => Assert.Equal(MemoryOutcome.Denied, r.Outcome));
        Assert.Equal(16, rig.Audit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability));

        var throwing = NewRig(_ => new ThrowingCheck());
        Assert.Equal(MemoryOutcome.Denied, throwing.Memory.GetRecord(DecisionId, Owner, "c-throw").Outcome);
        Assert.Equal("", (await throwing.Memory.BuildPromptBlockWithIdsAsync("serra", CancellationToken.None)).Text);

        TestDirectories.ReplaceFileWithDirectory(rig.Paths.AuditLogPath);
        var unaudited = rig.Memory.ListRecords(Active, Owner, "c-no-audit");
        Assert.Equal(MemoryOutcome.Denied, unaudited.Outcome);
        Assert.Null(unaudited.Items);
    }

    private sealed class ThrowingCheck : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            throw new InvalidOperationException("check broke " + Sentinel);
    }

    [Fact]
    public async Task Prompt_block_is_empty_when_memory_read_off()
    {
        var (rig, _) = NewToggleRig(allowed: false);

        var plain = rig.Memory.BuildPromptBlock();
        var asyncBlock = await rig.Memory.BuildPromptBlockAsync("serra Postgres", CancellationToken.None, forExternal: true);
        var withIds = await rig.Memory.BuildPromptBlockWithIdsAsync("serra Postgres", CancellationToken.None);
        var turn = await rig.SendAsync("Che database usa la serra?");

        Assert.Equal("", plain + asyncBlock + withIds.Text);
        Assert.Empty(withIds.ItemIds);
        Assert.NotNull(turn.Response);
        var prompts = rig.Client.Calls.Select(c => string.Join("\n", c.Messages.Select(m => m.Text))).ToList();
        Assert.NotEmpty(prompts);
        Assert.All(prompts, p => Assert.DoesNotContain(Sentinel, p, StringComparison.Ordinal));
        Assert.Empty(rig.MemoryStore.ListUsage(50));
        // One audit record per prompt build: three direct calls plus the one of the chat turn.
        var promptDenials = rig.Audit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability && r.Detail.Contains("action=memory.prompt_read", StringComparison.Ordinal));
        Assert.True(promptDenials >= 4, $"expected one permission.denied per prompt build, saw {promptDenials}");
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task Hygiene_endpoint_returns_403_when_memory_read_off()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _root, portOverride: 0);
        await app.StartAsync();
        try
        {
            Seed(app.Services.GetRequiredService<MemoryStore>());
            var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()) };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

            async Task<(HttpStatusCode Status, string Body)> GetAsync()
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/memory/hygiene");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
                using var response = await client.SendAsync(request, cts.Token);
                return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
            }

            var on = await GetAsync();
            Patch(app.Services.GetRequiredService<AssistantService>(), new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = PermissionToggle.Off, Scope = ["memory"] } } });
            var off = await GetAsync();

            Assert.Equal(HttpStatusCode.OK, on.Status);
            Assert.Equal(HttpStatusCode.Forbidden, off.Status);
            Assert.Contains(PinnedOffText, off.Body, StringComparison.Ordinal);
            Assert.All(new[] { Sentinel, DecisionId, token }, s => Assert.DoesNotContain(s, off.Body, StringComparison.Ordinal));
            Assert.Contains(app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void Explanation_has_no_memory_text_when_memory_read_off()
    {
        const string turnId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        var paths = new AssistantDataPaths(Path.Combine(_root, "explain"));
        var (audit, spans, memory) = (new AuditLedger(paths), new SpanStore(paths), new MemoryStore(paths));
        Seed(memory);
        spans.Insert(new SpanRecord(turnId, "00f067aa0ba902b7", null, SpanKinds.ChatTurn, new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero), 40,
            new Dictionary<string, string> { [SpanAttributes.RequestModel] = "test-model", [SpanAttributes.MemoryIds] = RuleId + "," + DecisionId, [SpanAttributes.MemoryCount] = "2", [SpanAttributes.RouteReason] = RouteReasons.SimpleQuestion }));
        var (check, policy) = TestPermissionChecks.Toggle(audit, allowed: true);
        var service = new ExplanationService(new Ryzhuk.Assistant.Core.Missions.MissionStore(paths), new ApprovalStore(paths), audit, spans, memory, check);

        var on = service.Explain(ExplanationService.ChatTurnKind, turnId)!;
        policy.Allowed = false;
        var off = service.Explain(ExplanationService.ChatTurnKind, turnId)!;

        Assert.Equal(2, on.Steps.Count(s => s.Action.StartsWith("memory:", StringComparison.Ordinal)));
        Assert.DoesNotContain(off.Steps, s => s.Action.StartsWith("memory:", StringComparison.Ordinal));
        Assert.All(new[] { RuleId, DecisionId, Sentinel }, s => Assert.DoesNotContain(s, JsonSerializer.Serialize(off), StringComparison.Ordinal));
        Assert.Contains(audit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
        Assert.Contains(off.Steps, s => s.Action == "model:test-model");
    }

    private static async Task<List<string>> ReadEverythingAsync(MemoryService memory)
    {
        var rendered = new List<string>();
        // Prompt builds last: they record usage, which the Usage read would then show.
        foreach (var name in Reads.Keys.OrderBy(k => k.StartsWith("BuildPromptBlock", StringComparison.Ordinal) ? 1 : 0))
        {
            rendered.Add(name + "=" + Render(await Reads[name](memory)));
        }

        return rendered;
    }

    [Fact]
    public async Task Reads_unchanged_when_on_in_manual_supervised_sandbox()
    {
        var baseline = await ReadEverythingAsync(NewRig(_ => TestPermissionChecks.Allow).Memory);
        var (rig, assistant, _) = NewEngineRig();
        Assert.Contains(Sentinel, string.Join("\n", baseline), StringComparison.Ordinal);

        foreach (var mode in new[] { AutonomyMode.Manual, AutonomyMode.Supervised, AutonomyMode.Sandbox })
        {
            SetMode(assistant, mode);
            Assert.Equal(PermissionToggle.On, assistant.GetConfig().Permissions[Capability].State);
            // The usage read of a later round already holds the earlier prompt usage: compare only the data reads.
            Assert.Equal(baseline.Where(b => !b.StartsWith("Usage=", StringComparison.Ordinal)), (await ReadEverythingAsync(rig.Memory)).Where(b => !b.StartsWith("Usage=", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void Reads_follow_mode_table()
    {
        var (rig, assistant, engineAudit) = NewEngineRig();
        MemoryRecordResult Get(string correlation) => rig.Memory.GetRecord(DecisionId, Owner, correlation);

        SetMode(assistant, AutonomyMode.Locked);
        Assert.Equal(MemoryOutcome.Ok, Get("c-locked").Outcome);
        Assert.Contains(Sentinel, rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        SetMode(assistant, AutonomyMode.SafeMode);
        Assert.Equal(MemoryOutcome.Ok, Get("c-safe").Outcome);

        SetMode(assistant, AutonomyMode.Supervised);
        Assert.False(assistant.Start(Owner, "c-start").Conflict);
        Assert.False(assistant.Pause(Owner, "c-pause").Conflict);
        var paused = Get("c-paused");
        Assert.Equal(MemoryOutcome.Denied, paused.Outcome);
        Assert.Contains("La lettura della memoria è negata", paused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("spento", paused.Message, StringComparison.Ordinal);
        Assert.Equal("", rig.Memory.BuildPromptBlock());

        Assert.False(assistant.Resume(Owner, "c-resume").Conflict);
        Assert.Equal(MemoryOutcome.Ok, Get("c-running").Outcome);

        assistant.EngageEmergencyStop(Owner, "c-stop");
        var stopped = Get("c-stopped");
        Assert.Equal(MemoryOutcome.Denied, stopped.Outcome);
        Assert.Contains("La lettura della memoria è negata", stopped.Message, StringComparison.Ordinal);
        Assert.Equal("", rig.Memory.BuildPromptBlock());
        Assert.Contains(engineAudit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
    }

    [Fact]
    public void Off_text_is_pinned()
    {
        var (rig, assistant, _) = NewEngineRig();
        Patch(assistant, new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = PermissionToggle.Off, Scope = ["memory"] } } });

        Assert.Equal(PinnedOffText, rig.Memory.GetRecord(DecisionId, Owner, "c-off-text").Message);
        Assert.Equal(PinnedOffText, rig.Memory.List(null, Owner).Message);
        Assert.Equal(PinnedOffText, MemoryReadGate.OffText);
    }
}
