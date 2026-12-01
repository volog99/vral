using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Explain;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// EXPLAIN1: <c>GET /v1/assistant/explain/{kind}/{id}</c>, the owner's read-only «Perché?» for one mission, approval or chat turn
/// (<see cref="ExplanationService"/>: the item, the verified audit records that name it, a deterministic Italian summary).
/// Owner only (<c>owner_command</c>); other origins get 403, audited as <c>explain.denied</c>. An unknown kind is 400 <c>invalid_kind</c>;
/// an unknown or malformed id is the same 404 <c>not_found</c> (no oracle). There is no write route here. A store error (503) or an unverified ledger is audited as <c>explain.unavailable</c> (reason code only).
/// </summary>
public static class ExplainEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/explain/{kind}/{id}", (string kind, string id, HttpRequest request, AssistantService assistant, AuditLedger audit, ExplanationService explanations) =>
        {
            if (OwnerRouteKit.Authorize(request, assistant, audit, "explain.denied", "GET /explain/{kind}/{id}", false, out _) is { } refused)
            {
                return refused;
            }

            if (!ExplanationService.IsKnownKind(kind))
            {
                return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_kind", "Tipo non valido: usa mission, approval oppure chat_turn.");
            }

            try
            {
                if (explanations.Explain(kind, id) is not { } explanation)
                {
                    return OwnerRouteKit.NotFound("not_found", "Elemento non trovato.");
                }

                // A chat turn comes from the local trace and has no ledger: not being verified is its normal state, not an incident.
                if (!explanation.LedgerVerified && kind != ExplanationService.ChatTurnKind)
                {
                    AuditUnavailable(audit, "ledger_unverified", kind);
                }

                return Results.Json(explanation, Ryzhuk.Assistant.Contracts.RyzhukJson.Options);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or JsonException or CryptographicException)
            {
                AuditUnavailable(audit, "store_error", kind);
                return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
            }
        });
    }

    /// <summary>Best effort, reason code and kind only (no id, no content), like <c>decisions.unavailable</c>: the answer is already fail-closed.</summary>
    private static void AuditUnavailable(AuditLedger audit, string reasonCode, string kind)
    {
        try
        {
            audit.Write(actor: "api", action: "explain.unavailable", outcome: "error", reason: reasonCode, detail: $"kind={kind}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed audit write must not turn the 503 (or the unverified answer) into a 500.
        }
    }
}
