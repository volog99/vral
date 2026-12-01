using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Retention;

/// <summary>Event history: day files older than <see cref="Days"/> are deleted, then the oldest while the total exceeds <see cref="MaxTotalMb"/>.</summary>
public sealed record EventsRetention(int Days, int MaxTotalMb);

/// <summary>Agent activity report: how many task groups, and how many runs per group, the report shows.</summary>
public sealed record AgentActivityRetention(int MaxGroups, int MaxRunsPerGroup);

/// <summary>Failure memory: rows not seen for <see cref="Days"/> are deleted, then the least recently seen beyond <see cref="MaxRows"/>.</summary>
public sealed record FailureMemoryRetention(int Days, int MaxRows);

/// <summary>Coding tasks: <see cref="TerminalDays"/> null keeps finished tasks forever, otherwise finished tasks older than that are deleted with their folders.</summary>
public sealed record CodingTasksRetention(int? TerminalDays);

/// <summary>Working memory (TASK-043a): <see cref="SummaryDays"/> null keeps session summaries forever, otherwise summaries last written longer ago are deleted. Decisions and preferences are never deleted.</summary>
public sealed record MemoryRetention(int? SummaryDays);

/// <summary>Agent messages (TASK-046a): <see cref="Days"/> null keeps the registry forever, otherwise messages older than that are deleted.</summary>
public sealed record AgentMessagesRetention(int? Days);

/// <summary>Research (AUDITFIX2): <see cref="Days"/> null keeps runs, sources and quarantine files forever, otherwise runs finished longer ago are deleted with their sources and unreferenced quarantine files.</summary>
public sealed record ResearchRetention(int? Days);

/// <summary>Commercial prospects (TASK-047b): <see cref="Days"/> null keeps prospects and drafts forever, otherwise those of experiments closed longer ago are deleted. Offers, events and budget entries are kept.</summary>
public sealed record CommercialRetention(int? Days);

