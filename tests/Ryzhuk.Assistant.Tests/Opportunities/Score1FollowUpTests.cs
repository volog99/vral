using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Missions;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// SCORE1 follow-ups, on the production composition: the services come out of the real DI container of the host (so a missing registration
/// shows here), the outcome comes from the real experiment close, the reads are counted on the call path that uses them.
/// </summary>
public sealed class Score1FollowUpTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);

    private const string SafeProfile = """{"profiles":{"service":{"taint":"none","class":"read","destination":"local","reversible":true,"scope":"none","approval_steps":1}}}""";

    private static OpportunityInput Input(string category = "service", string title = "Telegram bot per negozi") =>
        new(category, title, ["https://a.example/x", "https://b.example/y"], 50, 900, 0.5, 20, 30, 0.1, 1);

    // ---- (1) real profile source, (5) DI wiring ----

    [Fact]
    public async Task Ready_is_unreachable_without_a_profile_and_reachable_with_the_owners_profile_file()
    {
        await using var host = RunnerHost.Create(null);
        var service = host.Service<OpportunityService>();
        var row = service.Create(Input());

        var without = service.Card(row);
        Assert.False(without.Ready);
        Assert.Contains("data_risk_not_computable", without.Reasons);

        File.WriteAllText(Path.Combine(host.Root, CandidateProfileSource.FileName), SafeProfile);
        var with = service.Card(row);

        Assert.True(with.Ready, string.Join(",", with.Reasons));
        Assert.All(with.Evaluations, e => Assert.True(e.Computable));
        // Another category has no entry: still not ready.
        Assert.False(service.Card(service.Create(Input("other_cat", "Altro"))).Ready);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"profiles":[]}""")]
    [InlineData("""{"profiles":{"service":5}}""")]
    public async Task An_unreadable_profile_file_fails_closed(string content)
    {
        await using var host = RunnerHost.Create(null);
        var service = host.Service<OpportunityService>();
        var row = service.Create(Input());
        File.WriteAllText(Path.Combine(host.Root, CandidateProfileSource.FileName), content);

        Assert.False(service.Card(row).Ready);
    }

    [Fact]
    public async Task An_unrecognised_profile_value_is_not_computable_not_silently_safe()
    {
        await using var host = RunnerHost.Create(null);
        var service = host.Service<OpportunityService>();
        var row = service.Create(Input());
        File.WriteAllText(Path.Combine(host.Root, CandidateProfileSource.FileName), SafeProfile.Replace("\"read\"", "\"delete_everything\"", StringComparison.Ordinal));

        var card = service.Card(row);

        Assert.False(card.Ready);
        Assert.Contains("data_risk_not_computable", card.Reasons);
    }

    [Fact]
    public async Task The_container_wires_the_data_directory_config_into_the_service()
    {
        await using var host = RunnerHost.Create(null);
        var service = host.Service<OpportunityService>();
        var row = service.Create(Input());
        File.WriteAllText(Path.Combine(host.Root, CandidateProfileSource.FileName), SafeProfile);
        Assert.True(service.Card(row).Ready);

        // A threshold of 1 turns the same profile (ops risk 5) into a high-risk one: only possible if the service reads the data directory file.
        File.WriteAllText(Path.Combine(host.Root, CandidateCardConfigSource.FileName), """{"risk_threshold":1}""");
        var strict = service.Card(row);

        Assert.False(strict.Ready);
        Assert.Contains("ops_risk_high", strict.Reasons);
        Assert.IsType<CandidateCardConfigSource>(host.Service<CandidateCardConfigSource>());
        Assert.NotNull(host.Service<CandidateProfileSource>());
    }

    // ---- (2) production caller of RecordOutcome ----

    private sealed class Rig : IAsyncDisposable
    {
        private readonly RunnerHost _host;

        public Rig(IExperimentOpportunities? opportunities = null)
        {
            _host = RunnerHost.Create(null);
            Opportunities = _host.Service<OpportunityService>();
            Audit = _host.Service<AuditLedger>();
            var paths = _host.Service<AssistantDataPaths>();
            var ruleStore = new OwnerRuleStore(paths);
            Experiments = new OpportunityExperimentService(
                new OpportunityExperimentStore(paths), Audit, new TestClock(T0), new OwnerRuleEvaluator(ruleStore), new Mode(), new Goals(),
                opportunities ?? new OpportunityServiceExperimentOpportunities(Opportunities), new Lessons());
        }

        public OpportunityService Opportunities { get; }

        public OpportunityExperimentService Experiments { get; }

        public AuditLedger Audit { get; }

        public string Root => _host.Root;

        public T Service<T>() where T : notnull => _host.Service<T>();

        public Opportunity NewShortlisted(string category = "service", string title = "Telegram bot per negozi")
        {
            var row = Opportunities.Create(Input(category, title));
            return Opportunities.SetStatus(row.Id, OpportunityStatuses.Shortlisted);
        }

        public OpportunityExperiment Approved(string opportunityId)
        {
            var input = new ExperimentInput(
                "gol-000000000001", opportunityId, "Un mini-template si vende", "EUR incassati", 500, 100, T0.AddDays(30), ["Nessuna risposta"],
                [new ExperimentStep(0, "Preparare il template", "coding_cli", 0, "Il template compila", "none")]);
            return Experiments.Approve(Experiments.Propose(input, ExperimentActors.Assistant).Id, ExperimentActors.Owner);
        }

        public ValueTask DisposeAsync() => _host.DisposeAsync();
    }

    private sealed class Mode : IExperimentModeSource
    {
        public AutonomyMode Current => AutonomyMode.Supervised;
    }

    private sealed class Goals : IExperimentGoals
    {
        public bool Exists(string goalId) => true;
    }

    private sealed class Lessons : IExperimentLessonSink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }

        public void RecordFailure(string experimentId, string opportunityId, string code, string message)
        {
        }
    }

    [Fact]
    public async Task Closing_an_experiment_with_scale_records_a_success_that_moves_the_reliability_of_its_category()
    {
        await using var rig = new Rig();
        var row = rig.NewShortlisted();
        Assert.True(rig.Opportunities.Card(row).Get(CardDimensions.Reliability).InitialEstimate);
        var experiment = rig.Approved(row.Id);

        rig.Experiments.Close(experiment.Id, "scale", ExperimentActors.Owner);

        var reliability = rig.Opportunities.Card(rig.Opportunities.Get(row.Id)!).Get(CardDimensions.Reliability);
        Assert.False(reliability.InitialEstimate);
        Assert.Equal(100, reliability.Score);
        var outcome = Assert.Single(rig.Audit.ReadAll(), r => r.Action == "opportunity.outcome");
        Assert.Equal("ok", outcome.Outcome);
        Assert.Contains("category=service result=success", outcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closing_with_kill_records_a_failure_before_the_row_is_rejected()
    {
        await using var rig = new Rig();
        var row = rig.NewShortlisted();
        var experiment = rig.Approved(row.Id);

        rig.Experiments.Close(experiment.Id, "kill", ExperimentActors.Owner);

        Assert.Equal(OpportunityStatuses.Rejected, rig.Opportunities.Get(row.Id)!.Status);
        var outcome = Assert.Single(rig.Audit.ReadAll(), r => r.Action == "opportunity.outcome");
        Assert.Equal("fail", outcome.Outcome);
        Assert.Equal(0, rig.Opportunities.Card(rig.Opportunities.Get(row.Id)!).Get(CardDimensions.Reliability).Score);
        // The outcome of one category does not move another.
        Assert.True(rig.Opportunities.Card(rig.Opportunities.Create(Input("other_cat", "Altro"))).Get(CardDimensions.Reliability).InitialEstimate);
    }

    [Fact]
    public async Task A_register_that_cannot_record_the_outcome_does_not_block_the_close_or_the_kill()
    {
        await using var probe = new Rig();
        await using var rig = new Rig(new ThrowingOpportunities(probe.Opportunities));
        var row = probe.NewShortlisted();
        // The experiment lives in the rig whose register fails; the opportunity id only has to be known to it.
        var experiment = rig.Approved(row.Id);

        var closed = rig.Experiments.Close(experiment.Id, "kill", ExperimentActors.Owner);

        Assert.Equal("closed", closed.Status);
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action == "experiment.outcome_failed");
    }

    private sealed class ThrowingOpportunities(OpportunityService inner) : IExperimentOpportunities
    {
        public string? StatusOf(string opportunityId) => inner.Get(opportunityId)?.Status ?? "shortlisted";

        public void MarkExperimenting(string opportunityId)
        {
        }

        public void Reject(string opportunityId, string reason)
        {
        }

        public void RecordOutcome(string opportunityId, bool success) => throw new IOException("register down");
    }

    // ---- (3) the reliability window ----

    [Fact]
    public async Task Reliability_looks_at_the_most_recent_outcomes_only_and_does_not_depend_on_the_audit_volume()
    {
        await using var rig = new Rig();
        File.WriteAllText(Path.Combine(rig.Root, CandidateCardConfigSource.FileName), """{"reliability_window":3}""");
        var row = rig.NewShortlisted();
        for (var i = 0; i < 4; i++)
        {
            rig.Opportunities.RecordOutcome(row.Id, success: false);
        }

        for (var i = 0; i < 3; i++)
        {
            rig.Opportunities.RecordOutcome(row.Id, success: true);
        }

        Assert.Equal(100, rig.Opportunities.Card(row).Get(CardDimensions.Reliability).Score);

        // The history is the outcomes table, not a window over the audit file: dropping the whole ledger changes nothing.
        var auditPath = rig.Service<AssistantDataPaths>().AuditLogPath;
        File.Delete(auditPath);
        File.WriteAllText(auditPath, "");
        Assert.Equal(100, rig.Opportunities.Card(row).Get(CardDimensions.Reliability).Score);

        // A wider window sees the older failures too (3 of 7).
        File.WriteAllText(Path.Combine(rig.Root, CandidateCardConfigSource.FileName), """{"reliability_window":100}""");
        Assert.Equal(43, rig.Opportunities.Card(row).Get(CardDimensions.Reliability).Score);
    }

    [Fact]
    public async Task The_shipped_window_is_100_outcomes()
    {
        await using var rig = new Rig();
        var row = rig.NewShortlisted();
        for (var i = 0; i < 150; i++)
        {
            rig.Opportunities.RecordOutcome(row.Id, success: i >= 50);
        }

        // The oldest 50 failures aged out: the last 100 all succeeded.
        Assert.Equal(CandidateCardConfig.DefaultReliabilityWindow, 100);
        Assert.Equal(100, rig.Opportunities.Card(row).Get(CardDimensions.Reliability).Score);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("2.5")]
    [InlineData("1000000000000")]
    [InlineData("\"ten\"")]
    public async Task An_invalid_window_fails_closed(string window)
    {
        await using var rig = new Rig();
        var row = rig.NewShortlisted();
        File.WriteAllText(Path.Combine(rig.Root, CandidateCardConfigSource.FileName), "{\"reliability_window\":" + window + "}");

        var card = rig.Opportunities.Card(row);

        Assert.False(card.Ready);
        Assert.Equal("config_unreadable", card.ConfigError);
    }

    [Fact]
    public async Task A_failing_audit_write_rolls_the_outcome_back()
    {
        await using var rig = new Rig();
        var row = rig.NewShortlisted();
        var auditPath = rig.Service<AssistantDataPaths>().AuditLogPath;
        TestDirectories.ReplaceFileWithDirectory(auditPath);

        Assert.ThrowsAny<Exception>(() => rig.Opportunities.RecordOutcome(row.Id, success: true));

        Directory.Delete(auditPath);
        File.WriteAllText(auditPath, "");
        Assert.True(rig.Opportunities.Card(row).Get(CardDimensions.Reliability).InitialEstimate);
    }

    // ---- (4) per-request reads ----

    internal sealed class CountingConfig(AssistantDataPaths paths) : CandidateCardConfigSource(paths)
    {
        public int Reads { get; set; }

        public override CandidateCardConfigResult Resolve()
        {
            Reads++;
            return base.Resolve();
        }
    }

    internal sealed class CountingProfiles(AssistantDataPaths paths) : CandidateProfileSource(paths)
    {
        public int Reads { get; set; }

        public override IReadOnlyDictionary<string, CandidateRiskProfile>? Resolve()
        {
            Reads++;
            return base.Resolve();
        }
    }

    internal sealed class CountingStore(AssistantDataPaths paths) : OpportunityStore(paths)
    {
        public List<string> Queries { get; } = [];

        public override OutcomeHistory OutcomeHistory(string category, int window)
        {
            Queries.Add(category);
            return base.OutcomeHistory(category, window);
        }
    }

    [Fact]
    public async Task A_card_session_reads_the_config_the_profiles_and_each_category_history_once()
    {
        await using var host = RunnerHost.Create(null);
        var paths = host.Service<AssistantDataPaths>();
        var (config, profiles, store) = (new CountingConfig(paths), new CountingProfiles(paths), new CountingStore(paths));
        var service = new OpportunityService(store, host.Service<AuditLedger>(), TimeProvider.System, [new OpportunityLegalityFloor()], config, profiles);
        var rows = new[] { "service", "service", "service", "other_cat", "other_cat" }.Select((category, i) => service.Create(Input(category, "Candidato " + i))).ToList();
        (config.Reads, profiles.Reads) = (0, 0);
        store.Queries.Clear();

        var session = service.BeginCards();
        var cards = rows.Select(r => service.Card(r, session: session)).ToList();

        Assert.Equal(5, cards.Count);
        Assert.Equal(1, config.Reads);
        Assert.Equal(1, profiles.Reads);
        Assert.Equal(["service", "other_cat"], store.Queries);

        // Without a session every card reads again (the baseline the session removes).
        service.Card(rows[0]);
        service.Card(rows[1]);
        Assert.Equal(3, config.Reads);
    }
}
