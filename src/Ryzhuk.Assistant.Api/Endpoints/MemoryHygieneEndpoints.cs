using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// MEMHYGIENE1: <c>GET /v1/assistant/memory/hygiene</c>, the owner's read-only «Pulizia dei ricordi» report (<see cref="MemoryHygiene"/>).
/// Owner only (<c>owner_command</c>); other origins get 403, audited as <c>memory_hygiene.denied</c>. Query parameters are ignored, success writes
/// no audit record and no model is called. A store that cannot be read gives 503 with a fixed message and a <c>memory_hygiene.unavailable</c>
/// record (exception type name only). To act on an entry the owner uses the existing working-memory routes listed in it; there is no write route here.
/// </summary>
public static class MemoryHygieneEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/memory/hygiene", (HttpRequest request, AssistantService assistant, AuditLedger audit, IPermissionCheck permissions, MemoryStore store, RetentionSettingsStore retention, TimeProvider time) =>
        {
            if (OwnerRouteKit.Authorize(request, assistant, audit, "memory_hygiene.denied", "GET /memory/hygiene", false, out _) is { } refused)
            {
                return refused;
            }

            // PERMREAL1D: the report lists memory texts, so it is a memory read (origin: the owner, already admitted above).
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var originError))
            {
                return originError!;
            }

            var verdict = MemoryReadGate.Check(permissions, origin, "memory.hygiene_read", ApiHelpers.CorrelationId(request));
            if (!verdict.Allowed)
            {
                return OwnerRouteKit.Error(StatusCodes.Status403Forbidden, "forbidden", MemoryReadGate.DeniedText(verdict));
            }

            try
            {
                return Results.Ok(MemoryHygiene.Build(store.List(), retention.Current.Memory.SummaryDays, time.GetUtcNow()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try
                {
                    audit.Write(actor: "api", action: "memory_hygiene.unavailable", outcome: "error", reason: "the memory store could not be read", detail: $"error={ex.GetType().Name}");
                }
                catch (Exception auditEx) when (auditEx is not OperationCanceledException)
                {
                    // The 503 below is already the fail-closed answer; a failed audit write must not turn it into a 500.
                }

                return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Pulizia dei ricordi non disponibile: riprova più tardi.");
            }
        });
    }
}
