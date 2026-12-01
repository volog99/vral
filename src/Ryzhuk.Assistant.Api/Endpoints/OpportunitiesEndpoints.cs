using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TASK-045e: the owner's opportunity register on top of <see cref="OpportunityService"/>. <c>GET /opportunities</c> lists (highest score
/// first, rejected hidden unless asked for), <c>GET /opportunities/{id}</c> and <c>/history</c> read, <c>POST</c> creates, <c>PATCH</c>
/// replaces the inputs, <c>POST .../status</c> moves to candidate or shortlisted only and <c>POST .../reject</c> rejects with an optional reason.
/// 'experimenting' is never reachable from HTTP. Every route sits behind the owner bearer middleware and refuses every origin but
/// <c>owner_command</c> (403, audited as <c>opportunity.denied</c> with the route pattern only) before any work. An error is
/// <c>{error: code, message: fixed text}</c>: the message never contains request text, links or exception text, and nothing is stored.
/// </summary>
public static class OpportunitiesEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;
    private const string Actor = "owner";

    // Fixed text per error code: the service message is never forwarded and the request is never echoed.
    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [OpportunityCodes.InvalidTitle] = "Titolo non valido (1..200 caratteri di testo semplice).",
        [OpportunityCodes.InvalidCategory] = "Categoria non valida (1..40 caratteri tra a-z, 0-9, _ e -).",
        [OpportunityCodes.InsufficientEvidence] = "Prove insufficienti: servono almeno 2 domini distinti, link http/https assoluti.",
        [OpportunityCodes.InvalidNumber] = "Numeri non validi (finiti; costo, ricavo, ore, giorni >= 0; probabilita, rischio, fit tra 0 e 1).",
        [OpportunityCodes.InvalidStatus] = "Stato non consentito per questa richiesta.",
        [OpportunityCodes.InvalidReason] = "Motivo non valido (al massimo 500 caratteri di testo semplice).",
        [OpportunityCodes.LegalityFloor] = "Rifiutata: l'opportunita viola il limite di legalita.",
        [OpportunityCodes.NotFound] = "Opportunita non trovata.",
        [ScoutCodes.CapabilityDisabled] = "La ricerca web e spenta: accendila prima di cercare opportunita.",
        [ScoutCodes.SearchProviderNotConfigured] = "Nessun motore di ricerca configurato.",
        [ScoutCodes.ScoutBusy] = "Una ricerca e ancora in corso: attendi che finisca.",
        [ScoutCodes.QueueFull] = "Troppe ricerche in coda: riprova tra poco.",
    };

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/opportunities", (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service) =>
            Run(request, assistant, audit, "GET /opportunities", () =>
            {
                var status = request.Query["status"].FirstOrDefault();
                if (status is { Length: 0 })
                {
                    status = null;
                }

                if (!TryParseLimit(request.Query["limit"].FirstOrDefault(), out var limit) || (status is not null && !OpportunityStatuses.IsKnown(status)))
                {
                    return Error(StatusCodes.Status400BadRequest, "invalid_query", "Parametri di ricerca non validi (status noto, limit intero da 1 a 200).");
                }

                var session = service.BeginCards();
                return Results.Ok(service.List(status, limit).Select(o => ToJson(o, service.Card(o, session: session))).ToList());
            }));

        // "Cerca opportunita": one research run per category from fixed questions (never from the request); the body, if any, is ignored.
        group.MapPost("/opportunities/scout", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityScoutService scout, CancellationToken ct) =>
            await RunWithBodyAsync<ScoutRequest>(request, assistant, audit, "POST /opportunities/scout", ct, () => new ScoutRequest(), _ =>
            {
                var batch = scout.StartBatch("manual", ct);
                return Results.Json(
                    new
                    {
                        batch_id = batch.BatchId,
                        started = batch.Started.Select(s => new { category = s.Category, run_id = s.RunId }).ToList(),
                        skipped = batch.Skipped.Select(s => new { category = s.Category, code = s.Code }).ToList(),
                    },
                    statusCode: StatusCodes.Status202Accepted);
            }));

        group.MapGet("/opportunities/scout/status", (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityScoutService scout) =>
            Run(request, assistant, audit, "GET /opportunities/scout/status", () =>
            {
                var status = scout.GetStatus();
                // A dictionary, so a null time is written as null instead of being left out by the serializer's ignore-null default.
                return Results.Json(new Dictionary<string, object?>
                {
                    ["last_batch_at"] = status.LastBatchAt,
                    ["next_due_at"] = status.NextDueAt,
                    ["pending"] = status.Pending.Select(j => new { category = j.Category, run_id = j.RunId, created_at = j.CreatedAt }).ToList(),
                    ["research_web_enabled"] = status.WebEnabled,
                });
            }));

        group.MapGet("/opportunities/{id}", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service) =>
            Run(request, assistant, audit, "GET /opportunities/{id}", () =>
                service.Get(id) is { } row ? Results.Ok(ToJson(row, service.Card(row))) : NotFound()));

        group.MapGet("/opportunities/{id}/history", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service) =>
            Run(request, assistant, audit, "GET /opportunities/{id}/history", () =>
                service.Get(id) is null
                    ? NotFound()
                    : Results.Ok(service.History(id).Select(h => new { at = h.At, @event = h.Event, score = h.Score, status = h.Status, actor = h.Actor }).ToList())));

        // OPPLLM1: owner-only, ON REQUEST. The body is ignored; the capability opportunity.analysis is born off (403 + audit while off).
        group.MapPost("/opportunities/{id}/analysis", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityAnalysisService analysis, CancellationToken ct) =>
        {
            if (RequireOwner(request, assistant, audit, "POST /opportunities/{id}/analysis") is { } rejected)
            {
                return rejected;
            }

            try
            {
                var added = await analysis.AnalyzeAsync(id, ct);
                return Results.Json(new { opportunity_id = added.OpportunityId, at = added.At, run_id = added.RunId, text = added.Text }, statusCode: StatusCodes.Status201Created);
            }
            catch (OpportunityAnalysisPendingException pending)
            {
                return Results.Json(new { outcome = "approval_required", approval_id = pending.ApprovalId }, statusCode: StatusCodes.Status202Accepted);
            }
            catch (OpportunityAnalysisException ex) when (ex.Code == "capability_disabled")
            {
                return Error(StatusCodes.Status403Forbidden, ex.Code, "Analisi con modello spenta: il proprietario deve attivarla.");
            }
            catch (OpportunityAnalysisException ex) when (ex.Code == "emergency_stop")
            {
                return Error(StatusCodes.Status409Conflict, ex.Code, "Arresto di emergenza attivo: analisi non eseguita.");
            }
            catch (OpportunityAnalysisException ex)
            {
                return Error(StatusCodes.Status409Conflict, "analysis_not_produced", "Analisi non prodotta: " + ex.Code);
            }
            catch (OpportunityValidationException)
            {
                return NotFound();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
            }
        });

        // OPPLLM1FIX1: collects the analysis parked behind the owner's executor approval (202 while undecided, 201 once stored).
        group.MapPost("/opportunities/{id}/analysis/{approvalId}/collect", async (string id, string approvalId, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityAnalysisService analysis) =>
        {
            if (RequireOwner(request, assistant, audit, "POST /opportunities/{id}/analysis/{approvalId}/collect") is { } rejected)
            {
                return rejected;
            }

            try
            {
                return await analysis.CollectAsync(id, approvalId) is { } added
                    ? Results.Json(new { opportunity_id = added.OpportunityId, at = added.At, run_id = added.RunId, text = added.Text }, statusCode: StatusCodes.Status201Created)
                    : Results.Json(new { outcome = "pending", approval_id = approvalId }, statusCode: StatusCodes.Status202Accepted);
            }
            catch (OpportunityAnalysisException ex) when (ex.Code == "capability_disabled")
            {
                return Error(StatusCodes.Status403Forbidden, ex.Code, "Analisi con modello spenta o arresto di emergenza: richiesta annullata.");
            }
            catch (OpportunityAnalysisException ex)
            {
                return Error(StatusCodes.Status409Conflict, "analysis_not_produced", "Analisi non prodotta: " + ex.Code);
            }
            catch (OpportunityValidationException)
            {
                return NotFound();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
            }
        });

        group.MapGet("/opportunities/{id}/analyses", (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service, OpportunityAnalysisService analysis) =>
            Run(request, assistant, audit, "GET /opportunities/{id}/analyses", () =>
                service.Get(id) is null ? NotFound() : Results.Ok(analysis.List(id).Select(a => new { at = a.At, run_id = a.RunId, text = a.Text }).ToList())));

        // OPPUI1: read-only state for the panel. The literal segment outranks {id} in routing, so "analysis-switch" is never an id lookup.
        group.MapGet("/opportunities/analysis-switch", (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityAnalysisService analysis) =>
            Run(request, assistant, audit, "GET /opportunities/analysis-switch", () => Results.Ok(new { enabled = analysis.IsEnabled() })));

        group.MapPut("/opportunities/analysis-switch", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityAnalysisSwitch switcher, CancellationToken ct) =>
            await RunWithBodyAsync<SwitchRequest>(request, assistant, audit, "PUT /opportunities/analysis-switch", ct, null, body =>
            {
                try
                {
                    return Results.Ok(new { enabled = switcher.Set(body.Enabled) });
                }
                catch (OpportunityAnalysisException ex) when (ex.Code == "deny_failed")
                {
                    // The switch is off, but an approval parked by the analysis could not be closed: never a 200.
                    return Error(StatusCodes.Status503ServiceUnavailable, ex.Code, "Analisi spenta, ma alcune approvazioni in sospeso non sono state chiuse: ripetere lo spegnimento.");
                }
                catch (OpportunityAnalysisException ex)
                {
                    return Error(StatusCodes.Status409Conflict, ex.Code, "Arresto di emergenza attivo: l'analisi non si puo attivare.");
                }
            }));

        group.MapPost("/opportunities", async (HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service, CancellationToken ct) =>
            await RunWithBodyAsync<OpportunityRequest>(request, assistant, audit, "POST /opportunities", ct, null, body =>
                Results.Json(Detail(service, service.Create(body.ToInput(), Actor, ct)), statusCode: StatusCodes.Status201Created)));

        group.MapPatch("/opportunities/{id}", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service, CancellationToken ct) =>
            await RunWithBodyAsync<OpportunityRequest>(request, assistant, audit, "PATCH /opportunities/{id}", ct, null, body =>
                Results.Ok(Detail(service, service.Update(id, body.ToInput(), Actor, ct)))));

        // allowExperimenting is never true here: 'experimenting' belongs to the experiment machinery, 'rejected' to the reject route.
        group.MapPost("/opportunities/{id}/status", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service, CancellationToken ct) =>
            await RunWithBodyAsync<StatusRequest>(request, assistant, audit, "POST /opportunities/{id}/status", ct, null, body =>
                Results.Ok(Detail(service, service.SetStatus(id, body.Status!, false, Actor, ct)))));

        group.MapPost("/opportunities/{id}/reject", async (string id, HttpRequest request, AssistantService assistant, AuditLedger audit, OpportunityService service, CancellationToken ct) =>
            await RunWithBodyAsync<RejectRequest>(request, assistant, audit, "POST /opportunities/{id}/reject", ct, () => new RejectRequest(null), body =>
                Results.Ok(Detail(service, service.Reject(id, body.Reason, Actor, ct)))));
    }

    private sealed record SwitchRequest([property: JsonRequired] bool Enabled);

    /// <summary>Owner check, then the action with the service exceptions mapped to 400 / 404.</summary>
    private static IResult Run(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, Func<IResult> action) =>
        RequireOwner(request, assistant, audit, route) is { } rejected ? rejected : Guard(action);

    /// <summary>
    /// Like <see cref="Run"/> but reads the JSON body only after the owner check, so a refused caller costs nothing.
    /// With <paramref name="emptyBody"/> an empty request (no content) runs the action with that default body.
    /// </summary>
    private static async Task<IResult> RunWithBodyAsync<T>(HttpRequest request, AssistantService assistant, AuditLedger audit, string route, CancellationToken ct, Func<T>? emptyBody, Func<T, IResult> action)
        where T : class
    {
        if (RequireOwner(request, assistant, audit, route) is { } rejected)
        {
            return rejected;
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return TooLarge();
        }

        if (emptyBody is not null && request.ContentLength == 0)
        {
            return Guard(() => action(emptyBody()));
        }

        // Fixed text, never the Content-Type: a text/plain body or an unknown charset is a bad request, not a server fault.
        if (!request.HasJsonContentType())
        {
            return InvalidBody();
        }

        // A chunked body has no Content-Length: cap what the server will read for this request too.
        if (OwnerRouteKit.ApplyBodyCap(request, MaxBodyBytes))
        {
            return TooLarge();
        }

        T? body;
        try
        {
            body = await request.ReadFromJsonAsync<T>(RyzhukJson.Options, ct);
        }
        catch (BadHttpRequestException)
        {
            return TooLarge();
        }
        // InvalidOperationException: a Content-Type charset the framework does not know ("charset=utf-7") is a bad body.
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return InvalidBody();
        }

        return body is null ? InvalidBody() : Guard(() => action(body));
    }

    /// <summary>Runs the action and maps the service exceptions to 400 (fixed text per code) / 404; an unusable audit or store is a 503.</summary>
    private static IResult Guard(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (OpportunityValidationException ex)
        {
            return ex.Code == OpportunityCodes.NotFound
                ? NotFound()
                : Error(StatusCodes.Status400BadRequest, ex.Code, Messages.GetValueOrDefault(ex.Code, "Richiesta rifiutata da una regola."));
        }
        catch (ScoutStartException ex)
        {
            return Error(StatusCodes.Status409Conflict, ex.Code, Messages.GetValueOrDefault(ex.Code, "Ricerca non avviabile."));
        }
        // Fail closed: the audit write sits inside the store transaction, so nothing was stored when it failed.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", "Registro non disponibile: operazione non eseguita.");
        }
    }

    /// <summary>Null for the owner; otherwise the 400/403 result. A refused caller is audited with the route pattern only.</summary>
    private static IResult? RequireOwner(HttpRequest request, AssistantService assistant, AuditLedger audit, string route)
    {
        if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return error!;
        }

        // ChatTurnOrigin.IsOwner: an owner command below the ASR confidence threshold is not the owner.
        if (ChatTurnOrigin.IsOwner(origin))
        {
            return null;
        }

        audit.Write(actor: "api", action: "opportunity.denied", outcome: "deny", reason: "origin is not owner_command", detail: $"route={route}");
        return Error(StatusCodes.Status403Forbidden, "forbidden", "Solo il proprietario puo gestire le opportunita (owner_command).");
    }

    /// <summary>Absent = 50; 1..200 as given, above 200 capped to 200; anything else is invalid.</summary>
    private static bool TryParseLimit(string? text, out int limit)
    {
        limit = DefaultLimit;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
        {
            return false;
        }

        limit = Math.Min(parsed, MaxLimit);
        return true;
    }

    private static IResult Error(int status, string code, string message) => Results.Json(new { error = code, message }, statusCode: status);

    private static IResult NotFound() => Error(StatusCodes.Status404NotFound, OpportunityCodes.NotFound, Messages[OpportunityCodes.NotFound]);

    private static IResult InvalidBody() => Error(StatusCodes.Status400BadRequest, "invalid_body", "Corpo JSON non valido (oggetto con tutti i campi richiesti, Content-Type application/json).");

    private static IResult TooLarge() => Error(StatusCodes.Status413PayloadTooLarge, "payload_too_large", "Richiesta troppo lunga.");

    private static object Detail(OpportunityService service, Opportunity row) => ToJson(row, service.Card(row));

    private static object ToJson(Opportunity row, CandidateCard card)
    {
        var b = OpportunityScore.Compute(row.CostEur, row.OwnerHours, row.ExpectedRevenue90dEur, row.Probability, row.TimeToFirstEuroDays, row.Fit, row.Risk);
        return new
        {
            id = row.Id,
            category = row.Category,
            title = row.Title,
            evidence = row.Evidence,
            cost_eur = row.CostEur,
            expected_revenue_90d_eur = row.ExpectedRevenue90dEur,
            probability = row.Probability,
            owner_hours = row.OwnerHours,
            time_to_first_euro_days = row.TimeToFirstEuroDays,
            risk = row.Risk,
            fit = row.Fit,
            status = row.Status,
            score = row.Score,
            breakdown = new { ratio = b.Ratio, @base = b.Base, time_factor = b.TimeFactor, fit_factor = b.FitFactor, risk_factor = b.RiskFactor, score = b.Score },
            card = new
            {
                ready = card.Ready,
                final_score = card.FinalScore,
                reasons = card.Reasons,
                config_error = card.ConfigError,
                evaluations = card.Evaluations.Select(e => new { name = e.Name, score = e.Score, source = e.Source, computable = e.Computable, initial_estimate = e.InitialEstimate }).ToList(),
            },
            rejected_reason = row.RejectedReason,
            created_at = row.CreatedAt,
            updated_at = row.UpdatedAt,
        };
    }

    // Every input field is required (create and full-replace patch alike); property names are snake_case through RyzhukJson.Options
    // (the policy does not split before digits, hence the explicit name for the 90-day revenue).
    private sealed record OpportunityRequest(
        [property: JsonRequired] string? Category,
        [property: JsonRequired] string? Title,
        [property: JsonRequired] List<string>? Evidence,
        [property: JsonRequired] double CostEur,
        [property: JsonRequired, JsonPropertyName("expected_revenue_90d_eur")] double ExpectedRevenue90dEur,
        [property: JsonRequired] double Probability,
        [property: JsonRequired] double OwnerHours,
        [property: JsonRequired] int TimeToFirstEuroDays,
        [property: JsonRequired] double Risk,
        [property: JsonRequired] double Fit)
    {
        // The service validates null text and a null list itself (fixed codes), so they pass through as empty/absent here.
        public OpportunityInput ToInput() => new(Category!, Title!, Evidence ?? [], CostEur, ExpectedRevenue90dEur, Probability, OwnerHours, TimeToFirstEuroDays, Risk, Fit);
    }

    private sealed record StatusRequest([property: JsonRequired] string? Status);

    private sealed record RejectRequest(string? Reason);

    private sealed record ScoutRequest;
}
