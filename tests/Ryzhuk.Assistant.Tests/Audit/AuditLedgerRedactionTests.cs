using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>SECFIX1 slice 4 (SEC-AUDIT-1016 F7): the audit ledger redacts reason/detail with the broker's secret patterns before signing and writing.</summary>
public sealed class AuditLedgerRedactionTests : IDisposable
{
    // Built at runtime: the test file itself carries no token-shaped literal.
    private static readonly string Token = "ghp_" + new string('A', 36);
    private static readonly string SkToken = "sk-" + new string('b', 30);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-audit-redact-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public AuditLedgerRedactionTests() => _paths = new AssistantDataPaths(_dataRoot);

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private string FileText() => TestDirectories.ReadSharedText(_paths.AuditLogPath);

    [Fact]
    public void DetailIsRedacted()
    {
        var ledger = new AuditLedger(_paths, new StoredSecretRedaction(SecretRedactor.FromFile(PatternsPath()).RedactChunked));

        ledger.Write("owner", "test.detail", "allow", detail: "args {\"token\":\"x\"} " + Token);

        var text = FileText();
        Assert.DoesNotContain(Token, text);
        Assert.Contains("[REDACTED:", text);
        Assert.Contains("[REDACTED:", ledger.ReadAll().Single(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public void ReasonIsRedacted()
    {
        var ledger = new AuditLedger(_paths, new StoredSecretRedaction(SecretRedactor.FromFile(PatternsPath()).RedactChunked));

        ledger.Write("owner", "test.reason", "deny", reason: "failed with " + SkToken + "\r\nBOM\uFEFF\0end");

        Assert.DoesNotContain(SkToken, FileText());
        Assert.Contains("[REDACTED:openai-secret-key]", ledger.ReadAll().Single(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).Reason);
    }

    [Fact]
    public void DefaultLedgerRedacts()
    {
        // Production default: the constructor DI uses (no redactor argument) loads the shipped secret-patterns.json.
        var ledger = new AuditLedger(_paths);

        ledger.Write("owner", "test.default", "allow", reason: SkToken, detail: Token);

        var text = FileText();
        Assert.DoesNotContain(Token, text);
        Assert.DoesNotContain(SkToken, text);
        Assert.Contains("[REDACTED:", text);
    }

    [Fact]
    public void IncompleteRedactionFailsClosed()
    {
        var ledger = new AuditLedger(_paths, new StoredSecretRedaction(_ => new RedactionResult(string.Empty, false)));

        ledger.Write("owner", "test.incomplete", "allow", reason: "raw-reason " + Token, detail: "raw-detail " + Token);

        var text = FileText();
        Assert.DoesNotContain(Token, text);
        Assert.DoesNotContain("raw-detail", text);
        Assert.Equal("[REDACTION_INCOMPLETE]", ledger.ReadAll().Single(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public void RedactorThatThrowsFailsClosed()
    {
        var ledger = new AuditLedger(_paths, new StoredSecretRedaction(_ => throw new InvalidOperationException("boom")));

        ledger.Write("owner", "test.throws", "allow", detail: "raw-detail " + Token);

        Assert.DoesNotContain(Token, FileText());
        Assert.Equal("[REDACTION_INCOMPLETE]", ledger.ReadAll().Single(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public void ChainStillVerifiesAfterRedaction()
    {
        var ledger = new AuditLedger(_paths);

        ledger.Write("owner", "test.chain", "allow", detail: Token);
        ledger.Write("owner", "test.chain", "allow", detail: "plain");

        var verify = ledger.Verify();
        Assert.True(verify.Ok, verify.Why);
        Assert.Equal(3, verify.Lines); // 2 records + the pins-created marker
    }

    [Fact]
    public void LongDetailWithSecretNearCapIsRedactedBeforeTruncation()
    {
        var ledger = new AuditLedger(_paths);

        // The secret straddles the 600 char cap: truncating first would leave an unmatched partial token.
        ledger.Write("owner", "test.cap", "allow", detail: new string('x', 590) + Token);

        var detail = ledger.ReadAll().Single(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).Detail;
        Assert.DoesNotContain("ghp_", detail);
        Assert.Contains("[REDACTED:", detail);
    }

    private static string PatternsPath() => Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json");
}
