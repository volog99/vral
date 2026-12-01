using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Tests.Commercial;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Retention;

/// <summary>TASK-047b: "commercial_prospects" is a managed retention category (default 180 days): the prospects and drafts of experiments closed longer ago go; offers, events and budget entries stay.</summary>
public sealed class CommercialRetentionTests : IDisposable
{
    private readonly CommercialFixture _f = new();
    private readonly RetentionSettingsStore _settings;

    public CommercialRetentionTests() => _settings = new RetentionSettingsStore(_f.Paths);

    public void Dispose() => _f.Dispose();

    private RetentionCenter NewCenter()
    {
        var activity = new SqliteAgentActivityStore(Path.Combine(_f.Root, "agent-activity.db"), _f.Clock, _settings);
        var options = new AgentActivityOptions { DatabasePath = Path.Combine(_f.Root, "agent-activity.db"), PriceListPath = Path.Combine(_f.Root, "agent-pricing.json") };
        var events = new EventLogStore(_f.Paths.EventsDirectory, CodingTaskRedactor.Default, clock: _f.Clock, retention: _settings);
        var failures = new FailureMemoryStore(_f.Paths, CodingTaskRedactor.Default, null, _f.Clock, _settings);
        return new RetentionCenter(_settings, events, activity, failures, new SqliteCodingTaskStore(_f.Paths, _f.Clock), new MemoryStore(_f.Paths), new CodingTaskPaths(_f.Paths), _f.Audit, new AssistantEventBus(), () => false, options, _f.Clock, commercial: _f.Store);
    }

    [Fact]
    public void Describe_lists_the_category_with_the_180_day_default_and_an_italian_explanation()
    {
        var category = NewCenter().Describe().Categories.Single(c => c.Id == "commercial_prospects");

        Assert.True(RetentionCategories.IsManaged("commercial_prospects"));
        Assert.Equal("Contatti commerciali", category.Title);
        Assert.Contains("180", category.Spiegazione, StringComparison.Ordinal);
        Assert.Contains("identificativi", category.Spiegazione, StringComparison.Ordinal);
        var field = Assert.Single(category.Fields);
        Assert.Equal("commercial_prospects.days", field.Id);
        Assert.Equal(180, field.Value);
        Assert.Equal(180, RetentionSettings.Defaults.Commercial.Days);
        Assert.Null(RetentionSettings.Conservative.Commercial.Days);
    }

    [Fact]
    public void The_automatic_run_applies_the_production_default_and_keeps_everything_when_cleared()
    {
        var (closed, offer, prospect, draft) = _f.Seed();
        _f.Experiments.Close(closed.Id, "kill", ExperimentActors.Owner);
        var center = NewCenter();

        _f.Clock.Advance(TimeSpan.FromDays(100));
        Assert.Equal(0, center.RunAutomatic().CommercialDeleted); // closed 100 days ago: inside the window
        Assert.NotNull(_f.Store.GetProspect(prospect.Id));

        _f.Clock.Advance(TimeSpan.FromDays(90));
        _settings.Save(RetentionSettings.Defaults with { Commercial = new CommercialRetention(null) });
        Assert.Equal(0, center.RunAutomatic().CommercialDeleted);
        Assert.NotNull(_f.Store.GetDraft(draft.Id));

        _settings.Save(RetentionSettings.Defaults);
        var summary = center.RunAutomatic();
        Assert.Equal(2, summary.CommercialDeleted);
        Assert.Null(_f.Store.GetProspect(prospect.Id));
        Assert.Null(_f.Store.GetDraft(draft.Id));
        Assert.Equal(offer.Id, _f.Store.GetOffer(offer.Id)!.Id);
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "retention.applied" && r.Detail.Contains("commercial_deleted", StringComparison.Ordinal));
        Assert.DoesNotContain(CommercialFixture.ProspectName, _f.AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_explicit_purge_counts_first_deletes_on_request_and_audits_it()
    {
        var (closed, _, prospect, _) = _f.Seed();
        _f.Experiments.Close(closed.Id, "keep", ExperimentActors.Owner);
        _f.Clock.Advance(TimeSpan.FromDays(30));
        var cutoff = _f.Clock.GetUtcNow().AddDays(-10);
        var center = NewCenter();

        var dry = center.Purge("commercial_prospects", cutoff, dryRun: true);
        Assert.Null(dry.ErrorCode);
        Assert.Equal(2, dry.MatchedCount);
        Assert.NotNull(_f.Store.GetProspect(prospect.Id));

        var real = center.Purge("commercial_prospects", cutoff, dryRun: false);
        Assert.Equal(2, real.DeletedCount);
        Assert.Null(_f.Store.GetProspect(prospect.Id));
        Assert.Contains(_f.Audit.ReadAll(), r => r.Action == "retention.purged" && r.Detail.Contains("commercial_prospects", StringComparison.Ordinal));
    }

    [Fact]
    public void A_retention_file_written_before_the_commercial_section_loads_with_the_default()
    {
        File.WriteAllText(
            _f.Paths.RetentionSettingsPath,
            """{"events":{"days":45,"max_total_mb":200},"agent_activity":{"max_groups":100,"max_runs_per_group":50},"failure_memory":{"days":180,"max_rows":10000},"coding_tasks":{"terminal_days":null},"memory":{"summary_days":null},"agent_messages":{"days":30},"research":{"days":90}}""");

        var reloaded = new RetentionSettingsStore(_f.Paths);

        Assert.Null(reloaded.LoadError);
        Assert.Equal(180, reloaded.Current.Commercial.Days);
        Assert.Equal(45, reloaded.Current.Events.Days);
    }

    [Theory]
    [InlineData("""{"commercial_prospects":{"days":30}}""", true)]
    [InlineData("""{"commercial_prospects":{"days":null}}""", true)]
    [InlineData("""{"commercial_prospects":{"months":3}}""", false)]
    [InlineData("""{"commercial_prospects":{"days":"30"}}""", false)]
    public void The_patch_parser_knows_the_new_field_and_rejects_the_rest(string json, bool accepted)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);

        Assert.Equal(accepted, RetentionPatch.TryParse(document.RootElement, out var patch, out var invalid));
        if (accepted)
        {
            Assert.True(patch.CommercialDaysSet);
            Assert.Null(invalid);
        }
        else
        {
            Assert.DoesNotContain("months", invalid ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_range_is_enforced_like_the_other_day_fields()
    {
        var center = NewCenter();

        Assert.Null(center.PlanUpdate(new RetentionPatch { CommercialDaysSet = true, CommercialDays = 3650 }).InvalidField);
        Assert.Equal("commercial_prospects.days", center.PlanUpdate(new RetentionPatch { CommercialDaysSet = true, CommercialDays = 0 }).InvalidField);
        Assert.Equal("commercial_prospects.days", center.PlanUpdate(new RetentionPatch { CommercialDaysSet = true, CommercialDays = 3651 }).InvalidField);
    }
}
