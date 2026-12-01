using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// IDENT1B2B: the write routes (propose, decide, rollback). Propose is open to the owner and to the assistant's own initiative (the proposal is then authored
/// <c>assistant</c>); decide and rollback are owner-only. Authorisation comes first and is audited as <c>identity.denied</c>; the body is read only for an
/// authorised caller (64 KB, no repeated key). Server-owned fields (hash, entry id, time, provenance, verified evidence) are never read from the body: the wire
/// types do not carry them, and <see cref="IdentityProposalService"/> sets them. Every refusal is audited as <c>identity.refused</c> with its code only.
/// </summary>
public static partial class IdentityEndpoints
{
    private const int MaxEditIndexDigits = 9;

    private static void MapWrite(RouteGroupBuilder group)
    {
        group.MapPost(Root + "/proposals", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service, CancellationToken ct) =>
            RunWrite<ProposalBody>(request, assistant, audit, "POST /identity/proposals", true, ct, (body, actor) =>
            {
                var input = Checked(audit, actor, () => { Ready(store); return ToInput(body); });
                // The side-effecting call stays outside Intact: a store fault is a 503 (Guard), never a 409 integrity_failed.
                var created = service.Create(input, actor);
                return Results.Json(Intact(() => Proposal(service.View(created.ProposalId))));
            }));

