using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Core.Executors;

public static class ExecutorServiceCollectionExtensions
{
    /// <summary>
    /// Registers the executors (EXEC1a): the five executors, their registry and the <see cref="ExecutionService"/> that gates every run.
    /// Needs the core, the chat (its <see cref="StrongModelGateway"/>) and the budget to be registered first. Throws
    /// <see cref="InvalidOperationException"/> at startup if the <c>Executors</c> section is invalid.
    /// </summary>
    public static IServiceCollection AddRyzhukExecutors(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(ExecutorOptions.SectionName).Get<ExecutorOptions>() ?? new ExecutorOptions();
        options.Validate();
        services.AddSingleton(options);

        services.AddSingleton<ExecutionStore>();
        services.TryAddSingleton<Orchestration.AgentMessageStore>(); // shared with the retention centre (category agent_messages)
        services.TryAddSingleton<Orchestration.Orchestrator>(); // TASK-046b: owner delegation of goal activities
        services.TryAddSingleton<Orchestration.OrchestratorOverview>(); // TASK-046c: read-only owner view of the delegated steps
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorStore>(); // COORD6A: durable runs/nodes of the coordinator
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorJournal>();
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorCostLedger>(); // COORD9: per-step cost rows and aggregates
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorEscrow>(); // COORD11: optional limits enforced with escrow
        services.TryAddSingleton<Orchestration.Coordinator.ICoordinatorCards, Orchestration.Coordinator.CoordinatorCards>();
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorRunService>();
        services.TryAddSingleton<Orchestration.Coordinator.ICoordinatorStepRunner, Orchestration.Coordinator.OrchestratorStepRunner>(); // COORD6B: the hosted loop
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorVerification>(); // COORD8: the owner verdict bridge
        services.TryAddSingleton<Orchestration.Coordinator.INodeVerdictReader>(sp => sp.GetRequiredService<Orchestration.Coordinator.CoordinatorVerification>());
        services.TryAddSingleton<Orchestration.Coordinator.CoordinatorReconciler>();
        services.AddHostedService<Orchestration.Coordinator.CoordinatorHostedService>();
        services.AddSingleton<IExecutorPolicyGate, AssistantExecutorPolicyGate>();
        services.AddSingleton<ICodingTaskSubmitter, CodingTaskServiceSubmitter>();
        services.AddSingleton(sp => new ActionGrantService(sp.GetRequiredService<AuditLedger>(), sp.GetRequiredService<TimeProvider>()));
        // SEC1-S3b: the network is reachable only inside a matching single-use grant issued by ExecutionService for the running executor.
        services.AddSingleton<IExecutorHttp>(sp => new GrantEnforcingExecutorHttp(
            new HttpExecutorHttp(HttpExecutorHttp.CreateProductionHandler(), HttpExecutorHttp.DefaultMaxResponseBytes, HttpExecutorHttp.DefaultTimeout),
            sp.GetRequiredService<ActionGrantService>()));

        services.AddSingleton<RyzhukOsExecutor>();
        services.AddSingleton(sp => new ClaudeCodeExecutor(
            AdapterFor(sp, CodingAgentProvider.ClaudeCode), sp.GetRequiredService<ICodingTaskSubmitter>(), sp.GetRequiredService<TimeProvider>(), options));
        // The coding-task runner only knows Claude Code: Codex has no sandboxed worktree runner yet, so it is reported, never run.
        services.AddSingleton(sp => new CodexCliExecutor(AdapterFor(sp, CodingAgentProvider.OpenAiCodex), submitter: null, sp.GetRequiredService<TimeProvider>(), options));
        services.AddSingleton(sp => new AnthropicApiExecutor(sp.GetRequiredService<InfrastructureCredentialStore>(), sp.GetRequiredService<IExecutorHttp>(), options));
        services.AddSingleton(sp => new OpenAiApiExecutor(sp.GetRequiredService<InfrastructureCredentialStore>(), sp.GetRequiredService<IExecutorHttp>(), options));
        services.AddSingleton(sp => new ExecutorRegistry(
            [
                sp.GetRequiredService<RyzhukOsExecutor>(),
                sp.GetRequiredService<ClaudeCodeExecutor>(),
                sp.GetRequiredService<CodexCliExecutor>(),
                sp.GetRequiredService<AnthropicApiExecutor>(),
                sp.GetRequiredService<OpenAiApiExecutor>(),
            ],
            sp.GetRequiredService<ExecutionStore>()));
        // EXEC2c: the answer of a deferred (batch) run resumes the mission that asked, when the host has missions; the poller collects ended batches.
        services.TryAddSingleton<IDeferredResultSink>(sp => sp.GetService<Ryzhuk.Assistant.Core.Missions.MissionService>() is { } missions
            ? new Ryzhuk.Assistant.Core.Missions.MissionDeferredResultSink(missions)
            : new Ryzhuk.Assistant.Core.Missions.NullDeferredResultSink());
        services.AddSingleton<ExecutionService>();
        // OPPLLM1FIX2: leftover analysis approvals are denied at startup (needs the executor machinery, hence registered here).
        services.AddHostedService<Opportunities.OpportunityAnalysisStartupSweep>();
        services.AddHostedService<Opportunities.OpportunityAnalysisStopSweep>();
        services.AddHostedService<DeferredRunPoller>();
        return services;
    }

    private static ICodingAgentProviderAdapter AdapterFor(IServiceProvider sp, CodingAgentProvider provider) =>
        sp.GetServices<ICodingAgentProviderAdapter>().First(adapter => adapter.Provider == provider);

    /// <summary>Production policy question: the assistant's own gate (autonomy mode, permission matrix, pause), with the executor's capability and risk class.</summary>
    private sealed class AssistantExecutorPolicyGate(AssistantService assistant) : IExecutorPolicyGate
    {
        public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null) =>
            assistant.EvaluateForGate(origin, executor.PolicyCapability, executor.Risk, inScope: true, taint: facts?.Taint ?? StepTaint.None, arguments: facts?.Arguments);
    }

    /// <summary>The sanctioned start of a coding task: owner run approval, isolated clone, tripwire. Build and test stay off: the package asks for work, not for a build.</summary>
    private sealed class CodingTaskServiceSubmitter(CodingTaskService tasks) : ICodingTaskSubmitter
    {
        public CodingTaskSubmission Submit(string prompt, string requestedBy)
        {
            var result = tasks.Submit(prompt, allowBuildTest: false, requestedBy);
            return new CodingTaskSubmission(result.Task?.Id, result.Approval?.Id, result.ErrorCode);
        }
    }
}
