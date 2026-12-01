using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>SCORE1: the six-evaluation candidate card, its risk filter, config and audit trail (production defaults unless stated).</summary>
public sealed class CandidateCardTests : IDisposable
{
    private static readonly CandidateCardConfigResult Prod = new(CandidateCardConfig.Default, null);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-card-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public CandidateCardTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static CardEstimate E(int score, string source = "test") => new(score, source);

    private static CandidateCard Eval(CardEstimate? value = null, OutcomeHistory? history = null, CardEstimate? data = null, CardEstimate? ops = null,
        CardEstimate? cost = null, CardEstimate? effort = null, CandidateCardConfigResult? config = null) =>
        CandidateCardEvaluator.Evaluate(value ?? E(95), history ?? new OutcomeHistory(9, 1), "service", data ?? E(10), ops ?? E(10), cost ?? E(10), effort ?? E(10), config ?? Prod);

    private static CandidateRiskProfile Profile(string taint = "none", string cls = "read", string dest = "local", bool reversible = true, string scope = "none", int steps = 1) =>
        new(taint, cls, dest, reversible, scope, steps);

    private OpportunityService Service() =>
        new(new OpportunityStore(_paths), new AuditLedger(_paths), TimeProvider.System, [new OpportunityLegalityFloor()], new CandidateCardConfigSource(_paths));

    private static OpportunityInput Input() => new("service", "Telegram bot per negozi", ["https://a.example/x", "https://b.example/y"], 50, 900, 0.5, 20, 30, 0.1, 1);

    [Fact]
    public void Production_defaults_are_threshold_70_with_signed_weights()
    {
        var d = CandidateCardConfig.Default;
        Assert.Equal(70, d.RiskThreshold);
        Assert.True(d.ValueWeight > 0 && d.ReliabilityWeight > 0 && d.CostWeight < 0 && d.OwnerEffortWeight < 0);
        Assert.True(d.IsValid);
        Assert.Equal(CandidateCardConfig.Default, new CandidateCardConfigSource(_paths).Resolve().Config);
        Assert.Null(new CandidateCardConfigSource(_paths).Resolve().Error);
    }

    [Fact]
    public void Card_has_the_six_evaluations_each_with_a_source()
    {
        var card = Eval();
        Assert.Equal(CardDimensions.All, card.Evaluations.Select(e => e.Name));
        Assert.All(card.Evaluations, e => Assert.False(string.IsNullOrWhiteSpace(e.Source)));
        Assert.True(card.Ready);
    }

    [Theory]
    [InlineData(70, 0, false)]
    [InlineData(100, 0, false)]
    [InlineData(0, 70, false)]
    [InlineData(69, 69, true)]
    public void High_risk_with_high_value_is_not_ready(int data, int ops, bool ready)
    {
        var card = Eval(value: E(100), data: E(data), ops: E(ops), history: new OutcomeHistory(100, 0));
        Assert.Equal(ready, card.Ready);
        Assert.Equal(ready, card.Reasons.Count == 0);
        if (!ready)
        {
            Assert.True(card.FinalScore > 50, "the score is high, yet the candidate is still blocked");
        }
    }

    [Fact]
    public void Evaluation_without_source_is_maximum_risk_and_not_ready()
    {
        var noData = Eval(data: new CardEstimate(0, null));
        Assert.Equal(100, noData.Get(CardDimensions.DataRisk).Score);
        Assert.False(noData.Get(CardDimensions.DataRisk).Computable);
        Assert.False(noData.Ready);
        Assert.Contains("data_risk_not_computable", noData.Reasons);

        var noOps = Eval(ops: new CardEstimate(0, " "));
        Assert.Equal(100, noOps.Get(CardDimensions.OpsRisk).Score);
        Assert.False(noOps.Ready);

        Assert.Equal(0, Eval(value: new CardEstimate(100, null)).Get(CardDimensions.Value).Score);
        Assert.Equal(100, Eval(effort: new CardEstimate(5, "")).Get(CardDimensions.OwnerEffort).Score);
        Assert.Equal(100, CandidateCardEvaluator.Evaluate(E(50), new OutcomeHistory(1, 1), "service", E(1), E(1), null, E(1), Prod).Get(CardDimensions.Cost).Score);
    }

    [Fact]
    public void No_history_gives_50_flagged_as_initial_estimate_and_history_gives_the_rate()
    {
        var fresh = Eval(history: new OutcomeHistory(0, 0)).Get(CardDimensions.Reliability);
        Assert.Equal(50, fresh.Score);
        Assert.True(fresh.InitialEstimate);
        Assert.Contains("initial estimate", fresh.Source, StringComparison.Ordinal);

        var known = Eval(history: new OutcomeHistory(3, 1)).Get(CardDimensions.Reliability);
        Assert.Equal(75, known.Score);
        Assert.False(known.InitialEstimate);

        var unreadable = CandidateCardEvaluator.Evaluate(E(50), null, "service", E(1), E(1), E(1), E(1), Prod).Get(CardDimensions.Reliability);
        Assert.Equal(0, unreadable.Score);
        Assert.False(unreadable.Computable);
    }

