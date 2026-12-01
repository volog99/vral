// Shared harness of the coding-task lifecycle tests (split out of the former 2700-line CodingTaskLifecycleTests class so xUnit can run the pieces in parallel).
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 10 (spec §3, §8): the approval-backed lifecycle of a coding task end to end, with the REAL service, runner,
/// worker, stores, approvals, tripwire, trusted git and clone manager over temp directories, and a FAKE process executor
/// (the real Claude Code CLI is never started). The shared wiring lives here; the tests are split by topic into the
/// <c>CodingTaskLifecycle*Tests</c> classes that derive from it.
/// </summary>
public abstract class CodingTaskLifecycleTestBase
{
    protected const string DefaultPrompt = "Add a short comment to README.md";
    protected const string RepoId = "ryzhuk-assistant";

    internal static GitProcessRunner GitRunnerWith(Func<IReadOnlyList<string>, SafeProcessResult?> intercept) =>
        async (args, cwd, env, ct) => intercept(args) ?? await SafeProcessRunner.RunAsync("git", args, cwd, TimeSpan.FromMinutes(1), ct, env);

    /// <summary>
    /// Replaces the work directory (the anchor of the clones) by a junction to a relocated copy of it. Everything below the
    /// anchor stays a real directory, so only a check of the anchor itself can notice. Returns the relocated directory.
    /// </summary>
    protected static string LinkWorkDirectory(Harness h)
    {
        var work = h.TaskPaths.WorkDirectory;
        var moved = Path.Combine(h.WorkRoot, "moved-work");
        Directory.Move(work, moved);
        CreateJunction(work, moved);
        return moved;
    }

    protected static void UnlinkWorkDirectory(Harness h, string moved)
    {
        Directory.Delete(h.TaskPaths.WorkDirectory, recursive: false); // removes the junction only
        Directory.Move(moved, h.TaskPaths.WorkDirectory);
    }

    protected const string UnitTests = "unit-tests";
    protected const string Lint = "lint";

    protected static List<CommandAllowlistEntry> DefaultCheckEntries() =>
    [
        new() { Id = UnitTests, Program = "dotnet", Args = ["test", "--no-build"], Sandbox = "container", TimeoutSeconds = 300 },
        new() { Id = Lint, Program = "dotnet", Args = ["format", "--verify-no-changes"], Sandbox = "container" },
        new() { Id = "host-only", Program = "git", Args = ["status"] },
        new() { Id = "net-install", Program = "pnpm", Args = ["install", "--frozen-lockfile"], Sandbox = "container", Network = "install" },
        new() { Id = "placeholder", Program = "dotnet", Args = ["test", "<value>"], Sandbox = "container" },
    ];

    // ---------------------------------------------------------------- helpers

