using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The first rules load at startup; a tampered store raises the red alarm once (the provider itself never knows the alarm: no DI cycle).</summary>
public sealed class TrustRulesStartup(ZoneRuleSetProvider rules, IRedAlarm alarm) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var result = rules.Reload();
        if (result.IsFailed)
        {
            alarm.Raise(RedAlarmReason.RulesSignatureInvalid, result.FailureReason!);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
