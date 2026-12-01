using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// Composition of the trust subsystem (TRUST9). One engine instance serves every interface it has (a second one would let a revocation
/// change one copy while the zone check reads the other); the same holds for the rules provider and the alarms. Expects
/// <c>AssistantDataPaths</c>, <c>AuditLedger</c> and <c>AssistantEventBus</c> from the host composition.
/// </summary>
public static class TrustServiceCollectionExtensions
{
    public static IServiceCollection AddTrust(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        // Outside an HTTP request: Sconosciuto and ephemeral, so no place or level is ever granted by default (the Api replaces it, TRUST10).
        services.TryAddSingleton<ITrustRequestContext, UnknownTrustRequestContext>();

        services.AddSingleton<TrustStore>();
        // AUDITANCHOR1: the audit ledger finds this through its optional constructor parameter and anchors every checkpoint in trust.db.
        services.AddSingleton<Ryzhuk.Assistant.Core.Audit.IAuditAnchorStore>(sp => new TrustAuditAnchorStore(sp.GetRequiredService<TrustStore>()));
        services.AddSingleton<ITrustAlertSink, EventBusTrustAlertSink>();
        services.AddSingleton<ISilentAlarmSender, AuditOnlySilentAlarmSender>();
        services.AddSingleton<IRuleSetSigner, Ed25519RuleSetSigner>();
        services.AddSingleton<IRuleVersionAnchor, NoRuleVersionAnchor>();
        services.AddSingleton<ITotpSeedStore, UnavailableTotpSeedStore>();
        services.AddSingleton<IFactorVerifier, TotpFactorVerifier>();
        services.AddSingleton<FactorRegistry>();

        services.AddSingleton<ZoneRuleSetProvider>();
        services.AddSingleton<ITrustSettingsSource>(sp => sp.GetRequiredService<ZoneRuleSetProvider>());
        services.AddSingleton<TrustEngine>();
        services.AddSingleton<ITrustEngine>(sp => sp.GetRequiredService<TrustEngine>());
        services.AddSingleton<IIdentitySuspicion>(sp => sp.GetRequiredService<TrustEngine>());
        services.AddSingleton<TrustAlarms>();
        services.AddSingleton<IRedAlarm>(sp => sp.GetRequiredService<TrustAlarms>());
        services.AddSingleton<IDuressSignal>(sp => sp.GetRequiredService<TrustAlarms>());

        services.AddSingleton<PendingChangeQueue>();
        services.AddSingleton<IPendingChangeQueue>(sp => sp.GetRequiredService<PendingChangeQueue>());
        services.AddSingleton<RuleChangeService>();
        services.AddSingleton<IDuressKeyProtector, LocalSecretBoxDuressKeyProtector>();
        services.AddSingleton<DuressPhraseMatcher>();

        // The real engine probe; Tpm (sub-plan 2) and Vault (sub-plan 4) are not installed: a password reveal stays unavailable until they are.
        services.AddSingleton<ITrustComponentProbe>(sp => new EngineTrustProbe(sp.GetRequiredService<ITrustEngine>()));
        services.AddSingleton<ITrustComponentProbe>(new NotInstalledProbe(TrustComponent.Tpm));
        services.AddSingleton<ITrustComponentProbe>(new NotInstalledProbe(TrustComponent.Vault));
        services.AddSingleton<IScopeResolver, NoScopeResolver>();
        services.AddSingleton<ZoneAuthorizer>();
        services.AddSingleton<IZoneAuthorizer>(sp => sp.GetRequiredService<ZoneAuthorizer>());
        services.AddSingleton<IZoneComponentCheck>(sp => sp.GetRequiredService<ZoneAuthorizer>());

        // Order matters: the rules load first, and every queue handler (RuleChangeService, DuressPhraseMatcher) exists before the ticker's first tick,
        // else a change due during downtime becomes Failed(no_handler) for good. TrustAlarms is built here too: only its constructor restores the alarm.
        services.AddSingleton<TrustRulesStartup>();
        services.AddSingleton<IHostedService>(sp =>
        {
            BuildEagerParts(sp);
            return sp.GetRequiredService<TrustRulesStartup>();
        });
        services.AddSingleton<IHostedService>(sp =>
        {
            BuildEagerParts(sp);
            return new PendingChangeTicker(sp.GetRequiredService<IPendingChangeQueue>(), sp.GetRequiredService<TimeProvider>());
        });
        return services;
    }

    private static void BuildEagerParts(IServiceProvider sp)
    {
        _ = sp.GetRequiredService<TrustAlarms>();
        _ = sp.GetRequiredService<RuleChangeService>();
        _ = sp.GetRequiredService<DuressPhraseMatcher>();
    }
}

/// <summary>The context when no HTTP request is involved: the lowest place, no session, no request id. It never grants anything.</summary>
internal sealed class UnknownTrustRequestContext : ITrustRequestContext
{
    public string SessionKey => "no-request";

    public Place Place => Place.Sconosciuto;

    public bool IsEphemeral => true;

    public string? RequestId => null;
}
