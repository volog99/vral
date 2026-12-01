using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Identity.Import;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

[Trait("Category", "Slow")]
public sealed class IdentityBundleIntakeTests : IDisposable
{
    private readonly IdentityBundleFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static Dictionary<string, string> Files(params (string Rel, string Text)[] files) => files.ToDictionary(x => x.Rel, x => x.Text);

    private void AssertRefused(string name, string code, bool nothingCopied = true)
    {
        var ex = _f.Refusal(name);
        Assert.Equal(code, ex.Code);
        if (nothingCopied)
        {
            Assert.Empty(_f.InboxEntries());
        }
    }

    [Fact]
    public void WrongSha256_IsTotalRefusal_NothingCopied()
    {
        _f.Make("b1", Files(("a.md", "one"), ("sub/b.md", "two")));
        _f.WriteManifest("b1", new Dictionary<string, string> { ["a.md"] = IdentityBundleFixture.Sha("one"u8.ToArray()), ["sub/b.md"] = new string('0', 64) });

        AssertRefused("b1", IdentityBundleCodes.HashMismatch);
        var audit = Assert.Single(_f.AuditFor("identity.import.refused"));
        Assert.Equal(IdentityBundleCodes.HashMismatch, audit.Reason);
        Assert.Empty(_f.AuditFor("identity.import.received"));
    }

    [Fact]
    public void MissingListedFile_IsHashMismatch()
    {
        _f.Make("b1", Files(("a.md", "one"), ("b.md", "two")));
        File.Delete(Path.Combine(_f.BundleDir("b1"), "files", "b.md"));

        AssertRefused("b1", IdentityBundleCodes.HashMismatch);
    }

    [Fact]
    public void UnlistedExtraFile_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        _f.WriteFile("b1", "extra.md", "x"u8.ToArray());

