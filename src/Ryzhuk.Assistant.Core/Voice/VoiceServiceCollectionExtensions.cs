using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Voice.Fakes;

namespace Ryzhuk.Assistant.Core.Voice;

public static class VoiceServiceCollectionExtensions
{
    /// <summary>The only engine set that exists until TASK-023 picks real offline engines: scripted fakes that touch no device.</summary>
    public const string FakeEngine = "fake";

    /// <summary>
    /// Registers the push-to-talk voice session (TASK-024) over the fake engines. Throws <see cref="InvalidOperationException"/> at
    /// startup if <c>Voice:Engine</c> names an engine that does not exist (the host refuses to start rather than silently falling back)
    /// or if a <c>Voice</c> time budget is not positive and finite.
    /// </summary>
    public static IServiceCollection AddRyzhukVoice(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(VoiceOptions.SectionName);
        var engine = section["Engine"] ?? FakeEngine;
        if (!string.Equals(engine, FakeEngine, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Voice:Engine '{engine}' is not available: only '{FakeEngine}' exists until real offline voice engines are installed (TASK-023).");
        }

        var options = section.Get<VoiceOptions>() ?? new VoiceOptions();
        foreach (var (name, seconds) in new[]
        {
            (nameof(options.MaxListenSeconds), options.MaxListenSeconds),
            (nameof(options.AsrTimeoutSeconds), options.AsrTimeoutSeconds),
            (nameof(options.ThinkTimeoutSeconds), options.ThinkTimeoutSeconds),
            (nameof(options.SpeakTimeoutSeconds), options.SpeakTimeoutSeconds),
        })
        {
            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                throw new InvalidOperationException($"Voice:{name} must be a positive number of seconds.");
            }
        }

        services.AddSingleton(options);
        services.AddSingleton<FakeAudioCapture>();
        services.AddSingleton<FakeAsrEngine>();
        services.AddSingleton<FakeTtsEngine>();
        services.AddSingleton<IAudioCapture>(sp => sp.GetRequiredService<FakeAudioCapture>());
        services.AddSingleton<IAsrEngine>(sp => sp.GetRequiredService<FakeAsrEngine>());
        services.AddSingleton<ITtsEngine>(sp => sp.GetRequiredService<FakeTtsEngine>());
        services.AddSingleton<IVoiceChatBridge, ChatVoiceBridge>();
        services.AddSingleton(sp =>
        {
            var assistant = sp.GetRequiredService<AssistantService>();
            return new VoiceSession(
                sp.GetRequiredService<IAudioCapture>(),
                sp.GetRequiredService<IAsrEngine>(),
                sp.GetRequiredService<ITtsEngine>(),
                sp.GetRequiredService<IVoiceChatBridge>(),
                sp.GetRequiredService<VoiceMicrophoneSwitch>(),
                sp.GetRequiredService<CapabilityEmergencyStop>(),
                sp.GetRequiredService<AssistantEventBus>(),
                sp.GetRequiredService<AuditLedger>(),
                sp.GetRequiredService<VoiceOptions>(),
                // The threshold can change at runtime (PATCH /config): read the current value on every call.
                () => assistant.GetConfig().Authority.AsrMinConfidence);
        });
        return services;
    }
}
