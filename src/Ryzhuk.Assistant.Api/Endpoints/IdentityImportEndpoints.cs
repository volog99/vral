using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Identity.Import;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// IDENT1E2B: <c>POST /identity/import</c>, owner only (never the assistant's own initiative). The body names a folder under <c>identity/import</c>; the importer
/// verifies it and makes ONE import proposal, so nothing becomes active here. A bundle refusal answers 400 (404 for an unknown folder) with its fixed message and,
/// when the intake named one, the printable relative path of the offending file: never the file content. Upload is not part of phase 1.
/// </summary>
public static partial class IdentityEndpoints
{
    private static void MapImport(RouteGroupBuilder group) =>
        group.MapPost(Root + "/import", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityImporter importer, CancellationToken ct) =>
            RunWrite<ImportRequest>(request, assistant, audit, "POST /identity/import", false, ct, (body, actor) =>
            {
                Checked(audit, actor, () => { Ready(store); return 0; });
                var report = importer.Import(body.Bundle, actor, ct);
                return Results.Json(new ImportJson(report.ProposalId, report.BundleHash, report.Groups, report.OwnerRuleProposals, report.MemoryCandidates, report.ReferenceOnly,
                    report.Skipped.Select(s => new SkipJson(s.SourcePath, s.Code)).ToList(), report.SummaryAuditFailed,
                    report.SummaryAuditFailed ? "Proposta creata, ma il riepilogo non e' stato scritto nel registro: la proposta e' valida e resta aperta." : null));
            }));

    private static IResult BundleRefusal(IdentityBundleException ex)
    {
        var status = StatusFor(ex.Code);
        return ex.RelativePath is { } path
            ? Results.Json(new { error = ex.Code, message = MessageFor(ex.Code), path }, statusCode: status)
            : OwnerRouteKit.Error(status, ex.Code, MessageFor(ex.Code));
    }

    private sealed record ImportRequest([property: JsonRequired] string Bundle);

    private sealed record SkipJson([property: JsonPropertyName("path")] string Path, [property: JsonPropertyName("code")] string Code);

    private sealed record ImportJson(
        [property: JsonPropertyName("proposal_id")] string ProposalId,
        [property: JsonPropertyName("bundle_hash")] string BundleHash,
        [property: JsonPropertyName("groups")] IReadOnlyDictionary<string, int> Groups,
        [property: JsonPropertyName("owner_rule_proposals")] IReadOnlyDictionary<string, string> OwnerRuleProposals,
        [property: JsonPropertyName("memory_candidates")] int MemoryCandidates,
        [property: JsonPropertyName("reference_only")] IReadOnlyList<string> ReferenceOnly,
        [property: JsonPropertyName("skipped")] IReadOnlyList<SkipJson> Skipped,
        [property: JsonPropertyName("summary_audit_failed")] bool SummaryAuditFailed,
        [property: JsonPropertyName("message"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message);
}
