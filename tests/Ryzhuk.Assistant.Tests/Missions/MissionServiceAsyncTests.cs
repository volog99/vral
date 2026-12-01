using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>STAB5-b: request paths of <c>MissionService</c> never block a thread on async work (thread-pool starvation under load).</summary>
public sealed class MissionServiceAsyncTests : IDisposable
{
    // _stopGate.Wait() is the synchronous take of a SemaphoreSlim held for microseconds by sync callers (Pause, PauseAllForEmergencyStop), not a block on a Task: it is the only allowed form.
    private static readonly Regex SyncOverAsync = new(@"\.GetAwaiter\s*\(\s*\)\s*\.GetResult\s*\(|\.Result\b|(?<!_stopGate)\.Wait\s*\(", RegexOptions.CultureInvariant);

    [Fact]
    public void MissionService_HasNoSyncOverAsync()
    {
        var path = Path.Combine(RepoRoot(), "src", "Ryzhuk.Assistant.Core", "Missions", "MissionService.cs");
        var offending = File.ReadAllLines(path)
            .Select((line, index) => (Line: line.Trim(), Number: index + 1))
            .Where(l => !l.Line.StartsWith("//", StringComparison.Ordinal) && !l.Line.StartsWith("///", StringComparison.Ordinal))
            .Where(l => SyncOverAsync.IsMatch(l.Line))
            .Select(l => $"{l.Number}: {l.Line}")
            .ToArray();

        Assert.Empty(offending);
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-stab5b-" + Guid.NewGuid().ToString("n"));
    private readonly MissionStore _store;
    private readonly AuditLedger _audit;
    private readonly MissionService _missions;
    private readonly RecordingWorktrees _worktrees = new();

    public MissionServiceAsyncTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(paths);
        _store = new MissionStore(paths);
        var allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.2",
            Repositories = [new CommandAllowlistRepository { RepositoryId = "repo-a", SourcePath = Path.Combine(_root, "source"), Commands = [] }],
        });
        _missions = new MissionService(_store, _audit, new SqliteMissionQueue(paths), new MissionCancellationRegistry(), allowlist, _worktrees, new MissionLimitsStore(paths), new FixedClock(T0), new CapabilityEmergencyStop());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public async Task CancelAsync_QueuedMission_ReleasesWorktree()
    {
        var id = Seed(MissionStatus.Draft);
        _worktrees.HoldCleanup = new TaskCompletionSource();

        var cancel = _missions.CancelAsync(id);

        await _worktrees.CleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(cancel.IsCompleted);
        _worktrees.HoldCleanup.SetResult();
        var cancelled = await cancel.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(MissionStatus.Cancelled, cancelled!.Status);
        Assert.Equal(MissionStatus.Cancelled, _store.Get(id)!.Status);
        Assert.Equal([id], _worktrees.Released);
        Assert.False(_worktrees.LastToken.CanBeCanceled);
        Assert.Null(await _missions.CancelAsync("no-such-mission"));
    }

    [Fact]
    public async Task ApproveAsync_ReleasesWorktree_AndHashMismatchDoesNot()
    {
        var id = Seed(MissionStatus.AwaitingApproval);
        var hash = ContentHash.Sha256Hex(MissionService.ApprovalContentJson(_store.Get(id)!));

        await Assert.ThrowsAsync<MissionContentChangedException>(() => _missions.ApproveAsync(id, new string('0', 64)));
        Assert.Empty(_worktrees.Released);
        Assert.Equal(MissionStatus.AwaitingApproval, _store.Get(id)!.Status);
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "mission.approve");

        var approved = await _missions.ApproveAsync(id, hash);

        Assert.Equal(MissionStatus.Completed, approved!.Status);
        Assert.Equal(MissionStatus.Completed, _store.Get(id)!.Status);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "mission.approve" && r.Actor == $"assistant:mission:{id}");
        Assert.Equal([id], _worktrees.Released);
    }

    private string Seed(MissionStatus status)
    {
        var id = "m-" + Guid.NewGuid().ToString("n")[..8];
        var folder = Path.Combine(_root, "wt-" + id);
        Directory.CreateDirectory(folder);
        _store.Save(new MissionRecord
        {
            Id = id,
            Goal = "async cancel and approve",
            WorkingFolder = folder,
            Branch = "rz/" + id,
            RepositoryId = "repo-a",
            BranchCreated = true,
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = status,
            TranscriptJson = "[]",
            CreatedAt = T0.ToString("O"),
            UpdatedAt = T0.ToString("O"),
        });
        return id;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingWorktrees : IWorktreeManager
    {
        public TaskCompletionSource? HoldCleanup { get; set; }

        public TaskCompletionSource CleanupStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Released { get; } = [];

        public CancellationToken LastToken { get; private set; }

        public Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct) => throw new NotSupportedException();

        public Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct) => throw new NotSupportedException();

        public async Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct)
        {
            LastToken = ct;
            CleanupStarted.TrySetResult();
            if (HoldCleanup is { } hold)
            {
                await hold.Task.ConfigureAwait(false);
            }

            Released.Add(handle.MissionId);
        }

        public Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct) => throw new NotSupportedException();

        public Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct) => throw new NotSupportedException();

        public bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir) => throw new NotSupportedException();
    }

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }
}
