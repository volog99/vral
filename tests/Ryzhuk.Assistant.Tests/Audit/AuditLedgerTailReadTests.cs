using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>
/// QUALFIX1-S7 (audit R11): <see cref="AuditLedger.ReadRecent"/> and the start-up anchor read only the file tail. Ledgers are
/// generated in a temp dir; lines are written by hand where a real <see cref="AuditLedger.Write"/> would be too slow (fsync per line)
/// or cannot produce the shape under test (garbage, torn line, CRLF, very long line). The chain format itself is untouched.
/// </summary>
public sealed class AuditLedgerTailReadTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-audit-tail-" + Guid.NewGuid().ToString("n"));
    private AssistantDataPaths? _paths;

    private AssistantDataPaths Paths => _paths ??= new AssistantDataPaths(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private static AuditRecord Record(long seq, string detail = "") => new()
    {
        Seq = seq,
        At = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seq).ToString("O"),
        Actor = "tester",
        Action = "tail.test",
        Outcome = "allow",
        Detail = detail,
        Prev = new string('0', 64),
        Mac = "m" + seq,
    };

    private static string Line(long seq, string detail = "") => JsonSerializer.Serialize(Record(seq, detail));

    private void WriteRaw(string content) => File.WriteAllBytes(Paths.AuditLogPath, new UTF8Encoding(false).GetBytes(content));

    [Fact]
    public void ReadRecent_OnManyBlocks_EqualsTheTailOfAFullScan_ForSeveralWindows()
    {
        // TailBlockSize + 1 lines of ~200 bytes span ~200 blocks and force several buffer doublings, and a TailBlockSize / 2 window still has older lines to exclude.
        const int lines = AuditLedger.TailBlockSize + 1;
        var sb = new StringBuilder();
        for (var i = 1; i <= lines; i++)
        {
            sb.Append(Line(i, i % 7 == 0 ? "caffè ünï ✓ " + i : "d" + i)).Append('\n');
        }

        WriteRaw(sb.ToString());
        var ledger = new AuditLedger(Paths);
        var all = ledger.ReadAll();

        // TailBlockSize / 2 is the large window that stops mid-file after several buffer doublings (4096 now reaches the file start).
        foreach (var n in new[] { 1, 2, 7, 100, AuditLedger.TailBlockSize / 2, 4096, lines - 1, lines, 250_000 })
        {
            var recent = ledger.ReadRecent(n);
            Assert.Equal(all.TakeLast(n).Select(r => r.Seq), recent.Select(r => r.Seq));
            Assert.Equal(all.TakeLast(n), recent);
        }

        Assert.Equal(lines, ledger.ReadRecent(1)[0].Seq);
    }

    [Fact]
    public void ReadRecent_AndTheConstructor_NeverTouchEarlyLines_ThatAFullScanChokesOn()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 3000; i++)
        {
            sb.Append("{this is not json ").Append(i).Append('\n');
        }

        for (var i = 1; i <= 5; i++)
        {
            sb.Append(Line(3000 + i)).Append('\n');
        }

        WriteRaw(sb.ToString());

        var ledger = new AuditLedger(Paths); // the old constructor scanned the whole file and threw here
        Assert.Throws<JsonException>(() => ledger.ReadAll());

        // RECEIPT4: no checkpoint and no pins over unreadable lines means the pins-created marker may exist (fail closed), so the
        // constructor records the missing pins as a chained deny right after the readable tail.
        var recent = ledger.ReadRecent(3);
        Assert.Equal([3004L, 3005, 3006], recent.Select(r => r.Seq));
        Assert.Equal("audit.pin_mismatch", recent[^1].Action);
        Assert.Equal("deny", recent[^1].Outcome);

        var next = ledger.Write("tester", "tail.after", "allow");
        Assert.Equal(3007, next.Seq);
        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void Constructor_WithValidCheckpointAndPins_AddsNothing_OverUnreadableHeadLines()
    {
        var seeded = new AuditLedger(Paths);
        seeded.Write("tester", "tail.one", "allow");
        seeded.Write("tester", "tail.two", "allow");
        var tail = TestDirectories.ReadSharedText(Paths.AuditLogPath);
        var sb = new StringBuilder();
        for (var i = 0; i < 3000; i++)
        {
            sb.Append("{this is not json ").Append(i).Append('\n');
        }

        WriteRaw(sb.Append(tail).ToString());
        var before = TestDirectories.ReadSharedText(Paths.AuditLogPath);

        var ledger = new AuditLedger(Paths); // fast path: the checkpoint exists, so the log is never scanned for the marker
        Assert.Equal(before, TestDirectories.ReadSharedText(Paths.AuditLogPath));
        Assert.Equal("tail.two", ledger.ReadRecent(1)[0].Action);
    }

    [Fact]
    public void Constructor_WithCheckpoint_NeverScansUnreadableHeadLines_EvenWhenPinsAreMissing()
    {
        var seeded = new AuditLedger(Paths);
        seeded.Write("tester", "tail.one", "allow");
        var tail = TestDirectories.ReadSharedText(Paths.AuditLogPath);
        WriteRaw("{this is not json\n" + tail);
        TestDirectories.DeleteRecursive(Paths.AuditPinsDirectory);

        var ledger = new AuditLedger(Paths);

        // A scan would fail on line 1 and wrongly claim the checkpoint is missing too; the fast path only reports the pins.
        var last = ledger.ReadRecent(1)[0];
        Assert.Equal("audit.pin_mismatch", last.Action);
        Assert.Equal("mancano le copie fissate di audit-receipt.start/.pub", last.Reason);
    }

    [Fact]
    public void ReadRecent_FileWithoutTrailingNewline_ReturnsTheLastLine()
    {
        WriteRaw(Line(1) + "\n" + Line(2) + "\n" + Line(3));
        var ledger = new AuditLedger(Paths);

        Assert.Equal([2L, 3], ledger.ReadRecent(2).Select(r => r.Seq));
        Assert.Equal(3, ledger.ReadRecent(1)[0].Seq);
    }

    [Fact]
    public void ReadRecent_TrailingBlankAndWhitespaceLines_AreSkipped()
    {
        WriteRaw(Line(1) + "\n" + Line(2) + "\n\n   \n\t\n\n");
        var ledger = new AuditLedger(Paths);

        Assert.Equal([1L, 2], ledger.ReadRecent(5).Select(r => r.Seq));
        Assert.Equal(2, ledger.ReadRecent(1)[0].Seq);
    }

    [Fact]
    public void ReadRecent_ManyBlankLinesBeyondOneBlock_StillFindsTheRecords()
    {
        WriteRaw(Line(1) + "\n" + Line(2) + "\n" + new string('\n', 20_000));
        var ledger = new AuditLedger(Paths);

        Assert.Equal([1L, 2], ledger.ReadRecent(2).Select(r => r.Seq));
    }

    [Fact]
    public void ReadRecent_SingleLineFile_AndBomFirstLine_AsTheRealWriterProducesIt()
    {
        var ledger = new AuditLedger(Paths);
        var first = ledger.Write("tester", "tail.first", "allow");
        Assert.True(File.ReadAllBytes(Paths.AuditLogPath).AsSpan().StartsWith(Encoding.UTF8.GetPreamble()), "the real writer puts a BOM on the first line");

        var restarted = new AuditLedger(Paths);
        var only = Assert.Single(restarted.ReadRecent(10), r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal));
        Assert.Equal(first, only);
        Assert.Equal(first, Assert.Single(restarted.ReadAll(), r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)));
    }

    [Fact]
    public void ReadRecent_EmptyFile_MissingFile_AndNonPositiveCount_ReturnNothing()
    {
        var missing = new AuditLedger(Paths);
        Assert.Empty(missing.ReadRecent(5));

        WriteRaw("");
        var empty = new AuditLedger(Paths);
        Assert.Empty(empty.ReadRecent(5));
        Assert.Empty(empty.ReadAll());
        Assert.True(empty.Verify().Ok);

        WriteRaw(Line(1) + "\n");
        var one = new AuditLedger(Paths);
        Assert.Empty(one.ReadRecent(0));
        Assert.Empty(one.ReadRecent(-3));
    }

    [Fact]
    public void ReadRecent_TornLastLine_KeepsTodaysBehaviour_ItThrowsJsonException_AndSoDoesTheConstructor()
    {
        // Behaviour before QUALFIX1-S7: ReadLast() deserialized every line and let the JsonException of a torn line escape.
        // Kept on purpose: the ledger refuses to anchor on a line it cannot read.
        WriteRaw(Line(1) + "\n" + Line(2)[..40]);

        Assert.Throws<JsonException>(() => new AuditLedger(Paths));
    }

    [Fact]
    public void ReadRecent_LiteralNullLinesAtTheEnd_AreSkippedLikeReadAll()
    {
        WriteRaw(Line(1) + "\n" + Line(2) + "\nnull\nnull\n");
        var ledger = new AuditLedger(Paths);

        Assert.Equal([1L, 2], ledger.ReadAll().Select(r => r.Seq));
        Assert.Equal([2L], ledger.ReadRecent(1).Select(r => r.Seq));
        Assert.Equal([1L, 2], ledger.ReadRecent(5).Select(r => r.Seq));
    }

    [Fact]
    public void ReadRecent_CrLfLines_MatchReadAll()
    {
        var sb = new StringBuilder();
        for (var i = 1; i <= 500; i++)
        {
            sb.Append(Line(i, "crlf " + i)).Append("\r\n");
        }

        WriteRaw(sb.ToString());
        var ledger = new AuditLedger(Paths);

        Assert.Equal(ledger.ReadAll().TakeLast(37), ledger.ReadRecent(37));
    }

    [Fact]
    public void ReadRecent_LinesLongerThanTheReadBlock_AreReturnedWhole()
    {
        var huge = new string('x', 20_000);
        WriteRaw(Line(1, huge) + "\n" + Line(2, "short") + "\n" + Line(3, huge + "é") + "\n");
        var ledger = new AuditLedger(Paths);

        var recent = ledger.ReadRecent(3);
        Assert.Equal(ledger.ReadAll(), recent);
        Assert.Equal(huge + "é", recent[2].Detail);
        Assert.Equal([2L, 3], ledger.ReadRecent(2).Select(r => r.Seq));
    }

    [Fact]
    public void ReadRecent_MultiByteCharactersStraddlingBlockBoundaries_AreDecodedIntact()
    {
        // Varying line lengths put the 4 KiB block boundaries inside multi-byte characters at many different offsets.
        var sb = new StringBuilder();
        for (var i = 1; i <= 800; i++)
        {
            sb.Append(Line(i, new string('é', 1 + (i * 37 % 211)) + "日本語😀" + i)).Append('\n');
        }

        WriteRaw(sb.ToString());
        var ledger = new AuditLedger(Paths);
        var all = ledger.ReadAll();

        for (var n = 1; n <= 800; n += 53)
        {
            Assert.Equal(all.TakeLast(n), ledger.ReadRecent(n));
        }
    }

    [Fact]
    public void Write_AfterARestart_ContinuesSeqAndPrevFromTheTrueLastRecord_AndVerifyIsOkOnTheFullChain()
    {
        var first = new AuditLedger(Paths);
        for (var i = 0; i < 5; i++)
        {
            first.Write("tester", "tail.chain", "allow", detail: "n" + i);
        }

        var lastBefore = first.ReadAll()[^1];
        var second = new AuditLedger(Paths);
        var next = second.Write("tester", "tail.chain", "allow", detail: "after restart");

        Assert.Equal(lastBefore.Seq + 1, next.Seq);
        Assert.Equal(lastBefore.Mac, next.Prev);

        var third = new AuditLedger(Paths);
        third.Write("tester", "tail.chain", "allow", detail: "after second restart");

        var verify = third.Verify();
        Assert.True(verify.Ok, verify.Why);
        Assert.Equal(8, verify.Lines); // 7 records + the pins-created marker
        Assert.Equal(Enumerable.Range(1, 8).Select(i => (long)i), third.ReadAll().Select(r => r.Seq));
    }

    [Fact]
    public void Write_FromTwoLedgersOverTheSameFile_ReAnchorsOnTheTail_AndKeepsTheChainValid()
    {
        var a = new AuditLedger(Paths);
        a.Write("tester", "tail.a", "allow");
        var b = new AuditLedger(Paths);
        b.Write("tester", "tail.b", "allow"); // a's cached size is now stale: its next Write must re-read the tail
        var next = a.Write("tester", "tail.a2", "allow");

        Assert.Equal(4, next.Seq); // marker + 3 records
        Assert.True(a.Verify().Ok);
    }

    [Fact]
    public async Task Write_FromManyThreads_KeepsUniqueSequenceAndAValidChain()
    {
        var ledger = new AuditLedger(Paths);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 10; i++)
            {
                ledger.Write("tester", "tail.concurrent", "allow", detail: $"{t}-{i}");
            }
        })));

        var verify = new AuditLedger(Paths).Verify();
        Assert.True(verify.Ok, verify.Why);
        Assert.Equal(41, verify.Lines); // 40 records + the pins-created marker
    }

    [Fact]
    public void Write_DoesNotLetASecretIntoTheLedgerThroughTheNewRead_AndLedgerLinesAreNeverRewritten()
    {
        var canary = "sk-" + new string('b', 30);
        var ledger = new AuditLedger(Paths);
        ledger.Write("tester", "tail.secret", "allow", reason: canary, detail: canary);
        var before = File.ReadAllBytes(Paths.AuditLogPath);

        var restarted = new AuditLedger(Paths);
        _ = restarted.ReadRecent(10);
        restarted.Write("tester", "tail.after", "allow");

        var after = File.ReadAllBytes(Paths.AuditLogPath);
        Assert.True(after.AsSpan().StartsWith(before), "existing ledger bytes must never change");
        Assert.DoesNotContain(canary, Encoding.UTF8.GetString(after));
    }
}
