using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-012 (AS-9c): the whole development slice over the real HTTP API, service, worker, runner, clone manager, check runner,
/// Command Broker, store, approvals and branch committer, on a temp data directory and a temp source git repository:
/// WorkOrder link -> approval -> isolated clone -> (test-only mock) agent -> required check -> evidence -> awaiting_approval ->
/// promotion approval -> commit on <c>rz/&lt;task&gt;</c>. Only three things are fake: the agent process (a deterministic edit of the
/// clone), the container runtime that would run the check (no Docker), and the open gate. Nothing under the real
/// <c>%LOCALAPPDATA%\RyzhukAssistant</c> is touched: the data, work and missions roots are asserted to be under the temp root.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskVerticalSliceTests : IDisposable
{
    private const string Route = "/v1/assistant/coding-tasks";
    private const string ApprovalsRoute = "/v1/assistant/approvals";
    private const string RepoId = "ryzhuk-assistant";
    private const string WorkOrder = "wo-2026.10-slice";
    private const string Prompt = "Document the module in docs/a.md";
    private const string AgentDoc = "# A\n\nWritten by the mock agent.\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-vslice-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    // ------------------------------------------------------------------ the slice

    [Fact]
    public async Task Slice_WorkOrder_To_Evidence_To_AwaitingApproval_To_CommitOnRzBranch()
    {
        await using var host = await StartAsync(DocsOnlyAgent);
        host.AssertEverythingIsUnderTheTempRoot(_root);
        var before = host.SnapshotSource();

        // 1. Submit with the WorkOrder link, the path scope and the required check; approve the run, hash-bound.
        var (id, runApprovalId) = await host.SubmitAsync(new
        {
            prompt = Prompt,
            work_order_id = WorkOrder,
            allowed_paths = new[] { "docs/**" },
            required_checks = new[] { "unit" },
        });
        var submitted = host.Store.Get(id)!;
        Assert.Equal(WorkOrder, submitted.WorkOrderId);
        Assert.Equal(["unit"], submitted.RequiredChecks);
        Assert.Equal(CodingTaskHashing.RunHash(Prompt, RepoId, host.BaseSha, CodingAgentProvider.ClaudeCode, submitted.Limits, ["docs/**"], null, ["unit"], WorkOrder), submitted.ResourceHash);
        await host.ApproveAsync(runApprovalId, submitted.ResourceHash);

        // 2. The worker runs the mock agent in the isolated clone, then the required check through the real broker.
        await host.WaitForStatusAsync(id, "quarantined");
        var call = Assert.Single(host.Executor.Calls);
        Assert.Equal(host.ClaudePath, call.Executable);
        Assert.StartsWith(host.WorkRoot, call.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
        var check = Assert.Single(host.Sandbox.Calls);
        Assert.Equal("dotnet", check.Program);
        Assert.Equal(["test", "--no-build"], check.Arguments);
        Assert.False(check.AllowNetwork);

        // 3. The owner view: awaiting_approval, the linked WorkOrder, the passed check, evidence that matches the served patch.
        var detail = await host.GetTaskAsync(id);
        Assert.Equal("quarantined", detail.GetProperty("status").GetString());
        Assert.Equal("awaiting_approval", detail.GetProperty("contract_status").GetString());
        Assert.Equal(WorkOrder, detail.GetProperty("work_order_id").GetString());
        Assert.False(detail.GetProperty("promotion_blocked").GetBoolean());
        var checkResult = Assert.Single(detail.GetProperty("checks").EnumerateArray());
        Assert.Equal("unit", checkResult.GetProperty("check_id").GetString());
        Assert.Equal("passed", checkResult.GetProperty("status").GetString());

        var patch = await host.GetPatchAsync(id);
        var patchSha = Convert.ToHexStringLower(SHA256.HashData(patch));
        Assert.Equal(patchSha, detail.GetProperty("patch_sha256").GetString());
        var result = JsonSerializer.Deserialize<DevelopmentResult>(detail.GetProperty("result").GetRawText(), RyzhukJson.Options)!;
        Assert.Empty(result.Validate());
        Assert.Equal(WorkOrder, result.WorkOrderId);
        Assert.Equal(DevelopmentResultStatus.AwaitingApproval, result.Status);
        Assert.Equal(["docs/a.md"], result.FilesTouched);
        Assert.Equal(patchSha, Assert.Single(result.Evidence, e => e.Kind == EvidenceKinds.Diff).Sha256);
        Assert.Single(result.Evidence, e => e.Kind == EvidenceKinds.Test && e.Id.EndsWith("-unit", StringComparison.Ordinal));
        Assert.Contains("+Written by the mock agent.", Encoding.UTF8.GetString(patch), StringComparison.Ordinal);

        // Still nothing in the owner's repository: the branch only appears with the promotion approval.
        Assert.Equal(before, host.SnapshotSource());

        // 4. Request the promotion and approve it through the real endpoint with the independently computed hash.
        var quarantined = host.Store.Get(id)!;
        var promotionApprovalId = await host.RequestPromotionAsync(id);
        var expectedHash = CodingTaskHashing.PromotionHash(patch, quarantined.WriteTreeId!, host.BaseSha);
        Assert.Equal(expectedHash, host.ApprovalStore.Get(promotionApprovalId)!.ResourceHash);
        await host.ApproveAsync(promotionApprovalId, expectedHash);

        var adopted = await host.GetTaskAsync(id);
        Assert.Equal("adopted", adopted.GetProperty("status").GetString());
        Assert.Equal("completed", adopted.GetProperty("contract_status").GetString());
        var branch = "rz/" + id;
        Assert.Equal(branch, adopted.GetProperty("commit_branch").GetString());
        var commitSha = adopted.GetProperty("commit_sha").GetString()!;

        // One commit on top of the approved base, carrying exactly what the agent wrote.
        Assert.Equal(commitSha, Git(host.SourceRepo, "rev-parse", "refs/heads/" + branch).Trim());
        Assert.Equal(host.BaseSha, Git(host.SourceRepo, "rev-parse", commitSha + "^").Trim());
        Assert.Equal("1", Git(host.SourceRepo, "rev-list", "--count", host.BaseSha + ".." + commitSha).Trim());
        Assert.Equal(quarantined.WriteTreeId, Git(host.SourceRepo, "rev-parse", commitSha + "^{tree}").Trim());
        Assert.Equal(AgentDoc, Git(host.SourceRepo, "show", commitSha + ":docs/a.md").ReplaceLineEndings("\n"));
        Assert.Equal("docs/a.md", Git(host.SourceRepo, "diff", "--name-only", host.BaseSha, commitSha).Trim());

        // The owner's HEAD, index, work tree and every other ref are exactly as before; only the new branch exists.
        var after = host.SnapshotSource();
        var branchRef = "refs/heads/" + branch;
        var refLines = after.Refs.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(refLines, line => line.EndsWith(branchRef, StringComparison.Ordinal));
        Assert.Equal(
            before.Refs.ReplaceLineEndings("\n"),
            string.Concat(refLines.Where(line => !line.EndsWith(branchRef, StringComparison.Ordinal)).Select(line => line + "\n")));
        Assert.Equal(before with { Refs = after.Refs }, after);
        Assert.Equal("", Git(host.SourceRepo, "status", "--porcelain").Trim());
        Assert.Equal("main", Git(host.SourceRepo, "symbolic-ref", "--short", "HEAD").Trim());
    }

    [Fact]
    public async Task Slice_AgentEditsOutsideTheAllowedPaths_IsBlocked_NoBranchIsCreated()
    {
        await using var host = await StartAsync((call, ct) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "src", "x.cs"), "// outside the approved scope\n");
            return DocsOnlyAgent(call, ct);
        });
        var before = host.SnapshotSource();
        var (id, runApprovalId) = await host.SubmitAsync(new
        {
            prompt = Prompt,
            work_order_id = WorkOrder,
            allowed_paths = new[] { "docs/**" },
            required_checks = new[] { "unit" },
        });
        await host.ApproveAsync(runApprovalId, host.Store.Get(id)!.ResourceHash);

        await host.WaitForStatusAsync(id, "quarantined");

        var detail = await host.GetTaskAsync(id);
        Assert.True(detail.GetProperty("promotion_blocked").GetBoolean());
        Assert.Equal("patch_paths_violation", detail.GetProperty("error_code").GetString());
        Assert.Contains("path_not_allowed:src/x.cs", detail.GetProperty("tripwire_findings").GetString(), StringComparison.Ordinal);

        using var request = host.Request(HttpMethod.Post, $"{Route}/{id}/promote");
        using var response = await host.SendAsync(request);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("promotion_blocked", error.RootElement.GetProperty("code").GetString());

        // No promotion approval exists, the task stays quarantined and the owner's repository has no new ref at all.
        var stored = host.Store.Get(id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, stored.Status);
        Assert.Null(stored.PromotionApprovalId);
        Assert.Null(stored.CommitBranch);
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal("", Git(host.SourceRepo, "branch", "--list", "rz/*").Trim());
        Assert.Equal(before, host.SnapshotSource());
    }

    // ------------------------------------------------------------------ the mock agent

    /// <summary>The test-only agent: rewrites <c>docs/a.md</c> in the clone and reports a successful run.</summary>
    private static Task<SafeProcessResult> DocsOnlyAgent(FakeExecutorCall call, CancellationToken ct)
    {
        File.WriteAllText(Path.Combine(call.WorkingDirectory, "docs", "a.md"), AgentDoc);
        return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
    }

    // ------------------------------------------------------------------ harness

    private async Task<SliceHost> StartAsync(Func<FakeExecutorCall, CancellationToken, Task<SafeProcessResult>> agent)
    {
        var sourceRepo = Path.Combine(_root, "src");
        var dataRoot = Path.Combine(_root, "data");
        var workRoot = Path.Combine(_root, "data-work");
        var home = Path.Combine(_root, "home");
        var startup = Path.Combine(_root, "startup");
        var scheduledTasks = Path.Combine(_root, "scheduled-tasks");
        Directory.CreateDirectory(Path.Combine(home, ".claude"));
        Directory.CreateDirectory(startup);
        Directory.CreateDirectory(scheduledTasks);

        Directory.CreateDirectory(Path.Combine(sourceRepo, "docs"));
        Directory.CreateDirectory(Path.Combine(sourceRepo, "src"));
        Git(sourceRepo, "init", "-b", "main");
        Git(sourceRepo, "config", "user.email", "test@example.com");
        Git(sourceRepo, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(sourceRepo, "README.md"), "# Test repository\n");
        File.WriteAllText(Path.Combine(sourceRepo, "docs", "a.md"), "# A\n");
        File.WriteAllText(Path.Combine(sourceRepo, "src", "x.cs"), "class X { }\n");
        Git(sourceRepo, "add", "-A");
        Git(sourceRepo, "commit", "-m", "initial");
        var baseSha = Git(sourceRepo, "rev-parse", "HEAD").Trim();

        // A stand-in for the pinned Claude Code binary: never executed (the executor is fake), only hashed.
        var exeBytes = RandomNumberGenerator.GetBytes(256);
        var claudePath = Path.Combine(_root, "bin", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(claudePath)!);
        File.WriteAllBytes(claudePath, exeBytes);

        var allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories =
            [
                new CommandAllowlistRepository
                {
                    RepositoryId = RepoId,
                    SourcePath = sourceRepo,
                    ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                    Commands =
                    [
                        new() { Id = "unit", Program = "dotnet", Args = ["test", "--no-build"], Sandbox = "container", TimeoutSeconds = 300 },
                    ],
                },
            ],
        });
        var sandbox = new RecordingCheckSandbox();
        var executor = new FakeCodingAgentProcessExecutor { Behavior = agent };

        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new CodingTaskRuntimeOptions
                {
                    Executable = new ClaudeCodeExecutableOptions(claudePath, Convert.ToHexStringLower(SHA256.HashData(exeBytes))),
                    IsPlatformSupported = () => true,
                    GateWaitInterval = TimeSpan.FromMilliseconds(50),
                    TripwireTargetsFactory = (paths, gitDir, clonePath) =>
                        new TripwireTargets(
                            gitDir, Path.Combine(home, ".claude", "settings.json"), Path.Combine(home, ".claude.json"), paths.OwnerTokenPath, [startup], scheduledTasks, clonePath),
                });
                services.AddSingleton<ICodingTaskGate>(new OpenGate());
                services.AddSingleton<ICodingAgentProcessExecutor>(executor);

                // The real broker and check runner over a container runtime that never starts a process (no Docker).
                services.AddSingleton(allowlist);
                services.AddSingleton<IExecutionSandbox>(sandbox);
                services.AddSingleton(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = sourceRepo });

                // The clone itself is a real local git clone (as in the lifecycle tests), not a container run.
                services.AddSingleton(sp => new IsolatedCloneManager(
                    allowlist, sp.GetRequiredService<AssistantDataPaths>(), sp.GetRequiredService<AuditLedger>(), new LocalProcessSandbox(), Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow));
            },
            codingWorkRootOverride: workRoot);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new SliceHost(app, new Uri(address), token, executor, sandbox, sourceRepo, baseSha, claudePath);
    }

    private static string Git(string cwd, params string[] args)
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

    /// <summary>Everything about the source repository the pipeline must leave untouched until the promotion creates its branch.</summary>
    private sealed record SourceSnapshot(string Head, string Tree, string IndexBase64, string Refs, int ReflogLines, string WorkTree);

    private sealed class OpenGate : ICodingTaskGate
    {
        public string? ClosedReason() => null;
    }

    /// <summary>A container runtime that records every request and reports a passing check; it never starts a process.</summary>
    private sealed class RecordingCheckSandbox : IExecutionSandbox
    {
        private readonly object _gate = new();
        private readonly List<SandboxExecutionRequest> _calls = [];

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

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            lock (_gate)
            {
                _calls.Add(request);
            }

            return Task.FromResult(new SandboxExecutionResult(
                Started: true, ExitCode: 0, Stdout: "Passed! 3 tests", Stderr: "", Duration: TimeSpan.FromMilliseconds(5), Error: null,
                DockerArgs: ["run", "--rm", "--network", "none"]));
        }
    }

    private sealed class SliceHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public SliceHost(
            WebApplication app, Uri baseAddress, string token, FakeCodingAgentProcessExecutor executor, RecordingCheckSandbox sandbox,
            string sourceRepo, string baseSha, string claudePath)
        {
            _app = app;
            _token = token;
            Executor = executor;
            Sandbox = sandbox;
            SourceRepo = sourceRepo;
            BaseSha = baseSha;
            ClaudePath = claudePath;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Client { get; }

        public FakeCodingAgentProcessExecutor Executor { get; }

        public RecordingCheckSandbox Sandbox { get; }

        public string SourceRepo { get; }

        public string BaseSha { get; }

        public string ClaudePath { get; }

        public ICodingTaskStore Store => _app.Services.GetRequiredService<ICodingTaskStore>();

        public ApprovalStore ApprovalStore => _app.Services.GetRequiredService<ApprovalStore>();

        public ApprovalsService Approvals => _app.Services.GetRequiredService<ApprovalsService>();

        public string WorkRoot => _app.Services.GetRequiredService<AssistantDataPaths>().CodingWorkDirectory;

        /// <summary>The data, missions and coding work roots are all inside the temp root, never in the real assistant data directory.</summary>
        public void AssertEverythingIsUnderTheTempRoot(string tempRoot)
        {
            var paths = _app.Services.GetRequiredService<AssistantDataPaths>();
            var root = Path.GetFullPath(tempRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var path in new[] { paths.RootDirectory, paths.MissionsDirectory, paths.CodingWorkDirectory, paths.DatabasePath, paths.OwnerTokenPath })
            {
                Assert.StartsWith(root, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                var real = Path.GetFullPath(Path.Combine(localAppData, "RyzhukAssistant"));
                Assert.DoesNotContain(real, new[] { paths.RootDirectory, paths.MissionsDirectory, paths.CodingWorkDirectory }.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
                Assert.False(Path.GetFullPath(paths.RootDirectory).StartsWith(real, StringComparison.OrdinalIgnoreCase));
            }
        }

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            return await Client.SendAsync(request, cts.Token);
        }

        public async Task<(string Id, string ApprovalId)> SubmitAsync(object body)
        {
            using var request = Request(HttpMethod.Post, Route, body);
            using var response = await SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Accepted, $"submit answered {(int)response.StatusCode}: {text}");
            using var document = JsonDocument.Parse(text);
            var task = document.RootElement.GetProperty("task");
            Assert.Equal("pending_approval", task.GetProperty("status").GetString());
            return (task.GetProperty("id").GetString()!, document.RootElement.GetProperty("approval_id").GetString()!);
        }

        public async Task<string> RequestPromotionAsync(string id)
        {
            using var request = Request(HttpMethod.Post, $"{Route}/{id}/promote");
            using var response = await SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Accepted, $"promote answered {(int)response.StatusCode}: {text}");
            using var document = JsonDocument.Parse(text);
            Assert.Equal("promotion_pending", document.RootElement.GetProperty("task").GetProperty("status").GetString());
            return document.RootElement.GetProperty("approval_id").GetString()!;
        }

        /// <summary>The real approve endpoint, bound to <paramref name="currentHash"/> (a stale hash would be refused as a mismatch).</summary>
        public async Task ApproveAsync(string approvalId, string currentHash)
        {
            using var request = Request(HttpMethod.Post, $"{ApprovalsRoute}/{approvalId}/approve", new { current_hash = currentHash });
            using var response = await SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"approve answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        public async Task<JsonElement> GetTaskAsync(string id)
        {
            using var request = Request(HttpMethod.Get, $"{Route}/{id}");
            using var response = await SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.GetProperty("task").Clone();
        }

        public async Task<byte[]> GetPatchAsync(string id)
        {
            using var request = Request(HttpMethod.Get, $"{Route}/{id}/patch");
            using var response = await SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsByteArrayAsync();
        }

        /// <summary>Polls the owner view until the task has <paramref name="status"/>; a task that ends elsewhere fails the test at once.</summary>
        public async Task WaitForStatusAsync(string id, string status)
        {
            var deadline = DateTime.UtcNow + FakeCodingAgentProcessExecutor.WaitTimeout;
            while (true)
            {
                var task = await GetTaskAsync(id);
                var current = task.GetProperty("status").GetString();
                if (current == status)
                {
                    return;
                }

                var terminal = current is "failed" or "timed_out" or "denied" or "expired" or "cancelled" or "discarded" or "adopted";
                Assert.False(terminal, $"Task ended as {current} ({(task.TryGetProperty("error_code", out var code) ? code.GetString() : "no error code")}) instead of {status}.");
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException($"Task did not reach {status}; last status {current}.");
                }

                await Task.Delay(50);
            }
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
                Git(SourceRepo, "rev-parse", "HEAD").Trim(),
                Git(SourceRepo, "rev-parse", "HEAD^{tree}").Trim(),
                Convert.ToBase64String(File.ReadAllBytes(Path.Combine(gitDir, "index"))),
                Git(SourceRepo, "for-each-ref"),
                File.Exists(reflog) ? File.ReadAllLines(reflog).Length : 0,
                string.Join('\n', files));
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
