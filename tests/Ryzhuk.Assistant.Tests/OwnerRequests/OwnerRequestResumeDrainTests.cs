using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Tests.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRequests;

/// <summary>Review STAB7 L1: the production host stops through the drain of the background ticket resumes (the unit behaviour is in OwnerRequestServiceTests).</summary>
[Trait("Category", "Slow")]
public sealed class OwnerRequestResumeDrainTests
{
    [Fact]
    public async Task The_host_registers_the_resume_drain_as_a_hosted_service()
    {
        await using var host = RunnerHost.Create(null);

        Assert.Single(host.App.Services.GetServices<IHostedService>(), s => s is OwnerRequestResumeDrain);
    }
}
