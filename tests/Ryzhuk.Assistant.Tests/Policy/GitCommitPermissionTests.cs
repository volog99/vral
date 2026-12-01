using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Quarantine;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Ryzhuk.Assistant.Tests.CodingTasks;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// PERMREAL1F (spec permessi-reali 4.2 row git_commit, D5, D7): the gate itself (risk class, scope, pinned text, mode table), the coding task commit with
/// its recheck right before the ref moves, and the mission delivery (bundle heads) with real git. The forward merge and the rollback (D5) live in the partial
/// <c>CodingTaskMergeTests</c> / <c>ExperimentPromotionTests</c> rigs, which own the Kestrel host and the repository fixtures.
/// </summary>
[Trait("Category", "Slow")]
public sealed class GitCommitPermissionTests : CodingTaskLifecycleTestBase, IDisposable
{
    private const string Capability = "git_commit";
    private const string PinnedOffText = "Il permesso di commit in git è spento: riaccendilo in Permessi per far salvare modifiche ai repository."; // pinned, not read from the constant
    private static readonly ActionOrigin Owner = new() { Type = ActionOriginType.OwnerCommand };
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-git-commit-" + Guid.NewGuid().ToString("n"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        _disposables.ForEach(d => d.Dispose());
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>A policy that records what the site declares and denies git_commit when <see cref="Off"/>, or after <see cref="AllowedAsks"/> checks (switched off meanwhile).</summary>
    private sealed class RecordingPolicy : IPermissionPolicy
    {
        private int _asked;

        public volatile bool Off;

        /// <summary>When set, the first N git_commit checks are allowed and the rest denied.</summary>
        public int? AllowedAsks { get; set; }

        public ConcurrentBag<(string Capability, RiskClass Risk, bool InScope, ActionOriginType Origin)> Asked { get; } = [];

        public int GitCommitAsks => Volatile.Read(ref _asked);

        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            Asked.Add((capability, riskClass, inScope, origin.Type));
            var deny = false;
            if (capability == Capability)
            {
                var n = Interlocked.Increment(ref _asked);
                deny = AllowedAsks is { } allowed ? n > allowed : Off;
            }

