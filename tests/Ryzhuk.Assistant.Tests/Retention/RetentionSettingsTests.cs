using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests.Retention;

/// <summary>TASK-031: the retention configuration (defaults, bounds, patch parsing, aggressiveness) and its persistence.</summary>
public sealed class RetentionSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-retention-settings-" + Guid.NewGuid().ToString("n"));

    public RetentionSettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string FilePath => Path.Combine(_dir, "retention.json");

    [Fact]
    public void Defaults_equal_the_behaviour_before_the_retention_centre()
    {
        var defaults = RetentionSettings.Defaults;

        Assert.Equal(30, defaults.Events.Days);
        Assert.Equal(200, defaults.Events.MaxTotalMb);
        Assert.Equal(100, defaults.AgentActivity.MaxGroups);
        Assert.Equal(50, defaults.AgentActivity.MaxRunsPerGroup);
        Assert.Equal(180, defaults.FailureMemory.Days);
        Assert.Equal(10_000, defaults.FailureMemory.MaxRows);
        Assert.Null(defaults.CodingTasks.TerminalDays);
        Assert.Null(RetentionBounds.FirstInvalidField(defaults));

        // The stores' built-in options take their numbers from the same constants.
        var events = new EventLogOptions();
        Assert.Equal(30, events.RetentionDays);
        Assert.Equal(200L * 1024 * 1024, events.MaxTotalBytes);
        var failures = new FailureMemoryOptions();
        Assert.Equal(180, failures.RetentionDays);
        Assert.Equal(10_000, failures.MaxRows);
    }

    [Theory]
    [InlineData("events.days", 0)]
    [InlineData("events.days", 3651)]
    [InlineData("events.max_total_mb", 9)]
    [InlineData("events.max_total_mb", 100_001)]
    [InlineData("agent_activity.max_groups", 0)]
    [InlineData("agent_activity.max_groups", 1001)]
    [InlineData("agent_activity.max_runs_per_group", 0)]
    [InlineData("agent_activity.max_runs_per_group", 501)]
    [InlineData("failure_memory.days", 0)]
    [InlineData("failure_memory.days", 3651)]
    [InlineData("failure_memory.max_rows", 0)]
    [InlineData("failure_memory.max_rows", 1_000_001)]
    [InlineData("coding_tasks.terminal_days", 0)]
    [InlineData("coding_tasks.terminal_days", 3651)]
    public void A_value_out_of_range_names_its_field(string field, int value)
    {
        var (section, name) = Split(field);
        using var document = JsonDocument.Parse($$$"""{"{{{section}}}":{"{{{name}}}":{{{value}}}}}""");
        Assert.True(RetentionPatch.TryParse(document.RootElement, out var patch, out _));

        var next = patch.ApplyTo(RetentionSettings.Defaults);

        Assert.Equal(field, RetentionBounds.FirstInvalidField(next));
    }

    [Theory]
    [InlineData("events.days", 1)]
    [InlineData("events.days", 3650)]
    [InlineData("events.max_total_mb", 10)]
    [InlineData("events.max_total_mb", 100_000)]
    [InlineData("coding_tasks.terminal_days", 1)]
    [InlineData("coding_tasks.terminal_days", 3650)]
    public void The_bounds_themselves_are_valid(string field, int value)
    {
        var (section, name) = Split(field);
        using var document = JsonDocument.Parse($$$"""{"{{{section}}}":{"{{{name}}}":{{{value}}}}}""");
        Assert.True(RetentionPatch.TryParse(document.RootElement, out var patch, out _));

        Assert.Null(RetentionBounds.FirstInvalidField(patch.ApplyTo(RetentionSettings.Defaults)));
    }

    [Theory]
    [InlineData("""[]""", "body")]
    [InlineData("""{"events":5}""", "events")]
    [InlineData("""{"events":{"days":"7"}}""", "events.days")]
    [InlineData("""{"events":{"days":7.5}}""", "events.days")]
    [InlineData("""{"events":{"days":null}}""", "events.days")]
    [InlineData("""{"events":{"nope":7}}""", "events")]
    [InlineData("""{"unknown_section":{"days":7}}""", "body")]
    [InlineData("""{"coding_tasks":{"terminal_days":true}}""", "coding_tasks.terminal_days")]
    public void The_patch_parser_is_strict_and_never_echoes_unknown_names(string body, string expectedField)
    {
        using var document = JsonDocument.Parse(body);

        Assert.False(RetentionPatch.TryParse(document.RootElement, out _, out var field));
        Assert.Equal(expectedField, field);
    }

    [Fact]
    public void Terminal_days_null_is_an_explicit_value_and_absence_leaves_it_alone()
    {
        var withLimit = RetentionSettings.Defaults with { CodingTasks = new CodingTasksRetention(30) };
        using var clear = JsonDocument.Parse("""{"coding_tasks":{"terminal_days":null}}""");
        using var other = JsonDocument.Parse("""{"events":{"days":10}}""");
        Assert.True(RetentionPatch.TryParse(clear.RootElement, out var clearPatch, out _));
        Assert.True(RetentionPatch.TryParse(other.RootElement, out var otherPatch, out _));

        Assert.Null(clearPatch.ApplyTo(withLimit).CodingTasks.TerminalDays);
        Assert.Equal(30, otherPatch.ApplyTo(withLimit).CodingTasks.TerminalDays);
        Assert.Equal(10, otherPatch.ApplyTo(withLimit).Events.Days);
    }

    [Fact]
    public void Summary_days_defaults_to_forever_is_bounded_and_a_new_limit_is_more_aggressive()
    {
        var current = RetentionSettings.Defaults;
        using var set = JsonDocument.Parse("""{"memory":{"summary_days":90}}""");
        using var tooSmall = JsonDocument.Parse("""{"memory":{"summary_days":0}}""");
        Assert.True(RetentionPatch.TryParse(set.RootElement, out var patch, out _));
        Assert.True(RetentionPatch.TryParse(tooSmall.RootElement, out var invalidPatch, out _));

        var next = patch.ApplyTo(current);

        Assert.Null(current.Memory.SummaryDays);
        Assert.Equal(90, next.Memory.SummaryDays);
        Assert.Null(RetentionBounds.FirstInvalidField(next));
        Assert.Equal("memory.summary_days", RetentionBounds.FirstInvalidField(invalidPatch.ApplyTo(current)));
        Assert.True(next.IsMoreAggressiveThan(current));
        Assert.False(current.IsMoreAggressiveThan(next));
        Assert.Equal(["memory.summary_days"], next.ChangedIds(current));
    }

    [Fact]
    public void Only_a_smaller_limit_or_a_new_finished_task_limit_is_more_aggressive()
    {
        var current = RetentionSettings.Defaults;

        Assert.False(current.IsMoreAggressiveThan(current));
        Assert.True((current with { Events = current.Events with { Days = 29 } }).IsMoreAggressiveThan(current));
        Assert.True((current with { Events = current.Events with { MaxTotalMb = 199 } }).IsMoreAggressiveThan(current));
        Assert.True((current with { FailureMemory = current.FailureMemory with { MaxRows = 9_999 } }).IsMoreAggressiveThan(current));
        Assert.True((current with { CodingTasks = new CodingTasksRetention(365) }).IsMoreAggressiveThan(current));
        Assert.False((current with { Events = current.Events with { Days = 31 } }).IsMoreAggressiveThan(current));
        Assert.False((current with { AgentActivity = new AgentActivityRetention(1000, 500) }).IsMoreAggressiveThan(current));

        var limited = current with { CodingTasks = new CodingTasksRetention(30) };
        Assert.False(current.IsMoreAggressiveThan(limited));
        Assert.False((limited with { CodingTasks = new CodingTasksRetention(60) }).IsMoreAggressiveThan(limited));
        Assert.True((limited with { CodingTasks = new CodingTasksRetention(10) }).IsMoreAggressiveThan(limited));
    }

    [Fact]
    public void ChangedIds_lists_only_the_fields_that_differ()
    {
        var current = RetentionSettings.Defaults;
        var next = current with { Events = current.Events with { Days = 7 }, CodingTasks = new CodingTasksRetention(90) };

        Assert.Equal(["events.days", "coding_tasks.terminal_days"], next.ChangedIds(current));
    }

    [Fact]
    public void A_missing_file_means_the_defaults_without_an_error()
    {
        var store = new RetentionSettingsStore(FilePath);

        Assert.Equal(RetentionSettings.Defaults, store.Current);
        Assert.Null(store.LoadError);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Save_persists_atomically_and_a_new_store_reads_it_back()
    {
        var store = new RetentionSettingsStore(FilePath);
        var next = RetentionSettings.Defaults with
        {
            Events = new EventsRetention(7, 50),
            CodingTasks = new CodingTasksRetention(45),
        };

        store.Save(next);

        Assert.Equal(next, store.Current);
        Assert.Equal(next, new RetentionSettingsStore(FilePath).Current);
        Assert.Equal(FilePath, Assert.Single(Directory.GetFiles(_dir)));
    }

    [Fact]
    public void Save_refuses_an_invalid_configuration_and_keeps_the_previous_one()
    {
        var store = new RetentionSettingsStore(FilePath);
        var bad = RetentionSettings.Defaults with { FailureMemory = new FailureMemoryRetention(0, 10) };

        var error = Assert.Throws<ArgumentException>(() => store.Save(bad));

        Assert.StartsWith("failure_memory.days", error.Message, StringComparison.Ordinal);
        Assert.Equal(RetentionSettings.Defaults, store.Current);
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"events":{"days":0,"max_total_mb":200},"agent_activity":{"max_groups":100,"max_runs_per_group":50},"failure_memory":{"days":180,"max_rows":10000},"coding_tasks":{}}""")]
    public void A_damaged_or_out_of_range_file_falls_back_to_the_most_conservative_values_and_reports_a_fixed_code(string content)
    {
        File.WriteAllText(FilePath, content);

        var store = new RetentionSettingsStore(FilePath);

        Assert.Equal(RetentionSettings.Conservative, store.Current);
        Assert.Equal(RetentionSettingsStore.FileInvalidCode, store.LoadError);
    }

    [Fact]
    public void The_conservative_configuration_is_every_upper_bound_with_no_finished_task_limit_and_deletes_nothing_extra()
    {
        var conservative = RetentionSettings.Conservative;

        Assert.Null(RetentionBounds.FirstInvalidField(conservative));
        Assert.All(RetentionBounds.All.Where(b => !b.Nullable), b => Assert.Equal(b.Max, conservative.Values().Single(v => v.Id == b.Id).Value));
        Assert.Null(conservative.CodingTasks.TerminalDays);
        Assert.False(conservative.IsMoreAggressiveThan(RetentionSettings.Defaults));
        Assert.True(RetentionSettings.Defaults.IsMoreAggressiveThan(conservative));
    }

    [Fact]
    public void A_save_after_a_damaged_file_clears_the_load_error_and_replaces_the_conservative_values()
    {
        File.WriteAllText(FilePath, "garbage");
        var store = new RetentionSettingsStore(FilePath);
        Assert.Equal(RetentionSettingsStore.FileInvalidCode, store.LoadError);

        store.Save(RetentionSettings.Defaults);

        Assert.Null(store.LoadError);
        Assert.Equal(RetentionSettings.Defaults, new RetentionSettingsStore(FilePath).Current);
    }

    [Fact]
    public void The_fingerprint_is_stable_and_changes_with_any_value()
    {
        var current = RetentionSettings.Defaults;

        Assert.Equal(current.Fingerprint(), (current with { }).Fingerprint());
        Assert.NotEqual(current.Fingerprint(), (current with { Events = current.Events with { Days = 31 } }).Fingerprint());
        Assert.NotEqual(current.Fingerprint(), (current with { CodingTasks = new CodingTasksRetention(30) }).Fingerprint());
    }

    private static (string Section, string Name) Split(string field)
    {
        var parts = field.Split('.');
        return (parts[0], parts[1]);
    }
}
