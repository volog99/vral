using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Identity;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>IDENT1C: the executor package leaves the process like a cloud prompt does: no memory that holds a confidential identity text goes into it.</summary>
public sealed partial class ExecutorRoutingTests
{
    private IdentityPromptSource SeededIdentity(string root)
    {
        var paths = new AssistantDataPaths(root);
        var audit = new AuditLedger(paths);
        var store = new IdentityStore(paths, audit, new FixedTimeProvider(At));
        store.Commit(
            new IdentityCommit(null, [Hashed(Entry(text: "SENTINEL-VALUE-TEXT", why: "SENTINEL-WHY-TEXT", id: "v", layer: IdentityLayer.Values))], "motivo", IdentityActors.Owner, true, null, []),
            v => audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));
        return new IdentityPromptSource(store, new LexicalIdentityRelevance(), () => "0123456789abcdef", audit);
    }

    private static string SummaryOf(string summary) => System.Text.Json.JsonSerializer.Serialize(new { summary, resume_point = "Riparti da qui." });

    [Fact]
    public async Task Executor_package_leaves_out_a_summary_that_holds_a_confidential_identity_text()
    {
        var identityRoot = Path.Combine(Path.GetTempPath(), "rz-routeid-" + Guid.NewGuid().ToString("n"));
        try
        {
            using var rig = new RoutingRig(identity: SeededIdentity(identityRoot));
            rig.Store.AppendExchange("c-exec-1", [new ChatTurn("user", "Una domanda normale", "domanda", null, null, null, "2026-10-15T11:00:00Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null)]);
            rig.Chat.Client.EnqueueSummary(SummaryOf("SUMMARY-LEAK-MARKER il titolare crede in SENTINEL-VALUE-TEXT."));
            Assert.Equal(MemoryOutcome.Ok, (await rig.Memory.SummarizeAsync("c-exec-1", RoutingRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
            Assert.Contains("SUMMARY-LEAK-MARKER", await rig.Memory.BuildPromptBlockAsync(CodeRequest, CancellationToken.None), StringComparison.Ordinal);

            await rig.Chat.SendAsync(CodeRequest);

            Assert.Equal(1, rig.Fake.Runs);
            Assert.DoesNotContain("SUMMARY-LEAK-MARKER", rig.Fake.LastPackage!.MemoryContext, StringComparison.Ordinal);
            Assert.DoesNotContain("SENTINEL", rig.Fake.LastPackage.MemoryContext, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(CodeRequest, rig.Fake.LastPackage.Goal);
        }
        finally
        {
            TestDirectories.DeleteRecursive(identityRoot);
        }
    }

    [Fact]
    public async Task Executor_package_keeps_a_summary_built_only_from_unflagged_turns()
    {
        var identityRoot = Path.Combine(Path.GetTempPath(), "rz-routeid-" + Guid.NewGuid().ToString("n"));
        try
        {
            using var rig = new RoutingRig(identity: SeededIdentity(identityRoot));
            rig.Store.AppendExchange("c-exec-2", [new ChatTurn("user", "Una domanda normale", "domanda", null, null, null, "2026-10-15T11:00:00Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null)]);
            rig.Chat.Client.EnqueueSummary(SummaryOf("SUMMARY-CLEAN-MARKER abbiamo parlato dei backup."));
            Assert.Equal(MemoryOutcome.Ok, (await rig.Memory.SummarizeAsync("c-exec-2", RoutingRig.Owner, "corr-sum", CancellationToken.None)).Outcome);

            await rig.Chat.SendAsync(CodeRequest);

            Assert.Contains("SUMMARY-CLEAN-MARKER", rig.Fake.LastPackage!.MemoryContext, StringComparison.Ordinal);
        }
        finally
        {
            TestDirectories.DeleteRecursive(identityRoot);
        }
    }

    [Fact]
    public async Task Executor_package_with_an_unknown_identity_holds_only_the_owner_rules()
    {
        var identityRoot = Path.Combine(Path.GetTempPath(), "rz-routeid-" + Guid.NewGuid().ToString("n"));
        try
        {
            var paths = new AssistantDataPaths(identityRoot);
            Directory.CreateDirectory(paths.IdentityDir);
            File.WriteAllBytes(paths.IdentityDbPath, Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 % 251)).ToArray());
            var audit = new AuditLedger(paths);
            var unknown = new IdentityPromptSource(new IdentityStore(paths, audit, new FixedTimeProvider(At)), new LexicalIdentityRelevance(), () => "0123456789abcdef", audit);
            using var rig = new RoutingRig(identity: unknown);
            Assert.Equal(MemoryOutcome.Ok, rig.Memory.Create(new MemoryCreateRequest("preference", "RULE-KEEP-MARKER rispondi breve", null, null, PreferenceClasses.Regola), RoutingRig.Owner, "corr-m1").Outcome);
            Assert.Equal(MemoryOutcome.Ok, rig.Memory.Create(new MemoryCreateRequest("preference", "PREF-DROP-MARKER analizza con calma", null, null, PreferenceClasses.Preferenza), RoutingRig.Owner, "corr-m2").Outcome);
            rig.Store.AppendExchange("c-exec-3", [new ChatTurn("user", "Una domanda normale", "domanda", null, null, null, "2026-10-15T11:00:00Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null)]);
            rig.Chat.Client.EnqueueSummary(SummaryOf("SUMMARY-DROP-MARKER abbiamo parlato dei backup."));
            // IDENT1CB fix round: with the identity unknown the summary is refused (nothing stored), it used to be built and then filtered at the exit.
            Assert.Equal(MemoryOutcome.ModelUnavailable, (await rig.Memory.SummarizeAsync("c-exec-3", RoutingRig.Owner, "corr-sum", CancellationToken.None)).Outcome);

            await rig.Chat.SendAsync(CodeRequest);

            Assert.Equal(1, rig.Fake.Runs);
            Assert.Contains("RULE-KEEP-MARKER", rig.Fake.LastPackage!.MemoryContext, StringComparison.Ordinal);
            Assert.DoesNotContain("PREF-DROP-MARKER", rig.Fake.LastPackage.MemoryContext, StringComparison.Ordinal);
            Assert.DoesNotContain("SUMMARY-DROP-MARKER", rig.Fake.LastPackage.MemoryContext, StringComparison.Ordinal);
        }
        finally
        {
            TestDirectories.DeleteRecursive(identityRoot);
        }
    }
}