            return (deny ? PolicyDecision.Deny(origin.Type, "permesso disattivato per questa capability") : PolicyDecision.Allow(origin.Type, "test: allowed")) with { Capability = capability, RiskClass = riskClass };
        }
    }

    /// <summary>The production engine with the default catalog (git_commit on, supervised) behind the real <see cref="PermissionCheck"/>.</summary>
    private (IPermissionCheck Check, AssistantService Assistant, AuditLedger Audit) NewEngine()
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        var provider = new ServiceCollection().AddRyzhukAssistantCore(Path.Combine(_root, "engine")).AddSingleton<IExecutionSandbox>(new DeniedSandbox("git commit test: no sandbox probe")).BuildServiceProvider();
        _disposables.Add(provider);
        return (provider.GetRequiredService<IPermissionCheck>(), provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<AuditLedger>());
    }

    private static void Patch(AssistantService assistant, ConfigPatch patch) => Assert.NotNull(assistant.PatchConfig(patch, Owner, "git-commit-patch").UpdatedConfig);

    private static void SetMode(AssistantService assistant, AutonomyMode mode) { Patch(assistant, new ConfigPatch { AutonomyMode = mode }); Assert.Equal(mode, assistant.GetConfig().AutonomyMode); }

    private static void SetGitCommit(AssistantService assistant, PermissionToggle state) =>
        Patch(assistant, new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = state, Scope = ["ryzhuk_repos:unprotected_branches"] } } });

    private static List<AuditRecord> Denials(AuditLedger audit) => [.. audit.ReadAll().Where(r => r.Action == "permission.denied" && r.Capability == Capability)];

    // ------------------------------------------------------------------ the gate

    [Fact]
    public void Off_text_is_pinned()
    {
        var (check, assistant, audit) = NewEngine();
        SetGitCommit(assistant, PermissionToggle.Off);

        var verdict = GitCommitGate.CheckSelfInitiative(check, "git_commit.test", "c-off");

        Assert.False(verdict.Allowed);
        Assert.Equal(PinnedOffText, GitCommitGate.OffText);
        Assert.Equal(PinnedOffText, GitCommitGate.DeniedText(verdict));
        var denial = Assert.Single(Denials(audit));
        Assert.Contains("action=git_commit.test", denial.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("spento", GitCommitGate.DeniedText(new PermissionVerdict(false, "stop di emergenza attivo")), StringComparison.Ordinal);
        Assert.False(GitCommitGate.Check(new ThrowingCheck(), Owner, "git_commit.test", "c-throw").Allowed); // fail closed
    }

    private sealed class ThrowingCheck : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public void Git_commit_follows_mode_table()
    {
        var (check, assistant, audit) = NewEngine();
        bool Allowed(string c) => GitCommitGate.CheckSelfInitiative(check, "git_commit.test", c).Allowed;

        foreach (var mode in new[] { AutonomyMode.Locked, AutonomyMode.SafeMode })
        {
            SetMode(assistant, mode);
            var verdict = GitCommitGate.CheckSelfInitiative(check, "git_commit.test", "c-" + mode);
            Assert.False(verdict.Allowed, $"{mode}: {verdict.Reason}");
            Assert.DoesNotContain("spento", GitCommitGate.DeniedText(verdict), StringComparison.Ordinal);
        }

        SetMode(assistant, AutonomyMode.Supervised);
        Assert.True(Allowed("c-supervised"));
        Assert.False(assistant.Start(Owner, "c-start").Conflict);
        Assert.False(assistant.Pause(Owner, "c-pause").Conflict);
        Assert.False(Allowed("c-paused"));
        Assert.False(assistant.Resume(Owner, "c-resume").Conflict);
        Assert.True(Allowed("c-running"));
        assistant.EngageEmergencyStop(Owner, "c-stop");
        Assert.False(Allowed("c-stopped"));
        Assert.Contains(Denials(audit), r => r.Capability == Capability);
    }

    [Fact]
    public void Git_commit_on_changes_nothing()
    {
        var (check, _, audit) = NewEngine();
        var recording = new RecordingPolicy();
        var declared = GitCommitGate.CheckSelfInitiative(new PermissionCheck(recording, audit), "git_commit.test", "c-declared");

        Assert.True(GitCommitGate.CheckSelfInitiative(check, "git_commit.test", "c-on").Allowed);
        Assert.Empty(Denials(audit));
        Assert.True(declared.Allowed);
        var asked = Assert.Single(recording.Asked);
        Assert.Equal((Capability, RiskClass.G2ReversibleExperiment, true, ActionOriginType.SelfInitiative), asked); // D7: inScope declared true
    }

    [Fact]
    public async Task Git_commit_on_leaves_the_coding_task_promotion_unchanged()
    {
        var policy = new RecordingPolicy();
        using var h = new Harness(permissions: audit => new PermissionCheck(policy, audit));
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);

        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(promotion.Task!.PromotionApprovalId!)).Outcome);

        var adopted = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Adopted, adopted.Status);
        Assert.Equal(adopted.CommitSha, RunGit(h.SourceRepo, "rev-parse", "refs/heads/rz/" + quarantined.Id).Trim());
        Assert.Equal(2, policy.GitCommitAsks); // the check before the commit and the recheck right before the ref moves
    }

    // ------------------------------------------------------------------ coding task commit

    [Fact]
    public async Task Coding_task_commit_leaves_ref_unchanged_when_git_commit_off()
    {
        var policy = new RecordingPolicy { Off = true };
        using var h = new Harness(permissions: audit => new PermissionCheck(policy, audit));
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        var before = h.SnapshotSource();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        Assert.Contains(PinnedOffText, thrown.Message, StringComparison.Ordinal);
        Assert.Equal(before, h.SnapshotSource());
        Assert.DoesNotContain("rz/", RunGit(h.SourceRepo, "branch", "--list"));
        var after = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status); // visible: back to quarantine with the code
        Assert.Equal("git_commit_denied", after.ErrorCode);
        Assert.False(after.PromotionBlocked);
        Assert.Single(Denials(h.Audit));
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.promote" && r.Reason == "git_commit_denied");
    }

    [Fact]
    public async Task Recheck_before_ref_move_stops_a_commit_turned_off_meanwhile()
    {
        var policy = new RecordingPolicy { AllowedAsks = 1 }; // on at the first check, off at the second
        using var h = new Harness(permissions: audit => new PermissionCheck(policy, audit));
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        var before = h.SnapshotSource();

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        Assert.Equal(2, policy.GitCommitAsks);
        Assert.Equal(before, h.SnapshotSource()); // refs unchanged: update-ref never ran
        Assert.DoesNotContain("rz/", RunGit(h.SourceRepo, "branch", "--list"));
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.Single(Denials(h.Audit));
    }

    [Fact]
    public async Task Committer_stops_before_the_ref_move_when_its_gate_closes_or_throws()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var task = h.Get(quarantined.Id);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch"));
        var source = new SourceRepositoryResolution(null, RepoId, h.SourceRepo, Path.Combine(h.SourceRepo, ".git"), task.BaseSha);
        var committer = new CodingTaskBranchCommitter(h.TaskPaths);
        var before = h.SnapshotSource();

        var closed = await committer.CommitAsync(task, bytes, source, static () => "git_commit_denied", CancellationToken.None);
        var thrown = await committer.CommitAsync(task, bytes, source, static () => throw new InvalidOperationException("boom"), CancellationToken.None);

        Assert.Equal("git_commit_denied", closed.ErrorCode);
        Assert.Equal("git_commit_denied", thrown.ErrorCode); // a gate that cannot answer denies
        Assert.Equal(before, h.SnapshotSource());
    }

    // ------------------------------------------------------------------ mission delivery

    private const string BaseLine = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public static TheoryData<string, bool> BundleHeads() => new()
    {
        { "", false }, // no ref
        { BaseLine + " refs/heads/rz/m-1\n", true }, // exactly the branch at BaseSha
        { BaseLine + " refs/heads/rz/m-1\r\n", true }, // CRLF
        { BaseLine + " refs/tags/rz/m-1\n", false }, // a tag
        { new string('b', 40) + " refs/heads/rz/m-1\n", false }, // a new commit
        { BaseLine + " refs/heads/rz/m-1\n" + BaseLine + " refs/heads/main\n", false }, // two refs
        { BaseLine + " refs/heads/rz/m-1\n" + BaseLine + " HEAD\n", false }, // a second ref, HEAD
        { BaseLine + " refs/heads/rz/m-1\n\n" + BaseLine + " refs/heads/x\n", false }, // blank line then a ref
        { BaseLine + " refs/heads/rz/m-2\n", false }, // another branch
        { BaseLine[..39] + " refs/heads/rz/m-1\n", false }, // short id
        { BaseLine + " refs/heads/rz/m-1\0\n", false }, // control char
        { BaseLine + " refs/heads/rz/m-1 extra\n", false }, // trailing field
        { new string('x', 100_000), false }, // very long input
    };

    [Theory]
    [MemberData(nameof(BundleHeads))]
    public void Bundle_heads_are_accepted_only_for_exactly_the_branch_at_the_base(string heads, bool expected) =>
        Assert.Equal(expected, MissionQuarantine.BundleHeadsAreOnlyTheBase(heads, "rz/m-1", BaseLine));

    /// <summary>Runs the real bundle creation, then replaces the bundle with one holding exactly the given refs (a script inside the clone can create any shape).</summary>
    private sealed class ReplacingBundleSandbox(IExecutionSandbox inner, string[]? refs) : IExecutionSandbox
    {
        public async Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            var result = await inner.RunAsync(request, ct).ConfigureAwait(false);
            var i = request.Arguments.ToList().IndexOf("create");
            if (refs is not null && i > 0 && result.Started && result.ExitCode == 0 && !string.IsNullOrEmpty(request.OutputDirectory))
            {
                var path = Path.Combine(request.OutputDirectory, Path.GetFileName(request.Arguments[i + 1]));
                File.Delete(path);
                RunGit(request.WorkingDirectory, ["bundle", "create", path, .. refs!]);
            }

            return result;
        }
    }

    public static TheoryData<string, bool> DeliveryCases() => new()
    {
        { "new_commit", false }, // a commit made in the clone (by a script, outside any argv): refused
        { "base_only", true }, // the branch still at BaseSha: nothing new leaves
        { "tag_only", false },
        { "two_refs", false },
    };

    [Theory]
    [MemberData(nameof(DeliveryCases))]
    public async Task Mission_delivery_with_new_commits_refused_before_fetch_when_git_commit_off(string shape, bool delivered)
    {
        var (result, quarantinePath, audit, policy) = await DeliverAsync(shape, off: true);

        Assert.True(result.Ok == delivered, $"{shape}: ok={result.Ok} error={result.Error}");
        Assert.Contains(Denials(audit), r => r.Outcome == "deny"); // the check itself is audited whatever the bundle holds
        Assert.Equal(delivered, audit.ReadAll().Any(r => r.Action == "quarantine.import"));
        Assert.Equal(!delivered, audit.ReadAll().Any(r => r.Action == "quarantine.git_commit_refused"));

        // spec 8: a refusal record never carries paths. The unique temp-root name catches the data root in any escaping, ".bundle" the bundle file name.
        foreach (var record in audit.ReadAll().Where(r => r.Action is "quarantine.git_commit_refused" or "permission.denied"))
        {
            var text = record.Detail + "|" + record.Reason + "|" + record.NodeId;
            Assert.DoesNotContain(Path.GetFileName(_root), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".bundle", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(_root, text, StringComparison.OrdinalIgnoreCase);
        }

        if (!delivered)
        {
            Assert.Contains(PinnedOffText, result.Error, StringComparison.Ordinal);
            Assert.DoesNotContain(audit.ReadAll(), r => r.Action == "quarantine.deliver");
            if (Directory.Exists(quarantinePath))
            {
                Assert.Equal("", RunGit(_root, "--git-dir=" + quarantinePath, "for-each-ref", "refs/heads/rz").Trim());
            }
        }

        Assert.Equal(1, policy.GitCommitAsks);
    }

    [Fact]
    public async Task Mission_delivery_with_new_commits_passes_when_git_commit_on()
    {
        var (result, quarantinePath, audit, policy) = await DeliverAsync("new_commit", off: false);

        Assert.True(result.Ok, result.Error);
        Assert.Empty(Denials(audit));
        Assert.True(Directory.Exists(quarantinePath));
        Assert.Contains(audit.ReadAll(), r => r.Action == "quarantine.import");
        Assert.Equal(1, policy.GitCommitAsks); // the check runs before the fetch even when on
    }

    private async Task<(QuarantineDeliveryResult Result, string QuarantinePath, AuditLedger Audit, RecordingPolicy Policy)> DeliverAsync(string shape, bool off)
    {
        var source = Path.Combine(_root, "src");
        Directory.CreateDirectory(source);
        RunGit(source, "init", "-b", "main");
        RunGit(source, "config", "user.email", "test@example.com");
        RunGit(source, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(source, "README.md"), "hello\n");
        RunGit(source, "add", "README.md");
        RunGit(source, "commit", "-m", "initial");

        var data = Path.Combine(_root, "data");
        var paths = new AssistantDataPaths(data, Path.Combine(data, "missions"));
        var audit = new AuditLedger(paths);
        var allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository { RepositoryId = "test-repo", SourcePath = source, ContainerImage = "rz-mission-test@sha256:" + new string('0', 64), Commands = [] }],
        });
        var policy = new RecordingPolicy { Off = off };
        var check = new PermissionCheck(policy, audit);
        var inner = new LocalProcessSandbox();
        var clones = new IsolatedCloneManager(allowlist, paths, audit, inner, TestPermissionChecks.Allow);
        var created = await clones.CreateAsync("test-repo", "m-1", "main", CancellationToken.None);
        Assert.True(created.Ok, created.Error);
        var handle = created.Handle!;
        if (shape == "new_commit")
        {
            File.WriteAllText(Path.Combine(handle.WorktreePath, "new.txt"), "from a script\n");
            RunGit(handle.WorktreePath, "add", "new.txt");
            RunGit(handle.WorktreePath, "-c", "user.email=m@example.com", "-c", "user.name=M", "commit", "-m", "mission work");
        }

        if (shape == "tag_only")
        {
            RunGit(handle.WorktreePath, "tag", "t1", handle.BaseSha!);
        }

        string[]? refs = shape switch
        {
            "tag_only" => ["refs/tags/t1"],
            "two_refs" => [handle.Branch, "main"],
            _ => null,
        };
        var quarantine = new MissionQuarantine(allowlist, paths, audit, new ReplacingBundleSandbox(inner, refs), check);
        var result = await quarantine.DeliverAsync("test-repo", "m-1", handle.Branch, handle.WorktreePath, handle.BaseSha, CancellationToken.None);
        return (result, Path.Combine(paths.RootDirectory, "quarantine", "test-repo.git"), audit, policy);
    }
}