    [Fact]
    public void Final_score_rises_with_value_and_reliability_and_falls_with_cost_and_effort()
    {
        var baseline = Eval(value: E(50), history: new OutcomeHistory(1, 1), cost: E(50), effort: E(50)).FinalScore;
        Assert.True(Eval(value: E(80), history: new OutcomeHistory(1, 1), cost: E(50), effort: E(50)).FinalScore > baseline);
        Assert.True(Eval(value: E(50), history: new OutcomeHistory(3, 1), cost: E(50), effort: E(50)).FinalScore > baseline);
        Assert.True(Eval(value: E(50), history: new OutcomeHistory(1, 1), cost: E(80), effort: E(50)).FinalScore < baseline);
        Assert.True(Eval(value: E(50), history: new OutcomeHistory(1, 1), cost: E(50), effort: E(80)).FinalScore < baseline);
        Assert.InRange(Eval(value: E(100), history: new OutcomeHistory(1, 0), cost: E(0), effort: E(0)).FinalScore, 0, 100);
    }

    [Fact]
    public void Profile_derives_risks_and_unknown_values_are_not_computable()
    {
        Assert.Equal(0, CandidateCardEvaluator.DataRisk(Profile())!.Score);
        Assert.True(CandidateCardEvaluator.DataRisk(Profile("secret", "exec", "external"))!.Score >= 100);
        Assert.True(CandidateCardEvaluator.OpsRisk(Profile(cls: "exec", reversible: false, scope: "system"))!.Score >= 100);
        Assert.True(CandidateCardEvaluator.OpsRisk(Profile(reversible: false))!.Score > CandidateCardEvaluator.OpsRisk(Profile())!.Score);
        Assert.Null(CandidateCardEvaluator.DataRisk(null));
        Assert.Null(CandidateCardEvaluator.DataRisk(Profile(taint: "weird")));
        Assert.Null(CandidateCardEvaluator.OpsRisk(Profile(scope: "everywhere")));
        Assert.Equal(75, CandidateCardEvaluator.OwnerEffort(Profile(steps: 3))!.Score);
        Assert.Null(CandidateCardEvaluator.OwnerEffort(Profile(steps: -1)));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"risk_threshold\": \"high\"}")]
    [InlineData("{\"risk_threshold\": 101}")]
    [InlineData("{\"weights\": {\"value\": -1}}")]
    [InlineData("{\"weights\": {\"cost\": 0.5}}")]
    [InlineData("[]")]
    public void Unreadable_or_invalid_config_fails_closed(string json)
    {
        File.WriteAllText(Path.Combine(_root, CandidateCardConfigSource.FileName), json);
        var result = new CandidateCardConfigSource(_paths).Resolve();
        Assert.NotNull(result.Error);

        var card = Eval(config: result);
        Assert.False(card.Ready);
        Assert.Contains("config_unreadable", card.Reasons);
    }

    [Fact]
    public void Oversized_config_fails_closed_and_a_valid_one_overrides_defaults()
    {
        var file = Path.Combine(_root, CandidateCardConfigSource.FileName);
        File.WriteAllText(file, new string(' ', 5000));
        Assert.NotNull(new CandidateCardConfigSource(_paths).Resolve().Error);

        File.WriteAllText(file, "{\"risk_threshold\": 30, \"weights\": {\"value\": 1}}");
        var ok = new CandidateCardConfigSource(_paths).Resolve();
        Assert.Null(ok.Error);
        Assert.Equal(30, ok.Config.RiskThreshold);
        Assert.Equal(1, ok.Config.ValueWeight);
        Assert.Equal(CandidateCardConfig.Default.CostWeight, ok.Config.CostWeight);
        Assert.False(Eval(ops: E(30), config: ok).Ready);
    }

    [Fact]
    public void Service_card_for_a_register_row_uses_production_defaults_and_blocks_without_a_profile()
    {
        var service = Service();
        var row = service.Create(Input());
        var card = service.Card(row);
        Assert.Equal(CardDimensions.All, card.Evaluations.Select(e => e.Name));
        Assert.Equal(50, card.Get(CardDimensions.Reliability).Score);
        Assert.True(card.Get(CardDimensions.Reliability).InitialEstimate);
        Assert.Equal(10, card.Get(CardDimensions.OpsRisk).Score);
        Assert.False(card.Get(CardDimensions.DataRisk).Computable);
        Assert.False(card.Ready);

        var safe = service.Card(row, Profile());
        Assert.True(safe.Ready);
        Assert.False(service.Card(row, Profile("secret", "exec", "external")).Ready);
    }

    [Fact]
    public void Service_card_with_a_profile_of_unknown_scope_does_not_fall_back_to_the_register_risk()
    {
        var service = Service();
        var row = service.Create(Input() with { Risk = 0 });
        Assert.Equal(0, row.Risk);

        var card = service.Card(row, Profile(scope: "everywhere"));
        Assert.False(card.Get(CardDimensions.OpsRisk).Computable);
        Assert.Equal(100, card.Get(CardDimensions.OpsRisk).Score);
        Assert.False(card.Ready);
        Assert.Contains("ops_risk_not_computable", card.Reasons);
    }

    [Theory]
    [InlineData("{\"weights\": {\"value\": 1e308, \"reliability\": 1e308}}")]
    [InlineData("{\"weights\": {\"value\": 1e308}}")]
    [InlineData("{\"weights\": {\"reliability\": 11}}")]
    [InlineData("{\"weights\": {\"cost\": -1e308}}")]
    [InlineData("{\"weights\": {\"owner_effort\": -10.5}}")]
    public void Out_of_range_weights_are_unreadable_config_and_never_ready(string json)
    {
        File.WriteAllText(Path.Combine(_root, CandidateCardConfigSource.FileName), json);
        var result = new CandidateCardConfigSource(_paths).Resolve();
        Assert.Equal("config_unreadable", result.Error);

        var card = Eval(config: result);
        Assert.False(card.Ready);
        Assert.Contains("config_unreadable", card.Reasons);

        var service = Service();
        var served = service.Card(service.Create(Input()), Profile());
        Assert.False(served.Ready);
        Assert.True(double.IsFinite(served.FinalScore));
    }

    [Fact]
    public void Non_finite_final_score_is_not_ready_with_score_zero_and_never_throws()
    {
        var huge = new CandidateCardConfigResult(new CandidateCardConfig(70, 1e308, 1e308, -0.2, -0.1), null);
        var card = Eval(config: huge);
        Assert.Equal(0, card.FinalScore);
        Assert.False(card.Ready);
        Assert.Contains("score_not_finite", card.Reasons);
    }

    [Fact]
    public void Audit_stores_the_card_with_the_decision_and_the_outcome()
    {
        var service = Service();
        var row = service.Create(Input());
        service.SetStatus(row.Id, OpportunityStatuses.Shortlisted);
        service.RecordOutcome(row.Id, success: true);
        service.RecordOutcome(row.Id, success: false);
        service.Reject(row.Id, "no time");

        var audit = new AuditLedger(_paths).ReadAll();
        var cards = audit.Where(r => r.Action == "opportunity.card").ToList();
        Assert.Equal(2, cards.Count);
        Assert.Contains("decision=opportunity.status_changed", cards[0].Detail, StringComparison.Ordinal);
        Assert.Contains("decision=opportunity.rejected", cards[1].Detail, StringComparison.Ordinal);
        Assert.All(cards, c => Assert.Contains("value=", c.Detail, StringComparison.Ordinal));
        Assert.DoesNotContain(audit, r => r.Detail.Contains("Telegram", StringComparison.Ordinal) || r.Detail.Contains("no time", StringComparison.Ordinal));

        var outcomes = audit.Where(r => r.Action == "opportunity.outcome").ToList();
        Assert.Equal(["ok", "fail"], outcomes.Select(o => o.Outcome));
        Assert.All(outcomes, o => Assert.Contains("category=service", o.Detail, StringComparison.Ordinal));
        Assert.Equal(50, service.Card(service.Get(row.Id)!).Get(CardDimensions.Reliability).Score);
        Assert.False(service.Card(service.Get(row.Id)!).Get(CardDimensions.Reliability).InitialEstimate);
    }

    [Fact]
    public void Outcome_for_an_unknown_opportunity_is_refused()
    {
        var ex = Assert.Throws<OpportunityValidationException>(() => Service().RecordOutcome("opp-000000000000", true));
        Assert.Equal(OpportunityCodes.NotFound, ex.Code);
    }

    [Fact]
    public void Panel_shows_the_six_evaluations_with_their_sources()
    {
        var html = OpportunitiesPanel.SectionHtml + OpportunitiesPanel.Script;
        foreach (var label in new[] { "Valore", "Affidabilità", "Rischio dati", "Rischio operativo", "Costo", "Impegno owner", "fonte: ", "stima iniziale", "non calcolabile" })
        {
            Assert.Contains(label, html, StringComparison.Ordinal);
        }

        Assert.Contains("oppCard(v)", html, StringComparison.Ordinal);
    }
}
