using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using System.Text;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>AUDITANCHOR1: the audit anchor lives in trust.db (outside the audit folder), moves only forward, and a real host wires it.</summary>
public sealed class TrustAuditAnchorStoreTests : IDisposable
{
    private const string Key = "audit_anchor";
    private readonly string _root = TrustTestPaths.NewRoot();

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private TrustStore NewStore() => new(new AssistantDataPaths(_root), TimeProvider.System);

    private static string Mac(char c) => new(c, 64);

    [Fact]
    public void Advance_OnlyMovesForward_AndSurvivesANewStoreInstance()
    {
        var anchors = new TrustAuditAnchorStore(NewStore());
        Assert.Null(anchors.Read());

        anchors.Advance(5, Mac('a'));
        anchors.Advance(3, Mac('b'));
        anchors.Advance(5, Mac('c'));

        Assert.Equal((5L, Mac('a')), new TrustAuditAnchorStore(NewStore()).Read());

        anchors.Advance(6, Mac('d'));
        Assert.Equal((6L, Mac('d')), anchors.Read());
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("5")]
    [InlineData("-5 aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("0 aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("5 short")]
    [InlineData("5 AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("5 aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa extra")]
    [InlineData("99999999999999999999 aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void MalformedRow_IsUnreadableAndNeverAdvanced_NeverNull(string raw)
    {
        var store = NewStore();
        store.SetSetting(Key, Encoding.UTF8.GetBytes(raw));
        var anchors = new TrustAuditAnchorStore(store);

        Assert.ThrowsAny<Exception>(() => anchors.Read());
        Assert.ThrowsAny<Exception>(() => anchors.Advance(9, Mac('a')));
    }

    [Fact]
    public void NonUtf8Row_IsUnreadable()
    {
        var store = NewStore();
        store.SetSetting(Key, [0xFF, 0xFE, 0x00]);

        Assert.ThrowsAny<Exception>(() => new TrustAuditAnchorStore(store).Read());
    }

    [Theory]
    [InlineData(0L, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(-1L, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(1L, "")]
    [InlineData(1L, "not-a-mac")]
    [InlineData(1L, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    public void Advance_RejectsAnInvalidAnchor_AndStoresNothing(long seq, string mac)
    {
        var store = NewStore();
        var anchors = new TrustAuditAnchorStore(store);

        Assert.ThrowsAny<ArgumentException>(() => anchors.Advance(seq, mac));
        Assert.Null(store.GetSetting(Key));
    }

    [Fact]
    public void ProductionWiring_AnAppendStoresTheAnchor_AndDeletingLogAndCheckpointIsNotOk()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AssistantDataPaths(_root));
        services.AddSingleton<AuditLedger>();
        services.AddSingleton(new AssistantEventBus());
        services.AddSingleton(TimeProvider.System);
        services.AddTrust();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var ledger = provider.GetRequiredService<AuditLedger>();
        var record = ledger.Write("owner", "wiring.test", "allow");

        var row = Assert.IsType<byte[]>(provider.GetRequiredService<TrustStore>().GetSetting(Key));
        Assert.Equal($"{record.Seq} {record.Mac}", Encoding.UTF8.GetString(row));
        Assert.NotNull(provider.GetRequiredService<IAuditAnchorStore>());
        Assert.True(ledger.Verify().Ok);

        var paths = provider.GetRequiredService<AssistantDataPaths>();
        File.Delete(paths.AuditLogPath);
        File.Delete(paths.AuditTailCheckpointPath);

        Assert.False(ledger.Verify().Ok);
    }

    /// <summary>AUDITANCHOR1 review L1: the real host registration (AddRyzhukAssistantCore), not a test-built container, gives the ledger its anchor store.</summary>
    [Fact]
    public void HostComposition_LedgerGetsAnchorStore()
    {
        // A denied sandbox keeps the validation free of the Docker probe, as in CoreCompositionTests; every root is the temp root.
        using var provider = new ServiceCollection()
            .AddRyzhukAssistantCore(_root, Path.Combine(_root, "missions"))
            .AddSingleton<IExecutionSandbox>(new DeniedSandbox("anchor composition test: no sandbox probe"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var ledger = provider.GetRequiredService<AuditLedger>();
        var first = ledger.Write("owner", "host.composition", "allow");
        var last = ledger.Write("owner", "host.composition2", "allow");

        var row = Assert.IsType<byte[]>(new TrustStore(new AssistantDataPaths(_root), TimeProvider.System).GetSetting(Key));
        Assert.Equal($"{last.Seq} {last.Mac}", Encoding.UTF8.GetString(row));
        Assert.True(last.Seq > first.Seq);
    }
}