/// <summary>
/// The one retention configuration (TASK-031). The defaults are exactly the behaviour before the retention centre existed
/// (events 30 days / 200 MB, activity 100 groups / 50 runs, failure memory 180 days / 10 000 rows, coding tasks kept forever),
/// so nothing changes until the owner configures something. The stores take their built-in defaults from these constants.
/// </summary>
public sealed record RetentionSettings(
    EventsRetention Events,
    AgentActivityRetention AgentActivity,
    FailureMemoryRetention FailureMemory,
    CodingTasksRetention CodingTasks,
    MemoryRetention Memory,
    AgentMessagesRetention AgentMessages,
    ResearchRetention Research,
    CommercialRetention Commercial)
{
    public const int DefaultEventsDays = 30;
    public const int DefaultEventsMaxTotalMb = 200;
    public const int DefaultAgentActivityMaxGroups = 100;
    public const int DefaultAgentActivityMaxRunsPerGroup = 50;
    public const int DefaultFailureMemoryDays = 180;
    public const int DefaultFailureMemoryMaxRows = 10_000;
    public const int DefaultAgentMessagesDays = 90;
    public const int DefaultResearchDays = 90;
    public const int DefaultCommercialDays = 180;

    public static RetentionSettings Defaults { get; } = new(
        new EventsRetention(DefaultEventsDays, DefaultEventsMaxTotalMb),
        new AgentActivityRetention(DefaultAgentActivityMaxGroups, DefaultAgentActivityMaxRunsPerGroup),
        new FailureMemoryRetention(DefaultFailureMemoryDays, DefaultFailureMemoryMaxRows),
        new CodingTasksRetention(null),
        new MemoryRetention(null),
        new AgentMessagesRetention(DefaultAgentMessagesDays),
        new ResearchRetention(DefaultResearchDays),
        new CommercialRetention(DefaultCommercialDays));

    /// <summary>
    /// The configuration that deletes the least: every field at its upper bound, no limit on finished coding tasks. It applies
    /// while <c>retention.json</c> cannot be trusted (fail safe: an unreadable file must never make the assistant delete more).
    /// </summary>
    public static RetentionSettings Conservative { get; } = new(
        new EventsRetention(RetentionBounds.For(RetentionFields.EventsDays).Max, RetentionBounds.For(RetentionFields.EventsMaxTotalMb).Max),
        new AgentActivityRetention(RetentionBounds.For(RetentionFields.AgentActivityMaxGroups).Max, RetentionBounds.For(RetentionFields.AgentActivityMaxRunsPerGroup).Max),
        new FailureMemoryRetention(RetentionBounds.For(RetentionFields.FailureMemoryDays).Max, RetentionBounds.For(RetentionFields.FailureMemoryMaxRows).Max),
        new CodingTasksRetention(null),
        new MemoryRetention(null),
        new AgentMessagesRetention(null),
        new ResearchRetention(null),
        new CommercialRetention(null));

    /// <summary>A short stable digest of every value; binds an approval to the configuration it was planned against.</summary>
    public string Fingerprint() =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join(';', Values().Select(static v => v.Id + '=' + (v.Value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null"))))));

    /// <summary>The id and current value of every field, in a stable order.</summary>
    public IReadOnlyList<(string Id, int? Value)> Values() =>
    [
        (RetentionFields.EventsDays, Events.Days),
        (RetentionFields.EventsMaxTotalMb, Events.MaxTotalMb),
        (RetentionFields.AgentActivityMaxGroups, AgentActivity.MaxGroups),
        (RetentionFields.AgentActivityMaxRunsPerGroup, AgentActivity.MaxRunsPerGroup),
        (RetentionFields.FailureMemoryDays, FailureMemory.Days),
        (RetentionFields.FailureMemoryMaxRows, FailureMemory.MaxRows),
        (RetentionFields.CodingTasksTerminalDays, CodingTasks.TerminalDays),
        (RetentionFields.MemorySummaryDays, Memory.SummaryDays),
        (RetentionFields.AgentMessagesDays, AgentMessages.Days),
        (RetentionFields.ResearchDays, Research.Days),
        (RetentionFields.CommercialDays, Commercial.Days),
    ];

    /// <summary>
    /// A configuration read from disk or from an approval payload written before the working memory existed has no <c>memory</c>
    /// section: it gets the default (summaries kept forever) instead of being rejected.
    /// </summary>
    public RetentionSettings WithMemoryDefault() => Memory is null ? this with { Memory = Defaults.Memory } : this;

    /// <summary>Same for a file or payload written before the agent-message registry existed (TASK-046a): no <c>agent_messages</c> section gets the 90-day default.</summary>
    public RetentionSettings WithAgentMessagesDefault() => AgentMessages is null ? this with { AgentMessages = Defaults.AgentMessages } : this;

    /// <summary>Every section a file or payload written by an older version may lack gets its default.</summary>
    public RetentionSettings WithMissingSectionDefaults() => WithMemoryDefault().WithAgentMessagesDefault().WithResearchDefault().WithCommercialDefault();

    /// <summary>Same for a file or payload written before research retention existed (AUDITFIX2): no <c>research</c> section gets the 90-day default.</summary>
    public RetentionSettings WithResearchDefault() => Research is null ? this with { Research = Defaults.Research } : this;

    /// <summary>Same for a file or payload written before the commercial cycle existed (TASK-047b): no <c>commercial_prospects</c> section gets the 180-day default.</summary>
    public RetentionSettings WithCommercialDefault() => Commercial is null ? this with { Commercial = Defaults.Commercial } : this;

    /// <summary>Ids of the fields whose value differs from <paramref name="other"/>.</summary>
    public IReadOnlyList<string> ChangedIds(RetentionSettings other)
    {
        var before = other.Values();
        return Values().Where((v, i) => v.Value != before[i].Value).Select(static v => v.Id).ToList();
    }

    /// <summary>
    /// True when this configuration would delete more than <paramref name="current"/> does: a smaller limit, or a finished-task
    /// limit where there was none. Widening a limit (or removing the coding-task limit) is never more aggressive.
    /// </summary>
    public bool IsMoreAggressiveThan(RetentionSettings current)
    {
        var before = current.Values();
        var after = Values();
        for (var i = 0; i < after.Count; i++)
        {
            var (_, now) = after[i];
            var was = before[i].Value;
            if (now is { } n && (was is null || n < was.Value))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Stable ids of the configurable fields (used in API errors, audit and events).</summary>
public static class RetentionFields
{
    public const string EventsDays = "events.days";
    public const string EventsMaxTotalMb = "events.max_total_mb";
    public const string AgentActivityMaxGroups = "agent_activity.max_groups";
    public const string AgentActivityMaxRunsPerGroup = "agent_activity.max_runs_per_group";
    public const string FailureMemoryDays = "failure_memory.days";
    public const string FailureMemoryMaxRows = "failure_memory.max_rows";
    public const string CodingTasksTerminalDays = "coding_tasks.terminal_days";
    public const string MemorySummaryDays = "memory.summary_days";
    public const string AgentMessagesDays = "agent_messages.days";
    public const string ResearchDays = "research.days";
    public const string CommercialDays = "commercial_prospects.days";
}

/// <summary>The accepted range of one field. <see cref="Nullable"/>: null is a valid value (keep forever).</summary>
public sealed record RetentionBound(string Id, int Min, int Max, bool Nullable);

/// <summary>Bounds of every field and the validation of a whole configuration.</summary>
public static class RetentionBounds
{
    public static IReadOnlyList<RetentionBound> All { get; } =
    [
        new(RetentionFields.EventsDays, 1, 3650, false),
        new(RetentionFields.EventsMaxTotalMb, 10, 100_000, false),
        new(RetentionFields.AgentActivityMaxGroups, 1, 1000, false),
        new(RetentionFields.AgentActivityMaxRunsPerGroup, 1, 500, false),
        new(RetentionFields.FailureMemoryDays, 1, 3650, false),
        new(RetentionFields.FailureMemoryMaxRows, 1, 1_000_000, false),
        new(RetentionFields.CodingTasksTerminalDays, 1, 3650, true),
        new(RetentionFields.MemorySummaryDays, 1, 3650, true),
        new(RetentionFields.AgentMessagesDays, 1, 3650, true),
        new(RetentionFields.ResearchDays, 1, 3650, true),
        new(RetentionFields.CommercialDays, 1, 3650, true),
    ];

    public static RetentionBound For(string id) => All.Single(b => string.Equals(b.Id, id, StringComparison.Ordinal));

    /// <summary>The id of the first field out of range, or null when the whole configuration is valid.</summary>
    public static string? FirstInvalidField(RetentionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var (id, value) in settings.Values())
        {
            var bound = For(id);
            if (value is null ? !bound.Nullable : value < bound.Min || value > bound.Max)
            {
                return id;
            }
        }

        return null;
    }
}

/// <summary>
/// A full or partial update of the configuration. A field that is <c>null</c> is left as it is; the finished-task limit has an
/// explicit "set" flag because null is also a real value there (keep forever).
/// </summary>
public sealed record RetentionPatch
{
    public int? EventsDays { get; init; }

    public int? EventsMaxTotalMb { get; init; }

    public int? AgentActivityMaxGroups { get; init; }

    public int? AgentActivityMaxRunsPerGroup { get; init; }

    public int? FailureMemoryDays { get; init; }

    public int? FailureMemoryMaxRows { get; init; }

    public bool CodingTasksTerminalDaysSet { get; init; }

    public int? CodingTasksTerminalDays { get; init; }

    public bool MemorySummaryDaysSet { get; init; }

    public int? MemorySummaryDays { get; init; }

    public bool AgentMessagesDaysSet { get; init; }

    public int? AgentMessagesDays { get; init; }

    public bool ResearchDaysSet { get; init; }

    public int? ResearchDays { get; init; }

    public bool CommercialDaysSet { get; init; }

    public int? CommercialDays { get; init; }

    public RetentionSettings ApplyTo(RetentionSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return new RetentionSettings(
            new EventsRetention(EventsDays ?? current.Events.Days, EventsMaxTotalMb ?? current.Events.MaxTotalMb),
            new AgentActivityRetention(AgentActivityMaxGroups ?? current.AgentActivity.MaxGroups, AgentActivityMaxRunsPerGroup ?? current.AgentActivity.MaxRunsPerGroup),
            new FailureMemoryRetention(FailureMemoryDays ?? current.FailureMemory.Days, FailureMemoryMaxRows ?? current.FailureMemory.MaxRows),
            new CodingTasksRetention(CodingTasksTerminalDaysSet ? CodingTasksTerminalDays : current.CodingTasks.TerminalDays),
            new MemoryRetention(MemorySummaryDaysSet ? MemorySummaryDays : current.Memory.SummaryDays),
            new AgentMessagesRetention(AgentMessagesDaysSet ? AgentMessagesDays : current.AgentMessages.Days),
            new ResearchRetention(ResearchDaysSet ? ResearchDays : current.Research.Days),
            new CommercialRetention(CommercialDaysSet ? CommercialDays : current.Commercial.Days));
    }

    /// <summary>
    /// Strict parse of the request body: an object with the optional sections <c>events</c>, <c>agent_activity</c>,
    /// <c>failure_memory</c>, <c>coding_tasks</c>, <c>memory</c>, <c>agent_messages</c>, <c>research</c>, <c>commercial_prospects</c>. Anything unknown, of the wrong type or non-integer is rejected and the
    /// offending field id is returned (never the value). Range checks are done on the resulting configuration, not here.
    /// </summary>
    public static bool TryParse(JsonElement body, out RetentionPatch patch, out string? invalidField)
    {
        patch = new RetentionPatch();
        invalidField = null;
        if (body.ValueKind != JsonValueKind.Object)
        {
            invalidField = "body";
            return false;
        }

        int? eventsDays = null, eventsMb = null, groups = null, runs = null, failureDays = null, failureRows = null, terminalDays = null, summaryDays = null, messageDays = null, researchDays = null, commercialDays = null;
        var terminalSet = false;
        var summarySet = false;
        var messagesSet = false;
        var researchSet = false;
        var commercialSet = false;

        foreach (var section in body.EnumerateObject())
        {
            if (section.Value.ValueKind != JsonValueKind.Object)
            {
                invalidField = SafeName(section.Name);
                return false;
            }

            foreach (var field in section.Value.EnumerateObject())
            {
                var id = section.Name + "." + field.Name;
                var nullableValue = field.Value.ValueKind == JsonValueKind.Null;
                if (!nullableValue && !(field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out _)))
                {
                    invalidField = IsKnown(id) ? id : SafeName(section.Name);
                    return false;
                }

                int? value = nullableValue ? null : field.Value.GetInt32();
                switch (id)
                {
                    case RetentionFields.EventsDays when value is not null: eventsDays = value; break;
                    case RetentionFields.EventsMaxTotalMb when value is not null: eventsMb = value; break;
                    case RetentionFields.AgentActivityMaxGroups when value is not null: groups = value; break;
                    case RetentionFields.AgentActivityMaxRunsPerGroup when value is not null: runs = value; break;
                    case RetentionFields.FailureMemoryDays when value is not null: failureDays = value; break;
                    case RetentionFields.FailureMemoryMaxRows when value is not null: failureRows = value; break;
                    case RetentionFields.CodingTasksTerminalDays: terminalDays = value; terminalSet = true; break;
                    case RetentionFields.MemorySummaryDays: summaryDays = value; summarySet = true; break;
                    case RetentionFields.AgentMessagesDays: messageDays = value; messagesSet = true; break;
                    case RetentionFields.ResearchDays: researchDays = value; researchSet = true; break;
                    case RetentionFields.CommercialDays: commercialDays = value; commercialSet = true; break;
                    default:
                        invalidField = IsKnown(id) ? id : SafeName(section.Name);
                        return false;
                }
            }
        }

        patch = new RetentionPatch
        {
            EventsDays = eventsDays,
            EventsMaxTotalMb = eventsMb,
            AgentActivityMaxGroups = groups,
            AgentActivityMaxRunsPerGroup = runs,
            FailureMemoryDays = failureDays,
            FailureMemoryMaxRows = failureRows,
            CodingTasksTerminalDays = terminalDays,
            CodingTasksTerminalDaysSet = terminalSet,
            MemorySummaryDays = summaryDays,
            MemorySummaryDaysSet = summarySet,
            AgentMessagesDays = messageDays,
            AgentMessagesDaysSet = messagesSet,
            ResearchDays = researchDays,
            ResearchDaysSet = researchSet,
            CommercialDays = commercialDays,
            CommercialDaysSet = commercialSet,
        };
        return true;
    }

    private static bool IsKnown(string id) => RetentionBounds.All.Any(b => string.Equals(b.Id, id, StringComparison.Ordinal));

    /// <summary>The section name when it is one of ours, otherwise a fixed word: an unknown name from the request is never echoed.</summary>
    private static string SafeName(string section) =>
        RetentionBounds.All.Any(b => b.Id.StartsWith(section + ".", StringComparison.Ordinal)) ? section : "body";
}