        group.MapPost(Root + "/proposals/{id}/decide", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service, CancellationToken ct) =>
            RunWrite<DecideRequest>(request, assistant, audit, "POST /identity/proposals/{id}/decide", false, ct, (body, actor) =>
            {
                var input = Checked(audit, actor, () => { RequireHex(id, ProposalIdLength); Ready(store); return ToDecide(body); });
                return service.Decide(id, input, actor) is { } version
                    ? Results.Json(Intact(() => Version(store, version, withEntries: true)))
                    : Results.Json(new RejectedJson("rejected"));
            }));

        group.MapPost(Root + "/rollback", (HttpRequest request, AssistantService assistant, AuditLedger audit, IdentityStore store, IdentityProposalService service, CancellationToken ct) =>
            RunWrite<RollbackRequest>(request, assistant, audit, "POST /identity/rollback", false, ct, (body, actor) =>
            {
                var (to, motivation) = Checked(audit, actor, () =>
                {
                    Ready(store);
                    var target = Required(body.ToVersionId);
                    RequireHex(target, VersionIdLength);
                    return (target, Required(body.Motivation));
                });
                var rolledBack = service.Rollback(to, motivation, actor);
                return Results.Json(Intact(() => Version(store, rolledBack, withEntries: true)));
            }));
    }

    private static async Task<IResult> RunWrite<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, bool allowSelfInitiative, CancellationToken ct, Func<T, string, IResult> action)
        where T : class
    {
        if (OwnerRouteKit.Authorize(request, assistant, audit, Denied, route, allowSelfInitiative, out var actor) is { } refused)
        {
            return refused;
        }

        var ran = false;
        var result = await OwnerRouteKit.ReadAsync<T>(request, ct, body => { ran = true; return action(body, actor); }, null, Map, rejectDuplicateKeys: true);
        if (!ran)
        {
            // An oversize body (declared or streamed) is its own refusal; every other unreadable body is invalid_body.
            AuditRefused(audit, actor, result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status413PayloadTooLarge } ? "payload_too_large" : "invalid_body");
        }

        return result;
    }

    /// <summary>A refusal the endpoint itself raises while parsing (the service audits its own): audited with its code, then rethrown for the status map.</summary>
    private static TOut Checked<TOut>(AuditLedger audit, string actor, Func<TOut> parse)
    {
        try
        {
            return parse();
        }
        catch (IdentityException ex)
        {
            AuditRefused(audit, actor, ex.Code);
            throw;
        }
    }

    private static void AuditRefused(AuditLedger audit, string actor, string code)
    {
        try
        {
            audit.Write(actor, "identity.refused", "refused", reason: code);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The request is refused either way; a failing audit must not turn a refusal into a 500.
        }
    }

    private static string Required(string? value) => value ?? throw Invalid();

    private static T ParseSnake<T>(string? text, string code) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
        {
            if (string.Equals(Snake(value), text, StringComparison.Ordinal))
            {
                return value;
            }
        }

        throw new IdentityException(code, "unknown value");
    }

    private static List<EvidenceRef> ToEvidence(List<EvidenceBody?>? evidence) =>
        (evidence ?? []).Select(e => e is null ? throw Invalid() : new EvidenceRef(Required(e.Kind), Required(e.Id), e.Verified)).ToList();

    private static ProposalInput ToInput(ProposalBody body) =>
        new(Required(body.BaseVersionId), (body.Ops ?? []).Select(ToOp).ToList(), Required(body.Motivation), ToEvidence(body.Evidence));

    private static ProposalOp ToOp(OpBody? op)
    {
        if (op is null)
        {
            throw Invalid();
        }

        var kind = ParseSnake<ProposalOpKind>(op.Op, IdentityCodes.InvalidOp);
        // The caller never names the id of a new entry; for every other op it names the existing entry.
        return new ProposalOp(kind, kind == ProposalOpKind.Add ? null : op.EntryId, op.NewEntry is null ? null : ToEntry(op.NewEntry), op.Reason ?? string.Empty);
    }

    /// <summary>Placeholders for the server-owned fields: the service replaces id, time, hash, supersedes, provenance kind and (for non-owners) verified evidence.</summary>
    private static IdentityEntry ToEntry(EntryBody e) =>
        new(string.Empty, ParseSnake<IdentityLayer>(e.Layer, IdentityCodes.InvalidLayer), Required(e.Text), Required(e.Why), ParseSnake<EpistemicLevel>(e.Level, IdentityCodes.InvalidLevel),
            e.Scope ?? [], new Provenance(ProvenanceKind.Learned, null, null, e.Provenance?.Untrusted == true), ToEvidence(e.Evidence), DateTimeOffset.UnixEpoch, null, string.Empty);

    /// <summary>Edit keys are decimal indices like the cursor (<c>0</c> allowed); two keys for the same index are refused.</summary>
    private static DecideInput ToDecide(DecideRequest body)
    {
        var edits = new Dictionary<int, (string Text, string Why)>();
        foreach (var (key, edit) in body.Edits ?? [])
        {
            if (edit is null || key.Length is < 1 or > MaxEditIndexDigits || !key.All(char.IsAsciiDigit)
                || !edits.TryAdd(int.Parse(key, NumberStyles.None, CultureInfo.InvariantCulture), (Required(edit.Text), Required(edit.Why))))
            {
                throw Invalid();
            }
        }

        return new DecideInput(Required(body.BaseVersionId), body.Accept ?? throw Invalid(), edits, body.Note);
    }

    private sealed record EvidenceBody([property: JsonRequired] string Kind, [property: JsonRequired] string Id, bool Verified = false);

    private sealed record ProvenanceBody(bool Untrusted = false);

    private sealed record EntryBody(
        [property: JsonRequired] string Layer,
        [property: JsonRequired] string Text,
        [property: JsonRequired] string Why,
        [property: JsonRequired] string Level,
        List<string>? Scope = null,
        List<EvidenceBody?>? Evidence = null,
        ProvenanceBody? Provenance = null);

    private sealed record OpBody([property: JsonRequired] string Op, string? EntryId = null, string? Reason = null, EntryBody? NewEntry = null);

    private sealed record ProposalBody(
        [property: JsonRequired] string BaseVersionId,
        [property: JsonRequired] List<OpBody?> Ops,
        [property: JsonRequired] string Motivation,
        List<EvidenceBody?>? Evidence = null);

    private sealed record EditBody([property: JsonRequired] string Text, [property: JsonRequired] string Why);

    private sealed record DecideRequest(
        [property: JsonRequired] string BaseVersionId,
        [property: JsonRequired] List<int> Accept,
        Dictionary<string, EditBody?>? Edits = null,
        string? Note = null);

    private sealed record RollbackRequest([property: JsonRequired] string ToVersionId, [property: JsonRequired] string Motivation);

    private sealed record RejectedJson([property: JsonPropertyName("status")] string Status);
}
