using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>An audit ledger whose writes can be made to fail (the failure path of a store write that audits inside its transaction).</summary>
internal sealed class FlakyAudit(AssistantDataPaths paths) : AuditLedger(paths)
{
    public bool Fail { get; set; }

    /// <summary>When set, only actions starting with this prefix fail (the rest of the ledger works).</summary>
    public string? FailActionPrefix { get; set; }

    public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
        Fail || (FailActionPrefix is not null && action.StartsWith(FailActionPrefix, StringComparison.Ordinal)) ? throw new IOException("audit down") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
}

/// <summary>Real SQLite, audit, owner rules, experiments, budget and redactor; fake autonomy mode, goals, opportunities and lessons. Shared by the TASK-047b service, store and retention tests.</summary>
internal sealed class CommercialFixture : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    public const string Opp = "opp-000000000001";
    public const string ProspectName = "Rossi Forniture Zzyzx Srl";
    public const string ProspectAddress = "ordini@rossi-zzyzx.example";

    /// <summary>What the API passes for an authenticated owner command.</summary>
    public static readonly ActionOrigin OwnerOrigin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);

    public CommercialFixture()
    {
        Directory.CreateDirectory(Root);
        Paths = new AssistantDataPaths(Root);
        Audit = new FlakyAudit(Paths);
        Clock = new TestClock(T0);
        RuleStore = new OwnerRuleStore(Paths);
        Rules = new OwnerRuleService(RuleStore, Audit, Clock);
        ExperimentStore = new OpportunityExperimentStore(Paths);
        Opps.Statuses[Opp] = "shortlisted";
        Experiments = new OpportunityExperimentService(ExperimentStore, Audit, Clock, new OwnerRuleEvaluator(RuleStore), Mode, new FakeGoals(), Opps, new FakeLessons());
        BudgetStore = new BudgetStore(Paths);
        Budget = new BudgetService(BudgetStore, Audit, Clock);
        Store = new CommercialStore(Paths, ExperimentStore);
        Service = NewService();
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "rz-commercial-" + Guid.NewGuid().ToString("n"));

    public AssistantDataPaths Paths { get; }

    public FlakyAudit Audit { get; }

    public TestClock Clock { get; }

    public OwnerRuleStore RuleStore { get; }

    public OwnerRuleService Rules { get; }

    public OpportunityExperimentStore ExperimentStore { get; }

    public OpportunityExperimentService Experiments { get; }

    public BudgetStore BudgetStore { get; }

    public BudgetService Budget { get; }

    public CommercialStore Store { get; }

    public CommercialService Service { get; }

    public FakeMode Mode { get; } = new();

    public FakeOpps Opps { get; } = new();

    public CommercialService NewService() => new(
        Store, Experiments, Budget, BudgetStore, Audit, Clock, SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")), [new OpportunityLegalityFloor()]);

    public void Dispose() => TestDirectories.DeleteRecursive(Root);

    /// <summary>An approved experiment whose plan has a contact step (index 1).</summary>
    public OpportunityExperiment ApprovedExperiment(string opportunity = Opp)
    {
        Opps.Statuses.TryAdd(opportunity, "shortlisted");
        var proposed = Experiments.Propose(new ExperimentInput(
            "gol-000000000001", opportunity, "Un mini-template si vende", "EUR incassati", 500, 100, T0.AddDays(30), ["Nessuna risposta dopo 10 contatti"],
            [
                new ExperimentStep(0, "Preparare l'offerta", "coding_cli", 0, "L'offerta e pronta", "none"),
                new ExperimentStep(1, "Scrivere ai primi clienti", "gateway", 0, "Risposta ricevuta", "contact"),
            ]), ExperimentActors.Assistant);
        return Experiments.Approve(proposed.Id, ExperimentActors.Owner);
    }

    public OwnerRule ActiveRule(string scope, string effect)
    {
        var rule = Rules.Propose(new OwnerRuleInput("Regola di prova", scope, effect, null), OwnerRuleActors.Owner);
        return Rules.Activate(rule.Id, OwnerRuleActors.Owner);
    }

    public Offer NewOffer(string experimentId, string actor = CommercialActors.Assistant) =>
        Service.AddOffer(experimentId, "Mini-template gestionale", "Un foglio pronto per gestire gli ordini.", 49.90m, "https://demo.example/template", actor);

    public Prospect NewProspect(string experimentId, string address = ProspectAddress, string actor = CommercialActors.Assistant) =>
        Service.AddProspect(experimentId, ProspectName, ProspectChannels.Email, address, "https://registro.example/imprese/rossi", actor);

    public OutreachDraft NewDraft(string experimentId, Prospect prospect, Offer offer, string body = "Buongiorno, vi propongo un foglio per gestire gli ordini. Cordiali saluti.") =>
        Service.AddDraft(experimentId, prospect.Id, offer.Id, "Proposta per la gestione degli ordini", body, CommercialActors.Assistant);

    /// <summary>An approved experiment with one offer, one prospect and one draft in the <c>draft</c> state.</summary>
    public (OpportunityExperiment Experiment, Offer Offer, Prospect Prospect, OutreachDraft Draft) Seed()
    {
        var experiment = ApprovedExperiment();
        var offer = NewOffer(experiment.Id);
        var prospect = NewProspect(experiment.Id);
        return (experiment, offer, prospect, NewDraft(experiment.Id, prospect, offer));
    }

    /// <summary>The seeded draft submitted and approved by the owner; the owner can mark it sent.</summary>
    public (OpportunityExperiment Experiment, Offer Offer, Prospect Prospect, OutreachDraft Draft) SeedApproved()
    {
        var (experiment, offer, prospect, draft) = Seed();
        var pending = Service.RequestApproval(draft.Id, null, CommercialActors.Assistant);
        Experiments.DecideAction(pending.ActionId!, true, ExperimentActors.Owner);
        return (experiment, offer, prospect, Service.GetDraft(draft.Id)!);
    }

    public string AuditText() => TestDirectories.ReadSharedText(Paths.AuditLogPath);

    public sealed class FakeMode : IExperimentModeSource
    {
        private AutonomyMode _mode = AutonomyMode.Supervised;

        /// <summary>When set, every read of <see cref="Current"/> asks it (a mode that changes mid-operation).</summary>
        public Func<AutonomyMode>? Script { get; set; }

        public AutonomyMode Current
        {
            get => Script?.Invoke() ?? _mode;
            set => _mode = value;
        }
    }

    private sealed class FakeGoals : IExperimentGoals
    {
        public bool Exists(string goalId) => goalId == "gol-000000000001";
    }

    public sealed class FakeOpps : IExperimentOpportunities
    {
        public Dictionary<string, string> Statuses { get; } = [];

        public string? StatusOf(string opportunityId) => Statuses.GetValueOrDefault(opportunityId);

        public void MarkExperimenting(string opportunityId) => Statuses[opportunityId] = "experimenting";

        public void Reject(string opportunityId, string reason) => Statuses[opportunityId] = "rejected";
    }

    private sealed class FakeLessons : IExperimentLessonSink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }

        public void RecordFailure(string experimentId, string opportunityId, string code, string message)
        {
        }
    }
}