        var ex = _f.Refusal("b1");
        Assert.Equal(IdentityBundleCodes.UnlistedFile, ex.Code);
        Assert.Contains("extra.md", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_f.InboxEntries());
    }

    [Theory]
    [InlineData(".env")]
    [InlineData("telegram.json")]
    [InlineData("token")]
    [InlineData("a/.credentials.json")]
    [InlineData("a/x.credentials.bak")]
    [InlineData("run.LOG")]
    [InlineData("x.lock")]
    [InlineData("x.pid")]
    [InlineData("x.heartbeat")]
    [InlineData("STATO.json.bak")]
    [InlineData("__pycache__/m.pyc")]
    public void DeniedFile_IsRefused(string rel)
    {
        _f.Make("b1", Files(("ok.md", "fine"), (rel, "harmless")));

        AssertRefused("b1", IdentityBundleCodes.DeniedFile);
    }

    [Fact]
    public void FakeSecret_IsRefused_ReportingThePathOnly()
    {
        var secret = "ghp_" + new string('A', 8) + new string('b', 8) + new string('7', 8) + new string('Q', 8);
        _f.Make("b1", Files(("ok.md", "fine"), ("notes/leak.md", "token is " + secret)));

        var ex = _f.Refusal("b1");

        Assert.Equal(IdentityBundleCodes.Secret, ex.Code);
        Assert.Contains("notes/leak.md", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
        var audit = Assert.Single(_f.AuditFor("identity.import.refused"));
        Assert.Contains("notes/leak.md", audit.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, TestDirectories.ReadSharedText(_f.Paths.AuditLogPath), StringComparison.Ordinal);
        Assert.Empty(_f.InboxEntries());
    }

    [SkippableFact]
    public void Symlink_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var outside = Path.Combine(_f.Root, "outside.txt");
        File.WriteAllText(outside, "x");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_f.BundleDir("b1"), "files", "link.md"), outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Skip.If(true, "symbolic links cannot be created in this environment");
        }

        AssertRefused("b1", IdentityBundleCodes.Symlink);
    }

    [Fact]
    public void OversizeFile_AndTooManyFiles_AreRefused()
    {
        _f.Make("big", Files(("a.md", "one")));
        _f.WriteFile("big", "huge.bin", new byte[IdentityBundleIntake.MaxFileBytes + 1]);
        AssertRefused("big", IdentityBundleCodes.TooLarge);

        var many = Enumerable.Range(0, IdentityBundleIntake.MaxFiles + 1).ToDictionary(i => $"f{i}.md", i => "n" + i);
        _f.Make("many", many);
        AssertRefused("many", IdentityBundleCodes.TooLarge);
    }

    [Fact]
    public void BundleOverTheTotalCap_IsRefused()
    {
        var name = "sum";
        _f.Make(name, Files(("a.md", "one")));
        for (var i = 0; i < 17; i++)
        {
            _f.WriteFile(name, $"p{i}.bin", new byte[IdentityBundleIntake.MaxFileBytes - 1]);
        }

        AssertRefused(name, IdentityBundleCodes.TooLarge);
    }

    [Fact]
    public void ValidBundle_IsCopiedToInbox_WithTheSameHashes()
    {
        var files = Files((IdentityBundleIntake.CoreFileName, "core text"), ("skills/x/SKILL.md", "skill text"), ("notes.md", "notes"));
        _f.Make("b1", files, skipped: ["telegram.json"]);

        var bundle = _f.Intake.Receive("b1", CancellationToken.None);

        Assert.Equal(64, bundle.BundleHash.Length);
        Assert.Equal(Path.Combine(_f.Paths.IdentityInboxDir, bundle.BundleHash), bundle.InboxDir);
        Assert.Equal(["telegram.json"], bundle.Skipped);
        Assert.Equal(files.Count, bundle.Files.Count);
        foreach (var file in bundle.Files)
        {
            var bytes = Encoding.UTF8.GetBytes(files[file.RelativePath]);
            Assert.Equal(IdentityBundleFixture.Sha(bytes), file.Sha256);
            Assert.Equal(bytes.Length, file.Length);
            Assert.StartsWith(bundle.InboxDir, file.QuarantinePath, StringComparison.Ordinal);
            Assert.Equal(bytes, File.ReadAllBytes(file.QuarantinePath));
        }

        Assert.Single(_f.AuditFor("identity.import.received"));
        Assert.Empty(_f.AuditFor("identity.import.refused"));
    }

    [Theory]
    [InlineData("memory-candidates.json")]
    [InlineData("Memory-Candidates.JSON")]
    public void TheImportersCandidatesName_IsReservedAtTheRoot_IgnoringCase_NothingCopied(string key)
    {
        _f.Make("b1", Files(("a.md", "one"), (key, "[]")));

        AssertRefused("b1", IdentityBundleCodes.BadPath);
    }

    [Fact]
    public void ATamperedExistingInboxCopy_HasItsOwnCode_AndIsNeverRepaired()
    {
        _f.Make("b1", Files(("a.md", "one"), ("sub/b.md", "two")));
        var first = _f.Intake.Receive("b1", CancellationToken.None);
        var tampered = Path.Combine(first.InboxDir, "sub", "b.md");
        File.WriteAllText(tampered, "changed");

        var ex = _f.Refusal("b1");

        Assert.Equal(IdentityBundleCodes.InboxMismatch, ex.Code);
        Assert.Equal("changed", File.ReadAllText(tampered));
    }

    [Fact]
    public void ReceiveTwice_IsIdempotent_SameInboxDir()
    {
        _f.Make("b1", Files(("a.md", "one"), ("sub/b.md", "two")));

        var first = _f.Intake.Receive("b1", CancellationToken.None);
        var second = _f.Intake.Receive("b1", CancellationToken.None);

        Assert.Equal(first.BundleHash, second.BundleHash);
        Assert.Equal(first.InboxDir, second.InboxDir);
        Assert.Single(_f.InboxEntries());
        Assert.Equal(first.Files.Select(x => x.Sha256), second.Files.Select(x => x.Sha256));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("/etc/x")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("C:x")]
    [InlineData("C:\\x")]
    [InlineData("a\\b")]
    [InlineData("a:stream")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("lpt1/x")]
    [InlineData("a. ")]
    [InlineData("a\u0000b")]
    [InlineData("a\u0007b")]
    [InlineData("a/")]
    public void ManifestKeyTraversal_IsRefused(string key)
    {
        AssertKeyRefused(key);
    }

    [Fact]
    public void ManifestKey_OverTheLengthCap_IsRefused() => AssertKeyRefused(new string('k', IdentityBundleIntake.MaxKeyLength + 1));

    private void AssertKeyRefused(string key)
    {
        _f.Make("b1", Files(("ok.md", "fine")));
        var outside = Path.Combine(_f.Root, "sentinel.txt");
        File.WriteAllText(outside, "untouched");
        _f.WriteManifest("b1", new Dictionary<string, string> { ["ok.md"] = IdentityBundleFixture.Sha("fine"u8.ToArray()), [key] = new string('0', 64) });

        var ex = _f.Refusal("b1");

        Assert.Equal(IdentityBundleCodes.BadPath, ex.Code);
        Assert.Empty(_f.InboxEntries());
        Assert.Equal("untouched", File.ReadAllText(outside));
        Assert.Equal(["b1"], Directory.GetFileSystemEntries(_f.Paths.IdentityImportDropDir).Select(Path.GetFileName));
    }

    [Fact]
    public void ManifestCaseInsensitiveDuplicateKeys_AreRefused()
    {
        _f.Make("b1", Files(("A.md", "one"), ("a.md", "two")));

        AssertRefused("b1", IdentityBundleCodes.BadPath);
    }

    [Fact]
    public void ManifestKeys_DifferingOnlyByNormalizationForm_AreRefused()
    {
        _f.Make("b1", Files(("caf\u00e9.md", "one"), ("cafe\u0301.md", "two")));

        AssertRefused("b1", IdentityBundleCodes.BadPath);
    }

    [Fact]
    public void NonAsciiBadKey_IsNamedByIndexNeverEchoed()
    {
        _f.Make("b1", Files(("ok.md", "fine")));
        _f.WriteManifest("b1", new Dictionary<string, string> { ["ok.md"] = IdentityBundleFixture.Sha("fine"u8.ToArray()), ["\u202e..\u00e9/x"] = new string('0', 64) });

        var ex = _f.Refusal("b1");

        Assert.Equal(IdentityBundleCodes.BadPath, ex.Code);
        Assert.DoesNotContain("\u202e", ex.Message, StringComparison.Ordinal);
        Assert.Matches("#[0-9]+", ex.Message);
    }

    [Fact]
    public void MalformedManifest_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        _f.WriteManifestJson("b1", "{\"files\": {");
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);

        _f.WriteManifestJson("b1", "[]");
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);

        _f.WriteManifestJson("b1", "{\"files\":{\"a.md\":\"not-a-hash\"}}");
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);

        File.Delete(Path.Combine(_f.BundleDir("b1"), "MANIFEST.json"));
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);
    }

    [Fact]
    public void OversizeManifest_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        _f.WriteManifestBytes("b1", Encoding.UTF8.GetBytes("{\"pad\":\"" + new string('x', (int)IdentityBundleIntake.MaxFileBytes) + "\"}"));

        AssertRefused("b1", IdentityBundleCodes.TooLarge);
    }

    [Theory]
    [InlineData("..\\x")]
    [InlineData("../x")]
    [InlineData("C:\\x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a\u0000b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("/etc")]
    public void PathTraversalBundleName_IsRefused(string name)
    {
        AssertRefused(name, IdentityBundleCodes.BadPath);
    }

    [Fact]
    public void BundleName_Of300Chars_IsRefused() => AssertRefused(new string('n', 300), IdentityBundleCodes.BadPath);

    [Fact]
    public void UnknownBundle_IsNotFound() => AssertRefused("nothing-here", IdentityBundleCodes.NotFound);

    [Fact]
    public void DuplicateKeysInManifest_AreRefused()
    {
        var h = new string('a', 64);
        _f.Make("b1", Files(("a.md", "one")));
        _f.WriteManifestJson("b1", $"{{\"files\":{{\"a.md\":\"{h}\",\"a.md\":\"{h}\"}}}}");
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);

        _f.WriteManifestJson("b1", $"{{\"files\":{{\"a.md\":\"{h}\"}},\"files\":{{}}}}");
        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);
    }

    [Fact]
    public void BogusEncoding_Utf16Manifest_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var json = JsonSerializer.Serialize(new { files = new Dictionary<string, string> { ["a.md"] = IdentityBundleFixture.Sha("one"u8.ToArray()) } });
        _f.WriteManifestBytes("b1", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(json)).ToArray());

        AssertRefused("b1", IdentityBundleCodes.ManifestInvalid);
    }

    [Fact]
    public void Utf16FileWithASecret_IsRefused()
    {
        var secret = "ghp_" + new string('A', 8) + new string('b', 8) + new string('7', 8) + new string('Q', 8);
        _f.Make("b1", Files(("ok.md", "fine")));
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("token " + secret)).ToArray();
        _f.WriteFile("b1", "wide.md", bytes);
        _f.WriteManifest("b1", new Dictionary<string, string> { ["ok.md"] = IdentityBundleFixture.Sha("fine"u8.ToArray()), ["wide.md"] = IdentityBundleFixture.Sha(bytes) });

        AssertRefused("b1", IdentityBundleCodes.Secret);
    }

    [Fact]
    public void ManifestFilesCountOverTheCap_IsRefused()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var listed = Enumerable.Range(0, IdentityBundleIntake.MaxFiles + 1).ToDictionary(i => $"f{i}.md", _ => new string('0', 64));
        _f.WriteManifest("b1", listed);

        AssertRefused("b1", IdentityBundleCodes.TooLarge);
    }

    private sealed class FailingReceivedAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : Ryzhuk.Assistant.Core.Audit.AuditLedger(paths)
    {
        public override Ryzhuk.Assistant.Core.Audit.AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "identity.import.received" ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public void FailedReceivedAudit_LeavesNothingInTheInbox()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var intake = new IdentityBundleIntake(_f.Paths, IdentityTestSupport.Redactor(), new FailingReceivedAudit(_f.Paths));

        var ex = Assert.Throws<IdentityBundleException>(() => intake.Receive("b1", CancellationToken.None));

        Assert.Equal(IdentityCodes.AuditFailed, ex.Code);
        Assert.Empty(_f.InboxEntries());
    }

    [Fact]
    public void StrayCoreFileUnderFilesDir_IsUnlisted()
    {
        _f.Make("b1", Files(("CARLO-CORE.md", "core"), ("a.md", "one")));
        var stray = Path.Combine(_f.BundleDir("b1"), "files", "CARLO-CORE.md");
        File.WriteAllBytes(stray, "other"u8.ToArray());

        AssertRefused("b1", IdentityBundleCodes.UnlistedFile);
    }

    [Theory]
    [InlineData("utf16le")]
    [InlineData("utf16be")]
    [InlineData("utf32le")]
    [InlineData("utf32be")]
    public void WideFileWithoutBomWithASecret_IsRefused(string encoding)
    {
        var secret = "ghp_" + new string('A', 8) + new string('b', 8) + new string('7', 8) + new string('Q', 8);
        Encoding enc = encoding switch
        {
            "utf16le" => new UnicodeEncoding(false, false),
            "utf16be" => new UnicodeEncoding(true, false),
            "utf32le" => new UTF32Encoding(false, false),
            _ => new UTF32Encoding(true, false),
        };
        _f.Make("b1", Files(("ok.md", "fine")));
        var bytes = enc.GetBytes("token " + secret);
        _f.WriteFile("b1", "wide.md", bytes);
        _f.WriteManifest("b1", new Dictionary<string, string> { ["ok.md"] = IdentityBundleFixture.Sha("fine"u8.ToArray()), ["wide.md"] = IdentityBundleFixture.Sha(bytes) });

        AssertRefused("b1", IdentityBundleCodes.Secret);
    }

    [Fact]
    public void ManifestSwappedForAnOversizeFileAfterTheWalk_IsRefusedAsTooLarge()
    {
        _f.Make("b1", Files(("a.md", "one")));
        _f.Intake.AfterWalk = dir => File.WriteAllBytes(Path.Combine(dir, "MANIFEST.json"), new byte[IdentityBundleIntake.MaxFileBytes + 1]);

        AssertRefused("b1", IdentityBundleCodes.TooLarge);
    }

    [Fact]
    public void FilesGrownAfterTheWalk_AreStoppedByTheTotalBytesRead()
    {
        var names = Enumerable.Range(0, 20).Select(i => $"p{i}.md").ToArray();
        _f.Make("b1", names.ToDictionary(n => n, _ => "s"));
        _f.Intake.AfterWalk = _ =>
        {
            var grown = new Dictionary<string, string>();
            foreach (var n in names)
            {
                var bytes = Enumerable.Repeat((byte)'x', (int)IdentityBundleIntake.MaxFileBytes).ToArray();
                _f.WriteFile("b1", n, bytes);
                grown[n] = IdentityBundleFixture.Sha(bytes);
            }

            _f.WriteManifest("b1", grown);
        };

        AssertRefused("b1", IdentityBundleCodes.TooLarge);
    }

    [Fact]
    public void UnlistedFileUnderFilesDir_IsUnlisted_NotAHashMismatch()
    {
        _f.Make("b1", Files(("a.md", "one")));
        _f.WriteFile("b1", "deep/extra.md", "x"u8.ToArray());

        AssertRefused("b1", IdentityBundleCodes.UnlistedFile);
    }

    [Theory]
    [InlineData("cafe\u0301.md")]
    [InlineData("caf\u0065\u20dd.md")]
    [InlineData("\uff41.md")]
    [InlineData("\u2460.md")]
    [InlineData("\ufb01.md")]
    public void ManifestKey_WithCombiningMarkOrCompatibilityCodePoint_IsRefused(string key)
    {
        _f.Make("b1", Files((key, "one")));

        AssertRefused("b1", IdentityBundleCodes.BadPath);
    }

    [Fact]
    public void PlainAccentedKey_IsStillAccepted()
    {
        _f.Make("b1", Files(("caf\u00e9.md", "one")));

        var bundle = _f.Intake.Receive("b1", CancellationToken.None);

        Assert.Single(bundle.Files);
    }

    [Fact]
    public void ReceiveAgain_NeverReplacesTheExistingFolder_ExtraFilesStayByteIdentical()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var first = _f.Intake.Receive("b1", CancellationToken.None);
        var extra = Path.Combine(first.InboxDir, "memory-candidates.json");
        File.WriteAllText(extra, "[1,2,3]");
        var marker = Directory.GetCreationTimeUtc(first.InboxDir);

        var second = _f.Intake.Receive("b1", CancellationToken.None);

        Assert.Equal(first.InboxDir, second.InboxDir);
        Assert.Equal("[1,2,3]", File.ReadAllText(extra));
        Assert.Equal(marker, Directory.GetCreationTimeUtc(first.InboxDir));
        Assert.Empty(Directory.GetDirectories(_f.Paths.IdentityInboxDir, "*.part-*"));
    }

    [Fact]
    public void ReceiveAgain_WithAFailingReceivedAudit_DeletesNothingOfTheExistingFolder()
    {
        _f.Make("b1", Files(("a.md", "one")));
        var first = _f.Intake.Receive("b1", CancellationToken.None);
        var extra = Path.Combine(first.InboxDir, "memory-candidates.json");
        File.WriteAllText(extra, "[1,2,3]");
        var intake = new IdentityBundleIntake(_f.Paths, IdentityTestSupport.Redactor(), new FailingReceivedAudit(_f.Paths));

        Assert.Equal(IdentityCodes.AuditFailed, Assert.Throws<IdentityBundleException>(() => intake.Receive("b1", CancellationToken.None)).Code);

        Assert.Equal("[1,2,3]", File.ReadAllText(extra));
        Assert.True(File.Exists(Path.Combine(first.InboxDir, "a.md")));
    }

    [Fact]
    public void ReceiveAgain_WhenTheExistingFolderDiffers_IsRefusedAsInboxMismatch_AndNothingIsReplaced()
    {
        // [modifica-test] IDENT1E2B round 2: a differing EXISTING inbox copy has its own code (bundle_inbox_mismatch), it was bundle_hash_mismatch.
        _f.Make("b1", Files(("a.md", "one")));
        var first = _f.Intake.Receive("b1", CancellationToken.None);
        File.WriteAllText(Path.Combine(first.InboxDir, "a.md"), "tampered");

        var ex = Assert.Throws<IdentityBundleException>(() => _f.Intake.Receive("b1", CancellationToken.None));

        Assert.Equal(IdentityBundleCodes.InboxMismatch, ex.Code);
        Assert.Equal("tampered", File.ReadAllText(Path.Combine(first.InboxDir, "a.md")));
    }

    [Fact]
    public void BeforeCopy_RefusalHappensBeforeAnyWrite_ReceivedAuditNotWritten()
    {
        _f.Make("b1", Files(("a.md", "one")));

        var ex = Assert.Throws<IdentityException>(() => _f.Intake.Receive("b1", CancellationToken.None, hash => throw new IdentityException(IdentityBundleCodes.ImportPending, hash)));

        Assert.Equal(IdentityBundleCodes.ImportPending, ex.Code);
        Assert.Empty(_f.InboxEntries());
        Assert.Empty(_f.AuditFor("identity.import.received"));
    }
}
