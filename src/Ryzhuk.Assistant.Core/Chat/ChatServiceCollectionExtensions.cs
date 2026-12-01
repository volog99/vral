using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Security.Egress;
using Ryzhuk.Assistant.Core.Security.Quarantine;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;

namespace Ryzhuk.Assistant.Core.Chat;

public static class ChatServiceCollectionExtensions
{
    /// <summary>
    /// Registers the owner chat (TASK-040a). The model is one <see cref="IChatClient"/> (Ollama through OllamaSharp); it is a
    /// <c>TryAdd</c>, so tests, or the model router of a later task, plug in their own client without touching the chat.
    /// Also registers the working memory (TASK-043a) and the gateway of the strong model (TASK-042b, off unless <c>Chat:Routing:StrongModel</c> is set). Throws <see cref="InvalidOperationException"/> at startup if the <c>Chat</c> or <c>Memory</c> section is invalid.
    /// </summary>
    public static IServiceCollection AddRyzhukChat(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ChatSettings.SectionName).Get<ChatSettings>() ?? new ChatSettings();
        settings.Validate();

        services.AddSingleton(settings);
        services.TryAddSingleton<IChatClient>(_ => new OllamaApiClient(new Uri(settings.OllamaBaseUrl), settings.Model));
        services.AddSingleton(sp => new ChatModelInvoker(
            sp.GetRequiredService<IChatClient>(),
            sp.GetRequiredService<ChatSettings>(),
            sp.GetService<Ryzhuk.Assistant.Core.Cache.CallCache>(),
            sp.GetService<UsageGuard>(),
            sp.GetService<ILoggerFactory>()?.CreateLogger<ChatModelInvoker>()));
        // OBS1d: the weekly failure review needs the local brain, so it is registered with the chat services.
        services.AddSingleton<Ryzhuk.Assistant.Core.Evals.FailureReviewService>();
        services.AddHostedService<Ryzhuk.Assistant.Core.Evals.FailureReviewScheduler>();
        // SEC1-S4: the output egress filter; the allowlist is empty unless Security:Egress:AllowedHosts lists hosts (every external host is neutralised).
        var egress = configuration.GetSection(EgressOptions.Section).Get<EgressOptions>() ?? new EgressOptions();
        services.TryAddSingleton(egress);
        services.TryAddSingleton<EgressSanitizer>();
        // SEC1: one vault for the whole host; ChatService refuses prompts holding its live texts, the extractor is the only way untrusted text reaches a model.
        services.TryAddSingleton(_ => new QuarantinedVault(TimeProvider.System));
        // SEC1-S5: the conversation store is resolved lazily (only when a conversation id is given), so minimal containers without data paths still resolve the extractor.
        services.AddSingleton(sp => new QuarantinedExtractor(
            sp.GetRequiredService<ChatModelInvoker>(),
            sp.GetRequiredService<QuarantinedVault>(),
            () => sp.GetRequiredService<ConversationStore>()));
        // 045e-b1: the scout analyzer needs the extractor above, so it is registered here (AddOpportunities has no chat dependency); the host always composes both.
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityScoutAnalyzer>();
        // 045e-b2: the scout worker analyses completed runs with that analyzer, so it is registered beside it (a Core-only container has no analyzer and so no worker).
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.IScoutAnalyzer>(sp => sp.GetRequiredService<Ryzhuk.Assistant.Core.Opportunities.OpportunityScoutAnalyzer>());
        services.AddHostedService<Ryzhuk.Assistant.Core.Opportunities.OpportunityScoutWorker>();
        services.AddSingleton<IntentClassifier>();
        services.AddSingleton<ConversationStore>();
        services.AddSingleton<RoutingRegretStore>();
        services.AddRyzhukMemory(configuration);
        services.AddSingleton<IChatActions, ChatActions>();

        // TASK-042b: the paid model is reached only through Ryzhuk OS (RyzhukOsChatClient), never through the local IChatClient above.
        services.AddSingleton(sp => new StrongModelGateway(
            sp.GetRequiredService<RyzhukOsChatClient>(), sp.GetRequiredService<BudgetService>(), sp.GetRequiredService<ApprovalsService>(), sp.GetRequiredService<AuditLedger>(), settings));
        services.AddIdentity();
        // Task 048: the assistant profile (style only); ChatService reads it optionally and falls back to no profile.
        services.AddSingleton<Ryzhuk.Assistant.Core.Profile.ProfileStore>(sp => new Ryzhuk.Assistant.Core.Profile.ProfileStore(
            sp.GetRequiredService<AssistantDataPaths>(), sp.GetRequiredService<Ryzhuk.Assistant.Core.Broker.SecretRedactor>()));
        services.AddSingleton<Ryzhuk.Assistant.Core.Profile.ProfileService>(sp => new Ryzhuk.Assistant.Core.Profile.ProfileService(
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Profile.ProfileStore>(), sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop>(), TimeProvider.System,
            sp.GetService<Ryzhuk.Assistant.Core.Profile.IProfileStyleSource>()));
        // EXEC2b: the second pass over executor answers runs on the local brain.
        services.AddSingleton<ISelfCheckReviewer, LocalBrainSelfCheckReviewer>();
        services.AddSingleton<ChatService>();

        // TASK-049a: the morning summary reads the stores above plus the approvals, audit and missions; it needs the conversation store, so it lives here.
        services.AddSingleton<IPendingModelProposalSource>(sp =>
        {
            var proposals = sp.GetRequiredService<ModelProposalService>();
            return new ModelProposalCountSource(
                async ct => (await proposals.ListAsync(ct).ConfigureAwait(false)).Proposals.Count(p => p.Applicable),
                sp.GetRequiredService<ILogger<ModelProposalCountSource>>());
        });
        services.AddSingleton<MorningSummaryService>();
        services.AddSingleton<WeeklySummaryService>();
        return services;
    }
}