    protected static void CreateJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var process = Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mklink /J failed: " + error);
        }
    }

    protected static string RunGit(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var stdout = stdoutTask.GetAwaiter().GetResult();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }

    /// <summary>The gate reason of a <see cref="Harness.CloseGate"/> scenario: stop wins, then pause, then offline/error.</summary>
    protected static string ExpectedClosedCode(string scenario) => scenario switch
    {
        "paused" => "assistant_paused",
        "safe_mode" or "locked" => "safe_mode_active",
        "offline" or "error" => "assistant_not_running",
        _ => "emergency_stop_active",
    };

    /// <summary>Everything about the source repository the pipeline must leave untouched.</summary>
    protected sealed record SourceSnapshot(string Head, string Tree, string IndexBase64, string Refs, int ReflogLines, string WorkTree);

    protected sealed class HookingStore(ICodingTaskStore inner) : ICodingTaskStore
    {
        public Action<string, CodingTaskStatus, CodingTaskStatus>? AfterTransition { get; set; }

        /// <summary>Raised after every successful transition (after <see cref="AfterTransition"/>); drives the harness' event-based waits.</summary>
        public event Action? Transitioned;

        /// <summary>When set, a transition INTO this status is refused (returns false) as if the task had changed concurrently.</summary>
        public CodingTaskStatus? RefuseTransitionTo { get; set; }

        /// <summary>When set, a transition INTO this status throws this (non-IO) exception instead of running.</summary>
        public (CodingTaskStatus To, Exception Error)? ThrowOnTransitionTo { get; set; }

        public void Insert(CodingTaskRecord record) => inner.Insert(record);

        public CodingTaskRecord? Get(string id) => inner.Get(id);

        public IReadOnlyList<CodingTaskRecord> List(int limit) => inner.List(limit);

        public IReadOnlyList<CodingTaskRecord> ListByStatus(IReadOnlyCollection<CodingTaskStatus> statuses, DateTimeOffset? since, DateTimeOffset? until, (DateTimeOffset CreatedAt, string Id)? after, int limit) => inner.ListByStatus(statuses, since, until, after, limit);

        public bool TryTransition(string id, CodingTaskStatus from, CodingTaskStatus to, Func<CodingTaskRecord, CodingTaskRecord>? mutate = null)
        {
            if (RefuseTransitionTo == to)
            {
                return false;
            }

            if (ThrowOnTransitionTo is { } boom && boom.To == to)
            {
                throw boom.Error;
            }

            var moved = inner.TryTransition(id, from, to, mutate);
            if (moved)
            {
                try
                {
                    AfterTransition?.Invoke(id, from, to);
                }
                finally
                {
                    Transitioned?.Invoke();
                }
            }

            return moved;
        }

        public bool TryUpdateMerge(string id, string expectedState, CodingTaskMerge next, string? expectedApprovalId = null) =>
            inner.TryUpdateMerge(id, expectedState, next, expectedApprovalId);
    }

    protected sealed class OpenGate : ICodingTaskGate
    {
        public string? ClosedReason() => null;
    }

    /// <summary>Open until armed; once armed the first check passes (the entry gate) and every later one reports a stop.</summary>
    protected sealed class ClosesOnSecondCheckGate : ICodingTaskGate
    {
        private int _checksSinceArmed = -1;

        public void Arm() => _checksSinceArmed = 0;

        public string? ClosedReason() => _checksSinceArmed < 0 || _checksSinceArmed++ == 0 ? null : "emergency_stop";
    }

    /// <summary>Everything the lifecycle needs, wired the way DependencyInjection wires it, over one temp directory.</summary>
    protected sealed class Harness : IDisposable
    {
        private readonly CapabilityEmergencyStop _stop = new();

        internal Harness(
            string? pinSha = null,
            bool createExecutable = true,
            bool wrapStore = false,
            bool openGate = false,
            string? sourceRootOverride = null,
            bool containerUnavailable = false,
            GitProcessRunner? gitRunner = null,
            ICodingTaskGate? gateOverride = null,
            string? eventLogDirectory = null,
            bool withFailureMemory = false,
            IFailureMemoryStore? failureMemoryOverride = null,
            Func<AuditLedger, Ryzhuk.Assistant.Core.Policy.IPermissionCheck>? permissions = null)
        {
            WorkRoot = Path.Combine(Path.GetTempPath(), "rz-ctl-" + Guid.NewGuid().ToString("N"));
            SourceRepo = Path.Combine(WorkRoot, "src");
            var dataRoot = Path.Combine(WorkRoot, "data");
            HomeDir = Path.Combine(WorkRoot, "home");
            StartupDir = Path.Combine(WorkRoot, "startup");
            ScheduledTasksDir = Path.Combine(WorkRoot, "scheduled-tasks");
            Directory.CreateDirectory(SourceRepo);
            Directory.CreateDirectory(Path.Combine(HomeDir, ".claude"));
            Directory.CreateDirectory(StartupDir);
            Directory.CreateDirectory(ScheduledTasksDir);
            ClaudeSettings = Path.Combine(HomeDir, ".claude", "settings.json");
            ClaudeJson = Path.Combine(HomeDir, ".claude.json");

            RunGit(SourceRepo, "init", "-b", "main");
            RunGit(SourceRepo, "config", "user.email", "test@example.com");
            RunGit(SourceRepo, "config", "user.name", "Test");
            Directory.CreateDirectory(Path.Combine(SourceRepo, "src"));
            File.WriteAllText(Path.Combine(SourceRepo, "README.md"), "# Test repository\n");
            File.WriteAllText(Path.Combine(SourceRepo, "src", "app.txt"), "app\n");
            RunGit(SourceRepo, "add", "-A");
            RunGit(SourceRepo, "commit", "-m", "initial");
            BaseSha = RunGit(SourceRepo, "rev-parse", "HEAD").Trim();

            var exeBytes = RandomNumberGenerator.GetBytes(256);
            ClaudePath = Path.Combine(WorkRoot, "bin", "claude.exe");
            if (createExecutable)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ClaudePath)!);
                File.WriteAllBytes(ClaudePath, exeBytes);
            }

            // Explicit work root (a sibling inside WorkRoot): never RYZHUK_ASSISTANT_CODING_WORK_DIR of the test process.
            DataPaths = new AssistantDataPaths(dataRoot, Path.Combine(dataRoot, "missions"), dataRoot + "-work");
            File.WriteAllText(DataPaths.OwnerTokenPath, "test-owner-token-not-a-secret");
            TaskPaths = new CodingTaskPaths(DataPaths);
            Audit = new AuditLedger(DataPaths);
            Events = new AssistantEventBus(eventLogDirectory is null ? null : new EventLogStore(eventLogDirectory, CodingTaskRedactor.Default));
            ApprovalStore = new ApprovalStore(DataPaths);
            Approvals = new ApprovalsService(ApprovalStore, Audit, Events);
            var sqliteStore = new SqliteCodingTaskStore(DataPaths);
            // Always wrapped: the wrapper is a pass-through until a test sets one of its hooks, and its Transitioned event is what
            // the waits below listen to (no polling). wrapStore is kept so existing call sites read the same.
            _ = wrapStore;
            HookingStore = new HookingStore(sqliteStore);
            HookingStore.Transitioned += SignalTransition;
            Store = HookingStore;
            Stop = _stop;
            Registry = new CodingTaskCancellationRegistry(_stop);
            Executor = new FakeCodingAgentProcessExecutor();
            Executor.Behavior = (call, _) =>
            {
                File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "agent change\n");
                return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
            };

            var allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
            {
                SchemaVersion = "1.1",
                Repositories =
                [
                    new CommandAllowlistRepository
                    {
                        RepositoryId = RepoId,
                        SourcePath = SourceRepo,
                        ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                        Commands = CheckEntries,
                    },
                ],
            });
            Sandbox = new FakeCheckSandbox();
            Broker = new SpyBroker(new CommandBroker(
                allowlist,
                CodingTaskRedactor.Default,
                Audit,
                DataPaths,
                containerUnavailable ? new DeniedSandbox("container runtime not installed") : Sandbox));
            var clones = new IsolatedCloneManager(allowlist, DataPaths, Audit, new LocalProcessSandbox(), Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
            var resolver = new SelfRepositoryResolver(
                new RepositorySelfInspectionOptions { ConfiguredSourceRoot = sourceRootOverride ?? SourceRepo }, allowlist);

            Options = new CodingTaskRuntimeOptions
            {
                Executable = new ClaudeCodeExecutableOptions(ClaudePath, pinSha ?? Convert.ToHexStringLower(SHA256.HashData(exeBytes))),
                IsPlatformSupported = () => PlatformSupported,
                GateWaitInterval = TimeSpan.FromMilliseconds(50),
                TripwireTargetsFactory = (paths, gitDir, clonePath) =>
                    new TripwireTargets(gitDir, ClaudeSettings, ClaudeJson, paths.OwnerTokenPath, [StartupDir], ScheduledTasksDir, clonePath),
            };
            Gate = gateOverride ?? (openGate
                ? new OpenGate()
                : new CodingTaskGate(_stop, () => new AssistantStatusDto { State = State, AutonomyMode = Mode }));
            Queue = new CodingTaskQueue(Options.MaxOpenTasks);
            FailureMemory = failureMemoryOverride ?? (withFailureMemory ? new FailureMemoryStore(DataPaths, CodingTaskRedactor.Default) : null);
            var notifier = new CodingTaskNotifier(Audit, Events, FailureMemory);
            var permissionCheck = permissions?.Invoke(Audit) ?? Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow;
            Service = gitRunner is null
                ? new CodingTaskService(Store, Approvals, ApprovalStore, TaskPaths, Registry, Queue, Gate, resolver, notifier, Options, permissionCheck, allowlist: allowlist, failureMemory: FailureMemory)
                : new CodingTaskService(
                    Store, Approvals, ApprovalStore, TaskPaths, Registry, Queue, Gate, resolver, notifier, Options, permissionCheck, null, allowlist,
                    new CodingTaskBranchCommitter(TaskPaths, gitRunner), FailureMemory);
            Runner = new CodingTaskRunner(
                Store, TaskPaths, DataPaths, ApprovalStore, Registry, Gate, resolver, clones, Executor, CodingTaskRedactor.Default, notifier, Options,
                new CodingTaskCheckRunner(Broker, allowlist, TaskPaths, CodingTaskRedactor.Default));
            Worker = new CodingTaskWorker(Runner, Service, Queue, _stop, Gate, notifier, Options, new GateWaitCountingTimeProvider(Options.GateWaitInterval, this));
        }

        public string WorkRoot { get; }

        /// <summary>The failure memory wired into the notifier and the service; null unless the test asked for one.</summary>
        public IFailureMemoryStore? FailureMemory { get; }

        /// <summary>The live <c>commands</c> list of the test repository: a test may edit it between submit and run.</summary>
        public List<CommandAllowlistEntry> CheckEntries { get; } = DefaultCheckEntries();

        public FakeCheckSandbox Sandbox { get; }

        public SpyBroker Broker { get; }

        public string SourceRepo { get; }

        public string HomeDir { get; }

        public string StartupDir { get; }

        public string ScheduledTasksDir { get; }

        public string ClaudeSettings { get; }

        public string ClaudeJson { get; }

        public string ClaudePath { get; }

        public string BaseSha { get; }

        public bool PlatformSupported { get; set; } = true;

        public AssistantState State { get; set; } = AssistantState.Online;

        public AutonomyMode Mode { get; set; } = AutonomyMode.Supervised;

        public AssistantDataPaths DataPaths { get; }

        public CodingTaskPaths TaskPaths { get; }

        public AuditLedger Audit { get; }

        public AssistantEventBus Events { get; }

        public ApprovalStore ApprovalStore { get; }

        public ApprovalsService Approvals { get; }

        public ICodingTaskStore Store { get; }

        public HookingStore? HookingStore { get; }

        public CapabilityEmergencyStop Stop { get; }

        public CodingTaskCancellationRegistry Registry { get; }

        public FakeCodingAgentProcessExecutor Executor { get; }

        public CodingTaskRuntimeOptions Options { get; }

        public ICodingTaskGate Gate { get; }

        public CodingTaskQueue Queue { get; }

        public CodingTaskService Service { get; }

        public CodingTaskRunner Runner { get; }

        public CodingTaskWorker Worker { get; }

        private int _gateWaitsStarted;

        /// <summary>How many pause-gate waits the worker has started: each one means it re-read the gate and found the assistant still paused and the task still queued.</summary>
        public int GateWaitsStarted => Volatile.Read(ref _gateWaitsStarted);

        private void OnGateWaitStarted()
        {
            Interlocked.Increment(ref _gateWaitsStarted);
            SignalTransition();
        }

        /// <summary>
        /// Waits until the worker has re-evaluated the pause gate at least <paramref name="rounds"/> more times, counted from the call (the first
        /// one may already have read the gate before the caller changed it, so two rounds prove one full read of the new state). The positive
        /// evidence a "nothing happens while paused" assertion needs. Fails at once, with the status, if the held task settles meanwhile.
        /// </summary>
        public Task WaitForGateReevaluationsAsync(string heldTaskId, int rounds = 2)
        {
            var target = GateWaitsStarted + rounds;
            return WaitForAsync(
                () => GateWaitsStarted >= target,
                $"waiting for {rounds} pause-gate re-evaluations of the worker while {heldTaskId} is held (counter at call {target - rounds})",
                () => IsSettled(Get(heldTaskId).Status) ? $"task {heldTaskId} settled as {Get(heldTaskId).Status} ({Get(heldTaskId).ErrorCode}) instead of staying held; gate waits {GateWaitsStarted}/{target}." : null);
        }

        /// <summary>
        /// Queues a task that runs to the end and waits for it. The worker handles tasks one at a time in queue order, so once the probe is done
        /// every task queued before it has been handled (launched, skipped or cancelled): the evidence a "never started" assertion needs.
        /// </summary>
        public async Task RunProbeAsync()
        {
            var probe = await QueueAsync("probe task", workerStarted: true);
            await WaitForStatusAsync((probe, CodingTaskStatus.Quarantined));
        }

        /// <summary>Real time, only observed: counts the timers the worker arms for its pause-gate wait (due time = the gate wait interval, no period).</summary>
        private sealed class GateWaitCountingTimeProvider(TimeSpan gateWaitInterval, Harness owner) : TimeProvider
        {
            public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                if (dueTime == gateWaitInterval && period == Timeout.InfiniteTimeSpan)
                {
                    owner.OnGateWaitStarted();
                }

                return base.CreateTimer(callback, state, dueTime, period);
            }
        }

        public void Dispose() => TestDirectories.DeleteRecursive(WorkRoot);

        public CodingTaskRecord Get(string id) => Store.Get(id)!;

        public (CodingTaskRecord Task, string ApprovalId) Submit(
            string prompt = DefaultPrompt,
            bool allowBuildTest = false,
            string[]? allowedPaths = null,
            string[]? forbiddenPaths = null,
            string[]? requiredChecks = null,
            string? workOrderId = null)
        {
            var result = Service.Submit(prompt, allowBuildTest, "owner", allowedPaths, forbiddenPaths, requiredChecks, workOrderId);
            Assert.Null(result.ErrorCode);
            return (result.Task!, result.Approval!.Id);
        }

        /// <summary>Submit with a path scope, approve and run: the task as the runner left it.</summary>
        public async Task<CodingTaskRecord> RunScopedAsync(string[]? allowedPaths, string[]? forbiddenPaths)
        {
            var (task, approvalId) = Submit(allowedPaths: allowedPaths, forbiddenPaths: forbiddenPaths);
            Assert.Equal(ApprovalActionOutcome.Approved, (await ApproveAsync(approvalId)).Outcome);
            await Worker.ProcessAsync(task.Id, CancellationToken.None);
            return Get(task.Id);
        }

        public void TamperPathsInDatabase(string id, string allowedPathsJson)
        {
            SqliteConnection.ClearAllPools();
            using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = DataPaths.DatabasePath }.ToString());
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE coding_tasks SET allowed_paths_json = $json WHERE id = $id;";
            command.Parameters.AddWithValue("$json", allowedPathsJson);
            command.Parameters.AddWithValue("$id", id);
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        public Task<ApprovalActionResult> ApproveAsync(string approvalId) =>
            Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        /// <summary>
        /// Submit and approve: the task is Queued and nobody has picked it up yet. With a started worker
        /// (<paramref name="workerStarted"/>) it may already have been picked up by the time this returns, so only
        /// "approved and not failed" can be asserted.
        /// </summary>
        public async Task<string> QueueAsync(string prompt = DefaultPrompt, bool allowBuildTest = false, bool workerStarted = false)
        {
            var (task, approvalId) = Submit(prompt, allowBuildTest);
            var approved = await ApproveAsync(approvalId);
            Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
            var status = Get(task.Id).Status;
            if (workerStarted)
            {
                Assert.DoesNotContain(status, new[] { CodingTaskStatus.PendingApproval, CodingTaskStatus.Failed, CodingTaskStatus.Denied, CodingTaskStatus.Expired });
            }
            else
            {
                Assert.Equal(CodingTaskStatus.Queued, status);
            }

            return task.Id;
        }

        public async Task<CodingTaskRecord> RunAsync(string prompt = DefaultPrompt, bool allowBuildTest = false)
        {
            var id = await QueueAsync(prompt, allowBuildTest);
            await Worker.ProcessAsync(id, CancellationToken.None);
            return Get(id);
        }

        public async Task<CodingTaskRecord> RunToQuarantinedAsync(string prompt = DefaultPrompt)
        {
            var task = await RunAsync(prompt);
            Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
            return task;
        }

        public void ExpireApproval(string approvalId)
        {
            var record = ApprovalStore.Get(approvalId)!;
            ApprovalStore.Update(record with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O") });
        }

        public void CloseGate(string scenario)
        {
            switch (scenario)
            {
                case "capability_stop":
                    Stop.Engage();
                    break;
                case "autonomy_emergency_stop":
                    Mode = AutonomyMode.EmergencyStop;
                    break;
                case "paused":
                    State = AssistantState.Paused;
                    break;
                case "safe_mode":
                    Mode = AutonomyMode.SafeMode;
                    break;
                case "locked":
                    Mode = AutonomyMode.Locked;
                    break;
                case "offline":
                    State = AssistantState.Offline;
                    break;
                case "error":
                    State = AssistantState.Error;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario));
            }
        }

        public void CommitSource(string file, string content, string message)
        {
            File.WriteAllText(Path.Combine(SourceRepo, file), content);
            RunGit(SourceRepo, "add", file);
            RunGit(SourceRepo, "commit", "-m", message);
        }

        public void Tamper(string what)
        {
            switch (what)
            {
                case "settings":
                    File.WriteAllText(ClaudeSettings, """{"hooks":{"PreToolUse":[]}}""");
                    break;
                case "owner_token":
                    File.WriteAllText(DataPaths.OwnerTokenPath, "replaced-token");
                    break;
                case "startup":
                    File.WriteAllText(Path.Combine(StartupDir, "evil.bat"), "@echo off");
                    break;
                case "claude_json_security":
                    File.WriteAllText(ClaudeJson, """{"mcpServers":{"x":{"command":"evil"}}}""");
                    break;
                case "scheduled_tasks":
                    File.WriteAllText(Path.Combine(ScheduledTasksDir, "evil-task"), "<Task/>");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(what));
            }
        }

        public void TamperPromptInDatabase(string id)
        {
            SqliteConnection.ClearAllPools();
            using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = DataPaths.DatabasePath }.ToString());
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE coding_tasks SET prompt = 'tampered prompt' WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        public SourceSnapshot SnapshotSource()
        {
            var gitDir = Path.Combine(SourceRepo, ".git");
            var reflog = Path.Combine(gitDir, "logs", "HEAD");
            var files = Directory.EnumerateFiles(SourceRepo, "*", SearchOption.AllDirectories)
                .Where(f => !f.StartsWith(gitDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(f => Path.GetRelativePath(SourceRepo, f) + ":" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f))));
            return new SourceSnapshot(
                RunGit(SourceRepo, "rev-parse", "HEAD").Trim(),
                RunGit(SourceRepo, "rev-parse", "HEAD^{tree}").Trim(),
                Convert.ToBase64String(File.ReadAllBytes(Path.Combine(gitDir, "index"))),
                RunGit(SourceRepo, "for-each-ref"),
                File.Exists(reflog) ? File.ReadAllLines(reflog).Length : 0,
                string.Join('\n', files));
        }

        /// <summary>
        /// Starts the worker. Its startup reconcile runs inside <c>StartAsync</c> (see <see cref="CodingTaskWorker.StartAsync"/>), so a
        /// task submitted and approved right after this returns can never be failed as <c>host_restarted</c>.
        /// </summary>
        public Task StartWorkerAsync() => Worker.StartAsync(CancellationToken.None);

        // ------------------------------------------------------------ event-based waits

        private readonly object _signalLock = new();
        private TaskCompletionSource _transitioned = NewSignal();

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        private void SignalTransition()
        {
            lock (_signalLock)
            {
                _transitioned.TrySetResult();
            }
        }

        /// <summary>A status the runner will not leave on its own: anything past the pipeline's working phases.</summary>
        private static bool IsSettled(CodingTaskStatus status) =>
            status is not (CodingTaskStatus.PendingApproval or CodingTaskStatus.Queued or CodingTaskStatus.Preparing
                or CodingTaskStatus.Running or CodingTaskStatus.Collecting);

        /// <summary>
        /// Waits (woken by every store transition, no polling) until <paramref name="condition"/> holds. Fails after
        /// <see cref="FakeCodingAgentProcessExecutor.WaitTimeout"/> with <paramref name="what"/> and the state of every task, so a
        /// stuck run shows where it stopped instead of hanging for minutes. When <paramref name="failFast"/> returns a message the wait
        /// ends at once with it (for example: the task settled in a status that can never lead to the awaited one).
        /// </summary>
        public async Task WaitForAsync(Func<bool> condition, string what, Func<string?>? failFast = null)
        {
            using var timeout = new CancellationTokenSource(FakeCodingAgentProcessExecutor.WaitTimeout);
            while (true)
            {
                Task changed;
                lock (_signalLock)
                {
                    // Taken before the check: a transition landing between the check and the await completes this very signal.
                    changed = _transitioned.Task;
                }

                if (condition())
                {
                    return;
                }

                if (failFast?.Invoke() is { } early)
                {
                    throw new Xunit.Sdk.XunitException($"{what}: {early} {Describe()}");
                }

                try
                {
                    // The signal is the fast path; the short fallback only guards a state change that bypasses the store.
                    await changed.WaitAsync(TimeSpan.FromMilliseconds(500), timeout.Token);
                }
                catch (TimeoutException)
                {
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException($"{what}: not reached within {FakeCodingAgentProcessExecutor.WaitTimeout.TotalSeconds:0}s. {Describe()}");
                }

                lock (_signalLock)
                {
                    if (changed.IsCompleted)
                    {
                        _transitioned = NewSignal();
                    }
                }
            }
        }

        /// <summary>Waits until every given task has its status; fails at once if one of them settles in a different one.</summary>
        public Task WaitForStatusAsync(params (string Id, CodingTaskStatus Status)[] expected) =>
            WaitForAsync(
                () => expected.All(e => Get(e.Id).Status == e.Status),
                "waiting for " + string.Join(", ", expected.Select(e => $"{e.Id} -> {e.Status}")),
                () => expected.FirstOrDefault(e => IsSettled(Get(e.Id).Status) && Get(e.Id).Status != e.Status) is { Id: not null } wrong
                    ? $"task {wrong.Id} settled as {Get(wrong.Id).Status} ({Get(wrong.Id).ErrorCode}) instead of {wrong.Status}."
                    : null);

        /// <summary>
        /// Waits until the (fake) agent process was launched. A task that settles without ever reaching the executor fails the wait at
        /// once with its status and error code (a clone or pin failure), instead of the wait running into its timeout.
        /// </summary>
        public async Task WaitForAgentLaunchAsync(string taskId)
        {
            var launched = Executor.WaitUntilCalledAsync();
            await WaitForAsync(
                () => launched.IsCompleted,
                "waiting for the agent launch of " + taskId,
                () => IsSettled(Get(taskId).Status) ? $"task {taskId} settled as {Get(taskId).Status} ({Get(taskId).ErrorCode}) before the agent was launched." : null);
            await launched;
        }

        private string Describe()
        {
            try
            {
                return "Tasks: " + string.Join("; ", Store.List(20).Select(t => $"{t.Id}={t.Status}/{t.ErrorCode ?? "-"}")) + $"; executor calls: {Executor.Calls.Count}.";
            }
            catch (Exception ex)
            {
                return "Tasks: unreadable (" + ex.GetType().Name + ").";
            }
        }
    }

    // ---------------------------------------------------------------- fakes

    /// <summary>A container sandbox that records every request and answers from <see cref="Behavior"/>; it never starts a process.</summary>
    protected sealed class FakeCheckSandbox : IExecutionSandbox
    {
        private readonly object _gate = new();
        private readonly List<SandboxExecutionRequest> _calls = [];
        private readonly List<string> _released = [];
        private readonly TaskCompletionSource _called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _cancellationObserved;

        public Func<SandboxExecutionRequest, CancellationToken, Task<SandboxExecutionResult>> Behavior { get; set; } =
            (_, _) => Task.FromResult(Finished(0, ""));

        public IReadOnlyList<SandboxExecutionRequest> Calls
        {
            get
            {
                lock (_gate)
                {
                    return [.. _calls];
                }
            }
        }

        public IReadOnlyList<string> Released
        {
            get
            {
                lock (_gate)
                {
                    return [.. _released];
                }
            }
        }

        /// <summary>True once a run saw its token cancelled: the real sandbox kills the container's process tree then.</summary>
        public bool CancellationObserved => _cancellationObserved;

        public Task WaitUntilCalledAsync() => _called.Task.WaitAsync(FakeCodingAgentProcessExecutor.WaitTimeout);

        public static SandboxExecutionResult Finished(int exitCode, string stdout, string stderr = "") =>
            new(Started: true, exitCode, stdout, stderr, TimeSpan.FromMilliseconds(5), Error: null, DockerArgs: ["run", "--rm", "--network", "none"]);

        /// <summary>Started, then killed (timeout or cancellation): no exit code.</summary>
        public static SandboxExecutionResult Killed() =>
            new(Started: true, ExitCode: null, "", "", TimeSpan.FromMilliseconds(5), Error: "terminated", DockerArgs: ["run", "--rm", "--network", "none"]);

        public async Task<SandboxExecutionResult> BlockUntilCancelledAsync(CancellationToken ct)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _cancellationObserved = true;
            }

            return Killed();
        }

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            lock (_gate)
            {
                _calls.Add(request);
            }

            _called.TrySetResult();
            return Behavior(request, ct);
        }

        public Task ReleaseAsync(string workingDirectory, CancellationToken ct)
        {
            lock (_gate)
            {
                _released.Add(workingDirectory);
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Records what the check runner asked the broker and what it got back; <see cref="Override"/> replaces the answer.</summary>
    protected sealed class SpyBroker(ICommandBroker inner) : ICommandBroker
    {
        private readonly object _gate = new();
        private readonly List<CommandExecutionRequest> _requests = [];
        private readonly List<CommandExecutionResult> _results = [];

        public Func<CommandExecutionRequest, CommandExecutionResult?>? Override { get; set; }

        public IReadOnlyList<CommandExecutionRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        public IReadOnlyList<CommandExecutionResult> Results
        {
            get
            {
                lock (_gate)
                {
                    return [.. _results];
                }
            }
        }

        public async Task<CommandExecutionResult> ExecuteAsync(CommandExecutionRequest request, CancellationToken ct)
        {
            lock (_gate)
            {
                _requests.Add(request);
            }

            var result = Override?.Invoke(request) ?? await inner.ExecuteAsync(request, ct).ConfigureAwait(false);
            lock (_gate)
            {
                _results.Add(result);
            }

            return result;
        }

        public bool TryResolveRepository(string realWorkingFolderPath, out string repositoryId) =>
            inner.TryResolveRepository(realWorkingFolderPath, out repositoryId);

        public Task ReleaseAsync(string worktreePath, CancellationToken ct) => inner.ReleaseAsync(worktreePath, ct);
    }
}
