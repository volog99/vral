using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>STAB6-S1: the 503 path of the trust routes audits best effort; a failing audit write must leave a code-only trace in the shared gap counter.</summary>
public sealed class TrustEndpointsAuditGapTests : IDisposable
{
    private const string Secret = "SECRET-xyz";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-trust-gap-" + Guid.NewGuid().ToString("n"));

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException(Secret);
    }

    [Fact]
    public void Unavailable_AuditFailure_IsCounted()
    {
        var audit = new ThrowingAudit(new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions")));
        // The counter is process-wide: only an increase is asserted, never the absolute value.
        var before = BackgroundErrors.AuditGaps.Snapshot().Count;

        var result = TrustEndpoints.Guard(audit, "GET /trust/test", () => throw new InvalidOperationException(Secret));

        var json = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, json.StatusCode);
        var after = BackgroundErrors.AuditGaps.Snapshot();
        Assert.True(after.Count > before, $"before={before} after={after.Count}");
        Assert.DoesNotContain(Secret, after.LastSite ?? "");
    }
}
