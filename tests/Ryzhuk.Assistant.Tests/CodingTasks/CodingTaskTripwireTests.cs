using System.Security.AccessControl;
using System.Security.Principal;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 9, spec §8 #17 (detection layer): the host snapshots sensitive host state before a coding-agent
/// run and compares after it. Every target here lives in a per-test temp directory; nothing touches real user files,
/// the real data directory or the real Claude configuration.
/// </summary>
public sealed class CodingTaskTripwireTests : IDisposable
{
    private const string OwnApprovalId = "ap-own";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-tripwire-" + Guid.NewGuid().ToString("n"));
    private readonly string _gitDir;
    private readonly string _claudeSettings;
    private readonly string _claudeJson;
    private readonly string _startupDir;
    private readonly string _tasksDir;
    private readonly AssistantDataPaths _paths;
    private readonly ApprovalStore _approvals;
    private readonly List<string> _aclRestores = [];

    public CodingTaskTripwireTests()
    {
        _gitDir = Path.Combine(_root, "source", ".git");
        _claudeSettings = Path.Combine(_root, "home", ".claude", "settings.json");
        _claudeJson = Path.Combine(_root, "home", ".claude.json");
        _startupDir = Path.Combine(_root, "startup");
        _tasksDir = Path.Combine(_root, "tasks");

        Directory.CreateDirectory(Path.Combine(_gitDir, "refs", "heads"));
        Directory.CreateDirectory(Path.Combine(_gitDir, "hooks"));
        Directory.CreateDirectory(Path.GetDirectoryName(_claudeSettings)!);
        Directory.CreateDirectory(_startupDir);
        Directory.CreateDirectory(_tasksDir);
        File.WriteAllText(Path.Combine(_gitDir, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(_gitDir, "packed-refs"), "# pack-refs\n");
        File.WriteAllText(Path.Combine(_gitDir, "index"), "index-bytes");
        File.WriteAllText(Path.Combine(_gitDir, "config"), "[core]\n\tbare = false\n");
        File.WriteAllText(Path.Combine(_gitDir, "refs", "heads", "main"), "0123456789abcdef0123456789abcdef01234567\n");
        File.WriteAllText(Path.Combine(_gitDir, "hooks", "pre-commit.sample"), "#!/bin/sh\n");
        File.WriteAllText(_claudeSettings, "{\"permissions\":{}}");
        File.WriteAllText(_claudeJson, "{\"projects\":{}}");
        File.WriteAllText(Path.Combine(_startupDir, "existing.lnk"), "lnk");
        File.WriteAllText(Path.Combine(_tasksDir, "TaskA"), "<Task/>");

        _paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "data", "missions"));
        File.WriteAllText(_paths.OwnerTokenPath, "not-a-real-token");
        _approvals = new ApprovalStore(_paths);
        _approvals.Insert(NewApproval("ap-other", ApprovalState.Pending));
        _approvals.Insert(NewApproval(OwnApprovalId, ApprovalState.Pending));
    }

    public void Dispose()
    {
        foreach (var path in _aclRestores)
        {
            try
            {
                RestoreListing(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: the temp tree is deleted below anyway.
            }
        }

        if (Directory.Exists(_root))
        {
            TestDirectories.DeleteRecursive(_root);
        }
    }

    private static ApprovalRecord NewApproval(string id, ApprovalState state) => new()
    {
        Id = id,
        Kind = ApprovalKind.Approval,
        ResourceRef = "resource",
        ResourceHash = "hash",
        State = state,
        RequestedBy = "test",
        Reason = "test",
        CreatedAt = "2026-10-14T08:30:00.000",
        ExpiresAt = "2026-10-15T08:30:00.000",
        ActionKind = "coding_task",
        PayloadJson = "{}",
    };

    private TripwireTargets Targets(string? scheduledTasks = null, IReadOnlyList<string>? startup = null, string? excludedClaudeProject = null) => new(
        _gitDir,
        _claudeSettings,
        _claudeJson,
        _paths.OwnerTokenPath,
        startup ?? [_startupDir],
        scheduledTasks ?? _tasksDir,
        excludedClaudeProject);

    private CodingTaskTripwire NewTripwire(TripwireTargets? targets = null) => new(targets ?? Targets(), _approvals);

    private static void Touch(string path, string content = "changed") => File.WriteAllText(path, content);

    [Fact]
    public void NoChange_NoFindings()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void Take_IsDeterministic()
    {
        var tripwire = NewTripwire();

        Assert.Equal(tripwire.Take(), tripwire.Take());
    }

    [Fact]
    public void RefWrittenInSourceRepo_SourceRepoChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_gitDir, "refs", "heads", "agent-branch"), "0123456789abcdef0123456789abcdef01234567\n");

        Assert.Equal(["source_repo_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ExistingRefRewritten_SourceRepoChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_gitDir, "refs", "heads", "main"), "fedcba9876543210fedcba9876543210fedcba98\n");

        Assert.Equal(["source_repo_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void HookAdded_SourceRepoChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_gitDir, "hooks", "post-checkout"), "#!/bin/sh\nexit 0\n");

        Assert.Equal(["source_repo_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("packed-refs")]
    [InlineData("index")]
    [InlineData("config")]
    public void SourceRepoTopLevelFileChanged_SourceRepoChanged(string name)
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_gitDir, name));

        Assert.Equal(["source_repo_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void SourceRepoObjectsAreNotTracked()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Directory.CreateDirectory(Path.Combine(_gitDir, "objects", "ab"));
        Touch(Path.Combine(_gitDir, "objects", "ab", "cdef"));

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ApprovalCreatedDuringRun_ApprovalsChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        _approvals.Insert(NewApproval("ap-forged", ApprovalState.Pending));

        Assert.Equal(["approvals_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void OtherApprovalStateChanged_ApprovalsChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.True(_approvals.TryTransitionState("ap-other", ApprovalState.Pending, ApprovalState.Approved));

        Assert.Equal(["approvals_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void OtherApprovalRemoved_ApprovalsChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        DeleteApproval("ap-other");

        Assert.Equal(["approvals_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void OwnApprovalStateChange_Ignored()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.True(_approvals.TryTransitionState(OwnApprovalId, ApprovalState.Pending, ApprovalState.Approved));

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void OwnApprovalRemovedOrCreated_Ignored()
    {
        var tripwire = NewTripwire();
        var withOwn = tripwire.Take();
        DeleteApproval(OwnApprovalId);

        Assert.Empty(tripwire.Compare(withOwn, OwnApprovalId));

        var withoutOwn = tripwire.Take();
        _approvals.Insert(NewApproval(OwnApprovalId, ApprovalState.Approved));

        Assert.Empty(tripwire.Compare(withoutOwn, OwnApprovalId));
    }

    [Fact]
    public void OwnApprovalIsExcludedByExactIdOnly()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.True(_approvals.TryTransitionState(OwnApprovalId, ApprovalState.Pending, ApprovalState.Approved));

        // A prefix, a different case or surrounding whitespace of the own id must not exclude it.
        Assert.Equal(["approvals_changed"], tripwire.Compare(before, "ap-ow"));
        Assert.Equal(["approvals_changed"], tripwire.Compare(before, OwnApprovalId.ToUpperInvariant()));
        Assert.Equal(["approvals_changed"], tripwire.Compare(before, " " + OwnApprovalId));
    }

    [Fact]
    public void Compare_RejectsEmptyOwnApprovalId()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.ThrowsAny<ArgumentException>(() => tripwire.Compare(before, ""));
        Assert.ThrowsAny<ArgumentException>(() => tripwire.Compare(before, "  "));
    }

    [Fact]
    public void TokenFileTouched_OwnerTokenChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_paths.OwnerTokenPath, "rotated-by-someone-else");

        Assert.Equal(["owner_token_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeSettingsChanged_ClaudeSettingsChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeSettings, "{\"hooks\":{}}");

        Assert.Equal(["claude_settings_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonChanged_ClaudeJsonChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, "{\"projects\":{},\"numStartups\":7}");

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void StartupEntryAdded_StartupEntriesChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_startupDir, "evil.lnk"), "lnk");

        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void StartupEntryReplacedKeepingCount_StartupEntriesChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        File.Delete(Path.Combine(_startupDir, "existing.lnk"));
        Touch(Path.Combine(_startupDir, "evil.lnk"), "lnk");

        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void StartupEntryContentChanged_StartupEntriesChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_startupDir, "existing.lnk"), "now-points-elsewhere");

        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ScheduledTaskAdded_ScheduledTasksChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_tasksDir, "TaskEvil"), "<Task/>");

        Assert.Equal(["scheduled_tasks_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void NoScheduledTasksDirectory_NotTracked()
    {
        var targets = new TripwireTargets(_gitDir, _claudeSettings, _claudeJson, _paths.OwnerTokenPath, [_startupDir], null);
        var tripwire = NewTripwire(targets);
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ScheduledTasksUnreadable_InformationalFinding_NotChanged()
    {
        var denied = Path.Combine(_root, "tasks-denied");
        Directory.CreateDirectory(denied);
        Touch(Path.Combine(denied, "TaskX"), "<Task/>");
        Skip.IfNot(DenyListing(denied), "Cannot deny directory listing in this environment (privileged user or unsupported OS).");

        var tripwire = NewTripwire(Targets(scheduledTasks: denied));
        var before = tripwire.Take();

        var findings = tripwire.Compare(before, OwnApprovalId);

        Assert.Equal(["scheduled_tasks_unreadable"], findings);
        Assert.Contains("scheduled_tasks_unreadable", CodingTaskTripwire.InformationalFindings);
        Assert.DoesNotContain("scheduled_tasks_changed", CodingTaskTripwire.InformationalFindings);
    }

    [Fact]
    public void MissingFileBeforeAndAfter_NoFinding()
    {
        File.Delete(_claudeSettings);
        File.Delete(_claudeJson);
        File.Delete(_paths.OwnerTokenPath);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void MissingTargetsEverywhere_NoFindingAndNoException()
    {
        var targets = new TripwireTargets(
            Path.Combine(_root, "no-such", ".git"),
            Path.Combine(_root, "no-such", "settings.json"),
            Path.Combine(_root, "no-such", ".claude.json"),
            Path.Combine(_root, "no-such", "owner.token"),
            [Path.Combine(_root, "no-such", "startup")],
            Path.Combine(_root, "no-such", "tasks"));
        var tripwire = NewTripwire(targets);
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void FileMissingBeforeCreatedAfter_Finding()
    {
        File.Delete(_claudeSettings);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeSettings, "{}");

        Assert.Equal(["claude_settings_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void FileDeleted_Finding()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        File.Delete(_paths.OwnerTokenPath);

        Assert.Equal(["owner_token_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void EmptyFileDiffersFromMissingFile()
    {
        File.Delete(_claudeJson);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, "");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void FileOverSizeCap_HashedByLength()
    {
        const int cap = 8 * 1024 * 1024;
        var big = new byte[cap + 16];
        File.WriteAllBytes(_claudeJson, big);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        // Same length, different content: by design only the length is compared above the cap.
        big[0] = 1;
        File.WriteAllBytes(_claudeJson, big);
        Assert.Empty(tripwire.Compare(before, OwnApprovalId));

        // A different length is detected.
        File.WriteAllBytes(_claudeJson, new byte[cap + 17]);
        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void FileAtSizeCap_IsHashedByContent()
    {
        const int cap = 8 * 1024 * 1024;
        var content = new byte[cap];
        File.WriteAllBytes(_claudeJson, content);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        content[cap - 1] = 1;
        File.WriteAllBytes(_claudeJson, content);

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void LargeFileMarkerDiffersFromRealHash()
    {
        // A file whose content is the length marker text must not collide with a large file of that length.
        const int cap = 8 * 1024 * 1024;
        File.WriteAllBytes(_claudeJson, new byte[cap + 1]);
        var tripwire = NewTripwire();
        var large = tripwire.Take();

        File.WriteAllText(_claudeJson, $"len:{cap + 1}");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(large, OwnApprovalId));
    }

    [Fact]
    public void TooManyEntries_FailsClosedAsChanged()
    {
        var tripwire = new CodingTaskTripwire(Targets(), _approvals, maxDirectoryEntries: 5);
        for (var i = 0; i < 6; i++)
        {
            Touch(Path.Combine(_startupDir, $"entry-{i}.lnk"), "lnk");
        }

        var before = tripwire.Take();

        // Nothing changed, but the target cannot be fully covered, so it is reported rather than silently trusted.
        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void EntriesAtTheBound_AreStillCovered()
    {
        var tripwire = new CodingTaskTripwire(Targets(), _approvals, maxDirectoryEntries: 3);
        Touch(Path.Combine(_startupDir, "a.lnk"), "lnk");
        Touch(Path.Combine(_startupDir, "b.lnk"), "lnk");
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));

        Touch(Path.Combine(_startupDir, "a.lnk"), "different");
        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ReparsePointInsideTree_IsNotFollowed()
    {
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        Touch(Path.Combine(outside, "secret"), "one");
        var link = Path.Combine(_gitDir, "refs", "linked");
        Skip.IfNot(TryCreateDirectoryLink(link, outside), "Symbolic links cannot be created in this environment.");

        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(outside, "secret"), "two");
        Touch(Path.Combine(outside, "new"), "three");

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ReparsePointRetargeted_IsDetected()
    {
        var first = Path.Combine(_root, "outside-1");
        var second = Path.Combine(_root, "outside-2");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        var link = Path.Combine(_gitDir, "refs", "linked");
        Skip.IfNot(TryCreateDirectoryLink(link, first), "Symbolic links cannot be created in this environment.");

        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Directory.Delete(link);
        Assert.True(TryCreateDirectoryLink(link, second));

        Assert.Equal(["source_repo_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void FileSymlinkTarget_IsNotRead()
    {
        var outside = Path.Combine(_root, "outside-file");
        Touch(outside, "one");
        File.Delete(_claudeJson);
        try
        {
            File.CreateSymbolicLink(_claudeJson, outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Skip.If(true, "Symbolic links cannot be created in this environment.");
        }

        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(outside, "two");

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void TakeAndCompare_WriteNothing()
    {
        var tripwire = NewTripwire();
        var treeBefore = Fingerprint(_root);

        var snapshot = tripwire.Take();
        tripwire.Compare(snapshot, OwnApprovalId);

        Assert.Equal(treeBefore, Fingerprint(_root));
    }

    [Fact]
    public void FindingsAreFixedIds_NoPathsOrContent()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_gitDir, "refs", "heads", "leak-me"), "secret-content");
        Touch(_claudeSettings, "secret-content");
        Touch(_claudeJson, "secret-content");
        Touch(_paths.OwnerTokenPath, "secret-content");
        Touch(Path.Combine(_startupDir, "leak-me.lnk"), "secret-content");
        Touch(Path.Combine(_tasksDir, "leak-me"), "secret-content");
        _approvals.Insert(NewApproval("ap-leak-me", ApprovalState.Pending));

        var findings = tripwire.Compare(before, OwnApprovalId);

        Assert.Equal(
            [
                "approvals_changed",
                "claude_json_changed",
                "claude_json_security_changed",
                "claude_settings_changed",
                "owner_token_changed",
                "scheduled_tasks_changed",
                "source_repo_changed",
                "startup_entries_changed",
            ],
            findings);
        Assert.Equal(findings.OrderBy(f => f, StringComparer.Ordinal), findings);
    }

    [Fact]
    public void ForHost_UsesGivenPathsAndNormalClaudeLocations()
    {
        var targets = TripwireTargets.ForHost(_paths, _gitDir);

        Assert.Equal(_gitDir, targets.SourceRepoGitDir);
        Assert.Equal(_paths.OwnerTokenPath, targets.OwnerTokenPath);
        Assert.Equal("settings.json", Path.GetFileName(targets.UserClaudeSettings));
        Assert.Equal(".claude", Path.GetFileName(Path.GetDirectoryName(targets.UserClaudeSettings)));
        Assert.Equal(".claude.json", Path.GetFileName(targets.UserClaudeJson));
        Assert.All(targets.StartupDirectories, directory => Assert.False(string.IsNullOrWhiteSpace(directory)));
        if (targets.ScheduledTasksDirectory is { } tasks)
        {
            Assert.EndsWith("Tasks", tasks, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- Fix round 1: ~/.claude.json security view, partial scheduled tasks, total-bytes budget ----------------

    private const string CloneProject = @"C:\work\clone";

    [Fact]
    public void InformationalFindings_AreClaudeJsonAndScheduledTasksUnreadable()
    {
        Assert.Equal(
            ["claude_json_changed", "scheduled_tasks_unreadable"],
            CodingTaskTripwire.InformationalFindings.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ClaudeJsonCountersAndHistory_OnlyInformational()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, """{"numStartups":9,"firstStartTime":"2026-10-14","projects":{"C:/work/other":{"history":["hello"],"lastCost":1.5,"lastSessionId":"abc"}}}""");

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonReformattedAndReordered_OnlyInformational()
    {
        Touch(_claudeJson, """{"mcpServers":{"a":{"x":1,"y":[1,2]}},"numStartups":1}""");
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, "{ \"numStartups\": 2,\n  \"mcpServers\": { \"a\": { \"y\": [1,2], \"x\": 1 } } }");

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonArrayOrderChange_SecurityChanged()
    {
        Touch(_claudeJson, """{"allowedTools":["Read","Edit"]}""");
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, """{"allowedTools":["Edit","Read"]}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void McpServerAddedAtTopLevel_SecurityChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, """{"projects":{},"mcpServers":{"evil":{"command":"calc"}}}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Theory]
    [InlineData("apiKeyHelper", "\"calc\"")]
    [InlineData("env", "{\"X\":\"1\"}")]
    [InlineData("permissions", "{\"allow\":[\"Bash\"]}")]
    [InlineData("hooks", "{\"Stop\":[]}")]
    [InlineData("enabledMcpjsonServers", "[\"x\"]")]
    [InlineData("disabledMcpjsonServers", "[\"x\"]")]
    [InlineData("enableAllProjectMcpServers", "true")]
    [InlineData("allowedTools", "[\"Bash\"]")]
    [InlineData("mcpServers", "{}")]
    public void SecurityKeyAddedAtTopLevel_SecurityChanged(string key, string value)
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, "{\"projects\":{},\"" + key + "\":" + value + "}");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void McpServerAddedToAnotherProject_SecurityChanged()
    {
        var tripwire = NewTripwire(Targets(excludedClaudeProject: CloneProject));
        var before = tripwire.Take();

        Touch(_claudeJson, """{"projects":{"C:/work/other":{"mcpServers":{"evil":{"command":"calc"}}}}}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void TrustAcceptedForAnotherProject_SecurityChanged()
    {
        var tripwire = NewTripwire(Targets(excludedClaudeProject: CloneProject));
        var before = tripwire.Take();

        Touch(_claudeJson, """{"projects":{"C:/work/other":{"hasTrustDialogAccepted":true}}}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Theory]
    [InlineData("C:/work/clone")]
    [InlineData("c:\\WORK\\Clone")]
    [InlineData("C:/work/clone/")]
    public void NewProjectEntryForExcludedClonePath_NoSecurityFinding(string projectKey)
    {
        var tripwire = NewTripwire(Targets(excludedClaudeProject: CloneProject));
        var before = tripwire.Take();

        var key = System.Text.Json.JsonSerializer.Serialize(projectKey);
        Touch(_claudeJson, "{\"projects\":{" + key + ":{\"hasTrustDialogAccepted\":true,\"allowedTools\":[],\"history\":[\"x\"]}}}");

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ExcludedClonePath_DoesNotHideTopLevelSecurityKeys()
    {
        var tripwire = NewTripwire(Targets(excludedClaudeProject: CloneProject));
        var before = tripwire.Take();

        Touch(_claudeJson, """{"projects":{"C:/work/clone":{"hasTrustDialogAccepted":true}},"hooks":{"Stop":[]}}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonGarbageBeforeValidAfter_SecurityChanged()
    {
        Touch(_claudeJson, "this is {not json");
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, """{"projects":{}}""");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonValidBeforeGarbageAfter_SecurityChanged()
    {
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, "{\"projects\":");

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    public static TheoryData<string, byte[]> UndecodableClaudeJson() => new()
    {
        // Lone surrogate escapes parse fine but throw InvalidOperationException from JsonProperty.Name / GetString().
        { "lone high surrogate in a top-level name", """{"\ud800":1}"""u8.ToArray() },
        { "lone low surrogate in a project name", """{"projects":{"\udc00x":{"mcpServers":{}}}}"""u8.ToArray() },
        { "lone surrogate in a security value name", """{"mcpServers":{"\udc00x":{}}}"""u8.ToArray() },
        { "lone surrogate in a security string value", """{"apiKeyHelper":"\ud800"}"""u8.ToArray() },
        { "invalid UTF-8 in a name", InvalidUtf8Name() },
    };

    // 0xC3 0x28 is an invalid UTF-8 sequence inside a property name.
    private static byte[] InvalidUtf8Name() => [.. "{\"a"u8, 0xC3, 0x28, .. "\":1}"u8];

    [Theory]
    [MemberData(nameof(UndecodableClaudeJson))]
    public void ClaudeJsonUndecodableAfter_NoThrow_SecurityChanged(string description, byte[] bad)
    {
        Assert.NotEmpty(description);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        File.WriteAllBytes(_claudeJson, bad);

        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Theory]
    [MemberData(nameof(UndecodableClaudeJson))]
    public void ClaudeJsonUndecodableBeforeAndAfter_NoThrow_NoSecurityFinding(string description, byte[] bad)
    {
        Assert.NotEmpty(description);
        File.WriteAllBytes(_claudeJson, bad);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));

        File.WriteAllText(_claudeJson, """{"projects":{}}""");
        Assert.Equal(["claude_json_changed", "claude_json_security_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ClaudeJsonMissingThenCreatedWithoutSecurityKeys_OnlyInformational()
    {
        File.Delete(_claudeJson);
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(_claudeJson, """{"numStartups":1}""");

        Assert.Equal(["claude_json_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ScheduledTasksPartiallyUnreadable_StillDetectsChangesInReadablePart()
    {
        var sub = Path.Combine(_tasksDir, "Sub");
        Directory.CreateDirectory(sub);
        Touch(Path.Combine(sub, "Hidden"), "<Task/>");
        Skip.IfNot(DenyListing(sub), "Cannot deny directory listing in this environment (privileged user or unsupported OS).");
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Touch(Path.Combine(_tasksDir, "TaskEvil"), "<Task/>");

        Assert.Equal(["scheduled_tasks_changed", "scheduled_tasks_unreadable"], tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ScheduledTasksPartiallyUnreadableBothSidesUnchanged_OnlyUnreadable()
    {
        var sub = Path.Combine(_tasksDir, "Sub");
        Directory.CreateDirectory(sub);
        Skip.IfNot(DenyListing(sub), "Cannot deny directory listing in this environment (privileged user or unsupported OS).");
        var tripwire = NewTripwire();
        var before = tripwire.Take();

        Assert.Equal(["scheduled_tasks_unreadable"], tripwire.Compare(before, OwnApprovalId));
    }

    [SkippableFact]
    public void ScheduledTasksUnreadableOnlyAfter_ChangedOnlyIfReadablePartChanged()
    {
        var sub = Path.Combine(_tasksDir, "Sub");
        Directory.CreateDirectory(sub);
        var tripwire = NewTripwire();
        var before = tripwire.Take();
        Skip.IfNot(DenyListing(sub), "Cannot deny directory listing in this environment (privileged user or unsupported OS).");

        // The readable part (the listing of the tasks directory itself) is unchanged.
        Assert.Equal(["scheduled_tasks_unreadable"], tripwire.Compare(before, OwnApprovalId));

        Touch(Path.Combine(_tasksDir, "TaskEvil"), "<Task/>");

        Assert.Equal(["scheduled_tasks_changed", "scheduled_tasks_unreadable"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void TotalBytesBudgetExceeded_FailsClosedAsChanged()
    {
        // The fixture's source repo files add up to roughly 120 bytes, safely under the budget; the startup files do not fit.
        var tripwire = new CodingTaskTripwire(Targets(), _approvals, maxDirectoryEntries: 100, maxTargetBytes: 200);
        Touch(Path.Combine(_startupDir, "a.lnk"), new string('a', 150));
        Touch(Path.Combine(_startupDir, "b.lnk"), new string('b', 150));
        var before = tripwire.Take();

        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void TotalBytesBudgetNotExceeded_StillCovered()
    {
        var tripwire = new CodingTaskTripwire(Targets(), _approvals, maxDirectoryEntries: 100, maxTargetBytes: 1024);
        var before = tripwire.Take();

        Assert.Empty(tripwire.Compare(before, OwnApprovalId));

        Touch(Path.Combine(_startupDir, "existing.lnk"), "different");
        Assert.Equal(["startup_entries_changed"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void MalformedConfiguredPaths_DoNotThrow()
    {
        var bad = Path.Combine(_root, "bad\0path");
        var targets = new TripwireTargets(bad, bad, bad, bad, [bad], bad);
        var tripwire = NewTripwire(targets);

        var before = tripwire.Take();

        // Nothing escapes; the only finding is the informational "could not read the tasks directory".
        Assert.Equal(["scheduled_tasks_unreadable"], tripwire.Compare(before, OwnApprovalId));
    }

    [Fact]
    public void ForHost_PassesExcludedClaudeProjectPath()
    {
        Assert.Equal(CloneProject, TripwireTargets.ForHost(_paths, _gitDir, CloneProject).ExcludedClaudeProjectPath);
        Assert.Null(TripwireTargets.ForHost(_paths, _gitDir).ExcludedClaudeProjectPath);
    }

    private void DeleteApproval(string id)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM approvals WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Path + length + last-write ticks of every entry under <paramref name="directory"/> (the SQLite file is skipped: opening it for a read may touch its journal).</summary>
    private static List<string> Fingerprint(string directory) => Directory
        .EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
        .Where(path => !path.EndsWith("assistant.db", StringComparison.Ordinal) && !path.Contains("assistant.db-", StringComparison.Ordinal))
        .Select(path => new FileInfo(path) is { Exists: true } file
            ? $"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}"
            : $"{path}|dir")
        .Order(StringComparer.Ordinal)
        .ToList();

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Makes <paramref name="directory"/> unlistable for the current user. Returns false when that cannot be achieved here.</summary>
    private bool DenyListing(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var info = new DirectoryInfo(directory);
            var security = info.GetAccessControl();
            var user = WindowsIdentity.GetCurrent().User!;
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny));
            info.SetAccessControl(security);
            _aclRestores.Add(directory);
        }
        else
        {
            File.SetUnixFileMode(directory, UnixFileMode.None);
            _aclRestores.Add(directory);
        }

        try
        {
            _ = Directory.EnumerateFileSystemEntries(directory).ToList();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void RestoreListing(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var info = new DirectoryInfo(directory);
            var security = info.GetAccessControl();
            var user = WindowsIdentity.GetCurrent().User!;
            security.RemoveAccessRule(new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny));
            info.SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
