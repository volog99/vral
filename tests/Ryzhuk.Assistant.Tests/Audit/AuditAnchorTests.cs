using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITANCHOR1: the ledger records an anchor outside the audit folder, so deleting the log and its checkpoint together is no longer "empty and fine".</summary>
public sealed class AuditAnchorTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-audit-anchor-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly FakeAnchorStore _anchors = new();

    public AuditAnchorTests() => _paths = new AssistantDataPaths(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    /// <summary>In-memory anchor store with the contract of the production one: forward only.</summary>
    private sealed class FakeAnchorStore : IAuditAnchorStore
    {
        public (long Seq, string Mac)? Current { get; private set; }

        public bool FailRead { get; set; }

        public bool FailAdvance { get; set; }

        /// <summary>Runs once, inside the first failing <see cref="Advance"/> (after the caller's record and checkpoint are on disk).</summary>
        public Action? OnFailedAdvance { get; set; }

        public (long Seq, string Mac)? Read() => FailRead ? throw new IOException("anchor store down") : Current;

        public void Advance(long seq, string mac)
        {
            if (FailAdvance)
            {
                var hook = OnFailedAdvance;
                OnFailedAdvance = null;
                hook?.Invoke();
                throw new IOException("anchor store down");
            }

            if (Current is not { } c || seq > c.Seq)
            {
                Current = (seq, mac);
            }
        }

        public void Force(long seq, string mac) => Current = (seq, mac);
    }

    private AuditLedger NewLedger(IAuditAnchorStore? anchors) => new(_paths, anchors: anchors);

    private AuditLedger WriteRecords(int count)
    {
        var ledger = NewLedger(_anchors);
        for (var i = 0; i < count; i++)
        {
            ledger.Write("owner", "anchor.test" + i, "allow", reason: "reason " + i);
        }

        return ledger;
    }

    private string[] Lines() => TestDirectories.ReadSharedLines(_paths.AuditLogPath).Where(l => l.Length > 0).ToArray();

    [Fact]
    public void LogAndCheckpointDeleted_WithAnchor_IsNotOk()
    {
        WriteRecords(3);
        Assert.Equal(Lines().Length, _anchors.Current!.Value.Seq); // the first write also chains the pins-created marker
        File.Delete(_paths.AuditLogPath);
        File.Delete(_paths.AuditTailCheckpointPath);

        var result = NewLedger(_anchors).Verify();

        Assert.False(result.Ok);
        Assert.Contains("ancorat", result.Why, StringComparison.Ordinal);
        // The gap this closes: without an anchor store the very same disk state still reads as an empty, healthy ledger.
        Assert.True(NewLedger(null).Verify().Ok);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TruncatedBelowAnchor_IsNotOk(bool restoreOlderCheckpoint)
    {
        var ledger = WriteRecords(2);
        var olderCheckpoint = File.ReadAllText(_paths.AuditTailCheckpointPath);
        ledger.Write("owner", "anchor.more1", "allow");
        ledger.Write("owner", "anchor.more2", "allow");
        var kept = Lines().Length - 2; // the log is cut by the two newest records
        Assert.Equal(Lines().Length, _anchors.Current!.Value.Seq);
        File.WriteAllText(_paths.AuditLogPath, string.Join("\n", Lines().Take(kept)) + "\n");
        if (restoreOlderCheckpoint)
        {
            File.WriteAllText(_paths.AuditTailCheckpointPath, olderCheckpoint);
        }
        else
        {
            File.Delete(_paths.AuditTailCheckpointPath);
        }

        var result = NewLedger(_anchors).Verify();

        Assert.False(result.Ok);
        Assert.Contains("ancorat", result.Why, StringComparison.Ordinal);
        if (restoreOlderCheckpoint)
        {
            // The older signed checkpoint matches the shortened log, so only the anchor can see the cut.
            Assert.True(NewLedger(null).Verify().Ok);
        }
    }

    [Fact]
    public void AnchorMacMismatch_IsNotOk()
    {
        WriteRecords(3);
        _anchors.Force(Lines().Length, new string('a', 64));

        var result = NewLedger(_anchors).Verify();

        Assert.False(result.Ok);
        Assert.Contains("ancorat", result.Why, StringComparison.Ordinal);
        Assert.False(NewLedger(_anchors).ReadVerified().Result.Ok);
    }

    [Fact]
    public void NoAnchorNoLog_StillOk()
    {
        var result = NewLedger(_anchors).Verify();

        Assert.True(result.Ok);
        Assert.Equal("registro ancora vuoto", result.Why);
        Assert.Null(_anchors.Current);
    }

    [Fact]
    public void Anchor_AdvancesWithCheckpoint_NeverDecreases()
    {
        var ledger = NewLedger(_anchors);
        var seen = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            ledger.Write("owner", "anchor.grow" + i, "allow");
            seen.Add(_anchors.Current!.Value.Seq);
            Assert.True(ledger.Verify().Ok);
        }

        Assert.Equal(seen.Order(), seen);
        Assert.Equal(seen.Distinct().Count(), seen.Count);
        Assert.Equal(Lines().Length, seen[^1]);

        // A log restarted from nothing writes seq 1 again: the anchor must stay at the high mark, and the ledger must say so.
        File.Delete(_paths.AuditLogPath);
        File.Delete(_paths.AuditTailCheckpointPath);
        var restarted = NewLedger(_anchors);
        restarted.Write("owner", "anchor.fresh", "allow");
        Assert.Equal(seen[^1], _anchors.Current!.Value.Seq);
        Assert.False(restarted.Verify().Ok);
    }

    [Fact]
    public void AnchorStoreUnavailable_IsNotOk()
    {
        var ledger = WriteRecords(2);
        _anchors.FailRead = true;

        var verify = ledger.Verify();
        var verified = ledger.ReadVerified();

        Assert.False(verify.Ok);
        Assert.False(verified.Result.Ok);
        Assert.Empty(verified.Records);
        Assert.Contains("ancora", verify.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void AnchorStoreFailingOnAdvance_DoesNotStopAuditWrites_AndLeavesAnOkLedger()
    {
        var ledger = WriteRecords(1);
        _anchors.FailAdvance = true;

        var record = ledger.Write("owner", "anchor.advancefail", "allow");

        Assert.Equal(record.Seq - 1, _anchors.Current!.Value.Seq); // behind the log is lawful (crash between checkpoint and anchor)
        Assert.True(ledger.Verify().Ok);
    }

    [Fact]
    public void AnchorWriteFailure_IsVisible()
    {
        var ledger = WriteRecords(1);
        Assert.False(ledger.AnchorLagging);
        Assert.DoesNotContain("non aggiornata", ledger.Verify().Why, StringComparison.Ordinal);

        _anchors.FailAdvance = true;
        ledger.Write("owner", "anchor.advancefail", "allow");

        // The audit write is not blocked and the chain is intact (Ok), but the weakened protection is stated, not silent.
        var weakened = ledger.Verify();
        Assert.True(ledger.AnchorLagging);
        Assert.True(weakened.Ok);
        Assert.Contains("ancora non aggiornata", weakened.Why, StringComparison.Ordinal);
        Assert.Contains("ancora non aggiornata", ledger.ReadVerified().Result.Why, StringComparison.Ordinal);

        // A later successful advance clears the state.
        _anchors.FailAdvance = false;
        ledger.Write("owner", "anchor.recovered", "allow");
        Assert.False(ledger.AnchorLagging);
        Assert.DoesNotContain("non aggiornata", ledger.Verify().Why, StringComparison.Ordinal);
    }

    private const string LaggingAction = "audit.anchor.lagging";

    private int LaggingLines() => Lines().Count(l => l.Contains("\"" + LaggingAction + "\"", StringComparison.Ordinal));

    [Fact]
    public void AnchorLagging_RecordsOneAuditLine_PerTransition()
    {
        var ledger = WriteRecords(1);
        Assert.Equal(0, LaggingLines());

        _anchors.FailAdvance = true;
        ledger.Write("owner", "anchor.fail1", "allow");
        Assert.Equal(1, LaggingLines());

        for (var i = 0; i < 3; i++)
        {
            ledger.Write("owner", "anchor.still" + i, "allow");
        }

        Assert.Equal(1, LaggingLines());

        _anchors.FailAdvance = false;
        ledger.Write("owner", "anchor.recovered", "allow");
        Assert.False(ledger.AnchorLagging);
        Assert.Equal(1, LaggingLines());

        _anchors.FailAdvance = true;
        ledger.Write("owner", "anchor.fail2", "allow");
        Assert.Equal(2, LaggingLines());

        var line = ledger.ReadAll().First(r => r.Action == LaggingAction);
        Assert.Equal("assistant", line.Actor);
        Assert.Equal("warn", line.Outcome);
        Assert.Equal("anchor_store_write_failed", line.Reason);
        Assert.DoesNotContain("anchor store down", string.Join('\n', Lines()), StringComparison.Ordinal);
    }

    [Fact]
    public void AnchorLagging_AuditLine_DoesNotChangeCallerRecord()
    {
        var ledger = WriteRecords(1);
        _anchors.FailAdvance = true;

        var record = ledger.Write("owner", "anchor.caller", "allow", reason: "caller reason");

        Assert.Equal("anchor.caller", record.Action);
        Assert.Equal("owner", record.Actor);
        Assert.Equal("caller reason", record.Reason);
        Assert.Equal(1, LaggingLines());
        var all = ledger.ReadAll();
        Assert.Equal(record.Seq + 1, all[^1].Seq); // the extra line comes after the caller's record
        Assert.Equal(LaggingAction, all[^1].Action);
        Assert.True(ledger.Verify().Ok);
    }

    [Fact]
    public void AnchorLagging_AuditLineFailure_DoesNotReachCaller()
    {
        var ledger = WriteRecords(1);
        _anchors.FailAdvance = true;
        // The caller's record is already on disk when its anchor advance fails: break the log right then, so the extra line cannot be appended.
        _anchors.OnFailedAdvance = () => TestDirectories.ReplaceFileWithDirectory(_paths.AuditLogPath);

        var record = ledger.Write("owner", "anchor.caller", "allow", reason: "caller reason");

        Assert.Null(_anchors.OnFailedAdvance); // the hook ran, so the extra line really met a broken log
        Assert.Equal("anchor.caller", record.Action);
        Assert.Equal("caller reason", record.Reason);
        Assert.True(ledger.AnchorLagging);
    }

    [Fact]
    public void AnchorLagging_FirstWriteWithPinsMarker_OrderIsMarkerCallerLagging()
    {
        _anchors.FailAdvance = true;
        var ledger = NewLedger(_anchors);

        var record = ledger.Write("owner", "anchor.first", "allow");

        var actions = ledger.ReadAll().Select(r => r.Action).ToArray();
        Assert.Equal([AuditLedger.PinsCreatedAction, "anchor.first", LaggingAction], actions);
        Assert.Equal(1, LaggingLines());
        Assert.Equal("anchor.first", record.Action);
        Assert.True(ledger.AnchorLagging);
        Assert.True(ledger.Verify().Ok);
    }
}
