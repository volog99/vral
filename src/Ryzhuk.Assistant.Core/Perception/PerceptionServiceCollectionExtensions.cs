using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Perception.Fakes;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Perception;

public static class PerceptionServiceCollectionExtensions
{
    public const string FakeProvider = "fake";
    public const string SystemProvider = "system";

    /// <summary>
    /// Registers process/window perception (TASK-025). <c>Perception:Provider</c> defaults to <c>fake</c>; <c>system</c> selects the real
    /// OS adapters. Throws <see cref="InvalidOperationException"/> at startup for an unknown provider or a non-positive bound (the host
    /// refuses to start rather than silently falling back). Both capabilities stay off until the owner switches them on.
    /// </summary>
    public static IServiceCollection AddRyzhukPerception(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PerceptionOptions.SectionName).Get<PerceptionOptions>() ?? new PerceptionOptions();
        if (options.Provider is not (FakeProvider or SystemProvider))
        {
            throw new InvalidOperationException($"Perception:Provider '{options.Provider}' is not available: use '{FakeProvider}' or '{SystemProvider}'.");
        }

        if (options.MaxItems <= 0 || options.MaxTextChars <= 0 || !double.IsFinite(options.ProviderTimeoutSeconds) || options.ProviderTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("Perception:MaxItems, MaxTextChars and ProviderTimeoutSeconds must be positive.");
        }

        services.AddSingleton(options);
        if (options.Provider == SystemProvider)
        {
            services.AddSingleton<IProcessProvider, SystemProcessProvider>();
            services.AddSingleton<IWindowProvider, SystemWindowProvider>();
        }
        else
        {
            services.AddSingleton<IProcessProvider, FakeProcessProvider>();
            services.AddSingleton<IWindowProvider, FakeWindowProvider>();
        }

        services.AddSingleton<PerceptionSwitch>();
        services.AddSingleton(sp => new PerceptionService(
            sp.GetRequiredService<IProcessProvider>(),
            sp.GetRequiredService<IWindowProvider>(),
            sp.GetRequiredService<PerceptionSwitch>(),
            sp.GetRequiredService<CapabilityEmergencyStop>(),
            sp.GetRequiredService<AssistantEventBus>(),
            sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<SecretRedactor>().RedactChunked,
            sp.GetRequiredService<PerceptionOptions>()));
        return services;
    }
}
