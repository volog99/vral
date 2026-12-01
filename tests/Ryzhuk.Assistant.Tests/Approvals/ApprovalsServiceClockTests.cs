using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>STAB3-B: approval expiry reads an injected clock and parses expires_at invariantly, failing closed on unreadable values.</summary>
public sealed class ApprovalsServiceClockTests : IDisposable
{
    private const string ActionKind = "clock_action";
    private const string StrictType = "clockstrict";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(1);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-approvals-clock-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new();
    private readonly ApprovalStore _store;
    private readonly ApprovalsService _service;
    private int _handlerCalls;

    public ApprovalsServiceClockTests()
    {
        var paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"));
        _store = new ApprovalStore(paths);
        _service = new ApprovalsService(_store, new AuditLedger(paths), new AssistantEventBus(), _clock);
        _service.RegisterHandler(ActionKind, (_, _) =>
        {
            Interlocked.Increment(ref _handlerCalls);
            return Task.FromResult<object?>("ran");
        });
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private ApprovalItemDto Enqueue(bool strict) =>
        strict
            ? _service.Enqueue(ApprovalKind.Approval, StrictType + ":t1", "h1", "test", "reason", ActionKind, "{}", false, Ttl)
            : _service.Enqueue(ApprovalKind.Approval, "plain:t1", "", "test", "reason", ActionKind, "{}", false, Ttl);

    [Fact]
    public void Create_UsesInjectedClockForCreatedAndExpires()
    {
        var item = Enqueue(strict: false);

        Assert.Equal(_clock.GetUtcNow(), DateTimeOffset.Parse(item.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
        Assert.Equal(_clock.GetUtcNow() + Ttl, DateTimeOffset.Parse(item.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approve_OneTickBeforeExpiry_Succeeds(bool strict)
    {
        var item = Enqueue(strict);
        _clock.Set(_clock.GetUtcNow() + Ttl - TimeSpan.FromTicks(1));

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(1, _handlerCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approve_AtExpiry_IsRefused(bool strict)
    {
        var item = Enqueue(strict);
        _clock.Set(_clock.GetUtcNow() + Ttl);

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approve_OneTickAfterExpiry_IsRefused(bool strict)
    {
        var item = Enqueue(strict);
        _clock.Set(_clock.GetUtcNow() + Ttl + TimeSpan.FromTicks(1));

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approve_UnparsableExpiry_IsRefusedAsExpired(bool strict)
    {
        var id = InsertWithExpiry("not-a-date", strict);

        var result = await _service.ApproveAsync(id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_ItalianCulture_ParsesExpiryInvariantly()
    {
        // Day-first text: month 28 does not exist invariantly (unreadable, fail closed), while an it-IT parse would read 28 December 2099 as a far-future expiry.
        var id = InsertWithExpiry("28/12/2099 10:00:00 +00:00", strict: false);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = ItalianCulture();

            var result = await _service.ApproveAsync(id, null, null, CancellationToken.None);

            Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
            Assert.Equal(0, _handlerCalls);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void DependencyInjection_PassesRegisteredTimeProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        using var provider = services
            .AddRyzhukAssistantCore(_root, Path.Combine(_root, "di-missions"))
            .AddSingleton<IExecutionSandbox>(new DeniedSandbox("clock composition test: no sandbox probe"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var item = provider.GetRequiredService<ApprovalsService>().Enqueue(ApprovalKind.Approval, "plain:di", "", "test", "reason", ActionKind, "{}", false, Ttl);

        Assert.Equal(_clock.GetUtcNow() + Ttl, DateTimeOffset.Parse(item.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    private string InsertWithExpiry(string expiresAt, bool strict)
    {
        var id = "appr-" + Guid.NewGuid().ToString("n");
        _store.Insert(new ApprovalRecord
        {
            Id = id,
            Kind = ApprovalKind.Approval,
            ResourceRef = strict ? StrictType + ":t1" : "plain:t1",
            ResourceHash = strict ? "h1" : "",
            State = ApprovalState.Pending,
            RequestedBy = "test",
            Reason = "reason",
            CreatedAt = _clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
            ExpiresAt = expiresAt,
            ActionKind = ActionKind,
            PayloadJson = "{}",
        });
        return id;
    }

    /// <summary>it-IT when the runtime has culture data; the cloud container is globalization-invariant, so fall back to an invariant clone with Italian day-first date patterns.</summary>
    private static CultureInfo ItalianCulture()
    {
        try
        {
            var italian = CultureInfo.GetCultureInfo("it-IT");
            if (italian.Name == "it-IT" && italian.DateTimeFormat.ShortDatePattern.StartsWith("dd", StringComparison.Ordinal))
            {
                return italian;
            }
        }
        catch (CultureNotFoundException)
        {
        }

        var clone = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        clone.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy";
        clone.DateTimeFormat.DateSeparator = "/";
        return clone;
    }
}
