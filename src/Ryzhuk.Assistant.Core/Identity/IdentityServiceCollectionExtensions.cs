using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Identity;

public static class IdentityServiceCollectionExtensions
{
    /// <summary>Registers the identity store as a singleton; it opens its database lazily, so registering it touches no file. Needs a registered <see cref="ProfileStore"/>.</summary>
    public static IServiceCollection AddIdentity(this IServiceCollection services)
    {
        services.TryAddSingleton(sp =>
        {
            var audit = sp.GetRequiredService<AuditLedger>();
            var time = sp.GetService<TimeProvider>() ?? TimeProvider.System;
            var store = new IdentityStore(sp.GetRequiredService<AssistantDataPaths>(), audit, time);
            // Migration of profile.json runs lazily on first use of the store, under its gate (not at host start); no consumer depends on the migrator.
            store.SetInitializer(new IdentityMigrator(store, sp.GetRequiredService<ProfileStore>(), audit, time).EnsureMigrated);
            return store;
        });
        // The proposal service resolves its collaborators lazily, so registering it still touches nothing; the redactor is the DI one.
        services.TryAddSingleton(sp => new IdentityProposalService(
            sp.GetRequiredService<IdentityStore>(), sp.GetRequiredService<AuditLedger>(), sp.GetRequiredService<CapabilityEmergencyStop>(),
            sp.GetRequiredService<SecretRedactor>(), sp.GetService<TimeProvider>() ?? TimeProvider.System));
        // IDENT1B3: /profile is served from the style layer; ProfileService takes this source optionally (a Core-only container keeps the file behaviour).
        services.TryAddSingleton<IProfileStyleSource>(sp => new IdentityProfileFacade(
            sp.GetRequiredService<IdentityStore>(), sp.GetRequiredService<IdentityProposalService>(), sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<CapabilityEmergencyStop>(), sp.GetRequiredService<SecretRedactor>(), sp.GetService<TimeProvider>() ?? TimeProvider.System));
        // IDENT1C: the compiled identity block of the chat prompt; the chat takes it optionally and falls back to the profile block.
        services.TryAddSingleton<IIdentityRelevance>(new LexicalIdentityRelevance());
        services.TryAddSingleton(sp => new IdentityPromptSource(
            sp.GetRequiredService<IdentityStore>(), sp.GetRequiredService<IIdentityRelevance>(), audit: sp.GetRequiredService<AuditLedger>()));
        // IDENT1E2B: the bundle importer (intake, parsers, one import proposal); it writes proposals and inbox files only, never the active identity.
        services.TryAddSingleton(sp => new Import.IdentityBundleIntake(sp.GetRequiredService<AssistantDataPaths>(), sp.GetRequiredService<SecretRedactor>(), sp.GetRequiredService<AuditLedger>()));
        services.TryAddSingleton(sp => new Import.IdentityImporter(
            sp.GetRequiredService<Import.IdentityBundleIntake>(), sp.GetRequiredService<IdentityProposalService>(), sp.GetRequiredService<IdentityStore>(),
            sp.GetRequiredService<OwnerRules.OwnerRuleService>(), sp.GetRequiredService<SecretRedactor>(), sp.GetRequiredService<AuditLedger>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System, sp.GetRequiredService<CapabilityEmergencyStop>(), sp.GetRequiredService<AssistantDataPaths>()));
        return services;
    }
}
