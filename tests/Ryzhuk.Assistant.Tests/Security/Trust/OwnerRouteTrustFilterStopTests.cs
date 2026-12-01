using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Security.EmergencyStop;
using Ryzhuk.Assistant.Tests.Tray;
using Ryzhuk.Assistant.Tray;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed partial class OwnerRouteTrustFilterTests
{
    /// <summary>TRAYSTOP2 / DEC-054: with a slow disk (each stop audit record takes 2 s) the tray still gets its answer inside its real 5 s deadline.</summary>
    [Fact]
    public async Task TrayStop_SlowDisk_AnswersWithinDeadline()
    {
        SlowStopAuditLedger? ledger = null;
        await using var host = await StartAsync(configure: s =>
        {
            s.RemoveAll<AuditLedger>();
            s.AddSingleton<AuditLedger>(sp => ledger = SlowStopAuditLedger.Create(sp));
        });
        ledger ??= (SlowStopAuditLedger)host.Services.GetRequiredService<AuditLedger>();
        TestDirectories.ReplaceFileWithDirectory(host.Services.GetRequiredService<AssistantDataPaths>().TrustDatabasePath);
        var address = new Uri(host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var http = new HttpClient();
        var controller = new TrayController(http, new Uri($"http://127.0.0.1:{address.Port}/v1/assistant"), new FixedTokenSource(host.Token), FakeHostListenerVerifier.Ours());
        _ = await controller.RefreshAsync(); // cold-start cost paid by the first poll, as in a real tray
        ledger.Armed = true;

        var result = await controller.StopAsync();

        Assert.True(result.Success, $"tray stop failed with three {ledger.Delay.TotalSeconds:F0} s audit writes pending: {result.Message}");
        Assert.True(StopActive(host));
    }
}
