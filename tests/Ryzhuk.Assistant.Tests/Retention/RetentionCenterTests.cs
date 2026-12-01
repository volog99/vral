using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Retention;

/// <summary>
/// TASK-031: the retention centre on real stores in temp directories with a fake clock. Covers purge counting and deletion,
/// the coding-task safety rules (terminal only, folders strictly under their roots, links never followed), the emergency stop,
/// the audit and event trail, the automatic run and the hosted service.
/// </summary>
public sealed class RetentionCenterTests : IDisposable
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-retention-center-" + Guid.NewGuid().ToString("n"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "rz-retention-outside-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Now);
    private readonly AssistantDataPaths _paths;
    private readonly RetentionSettingsStore _settings;
    private readonly EventLogStore _events;
    private readonly FailureMemoryStore _failures;
    private readonly SqliteCodingTaskStore _tasks;
    private readonly CodingTaskPaths _taskPaths;
    private readonly AuditLedger _audit;
    private readonly AgentMessageStore _agentMessages;
    private readonly AssistantEventBus _bus = new();
    private bool _emergency;

    public RetentionCenterTests()
    {
        Directory.CreateDirectory(_outside);
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"), _dataRoot + "-work");
        _settings = new RetentionSettingsStore(_paths);
        _events = new EventLogStore(_paths.EventsDirectory, CodingTaskRedactor.Default, clock: _clock, retention: _settings);
        _failures = new FailureMemoryStore(_paths, CodingTaskRedactor.Default, null, _clock, _settings);
        _tasks = new SqliteCodingTaskStore(_paths, _clock);
        _taskPaths = new CodingTaskPaths(_paths);
        _audit = new AuditLedger(_paths);
        _agentMessages = new AgentMessageStore(_paths);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
        TestDirectories.DeleteRecursive(_outside);
    }

    private RetentionCenter NewCenter(RetentionSettingsStore? settings = null, EventLogStore? events = null)
    {
        var activity = new SqliteAgentActivityStore(Path.Combine(_dataRoot, "agent-activity.db"), _clock, _settings);
        var options = new AgentActivityOptions { DatabasePath = Path.Combine(_dataRoot, "agent-activity.db"), PriceListPath = Path.Combine(_dataRoot, "agent-pricing.json") };
        return new RetentionCenter(settings ?? _settings, events ?? _events, activity, _failures, _tasks, new MemoryStore(_paths), _taskPaths, _audit, _bus, () => _emergency, options, _clock, agentMessages: _agentMessages);
    }

    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private string DayPath(DateOnly day) => Path.Combine(_paths.EventsDirectory, EventLogStore.FileNameFor(day));

    private void WriteDay(DateOnly day) => File.WriteAllText(DayPath(day), "x");

    private string AuditText() => string.Join("\n", _audit.ReadAll().Select(r => $"{r.Action}|{r.Outcome}|{r.Reason}|{r.Detail}"));

    // ------------------------------------------------------------------ describe

    [Fact]
    public void Describe_lists_every_field_with_defaults_bounds_an_italian_explanation_and_the_unmanaged_list()
    {
        var overview = NewCenter().Describe();

        Assert.Equal(["events", "agent_activity", "failure_memory", "coding_tasks", "memory", "agent_messages", "research", "commercial_prospects"], overview.Categories.Select(c => c.Id));
        Assert.All(overview.Categories, c => Assert.False(string.IsNullOrWhiteSpace(c.Spiegazione)));
        Assert.Contains("30 giorni", overview.Categories[0].Spiegazione, StringComparison.Ordinal);
        Assert.Contains("per sempre", overview.Categories[3].Spiegazione, StringComparison.Ordinal);
        var days = overview.Categories[0].Fields.Single(f => f.Id == "events.days");
        Assert.Equal((30, 30, 1, 3650, false), (days.Value, days.Default, days.Min, days.Max, days.Nullable));
        var terminal = overview.Categories[3].Fields.Single();
        Assert.Null(terminal.Value);
        Assert.True(terminal.Nullable);
        Assert.Equal(["audit", "policy_versions", "approvals", "decisions"], overview.NonGestiti.Select(u => u.Id));
        Assert.All(overview.NonGestiti, u => Assert.False(string.IsNullOrWhiteSpace(u.Reason)));
        Assert.Null(overview.LoadError);
    }

    // ------------------------------------------------------------------ purge: categories

    [Theory]
    [InlineData("audit")]
    [InlineData("policy_versions")]
    [InlineData("approvals")]
    [InlineData("decisions")]
    public void Purging_a_protected_category_is_refused_even_as_a_dry_run(string category)
    {
        var center = NewCenter();

        Assert.Equal(RetentionErrors.CategoryProtected, center.Purge(category, Now, dryRun: true).ErrorCode);
        Assert.Equal(RetentionErrors.CategoryProtected, center.Purge(category, Now, dryRun: false).ErrorCode);
        // Only the real attempt leaves a (name-only) refusal line; nothing was purged.
        var entry = Assert.Single(_audit.ReadAll(), r => r.Action.StartsWith("retention.", StringComparison.Ordinal));
        Assert.Equal("retention.refused", entry.Action);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("")]
    [InlineData("../events")]
    public void Purging_an_unknown_category_is_refused(string category)
    {
        Assert.Equal(RetentionErrors.CategoryUnknown, NewCenter().Purge(category, Now, dryRun: false).ErrorCode);
    }

    [Fact]
    public void A_cutoff_in_the_future_or_unparsable_is_not_accepted()
    {
        var center = NewCenter();

        Assert.False(center.TryParseCutoff("2026-10-14T12:00:01Z", out _));
        Assert.False(center.TryParseCutoff("not a date", out _));
        Assert.False(center.TryParseCutoff(null, out _));
        Assert.True(center.TryParseCutoff("2026-10-14T12:00:00Z", out var cutoff));
        Assert.Equal(Now, cutoff);
        Assert.True(center.TryParseCutoff("2026-10-14T14:00:00+02:00", out var offset));
        Assert.Equal(Now, offset);
        Assert.Equal(RetentionErrors.Invalid, center.Purge("events", Now.AddDays(1), dryRun: false).ErrorCode);
    }

    [Fact]
    public void Events_dry_run_counts_and_a_real_purge_deletes_old_day_files_but_never_today()
    {
        WriteDay(Today.AddDays(-5));
        WriteDay(Today.AddDays(-2));
        WriteDay(Today.AddDays(-1));
        WriteDay(Today);
        var center = NewCenter();
        var cutoff = new DateTimeOffset(Today.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        var dry = center.Purge("events", cutoff, dryRun: true);

        Assert.Null(dry.ErrorCode);
        Assert.True(dry.DryRun);
        Assert.Equal(2, dry.MatchedCount);
        Assert.Equal(0, dry.DeletedCount);
        Assert.True(File.Exists(DayPath(Today.AddDays(-5))));
        Assert.Empty(_audit.ReadAll());

        var real = center.Purge("events", cutoff, dryRun: false);

        Assert.Equal((2, 0), (real.DeletedCount, real.SkippedCount));
        Assert.False(File.Exists(DayPath(Today.AddDays(-5))));
        Assert.False(File.Exists(DayPath(Today.AddDays(-2))));
        Assert.True(File.Exists(DayPath(Today.AddDays(-1))));
        Assert.True(File.Exists(DayPath(Today)));

        // Even a cutoff of "now" leaves today's file to its writer.
        center.Purge("events", Now, dryRun: false);
        Assert.True(File.Exists(DayPath(Today)));
    }

    [Fact]
    public void Failure_memory_dry_run_counts_and_a_real_purge_deletes_only_the_older_rows()
    {
        _clock.Set(Now.AddDays(-40));
        _failures.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-000000000001", "repo-a", "claude_code", "task_failed", "old failure", false));
        _clock.Set(Now.AddDays(-1));
        _failures.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-000000000002", "repo-a", "claude_code", "task_timeout", "recent failure", false));
        _clock.Set(Now);
        var center = NewCenter();

        var dry = center.Purge("failure_memory", Now.AddDays(-30), dryRun: true);

        Assert.Equal(1, dry.MatchedCount);
        Assert.Equal(0, dry.DeletedCount);
        Assert.Equal(2, All().Count);

        var real = center.Purge("failure_memory", Now.AddDays(-30), dryRun: false);

        Assert.Equal(1, real.DeletedCount);
        Assert.Equal("task_timeout", Assert.Single(All()).Code);
    }

    private IReadOnlyList<FailureMemoryEntry> All() =>
        _failures.Search(new FailureMemoryQuery(null, null, null, null, FailureMemoryStore.MaxLimit));

    // ------------------------------------------------------------------ purge: coding tasks

    [Fact]
    public void Coding_tasks_purge_deletes_only_old_terminal_tasks_with_their_folders_and_keeps_everything_else()
    {
        var oldAt = Now.AddDays(-40);
        var cutoff = Now.AddDays(-30);
        var failed = Seed(CodingTaskStatus.Failed, oldAt);
        var cancelled = Seed(CodingTaskStatus.Cancelled, oldAt);
        var timedOut = Seed(CodingTaskStatus.TimedOut, oldAt);
        var adoptedMerged = Seed(CodingTaskStatus.Adopted, oldAt, mergeState: "merged");
        var recent = Seed(CodingTaskStatus.Failed, Now.AddDays(-5));
        var keep = new[]
        {
            Seed(CodingTaskStatus.PendingApproval, oldAt),
            Seed(CodingTaskStatus.Queued, oldAt),
            Seed(CodingTaskStatus.Preparing, oldAt),
            Seed(CodingTaskStatus.Running, oldAt),
            Seed(CodingTaskStatus.Collecting, oldAt),
            Seed(CodingTaskStatus.Quarantined, oldAt),
            Seed(CodingTaskStatus.PromotionPending, oldAt),
            Seed(CodingTaskStatus.Adopted, oldAt, mergeState: "pending_approval"),
            Seed(CodingTaskStatus.Adopted, oldAt, mergeState: "merge_conflict"),
            Seed(CodingTaskStatus.Adopted, oldAt, mergeState: "failed"),
            recent,
        };
        var center = NewCenter();

        var dry = center.Purge("coding_tasks", cutoff, dryRun: true);

        Assert.Equal(4, dry.MatchedCount);
        Assert.All(keep.Concat([failed, cancelled, timedOut, adoptedMerged]), id => Assert.NotNull(_tasks.Get(id)));
        Assert.True(Directory.Exists(_taskPaths.TaskRoot(failed)));

        var real = center.Purge("coding_tasks", cutoff, dryRun: false);

        Assert.Equal((4, 0), (real.DeletedCount, real.SkippedCount));
        foreach (var id in new[] { failed, cancelled, timedOut, adoptedMerged })
        {
            Assert.Null(_tasks.Get(id));
            Assert.False(Directory.Exists(_taskPaths.TaskRoot(id)));
            Assert.False(Directory.Exists(_taskPaths.QuarantineDir(id)));
        }

        foreach (var id in keep)
        {
            Assert.NotNull(_tasks.Get(id));
            Assert.True(Directory.Exists(_taskPaths.TaskRoot(id)));
            Assert.True(Directory.Exists(_taskPaths.QuarantineDir(id)));
        }
    }

    [Fact]
    public void A_task_folder_that_is_a_link_is_refused_counted_as_skipped_and_its_target_and_row_survive()
    {
        var id = Seed(CodingTaskStatus.Failed, Now.AddDays(-40), createFolders: false);
        var target = Path.Combine(_outside, "precious");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "do not delete");
        Directory.CreateDirectory(_taskPaths.Root);
        CreateLink(_taskPaths.TaskRoot(id), target);

        var result = NewCenter().Purge("coding_tasks", Now.AddDays(-30), dryRun: false);

        Assert.Equal((0, 1), (result.DeletedCount, result.SkippedCount));
        Assert.True(File.Exists(Path.Combine(target, "keep.txt")));
        Assert.NotNull(_tasks.Get(id));
    }

    [Fact]
    public void A_work_root_that_is_a_link_is_refused_and_nothing_behind_it_is_deleted()
    {
        var id = Seed(CodingTaskStatus.Failed, Now.AddDays(-40), createFolders: false);
        var behind = Path.Combine(_outside, "behind");
        Directory.CreateDirectory(Path.Combine(behind, id));
        File.WriteAllText(Path.Combine(behind, id, "keep.txt"), "do not delete");
        Directory.CreateDirectory(Path.GetDirectoryName(_taskPaths.Root)!);
        CreateLink(_taskPaths.Root, behind);

        var result = NewCenter().Purge("coding_tasks", Now.AddDays(-30), dryRun: false);

        Assert.Equal((0, 1), (result.DeletedCount, result.SkippedCount));
        Assert.True(File.Exists(Path.Combine(behind, id, "keep.txt")));
        Assert.NotNull(_tasks.Get(id));
    }

    [Fact]
    public void A_link_inside_a_task_folder_is_removed_as_a_link_and_never_followed()
    {
        var id = Seed(CodingTaskStatus.Failed, Now.AddDays(-40));
        var target = Path.Combine(_outside, "precious-inner");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "do not delete");
        CreateLink(Path.Combine(_taskPaths.TaskRoot(id), "inner-link"), target);

        var result = NewCenter().Purge("coding_tasks", Now.AddDays(-30), dryRun: false);

        Assert.Equal((1, 0), (result.DeletedCount, result.SkippedCount));
        Assert.False(Directory.Exists(_taskPaths.TaskRoot(id)));
        Assert.True(File.Exists(Path.Combine(target, "keep.txt")));
        Assert.Null(_tasks.Get(id));
    }

    [Fact]
    public void The_trail_of_a_purge_has_the_counts_and_ids_only_never_a_prompt()
    {
        const string Secret = "SECRET-PROMPT-8f3a-do-not-log";
        Seed(CodingTaskStatus.Failed, Now.AddDays(-40), prompt: Secret);

        NewCenter().Purge("coding_tasks", Now.AddDays(-30), dryRun: false);

        var entry = Assert.Single(_audit.ReadAll(), r => r.Action == "retention.purged");
        using var detail = JsonDocument.Parse(entry.Detail);
        Assert.Equal("coding_tasks", detail.RootElement.GetProperty("category").GetString());
        Assert.Equal(1, detail.RootElement.GetProperty("deleted_count").GetInt32());
        Assert.Equal(0, detail.RootElement.GetProperty("skipped_count").GetInt32());
        Assert.Equal("2026-09-14T12:00:00.0000000Z", detail.RootElement.GetProperty("older_than").GetString());
        Assert.DoesNotContain(Secret, AuditText(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ emergency stop

    [Fact]
    public void While_the_emergency_stop_is_active_a_real_purge_and_a_more_aggressive_update_are_refused_but_a_dry_run_and_a_gentler_update_are_not()
    {
        WriteDay(Today.AddDays(-5));
        var center = NewCenter();
        _emergency = true;

        var purge = center.Purge("events", Now, dryRun: false);
        var tighten = center.Update(RetentionSettings.Defaults with { Events = new EventsRetention(7, 200) });
        var dry = center.Purge("events", Now, dryRun: true);
        var relax = center.Update(RetentionSettings.Defaults with { Events = new EventsRetention(60, 200) });

        Assert.Equal(RetentionErrors.Emergency, purge.ErrorCode);
        Assert.Equal(RetentionErrors.Emergency, tighten.ErrorCode);
        Assert.Null(dry.ErrorCode);
        Assert.Equal(1, dry.MatchedCount);
        Assert.Null(relax.ErrorCode);
        Assert.Equal(60, _settings.Current.Events.Days);
        Assert.True(File.Exists(DayPath(Today.AddDays(-5))));
        Assert.DoesNotContain("retention.purged", AuditText(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ update

    [Fact]
    public void Update_persists_audits_the_changed_ids_only_and_publishes_the_event()
    {
        var center = NewCenter();
        using var subscription = _bus.Subscribe(out var reader);
        var next = RetentionSettings.Defaults with { Events = new EventsRetention(45, 120), CodingTasks = new CodingTasksRetention(null) };

        var result = center.Update(next);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["events.days", "events.max_total_mb"], result.ChangedIds);
        Assert.Equal(next, new RetentionSettingsStore(_paths).Current);
        var entry = Assert.Single(_audit.ReadAll(), r => r.Action == "retention.changed");
        using var detail = JsonDocument.Parse(entry.Detail);
        Assert.Equal(["events.days", "events.max_total_mb"], detail.RootElement.GetProperty("changed_ids").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("45", entry.Detail, StringComparison.Ordinal);
        Assert.True(reader.TryRead(out var envelope));
        Assert.Equal("rz.assistant.retention_changed", envelope.Type);
        Assert.Equal(["events.days", "events.max_total_mb"], JsonSerializer.SerializeToElement(envelope.Data, RyzhukJson.Options).GetProperty("changed_ids").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void Update_with_nothing_changed_writes_no_audit_line_and_publishes_nothing()
    {
        var center = NewCenter();
        using var subscription = _bus.Subscribe(out var reader);

        var result = center.Update(RetentionSettings.Defaults);

        Assert.Null(result.ErrorCode);
        Assert.Empty(result.ChangedIds);
        Assert.Empty(_audit.ReadAll());
        Assert.False(reader.TryRead(out _));
        Assert.False(File.Exists(_paths.RetentionSettingsPath));
    }

    [Fact]
    public void Update_refuses_an_invalid_value_with_its_field_and_changes_nothing()
    {
        var center = NewCenter();

        var result = center.Update(RetentionSettings.Defaults with { FailureMemory = new FailureMemoryRetention(180, 0) });

        Assert.Equal((RetentionErrors.Invalid, "failure_memory.max_rows"), (result.ErrorCode, result.Field));
        Assert.Equal(RetentionSettings.Defaults, _settings.Current);
        Assert.Empty(_audit.ReadAll());
    }

    [Fact]
    public void A_more_aggressive_update_applies_the_new_limits_right_away_and_the_stores_follow_it()
    {
        WriteDay(Today.AddDays(-10));
        WriteDay(Today.AddDays(-2));
        var center = NewCenter();

        var result = center.Update(RetentionSettings.Defaults with { Events = new EventsRetention(5, 200) });

        Assert.Null(result.ErrorCode);
        Assert.False(File.Exists(DayPath(Today.AddDays(-10))));
        Assert.True(File.Exists(DayPath(Today.AddDays(-2))));
        Assert.Contains("retention.applied", AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_failure_memory_follows_a_changed_row_limit()
    {
        for (var i = 1; i <= 4; i++)
        {
            _clock.Set(Now.AddMinutes(i));
            _failures.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, $"ct-00000000000{i}", "repo-a", "claude_code", $"code_{i}", "failure", false));
        }

        Assert.Equal(4, All().Count);

        NewCenter().Update(RetentionSettings.Defaults with { FailureMemory = new FailureMemoryRetention(180, 2) });

        Assert.Equal(["code_4", "code_3"], All().Select(e => e.Code));
    }

    // ------------------------------------------------------------------ working memory (TASK-043a)

    private MemoryStore SeedMemory()
    {
        var store = new MemoryStore(_paths);
        var old = Now.AddDays(-100).ToString("O", CultureInfo.InvariantCulture);
        var recent = Now.AddDays(-2).ToString("O", CultureInfo.InvariantCulture);
        store.Insert(new MemoryItem("mem-000000000001", MemoryKinds.SessionSummary, "riassunto vecchio", "ripartire da qui", null, null, "chat:c1", old, old));
        store.Insert(new MemoryItem("mem-000000000002", MemoryKinds.SessionSummary, "riassunto recente", "ripartire da li", null, null, "chat:c2", recent, recent));
        store.Insert(new MemoryItem("mem-000000000003", MemoryKinds.Decision, "decisione vecchia", "motivo", ["alternativa"], null, "owner", old, old));
        store.Insert(new MemoryItem("mem-000000000004", MemoryKinds.Preference, "regola vecchia", null, null, PreferenceClasses.Regola, "owner", old, old));
        return store;
    }

    [Fact]
    public void Purging_the_memory_category_counts_and_marks_dormant_only_old_session_summaries()
    {
        var store = SeedMemory();
        var center = NewCenter();

        var dry = center.Purge(RetentionCategories.Memory, Now.AddDays(-30), dryRun: true);

        Assert.Null(dry.ErrorCode);
        Assert.Equal(1, dry.MatchedCount);
        Assert.Equal(4, store.List(null).Count);

        var real = center.Purge(RetentionCategories.Memory, Now.AddDays(-30), dryRun: false);

        Assert.Equal((1, 0), (real.DeletedCount, real.SkippedCount));
        Assert.Equal(["mem-000000000002", "mem-000000000003", "mem-000000000004"], store.List(null).Select(i => i.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_automatic_run_marks_old_summaries_dormant_only_when_summary_days_is_set_and_never_decisions_or_preferences()
    {
        var store = SeedMemory();
        var center = NewCenter();

        var withoutLimit = center.RunAutomatic();

        Assert.Equal(0, withoutLimit.MemorySummariesDormant);
        Assert.Equal(4, store.List(null).Count);

        _settings.Save(RetentionSettings.Defaults with { Memory = new MemoryRetention(30) });
        var withLimit = center.RunAutomatic();

        Assert.Equal(1, withLimit.MemorySummariesDormant);
        Assert.Equal(3, store.List(null).Count);
        Assert.NotNull(store.Get("mem-000000000003"));
        Assert.NotNull(store.Get("mem-000000000004"));
        Assert.Null(store.Get("mem-000000000001"));
    }

    [Fact]
    public void ExplainMemory_SaysNothingIsDeleted()
    {
        var center = NewCenter();
        var forever = center.Describe().Categories.Single(c => c.Id == RetentionCategories.Memory).Spiegazione;
        center.Update(RetentionSettings.Defaults with { Memory = new MemoryRetention(30) });
        var limited = center.Describe().Categories.Single(c => c.Id == RetentionCategories.Memory).Spiegazione;

        Assert.Contains("30 giorni diventano dormienti", limited, StringComparison.Ordinal);
        Assert.Contains("Nulla viene mai cancellato", limited, StringComparison.Ordinal);
        Assert.Contains("nulla viene mai cancellato", forever, StringComparison.Ordinal);
        Assert.DoesNotContain("eliminat", limited, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eliminat", forever, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_retention_file_written_before_the_memory_section_loads_with_the_default_instead_of_being_rejected()
    {
        File.WriteAllText(
            _paths.RetentionSettingsPath,
            """{"events":{"days":45,"max_total_mb":200},"agent_activity":{"max_groups":100,"max_runs_per_group":50},"failure_memory":{"days":180,"max_rows":10000},"coding_tasks":{"terminal_days":null}}""");

        var reloaded = new RetentionSettingsStore(_paths);

        Assert.Null(reloaded.LoadError);
        Assert.Equal(45, reloaded.Current.Events.Days);
        Assert.Null(reloaded.Current.Memory.SummaryDays);
    }

    // ------------------------------------------------------------------ agent messages (TASK-046a)

    private void SeedAgentMessages()
    {
        foreach (var (days, correlation) in new[] { (100, "old"), (95, "older"), (2, "recent") })
        {
            _agentMessages.Append(new AgentMessage(
                AgentMessageStore.NewId(), Now.AddDays(-days), "assistant", "claude-code", AgentMessageKinds.Request, null, null, correlation, "run-000000000001", null, "riassumi", "obiettivo 8 car."));
        }
    }

    [Fact]
    public void Describe_lists_agent_messages_as_managed_with_a_default_of_90_days_and_an_italian_explanation()
    {
        var overview = NewCenter().Describe();

        var category = overview.Categories.Single(c => c.Id == "agent_messages");
        Assert.True(RetentionCategories.IsManaged(RetentionCategories.AgentMessages));
        Assert.Equal("Messaggi tra agenti", category.Title);
        Assert.Contains("90 giorni", category.Spiegazione, StringComparison.Ordinal);
        var days = category.Fields.Single();
        Assert.Equal(("agent_messages.days", 90, 90, 1, 3650, true), (days.Id, days.Value, days.Default, days.Min, days.Max, days.Nullable));
        Assert.Equal(90, RetentionSettings.Defaults.AgentMessages.Days);
    }

    [Fact]
    public void Purging_the_agent_messages_category_counts_and_deletes_only_rows_older_than_the_cutoff()
    {
        SeedAgentMessages();
        var center = NewCenter();

        var dry = center.Purge(RetentionCategories.AgentMessages, Now.AddDays(-30), dryRun: true);

        Assert.Null(dry.ErrorCode);
        Assert.Equal(2, dry.MatchedCount);
        Assert.Equal(3, _agentMessages.Query(new AgentMessageFilter()).Count);

        var real = center.Purge(RetentionCategories.AgentMessages, Now.AddDays(-30), dryRun: false);

        Assert.Equal((2, 0), (real.DeletedCount, real.SkippedCount));
        Assert.Equal(["recent"], _agentMessages.Query(new AgentMessageFilter()).Select(m => m.CorrelationId));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "retention.purged" && r.Detail.Contains("agent_messages", StringComparison.Ordinal));
    }

    [Fact]
    public void Purging_agent_messages_is_refused_during_an_emergency_and_deletes_nothing()
    {
        SeedAgentMessages();
        _emergency = true;

        var result = NewCenter().Purge(RetentionCategories.AgentMessages, Now.AddDays(-30), dryRun: false);

        Assert.Equal(RetentionErrors.Emergency, result.ErrorCode);
        Assert.Equal(3, _agentMessages.Query(new AgentMessageFilter()).Count);
    }

    [Fact]
    public void The_automatic_run_applies_the_90_day_default_and_keeps_everything_when_the_limit_is_cleared()
    {
        SeedAgentMessages();
        var center = NewCenter();

        var withDefault = center.RunAutomatic();

        Assert.Equal(2, withDefault.AgentMessagesDeleted);
        Assert.Equal(["recent"], _agentMessages.Query(new AgentMessageFilter()).Select(m => m.CorrelationId));

        SeedAgentMessages();
        _settings.Save(RetentionSettings.Defaults with { AgentMessages = new AgentMessagesRetention(null) });
        var forever = center.RunAutomatic();

        Assert.Equal(0, forever.AgentMessagesDeleted);
        Assert.Equal(4, _agentMessages.Query(new AgentMessageFilter()).Count);
    }

    [Fact]
    public void A_retention_file_written_before_the_agent_messages_section_loads_with_the_90_day_default()
    {
        File.WriteAllText(
            _paths.RetentionSettingsPath,
            """{"events":{"days":45,"max_total_mb":200},"agent_activity":{"max_groups":100,"max_runs_per_group":50},"failure_memory":{"days":180,"max_rows":10000},"coding_tasks":{"terminal_days":null},"memory":{"summary_days":null}}""");

        var reloaded = new RetentionSettingsStore(_paths);

        Assert.Null(reloaded.LoadError);
        Assert.Equal(90, reloaded.Current.AgentMessages.Days);
    }

    // ------------------------------------------------------------------ automatic run

    [Fact]
    public void The_automatic_run_applies_the_event_window_and_only_purges_coding_tasks_when_a_limit_is_set()
    {
        WriteDay(Today.AddDays(-40));
        WriteDay(Today.AddDays(-3));
        var old = Seed(CodingTaskStatus.Failed, Now.AddDays(-400));
        var center = NewCenter();

        var withoutLimit = center.RunAutomatic();

        Assert.False(withoutLimit.Skipped);
        Assert.Equal(0, withoutLimit.CodingTasksDeleted);
        Assert.NotNull(_tasks.Get(old));
        Assert.False(File.Exists(DayPath(Today.AddDays(-40))));
        Assert.True(File.Exists(DayPath(Today.AddDays(-3))));

        _settings.Save(RetentionSettings.Defaults with { CodingTasks = new CodingTasksRetention(30) });
        var withLimit = center.RunAutomatic();

        Assert.Equal(1, withLimit.CodingTasksDeleted);
        Assert.Null(_tasks.Get(old));
        Assert.False(Directory.Exists(_taskPaths.TaskRoot(old)));
    }

    [Fact]
    public void A_damaged_settings_file_never_makes_the_run_delete_more_and_is_audited_once()
    {
        _settings.Save(RetentionSettings.Defaults with { Events = new EventsRetention(365, 200) });
        File.WriteAllText(_paths.RetentionSettingsPath, "{ not json");
        var reloaded = new RetentionSettingsStore(_paths);
        var events = new EventLogStore(_paths.EventsDirectory, CodingTaskRedactor.Default, clock: _clock, retention: reloaded);
        WriteDay(Today.AddDays(-40));
        WriteDay(Today.AddDays(-3));
        var center = NewCenter(reloaded, events);

        center.RunAutomatic();
        center.RunAutomatic();

        Assert.Equal(RetentionSettings.Conservative, reloaded.Current);
        Assert.True(File.Exists(DayPath(Today.AddDays(-40))));
        Assert.True(File.Exists(DayPath(Today.AddDays(-3))));
        var entry = Assert.Single(_audit.ReadAll(), r => r.Action == "retention.file_invalid");
        Assert.Equal(RetentionSettingsStore.FileInvalidCode, entry.Reason);
        Assert.Equal(RetentionSettingsStore.FileInvalidCode, center.Describe().LoadError);

        // The owner saving a configuration ends the fail-safe state.
        center.Update(RetentionSettings.Defaults);

        Assert.Null(reloaded.LoadError);
        Assert.False(File.Exists(DayPath(Today.AddDays(-40))));
    }

    [Fact]
    public void A_refusal_inside_the_action_after_the_gate_allowed_it_leaves_its_own_ledger_line()
    {
        var center = NewCenter();
        _emergency = true;

        center.Update(RetentionSettings.Defaults with { Events = new EventsRetention(7, 200) });
        center.Purge("events", Now, dryRun: false);
        center.Purge("events", Now, dryRun: true);

        var lines = _audit.ReadAll().Where(r => r.Action == "retention.refused").ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(RetentionErrors.Emergency, l.Reason));
        Assert.Equal(RetentionSettings.Defaults, _settings.Current);
    }

    [Fact]
    public void The_automatic_run_is_skipped_while_the_emergency_stop_is_active()
    {
        WriteDay(Today.AddDays(-40));
        _emergency = true;
        // Created before the stop: the startup pass of the store has already run, so put the file back.
        var center = NewCenter();
        WriteDay(Today.AddDays(-40));

        var summary = center.RunAutomatic();

        Assert.True(summary.Skipped);
        Assert.True(File.Exists(DayPath(Today.AddDays(-40))));
        Assert.Empty(_audit.ReadAll());
    }

    [Fact]
    public void A_failing_category_is_audited_by_exception_type_and_never_stops_the_others_or_throws()
    {
        _settings.Save(RetentionSettings.Defaults with { CodingTasks = new CodingTasksRetention(30) });
        var center = NewCenter();
        WriteDay(Today.AddDays(-40));
        DropCodingTasksTable();

        var summary = center.RunAutomatic();

        Assert.Equal(["coding_tasks"], summary.FailedCategories);
        Assert.False(File.Exists(DayPath(Today.AddDays(-40))));
        var failure = Assert.Single(_audit.ReadAll(), r => r.Action == "retention.failed");
        Assert.Equal("error", failure.Outcome);
        using var detail = JsonDocument.Parse(failure.Detail);
        Assert.Equal("SqliteException", detail.RootElement.GetProperty("exception_type").GetString());
        Assert.DoesNotContain("no such table", AuditText(), StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ hosted service

    [Fact]
    public void The_service_rejects_a_non_positive_interval()
    {
        var center = NewCenter();

        Assert.Throws<ArgumentOutOfRangeException>(() => new RetentionService(center, _clock, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromHours(6), RetentionService.DefaultInterval);
    }

    [Fact]
    public void RunOnce_applies_the_configuration_and_skips_during_the_emergency_stop()
    {
        var center = NewCenter();
        var service = new RetentionService(center, _clock);
        _settings.Save(RetentionSettings.Defaults with { Events = new EventsRetention(5, 200) });
        WriteDay(Today.AddDays(-10));
        _emergency = true;

        service.RunOnce();
        Assert.True(File.Exists(DayPath(Today.AddDays(-10))));

        _emergency = false;
        service.RunOnce();
        Assert.False(File.Exists(DayPath(Today.AddDays(-10))));
    }

    [Fact]
    public async Task The_hosted_service_applies_the_configuration_at_start_without_blocking_the_start()
    {
        var center = NewCenter();
        _settings.Save(RetentionSettings.Defaults with { Events = new EventsRetention(5, 200) });
        WriteDay(Today.AddDays(-10));
        using var service = new RetentionService(center, _clock, TimeSpan.FromHours(6));

        await service.StartAsync(CancellationToken.None);
        var deadline = Stopwatch.StartNew();
        while (File.Exists(DayPath(Today.AddDays(-10))) && deadline.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(20);
        }

        await service.StopAsync(CancellationToken.None);

        Assert.False(File.Exists(DayPath(Today.AddDays(-10))));
    }

    // ------------------------------------------------------------------ helpers

    private string Seed(CodingTaskStatus status, DateTimeOffset updatedAt, string? mergeState = null, bool createFolders = true, string prompt = "Fix the bug")
    {
        var id = CodingTaskIds.New();
        _tasks.Insert(CodingTaskRecord.CreatePending(id, prompt, "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", updatedAt));
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coding_tasks SET status=$status, updated_at=$updated, merge_state=$merge WHERE id=$id;";
        command.Parameters.AddWithValue("$status", status.ToString());
        command.Parameters.AddWithValue("$updated", updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$merge", (object?)mergeState ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());

        if (createFolders)
        {
            foreach (var folder in new[] { _taskPaths.TaskRoot(id), _taskPaths.QuarantineDir(id) })
            {
                Directory.CreateDirectory(Path.Combine(folder, "sub"));
                File.WriteAllText(Path.Combine(folder, "sub", "file.txt"), "content");
            }
        }

        return id;
    }

    private void DropCodingTasksTable()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE coding_tasks;";
        command.ExecuteNonQuery();
    }

    /// <summary>A directory junction on Windows (no privilege needed), a symlink elsewhere.</summary>
    private static void CreateLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Ryzhuk.Assistant.Tests.CodingTasks.LinkTestHelpers.CreateJunction(link, target);
        }
        else
        {
            Directory.CreateSymbolicLink(link, target);
        }
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Set(DateTimeOffset value) => _now = value;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
