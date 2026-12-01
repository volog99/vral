using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>RECEIPT1: every audit record carries an Ed25519 receipt checkable with the public key alone, on top of the HMAC chain.</summary>
public sealed class AuditReceiptTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-audit-receipt-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public AuditReceiptTests() => _paths = new AssistantDataPaths(_dataRoot);

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private AuditLedger WriteRecords(int count)
    {
        var ledger = new AuditLedger(_paths);
        for (var i = 0; i < count; i++)
        {
            ledger.Write("owner", "receipt.test" + i, "allow", reason: "reason " + i, detail: "detail " + i);
        }

        return ledger;
    }

    /// <summary>A log as a version before RECEIPT4 wrote it: signed records but no pins-created marker (keys and pins kept).</summary>
    private AuditLedger WriteRecordsWithoutMarker(int count)
    {
        // The first write creates pins, marker and checkpoint; a fresh log under the existing checkpoint then gets no pending marker.
        new AuditLedger(_paths).Write("owner", "receipt.seed", "allow");
        File.Delete(_paths.AuditLogPath);
        var ledger = WriteRecords(count);
        File.Delete(_paths.AuditTailCheckpointPath);
        return ledger;
    }

    private int Markers() => Lines().Count(l => JsonSerializer.Deserialize<AuditRecord>(l)!.Action.StartsWith(AuditLedger.PinsCreatedAction, StringComparison.Ordinal));

    private void DeleteCheckpointAndPins()
    {
        File.Delete(_paths.AuditTailCheckpointPath);
        TestDirectories.DeleteRecursive(_paths.AuditPinsDirectory);
    }

    private byte[] PublicKey() => AuditLedger.ReadReceiptPublicKey(_paths.AuditReceiptPublicKeyPath);

    private string[] Lines() => TestDirectories.ReadSharedLines(_paths.AuditLogPath).ToArray();

    private void Replace(string[] lines) => File.WriteAllText(_paths.AuditLogPath, string.Join("\n", lines) + "\n");

    [Fact]
    public void NewRecordsCarrySig_AndPublicKeyOnlyVerifierIsOk()
    {
        var ledger = WriteRecords(3);

        Assert.All(ledger.ReadAll(), r => Assert.False(string.IsNullOrEmpty(r.Sig)));
        Assert.Equal(32, PublicKey().Length);
        var result = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.True(result.Ok, result.Why);
        Assert.Equal(Lines().Length, result.Lines);
        Assert.Equal(0, result.UnsignedLegacy);
        Assert.True(ledger.Verify().Ok);
    }

    [Theory]
    [InlineData("reason")]
    [InlineData("detail")]
    [InlineData("actor")]
    [InlineData("outcome")]
    public void ChangedField_FailsHmacAndReceipt_NamingTheLine(string field)
    {
        var ledger = WriteRecords(3);
        var lines = Lines();
        var node = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(lines[1])!;
        node[field] = JsonSerializer.SerializeToElement("changed");
        lines[1] = JsonSerializer.Serialize(node);
        Replace(lines);

        var hmac = ledger.Verify();
        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.False(hmac.Ok);
        Assert.False(receipt.Ok);
        Assert.Equal(2, receipt.BrokenAtLine);
    }

    [Fact]
    public void SigSwappedWithAnotherRecord_FailsHmacAndReceipt()
    {
        var ledger = WriteRecords(3);
        var lines = Lines();
        var a = JsonSerializer.Deserialize<AuditRecord>(lines[0])!;
        var b = JsonSerializer.Deserialize<AuditRecord>(lines[1])!;
        lines[0] = JsonSerializer.Serialize(a with { Sig = b.Sig });
        Replace(lines);

        Assert.False(ledger.Verify().Ok);
        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.False(receipt.Ok);
        Assert.Equal(1, receipt.BrokenAtLine);
    }

    [Fact]
    public void RecordWithoutSigAfterSignedOne_FailsBothVerifiers()
    {
        var ledger = WriteRecords(3);
        var lines = Lines();
        var last = JsonSerializer.Deserialize<AuditRecord>(lines[2])!;
        lines[2] = JsonSerializer.Serialize(last with { Sig = null });
        Replace(lines);

        Assert.False(ledger.Verify().Ok);
        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.False(receipt.Ok);
        Assert.Equal(3, receipt.BrokenAtLine);
    }

    [Fact]
    public void LegacyUnsignedRecords_PassHmac_AndAreReportedAsLegacy()
    {
        // Records written by the previous ledger version: the receipt key does not exist yet and the lines carry no sig (nor a marker).
        WriteRecordsWithoutMarker(2);
        var legacy = Lines().Select(l => JsonSerializer.Serialize(JsonSerializer.Deserialize<AuditRecord>(l)! with { Sig = null })).ToArray();
        Replace(legacy);
        File.Delete(_paths.AuditReceiptKeyPath);
        File.Delete(_paths.AuditReceiptPublicKeyPath);
        File.Delete(_paths.AuditReceiptStartPath);
        // The previous version had no checkpoint and no pinned copies either (RECEIPT3).
        File.Delete(_paths.AuditTailCheckpointPath);
        TestDirectories.DeleteRecursive(_paths.AuditPinsDirectory);

        var ledger = new AuditLedger(_paths);
        ledger.Write("owner", "receipt.after", "allow");

        Assert.True(ledger.Verify().Ok);
        var start = AuditLedger.ReadReceiptStart(_paths.AuditReceiptStartPath);
        Assert.Equal(3, start);
        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey(), start);
        Assert.True(receipt.Ok, receipt.Why);
        Assert.Equal(2, receipt.UnsignedLegacy);
        Assert.Equal(Lines().Length, receipt.Lines);
    }

    [Fact]
    public void StrippedSigsWithEditedFields_AreRejectedByTheAnchoredVerifier_AndByHmacVerify()
    {
        var ledger = WriteRecords(3);
        var start = AuditLedger.ReadReceiptStart(_paths.AuditReceiptStartPath);
        Assert.Equal(1, start);
        // Attacker without any key strips every sig and rewrites a field; prev/seq/mac keep linking.
        var lines = Lines()
            .Select(l => JsonSerializer.Deserialize<AuditRecord>(l)! with { Sig = null })
            .Select((r, i) => JsonSerializer.Serialize(i == 1 ? r with { Reason = "forged" } : r))
            .ToArray();
        Replace(lines);

        var anchored = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey(), start);
        Assert.False(anchored.Ok);
        Assert.Equal(1, anchored.BrokenAtLine);
        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void StrippedSigsOnly_NoEdit_AreRejectedByHmacVerify_ThroughTheAnchor()
    {
        var ledger = WriteRecords(3);
        // Nothing else changes, so the HMAC chain alone would accept this log: only the anchor catches it.
        Replace(Lines().Select(l => JsonSerializer.Serialize(JsonSerializer.Deserialize<AuditRecord>(l)! with { Sig = null })).ToArray());

        var result = ledger.Verify();
        Assert.False(result.Ok);
        Assert.Equal(1, result.BrokenAtLine);
    }

    [Fact]
    public void KeyWithoutAnchorFile_FailsClosedAtStartup()
    {
        WriteRecords(1);
        File.Delete(_paths.AuditReceiptStartPath);

        Assert.Throws<InvalidOperationException>(() => new AuditLedger(_paths));
    }

    [Fact]
    public void MissingReceiptKey_WithSignedRecords_FailsClosedAtStartup()
    {
        WriteRecords(2);
        File.Delete(_paths.AuditReceiptKeyPath);

        Assert.Throws<InvalidOperationException>(() => new AuditLedger(_paths));
    }

    [Fact]
    public void HostileInput_NeverThrows_AndNamesTheLine()
    {
        WriteRecords(2);
        var good = Lines();
        var record = JsonSerializer.Deserialize<AuditRecord>(good[1])!;
        var cases = new[]
        {
            JsonSerializer.Serialize(record with { Sig = "!!not-base64!!" }),
            JsonSerializer.Serialize(record with { Sig = new string('A', 4096) }),
            good[1].Replace("\"reason\":\"reason 0\"", "\"reason\":null"),
            "not json at all \0 \u0001",
            JsonSerializer.Serialize(record with { Actor = new string('x', 200_000) }),
        };

        foreach (var bad in cases)
        {
            Replace([good[0], bad, good[2]]);
            var result = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
            Assert.False(result.Ok);
            Assert.Equal(2, result.BrokenAtLine);
        }

        Replace(good);
        Assert.False(AuditLedger.VerifyReceipts(_paths.AuditLogPath, new byte[5]).Ok);
        Assert.False(AuditLedger.VerifyReceipts(_paths.AuditLogPath, []).Ok);
    }

    [Fact]
    public void WrongPublicKey_Fails()
    {
        WriteRecords(2);
        var other = new string('x', 8);
        var otherPaths = new AssistantDataPaths(_dataRoot + "-other");
        try
        {
            _ = new AuditLedger(otherPaths);
            var wrong = AuditLedger.ReadReceiptPublicKey(otherPaths.AuditReceiptPublicKeyPath);
            var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, wrong);
            Assert.False(receipt.Ok, other);
            Assert.Equal(1, receipt.BrokenAtLine);
        }
        finally
        {
            TestDirectories.DeleteRecursive(_dataRoot + "-other");
        }
    }

    [Fact]
    public void ReopenedLedger_KeepsTheSameKey_AndContinuesTheChain()
    {
        WriteRecords(2);
        var before = File.ReadAllText(_paths.AuditReceiptPublicKeyPath);
        var again = new AuditLedger(_paths);
        again.Write("owner", "receipt.reopen", "allow");

        Assert.Equal(before, File.ReadAllText(_paths.AuditReceiptPublicKeyPath));
        Assert.True(AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey()).Ok);
    }

    [Fact]
    public void PrivateSeed_IsNeverInTheLogOrThePublicFile_AndIsStoredProtected()
    {
        WriteRecords(3);
        var protectedBytes = File.ReadAllBytes(_paths.AuditReceiptKeyPath);
        var seed = LocalSecretBox.Unprotect(protectedBytes);
        Assert.Equal(32, seed.Length);

        var log = File.ReadAllBytes(_paths.AuditLogPath);
        Assert.False(Contains(log, seed));
        Assert.False(Contains(log, Convert.ToBase64String(seed).Select(c => (byte)c).ToArray()));
        Assert.False(Contains(log, Convert.ToHexStringLower(seed).Select(c => (byte)c).ToArray()));
        Assert.False(Contains(File.ReadAllBytes(_paths.AuditReceiptPublicKeyPath), seed));
        if (OperatingSystem.IsWindows())
        {
            Assert.NotEqual(seed, protectedBytes);
        }
        else
        {
            // Off Windows LocalSecretBox is access control only: the file must be owner read/write.
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_paths.AuditReceiptKeyPath));
        }
    }

    [Fact]
    public void NewRecords_CarryTheV2ReceiptMarker()
    {
        var ledger = WriteRecords(2);

        Assert.All(ledger.ReadAll(), r => Assert.StartsWith("v2:", r.Sig, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("reason", "a|b", "a¦b")]
    [InlineData("detail", "a|b", "a¦b")]
    [InlineData("reason", "a¦b", "a|b")]
    [InlineData("detail", "a¦b", "a|b")]
    public void PipeSwappedInSignedField_FailsReceipt_NamingTheLine(string field, string written, string swapped)
    {
        var ledger = WriteRecords(1);
        ledger.Write("owner", "receipt.pipe", "allow", reason: field == "reason" ? written : "", detail: field == "detail" ? written : "");
        var lines = Lines();
        // RECEIPT4: the first write also chains the pins-created marker, so find the line by its action.
        var at = Array.FindIndex(lines, l => JsonSerializer.Deserialize<AuditRecord>(l)!.Action == "receipt.pipe");
        Assert.Equal(lines.Length - 1, at);
        var node = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(lines[at])!;
        Assert.Equal(written, node[field].GetString());
        node[field] = JsonSerializer.SerializeToElement(swapped);
        lines[at] = JsonSerializer.Serialize(node);
        Replace(lines);

        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.False(receipt.Ok);
        Assert.Equal(at + 1, receipt.BrokenAtLine);
    }

    [Fact]
    public void V1Receipts_StillVerify()
    {
        var ledger = WriteRecords(3);
        Replace(Lines().Select(l => JsonSerializer.Serialize(ResignV1(JsonSerializer.Deserialize<AuditRecord>(l)!))).ToArray());

        var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey(), AuditLedger.ReadReceiptStart(_paths.AuditReceiptStartPath));
        Assert.True(receipt.Ok, receipt.Why);
        Assert.Equal(0, receipt.UnsignedLegacy);
        Assert.True(ledger.Verify().Ok);
    }

    [Fact]
    public void ReceiptWithTheWrongVersionMarker_Fails()
    {
        var ledger = WriteRecords(2);
        var records = Lines().Select(l => JsonSerializer.Deserialize<AuditRecord>(l)!).ToArray();
        var v1 = ResignV1(records[0]);
        var cases = new[]
        {
            v1 with { Sig = "v2:" + v1.Sig },
            records[0] with { Sig = records[0].Sig!["v2:".Length..] },
            records[0] with { Sig = "v3:" + records[0].Sig!["v2:".Length..] },
            records[0] with { Sig = "v2:!!not-base64!!" },
            records[0] with { Sig = "v2:" },
        };

        foreach (var bad in cases)
        {
            Replace([JsonSerializer.Serialize(bad), JsonSerializer.Serialize(records[1])]);
            var receipt = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
            Assert.False(receipt.Ok, bad.Sig);
            Assert.Equal(1, receipt.BrokenAtLine);
            Assert.False(ledger.Verify().Ok);
        }
    }

    [Fact]
    public void DuplicateProperty_FailsVerify_AsUnreadableLine()
    {
        var ledger = WriteRecords(3);
        var lines = Lines();
        lines[1] = lines[1].Replace("\"reason\":", "\"reason\":\"shown\",\"reason\":", StringComparison.Ordinal);
        Replace(lines);

        var result = ledger.Verify();
        Assert.False(result.Ok);
        Assert.Equal(2, result.BrokenAtLine);
        Assert.Equal("riga illeggibile: qualcuno ha scritto qui", result.Why);
    }

    [Fact]
    public void DuplicateProperty_FailsVerifyReceipts_AsUnreadableLine()
    {
        WriteRecords(3);
        var lines = Lines();
        lines[1] = lines[1].Replace("\"reason\":", "\"reason\":\"shown\",\"reason\":", StringComparison.Ordinal);
        Replace(lines);

        var result = AuditLedger.VerifyReceipts(_paths.AuditLogPath, PublicKey());
        Assert.False(result.Ok);
        Assert.Equal(2, result.BrokenAtLine);
        Assert.Equal("riga illeggibile: qualcuno ha scritto qui", result.Why);
    }

    /// <summary>Re-signs a record with the RECEIPT1 (v1) message, as the ledger on main wrote it: delimiter text, no version marker in the sig.</summary>
    private AuditRecord ResignV1(AuditRecord record)
    {
        string[] parts =
        [
            "v1", record.Seq.ToString(), record.At, record.Actor, record.Action, record.Outcome, record.Reason, record.Capability,
            record.RiskClass, record.AutonomyMode, record.NodeId, record.Detail, record.Prev,
        ];
        var message = System.Text.Encoding.UTF8.GetBytes("rz-audit-receipt-v1|" + string.Join('|', parts.Select(p => p.Replace("|", "¦"))) + "|" + record.Mac);
        using var key = NSec.Cryptography.Key.Import(
            NSec.Cryptography.SignatureAlgorithm.Ed25519, LocalSecretBox.Unprotect(File.ReadAllBytes(_paths.AuditReceiptKeyPath)), NSec.Cryptography.KeyBlobFormat.RawPrivateKey);
        return record with { Sig = Convert.ToBase64String(NSec.Cryptography.SignatureAlgorithm.Ed25519.Sign(key, message)) };
    }

    private string PinnedStart => Path.Combine(_paths.AuditPinsDirectory, "audit-receipt.start");

    private string PinnedPub => Path.Combine(_paths.AuditPinsDirectory, "audit-receipt.pub");

    [Fact]
    public void CutTail_FailsVerify_AsTailCut()
    {
        var ledger = WriteRecords(4);
        Replace(Lines()[..2]);

        var result = ledger.Verify();
        Assert.False(result.Ok);
        Assert.Contains("coda tagliata", result.Why);
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    [Fact]
    public void CutTail_ThenNextWrite_DoesNotMoveTheCheckpointBack()
    {
        var ledger = WriteRecords(5);
        Replace(Lines()[..2]);
        ledger.Write("owner", "receipt.after-cut", "allow");

        Assert.False(ledger.Verify().Ok);
        File.Delete(_paths.AuditTailCheckpointPath);
        ledger.Write("owner", "receipt.after-delete", "allow");
        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void CutTail_ThenMoreWritesThanTheCut_StillFailsVerify()
    {
        var ledger = WriteRecords(5);
        Replace(Lines()[..2]);
        for (var i = 0; i < 6; i++)
        {
            ledger.Write("owner", "receipt.after-cut" + i, "allow");
        }

        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void CutTail_WithTheOldCheckpointLineReplayedBeforeTheNextWrite_StillFailsVerify()
    {
        var ledger = WriteRecords(5);
        var saved = Lines()[4];
        Replace(Lines()[..2]);
        for (var i = 0; i < 4; i++)
        {
            ledger.Write("owner", "receipt.after-cut" + i, "allow");
        }

        var lines = Lines();
        Replace([.. lines[..^1], saved, lines[^1]]);
        ledger.Write("owner", "receipt.after-replay", "allow");
        Replace(Lines().Where(l => l != saved).ToArray());

        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void MissingPins_NextToACheckpoint_AreNotRecreated()
    {
        WriteRecords(2);
        TestDirectories.DeleteRecursive(_paths.AuditPinsDirectory);

        Assert.False(new AuditLedger(_paths).Verify().Ok);
        Assert.False(File.Exists(PinnedStart));
    }

    [Fact]
    public void CheckpointOneRecordBehind_CrashBetweenAppendAndCheckpoint_IsNotAnError()
    {
        var ledger = WriteRecords(2);
        var previous = File.ReadAllText(_paths.AuditTailCheckpointPath);
        ledger.Write("owner", "receipt.next", "allow");
        File.WriteAllText(_paths.AuditTailCheckpointPath, previous);

        var result = ledger.Verify();
        Assert.True(result.Ok, result.Why);
    }

    [Fact]
    public void MissingCheckpoint_WithSignedRecords_FailsClosed()
    {
        var ledger = WriteRecords(2);
        File.Delete(_paths.AuditTailCheckpointPath);

        Assert.False(ledger.Verify().Ok);
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    [Fact]
    public void CheckpointWithForeignSignature_FailsClosed()
    {
        var ledger = WriteRecords(3);
        var sig = File.ReadAllText(_paths.AuditTailCheckpointPath).Trim().Split(' ')[^1];
        // Points at a record that exists with its real Mac: only the checkpoint signature can reject it.
        var first = JsonSerializer.Deserialize<AuditRecord>(Lines()[0])!;
        File.WriteAllText(_paths.AuditTailCheckpointPath, $"1 {first.Mac} {sig}");
        Replace(Lines()[..1]);

        Assert.False(ledger.Verify().Ok);
    }

    [Fact]
    public void ChangedStart_FailsVerify_AndStartupRecordsTheReason()
    {
        var ledger = WriteRecords(2);
        File.WriteAllText(_paths.AuditReceiptStartPath, "3");

        var result = ledger.Verify();
        Assert.False(result.Ok);
        Assert.Contains("copia fissata", result.Why);
        var reopened = new AuditLedger(_paths);
        Assert.Contains(reopened.ReadAll(), r => r.Action.StartsWith("audit.pin_mismatch", StringComparison.Ordinal) && r.Outcome == "deny");
        Assert.False(reopened.Verify().Ok);
    }

    [Fact]
    public void StartChangedTogetherWithItsPin_FailsThroughTheCheckpointSignature()
    {
        WriteRecords(2);
        File.WriteAllText(_paths.AuditReceiptStartPath, "3");
        File.WriteAllText(PinnedStart, "3");

        var reopened = new AuditLedger(_paths);
        Assert.False(reopened.Verify().Ok);
        reopened.Write("owner", "receipt.after", "allow");
        Assert.False(reopened.Verify().Ok);
    }

    [Fact]
    public void ChangedPub_FailsVerify_AndIsNotRepairedAtStartup()
    {
        var ledger = WriteRecords(1);
        File.WriteAllText(_paths.AuditReceiptPublicKeyPath, Convert.ToBase64String(new byte[32]));

        Assert.False(ledger.Verify().Ok);
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    [Fact]
    public void SignedLogFromPreviousVersion_GetsPinsAndCheckpointOnce()
    {
        WriteRecordsWithoutMarker(2);
        DeleteCheckpointAndPins();
        Assert.Equal(0, Markers());

        var ledger = new AuditLedger(_paths);

        Assert.Equal(File.ReadAllText(_paths.AuditReceiptStartPath).Trim(), File.ReadAllText(PinnedStart).Trim());
        Assert.Equal(Convert.ToBase64String(PublicKey()), File.ReadAllText(PinnedPub).Trim());
        Assert.Equal(0, Markers());
        Assert.Equal(2, Lines().Length);

        ledger.Write("owner", "receipt.after", "allow");
        Assert.True(File.Exists(_paths.AuditTailCheckpointPath));
        Assert.Equal(1, Markers());
        var result = ledger.Verify();
        Assert.True(result.Ok, result.Why);

        var reopened = new AuditLedger(_paths);
        reopened.Write("owner", "receipt.again", "allow");
        Assert.Equal(1, Markers());
        Assert.True(reopened.Verify().Ok);
    }

    [Fact]
    public void CheckpointAndPinsDeletedTogether_AfterTheMarker_AreNotRecreated()
    {
        WriteRecords(3);
        DeleteCheckpointAndPins();

        var reopened = new AuditLedger(_paths);

        Assert.False(File.Exists(PinnedStart));
        Assert.False(File.Exists(PinnedPub));
        Assert.False(File.Exists(_paths.AuditTailCheckpointPath));
        Assert.Contains(reopened.ReadAll(), r => r.Action.StartsWith("audit.pin_mismatch", StringComparison.Ordinal) && r.Outcome == "deny");
        var result = reopened.Verify();
        Assert.False(result.Ok);
        Assert.Contains("checkpoint", result.Why);
        Assert.Contains("copie fissate", result.Why);
    }

    [Fact]
    public void CheckpointAndPinsDeleted_WithTheTailCutAfterTheMarker_StillFailVerify()
    {
        WriteRecords(5);
        DeleteCheckpointAndPins();
        Replace(Lines()[..3]);

        Assert.False(new AuditLedger(_paths).Verify().Ok);
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    [Fact]
    public void CheckpointAndPinsDeleted_WithStartRewrittenLater_StillFailVerify()
    {
        WriteRecords(3);
        DeleteCheckpointAndPins();
        File.WriteAllText(_paths.AuditReceiptStartPath, "3");

        Assert.False(new AuditLedger(_paths).Verify().Ok);
        Assert.False(File.Exists(PinnedStart));
    }

    [Fact]
    public void FreshDataFolder_ConstructorWritesNothing_FirstWriteAppendsMarkerThenRecord()
    {
        var first = new AuditLedger(_paths);
        Assert.False(File.Exists(_paths.AuditLogPath));

        first.Write("owner", "receipt.first", "allow");
        var actions = Lines().Select(l => JsonSerializer.Deserialize<AuditRecord>(l)!).ToArray();
        Assert.Equal([AuditLedger.PinsCreatedAction, "receipt.first"], actions.Select(r => r.Action).ToArray());
        Assert.Equal(actions[0].Mac, actions[1].Prev);
        Assert.True(first.Verify().Ok);

        DeleteCheckpointAndPins();
        var reopened = new AuditLedger(_paths);

        Assert.Equal(1, Markers());
        Assert.False(File.Exists(PinnedStart));
        Assert.False(reopened.Verify().Ok);
    }

    [Fact]
    public void FailedMarkerAppend_FailsTheCallersWrite_AndNoRecordIsWrittenWithoutItsMarker()
    {
        var ledger = new AuditLedger(_paths);
        TestDirectories.ReplaceFileWithDirectory(_paths.AuditLogPath);

        Assert.ThrowsAny<Exception>(() => ledger.Write("owner", "receipt.lost", "allow"));

        TestDirectories.DeleteRecursive(_paths.AuditLogPath);
        Assert.False(File.Exists(_paths.AuditLogPath));
        ledger.Write("owner", "receipt.next", "allow");
        Assert.Equal([AuditLedger.PinsCreatedAction, "receipt.next"], Lines().Select(l => JsonSerializer.Deserialize<AuditRecord>(l)!.Action).ToArray());
    }

    [Fact]
    public void StalePendingInstance_AfterAnotherWroteTheMarker_AndTheTailIsCut_DoesNotLaunderTheCut()
    {
        var stale = new AuditLedger(_paths);
        var service = new AuditLedger(_paths);
        service.Write("owner", "receipt.one", "allow");
        service.Write("owner", "receipt.two", "allow");
        Replace(Lines()[..2]);
        File.Delete(_paths.AuditTailCheckpointPath);

        stale.Write("owner", "receipt.stale", "allow");

        Assert.Equal(1, Markers());
        Assert.False(File.Exists(_paths.AuditTailCheckpointPath));
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    [Fact]
    public void DuplicateActionKey_CountsAsMarkerMayExist_PinsNotRecreated()
    {
        WriteRecordsWithoutMarker(2);
        DeleteCheckpointAndPins();
        var lines = Lines();
        // Last-one-wins would read "receipt.test0" and hide the marker; the strict reader refuses the line instead.
        lines[0] = lines[0].Replace("\"action\":", "\"action\":\"" + AuditLedger.PinsCreatedAction + "\",\"action\":", StringComparison.Ordinal);
        Replace(lines);

        var ledger = new AuditLedger(_paths);

        Assert.False(File.Exists(PinnedStart));
        Assert.False(File.Exists(PinnedPub));
        var last = ledger.ReadRecent(1)[0];
        Assert.Equal("audit.pin_mismatch", last.Action);
        Assert.Equal("deny", last.Outcome);
        Assert.Contains("il registro dice che erano stati creati", last.Reason);
    }

    [Fact]
    public void PinsPresent_NoCheckpointNoMarker_FirstWriteAddsOneMarkerAndTheCheckpoint()
    {
        WriteRecordsWithoutMarker(2);
        var pinnedStart = File.ReadAllText(PinnedStart);
        var pinnedPub = File.ReadAllText(PinnedPub);
        Assert.False(File.Exists(_paths.AuditTailCheckpointPath));
        Assert.Equal(0, Markers());

        var ledger = new AuditLedger(_paths);
        Assert.Equal(0, Markers());
        ledger.Write("owner", "receipt.after", "allow");

        Assert.Equal(1, Markers());
        Assert.True(File.Exists(_paths.AuditTailCheckpointPath));
        Assert.Equal(pinnedStart, File.ReadAllText(PinnedStart));
        Assert.Equal(pinnedPub, File.ReadAllText(PinnedPub));
        Assert.True(ledger.Verify().Ok, ledger.Verify().Why);

        new AuditLedger(_paths).Write("owner", "receipt.again", "allow");
        Assert.Equal(1, Markers());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StrippedSigs_RaisedStartAndPin_DeletedCheckpoint_FailVerify_EvenAfterAWrite(bool cutTail)
    {
        WriteRecords(4);
        var lines = Lines();
        if (cutTail)
        {
            lines = lines[..3];
        }

        // The HMAC canonical form leaves Sig out, so stripping it keeps the chain; a raised .start (and its pin) relabels them as legacy.
        Replace(lines.Select(l => JsonSerializer.Serialize(JsonSerializer.Deserialize<AuditRecord>(l)! with { Sig = null })).ToArray());
        File.WriteAllText(_paths.AuditReceiptStartPath, "1000");
        File.WriteAllText(PinnedStart, "1000");
        File.Delete(_paths.AuditTailCheckpointPath);

        var ledger = new AuditLedger(_paths);
        Assert.False(ledger.Verify().Ok);

        // The chained marker is the anchor: a fresh checkpoint written over the stripped tail must not launder it.
        ledger.Write("owner", "receipt.after", "allow");
        Assert.False(ledger.Verify().Ok);
        Assert.False(new AuditLedger(_paths).Verify().Ok);
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}
