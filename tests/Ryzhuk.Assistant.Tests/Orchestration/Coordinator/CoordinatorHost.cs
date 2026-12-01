using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>
/// COORD7A test support (also used by COORD7B, COORD8, COORD12A and COORD12B): the real host on an ephemeral port with a private temp data
/// root (the missions directory lives below it, as <see cref="AssistantApiHost.Build"/> decides) and the owner token of that root. It never
/// touches the real data directory.
/// </summary>
public sealed class CoordinatorHost : IAsyncDisposable
{
    private static readonly TimeSpan RecoveryCeiling = TimeSpan.FromSeconds(30);

    public const string RoutePrefix = "/v1/assistant/orchestrator/runs";

    private readonly WebApplication _app;
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-coord-host-" + Guid.NewGuid().ToString("n"));

    private CoordinatorHost(Action<IServiceCollection>? configureServices, bool coordinatorLoop)
    {
        Directory.CreateDirectory(_dataRoot);
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: services =>
        {
            configureServices?.Invoke(services);
            if (!coordinatorLoop)
            {
                // No hosted loop: the startup recovery never runs, so the reconciler stays not recovered until a test recovers it.
                foreach (var descriptor in services.Where(d => d.ImplementationType == typeof(CoordinatorHostedService)).ToList())
                {
                    services.Remove(descriptor);
                }
            }
        });
    }

    public Uri Address { get; private set; } = null!;

    public IServiceProvider Services => _app.Services;

    public string DataRoot => _dataRoot;

    public string OwnerToken => _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

    public static async Task<CoordinatorHost> StartAsync(Action<IServiceCollection>? configureServices = null, bool coordinatorLoop = true)
    {
        var host = new CoordinatorHost(configureServices, coordinatorLoop);
        await host._app.StartAsync();
        host.Address = new Uri(host._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        if (coordinatorLoop)
        {
            // The hosted loop recovers in the background; a test that posts a verdict or ticks must not race that first recovery.
            var reconciler = host.Services.GetRequiredService<CoordinatorReconciler>();
            var deadline = DateTime.UtcNow + RecoveryCeiling;
            while (!reconciler.IsRecovered)
            {
                Assert.True(DateTime.UtcNow < deadline, "the coordinator loop did not finish its startup recovery");
                await Task.Delay(10);
            }
        }

        return host;
    }

    /// <summary>A client with the owner bearer and an <c>owner_command</c> origin by default; pass <paramref name="origin"/> null to send no origin header.</summary>
    public HttpClient Client(bool bearer = true, string? origin = "owner_command", string? token = null)
    {
        var client = new HttpClient { BaseAddress = Address };
        if (bearer)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? OwnerToken);
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    /// <summary>An active goal with <paramref name="activities"/> todo activities; returns the goal id and the activity ids.</summary>
    public (string GoalId, IReadOnlyList<string> ActivityIds) NewGoal(int activities)
    {
        var goals = Services.GetRequiredService<GoalService>();
        var goal = goals.CreateGoal(new NewGoal("Goal for the coordinator", 1));
        return (goal.Id, Enumerable.Range(0, activities).Select(i => goals.AddActivity(new NewActivity(goal.Id, "Step " + i)).Id).ToList());
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_dataRoot);
    }
}
