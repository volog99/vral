using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Security.Trust;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// TRUST10: <c>/v1/assistant/trust/*</c>. Every route sits behind the owner bearer middleware and never reads <c>X-Ryzhuk-Origin-*</c> or a client
/// place (VO-02). The client sees only <c>Shown()</c> values: never whether an operation proof exists, whether a duress phrase is set, the real
/// lockdown (<c>IRedAlarm.Current</c> can be duress), audit records or a code. Bodies are JSON objects of at most 16 KiB; an error is a fixed code, never an echo.
/// </summary>
public static class TrustEndpoints
{
    private const int MaxBodyBytes = 16 * 1024;
    private const int MaxIdChars = 128;
    private const string Root = "/trust";
    private static readonly Lock DuressGate = new();

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet(Root + "/status", (ITrustEngine engine, ZoneRuleSetProvider rules, IPendingChangeQueue queue, AuditLedger audit) =>
            Guard(audit, "GET /trust/status", () =>
            {
                var shown = engine.Shown();
                var status = new Dictionary<string, object?>
                {
                    ["place"] = Lower(shown.Place),
                    ["level"] = (int)shown.Level,
                    ["expires_at"] = shown.ExpiresAt,
                    ["factors"] = shown.Factors.ToString(),
                    ["fresh_proof_required"] = shown.FreshProofRequired,
                    ["enforcement"] = Lower(rules.Active.Enforcement),
                    ["pending_count"] = queue.ListWaiting().Count,
                };
                // Only the shown lockdown, and only the red alarm: duress never appears here.
                if (shown.Lockdown == LockdownKind.RedAlarm)
                {
                    status["alarm"] = "red";
                }

                return Results.Json(status);
            }));

        group.MapPost(Root + "/challenges", async (HttpRequest request, ITrustEngine engine, ZoneRuleSetProvider rules, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<ChallengeBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (body.Zone is null || !ZoneIds.All.Contains(body.Zone) || !TryOp(body.Op, out var op) || string.IsNullOrEmpty(body.TransactionText))
            {
                return string.IsNullOrEmpty(body.TransactionText) && body.Zone is not null && body.Op is not null ? InvalidText() : OwnerRouteKit.InvalidBody();
            }

            return Guard(audit, "POST /trust/challenges", () =>
            {
                try
                {
                    var challenge = engine.IssueChallenge(body.TransactionText);
                    var anyOf = rules.Active.RequirementFor(body.Zone, engine.Shown().Place, op).AnyOf.Select(f => f.ToString()).ToArray();
                    return Results.Json(new { challenge_id = challenge.ChallengeId, transaction_text = challenge.TransactionText, any_of = anyOf, expires_at = challenge.ExpiresAt });
                }
                catch (TrustException ex) when (ex.Code == "invalid_transaction_text")
                {
                    return InvalidText();
                }
            });
        });

        group.MapPost(Root + "/challenges/{id}/proofs", async (string id, HttpRequest request, ITrustEngine engine, OperationProofStash stash, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<ProofBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (id.Length > MaxIdChars || body.Payload is null || !TryFactor(body.Factor, out var factor))
            {
                return OwnerRouteKit.InvalidBody();
            }

            try
            {
                var result = await engine.SubmitProofAsync(new FactorProof(factor, id, System.Text.Encoding.UTF8.GetBytes(body.Payload)), ct);
                if (result.Operation is not null)
                {
                    stash.Put(result.Operation);
                }

                // Shown values only: a duress proof answers with the same fields and values as a genuine one.
                return Results.Json(new { outcome = Lower(result.Results.FirstOrDefault()?.Outcome ?? FactorOutcome.Unavailable), level = (int)result.Shown.Level, expires_at = result.Shown.ExpiresAt });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return Unavailable(audit, "POST /trust/challenges/{id}/proofs", ex);
            }
        });

        group.MapPost(Root + "/suspect", async (HttpRequest request, IIdentitySuspicion suspicion, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<SuspectBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Length > TrustDefaults.MaxReason)
            {
                return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_reason", "Motivo non valido (1..500 caratteri).");
            }

            return Guard(audit, "POST /trust/suspect", () =>
            {
                suspicion.Suspect(body.Reason, OwnerRouteKit.OwnerActor);
                return Results.Json(new { accepted = true }, statusCode: StatusCodes.Status202Accepted);
            });
        });

        group.MapGet(Root + "/rules", (ZoneRuleSetProvider rules, AuditLedger audit) =>
            Guard(audit, "GET /trust/rules", () =>
            {
                var active = rules.Active;
                var cells = active.Cells.Select(c => new
                {
                    zone = c.Zone,
                    place = Lower(c.Place),
                    op = Lower(c.Op),
                    kind = Lower(c.Requirement.Kind),
                    min_level = (int)c.Requirement.MinLevel,
                    any_of = c.Requirement.AnyOf.Select(f => f.ToString()).ToArray(),
                    operation_signature = c.Requirement.OperationSignature,
                    notify = c.Requirement.Notify,
                    delay = Lower(c.Requirement.Delay),
                }).ToArray();
                return Results.Json(new { version = active.Version, status = Lower(rules.Status), enforcement = Lower(active.Enforcement), cells });
            }));

        group.MapGet(Root + "/pending", (IPendingChangeQueue queue, AuditLedger audit) =>
            Guard(audit, "GET /trust/pending", () =>
                Results.Json(queue.ListWaiting().Select(p => new { id = p.Id, kind = p.Kind, summary = p.Summary, requested_at = p.RequestedAt, activates_at = p.ActivatesAt }).ToArray())));

        group.MapPost(Root + "/rules/changes", async (HttpRequest request, RuleChangeService changes, ZoneRuleSetProvider rules, ITrustEngine engine, IZoneComponentCheck components, OperationProofStash stash, ITrustRequestContext context, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<RulesBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (body.Rules.ValueKind != JsonValueKind.Object || !CleanText(body.Summary, TrustDefaults.MaxReason) || !ValidId(body.ChallengeId))
            {
                return OwnerRouteKit.InvalidBody();
            }

            return Guard(audit, "POST /trust/rules/changes", () =>
            {
                // The rules zone refuses while a trust component is down, whichever service decides (plan :64).
                if (components.UnavailableComponent(ZoneIds.Rules) is { } down)
                {
                    return Unavailable(audit, "POST /trust/rules/changes", new TrustException("component_unavailable_" + down.ToString().ToLowerInvariant()));
                }

                try
                {
                    var active = rules.Active;
                    var change = new RuleChangeRequest(ZoneRuleSet.Parse(body.Rules.GetRawText()), body.Summary!);
                    var op = RuleDiff.Classify(active, change.Proposed) == ChangeKind.Tighten ? ZoneOperation.Tighten : ZoneOperation.Loosen;
                    var proof = stash.TryTake(body.ChallengeId, Sha256Hex(changes.TransactionTextFor(change)), OperationProofStash.BindingOf(context));
                    return Render(changes.Request(change, proof), active, op, engine);
                }
                catch (TrustException ex) when (ex.Code is "invalid_rules" or "invalid_summary")
                {
                    return OwnerRouteKit.Error(StatusCodes.Status400BadRequest, ex.Code, "Regole o motivo non validi.");
                }
                catch (TrustException ex) when (ex.Code != "rules_unavailable")
                {
                    return OwnerRouteKit.Error(StatusCodes.Status409Conflict, "rules_change_refused", "Modifica rifiutata.");
                }
            });
        });

        group.MapPost(Root + "/duress-phrase", async (HttpRequest request, DuressPhraseMatcher matcher, IZoneAuthorizer zones, OperationProofStash stash, ITrustRequestContext context, TimeProvider time, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<DuressBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (body.Phrase is null || body.Phrase.Length > DuressPhraseMatcher.MaxChars * 4 || !ValidId(body.ChallengeId))
            {
                return OwnerRouteKit.InvalidBody();
            }

            if (body.Phrase.EnumerateRunes().Count() is < DuressPhraseMatcher.MinChars or > DuressPhraseMatcher.MaxChars)
            {
                return InvalidPhrase();
            }

            // One caller at a time: the first-or-replace choice and the change itself must not interleave with another request.
            lock (DuressGate)
            {
                return Guard(audit, "POST /trust/duress-phrase", () =>
                {
                    // One text and one operation whether or not a phrase exists (DEC-047): the strongest row, so no refusal tells the two cases apart.
                    // The text carries a keyed tag of the phrase, never the phrase: a proof for one phrase is refused for another.
                    // A fresh server salt in every text: a guess never gives a fixed text. A salt the client sends is used only to find its proof; no text built from it is returned.
                    string TextFor(string salt) => TrustTransactionText.Build("Imposta frase di allarme", "duress-phrase", JsonSerializer.Serialize(new { s = salt, fp = matcher.Fingerprint(salt, body.Phrase) }));
                    var freshSalt = RandomNumberGenerator.GetHexString(32, lowercase: true);
                    var text = TextFor(freshSalt);
                    OperationProof? proof = null;
                    if (IsSalt(body.Salt) && stash.TryTake(body.ChallengeId, Sha256Hex(TextFor(body.Salt!)), OperationProofStash.BindingOf(context)) is { } found)
                    {
                        (proof, text) = (found, TextFor(body.Salt!));
                    }

                    const ZoneOperation op = ZoneOperation.Loosen;
                    if (zones.Authorize(ZoneIds.Rules, op, new AuthorizationContext(text, time.GetUtcNow(), Proof: proof)) is not ZoneAuthorization.Decided decided)
                    {
                        return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "trust_unavailable", "Verifica non disponibile: riprova piu tardi.");
                    }

                    if (decided.Decision is not (ZoneDecision.Allowed or ZoneDecision.Delayed))
                    {
                        return Render(decided.Decision, null, op, null, TextFor(freshSalt), freshSalt);
                    }

                    try
                    {
                        // A first phrase is applied at once and a replacement waits, but both answer the same (DEC-047): the id of a first phrase is a fresh one that names nothing queued.
                        var wait = decided.Decision is ZoneDecision.Delayed delayed ? delayed.Wait : TimeSpan.Zero;
                        // A first phrase is applied at once (after SetPhrase accepted it, so a refusal leaves no row), and a twin row that applies nothing is queued
                        // with the same kind, summary and wait as a replacement; a twin that cannot be queued is a 503 like a replacement that cannot be queued.
                        var queued = matcher.SetPhrase(body.Phrase, wait) ?? matcher.QueueNoOpTwin(wait);
                        return Results.Json(new { pending_id = queued.Id }, statusCode: StatusCodes.Status202Accepted);
                    }
                    catch (TrustException ex) when (ex.Code is "duress_phrase_too_short" or "duress_phrase_too_long")
                    {
                        return InvalidPhrase();
                    }
                });
            }
        });

        group.MapPost(Root + "/pending/{id}/cancel", async (string id, HttpRequest request, IPendingChangeQueue queue, OperationProofStash stash, ITrustRequestContext context, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<ChallengeRefBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (id.Length > MaxIdChars || !ValidId(body.ChallengeId))
            {
                return OwnerRouteKit.InvalidBody();
            }

            // A refusal for any reason (no proof, wrong text, wrong session, not waiting) is the same answer; the queue and the engine audit the cause.
            return Guard(audit, "POST /trust/pending/{id}/cancel", () =>
                queue.Cancel(id, stash.TryTake(body.ChallengeId, Sha256Hex(PendingChangeQueue.CancelTextPrefix + id), OperationProofStash.BindingOf(context))!)
                    ? Results.Json(new { cancelled = true }) : ProofRequired());
        });

        group.MapPost(Root + "/factors/{id}/revoke", async (string id, HttpRequest request, RuleChangeService changes, OperationProofStash stash, ITrustRequestContext context, AuditLedger audit, CancellationToken ct) =>
        {
            var (body, error) = await ReadAsync<ChallengeRefBody>(request, ct);
            if (body is null)
            {
                return error!;
            }

            if (!TryFactor(id, out var factor) || !ValidId(body.ChallengeId))
            {
                return OwnerRouteKit.InvalidBody();
            }

            return Guard(audit, "POST /trust/factors/{id}/revoke", () =>
                changes.RevokeFactor(factor, stash.TryTake(body.ChallengeId, Sha256Hex(RuleChangeService.RevokeTextFor(factor)), OperationProofStash.BindingOf(context))!)
                    ? Results.Json(new { revoked = true }) : ProofRequired());
        });
    }

    /// <summary>
    /// The decision as the client sees it. Under duress (DEC-046) a refusal shows the requirement of the cell, not the raised one of the lockdown, so two
    /// refusals do not tell a coercer; the real decision is unchanged. A red alarm keeps the raised requirement.
    /// </summary>
    private static IResult Render(ZoneDecision decision, ZoneRuleSet? active, ZoneOperation op, ITrustEngine? engine, string? shownText = null, string? salt = null)
    {
        if (decision is ZoneDecision.NeedsProof or ZoneDecision.PhoneApproval && active is not null && engine?.Current() is { Lockdown: LockdownKind.Duress } real)
        {
            var text = decision is ZoneDecision.NeedsProof n ? n.TransactionText : ((ZoneDecision.PhoneApproval)decision).TransactionText;
            var cell = active.RequirementFor(ZoneIds.Rules, real.Place, op);
            decision = cell.Kind == RequirementKind.Proof ? new ZoneDecision.NeedsProof(cell.AnyOf, cell.MinLevel, text, cell.OperationSignature, cell.Notify) : new ZoneDecision.PhoneApproval(text, cell.Notify);
        }

        return decision switch
        {
            ZoneDecision.Allowed a => Results.Json(new { decision = "allowed", notify = a.Notify }),
            ZoneDecision.Delayed d => Results.Json(new { decision = "delayed", pending_id = d.PendingId, until = d.Until, notify = d.Notify }, statusCode: StatusCodes.Status202Accepted),
            ZoneDecision.NeedsProof n => Needs("needs_proof", shownText ?? n.TransactionText, n.Notify, n.AnyOf.Select(f => f.ToString()).ToArray(), n.MinLevel.ToString(), salt),
            ZoneDecision.PhoneApproval p => Needs("phone_approval", shownText ?? p.TransactionText, p.Notify, null, null, salt),
            _ => OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "trust_unavailable", "Verifica non disponibile: riprova piu tardi."),
        };
    }

    private static IResult Needs(string decision, string text, bool notify, string[]? anyOf, string? minLevel, string? salt)
    {
        var body = new Dictionary<string, object?> { ["decision"] = decision };
        if (anyOf is not null)
        {
            body["any_of"] = anyOf;
            body["min_level"] = minLevel;
        }

        body["transaction_text"] = text;
        body["notify"] = notify;
        if (salt is not null)
        {
            body["salt"] = salt;
        }

        return Results.Json(body, statusCode: StatusCodes.Status428PreconditionRequired);
    }

    private static IResult ProofRequired() => OwnerRouteKit.Error(StatusCodes.Status403Forbidden, "proof_required", "Serve una prova valida per questa operazione.");

    private static IResult InvalidPhrase() => OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_phrase", "Frase non valida (12..200 caratteri).");

    private static bool IsSalt(string? salt) => salt is { Length: 32 } && salt.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static bool ValidId(string? id) => id is null || (id.Length <= MaxIdChars && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    /// <summary>Free text the owner will be shown and sign: 1..max characters, no control, format, private-use or unassigned code point (bidi, NUL, zero-width).</summary>
    private static bool CleanText(string? text, int max) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= max && text.EnumerateRunes().All(r => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator));

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static async Task<(T? Body, IResult? Error)> ReadAsync<T>(HttpRequest request, CancellationToken ct)
        where T : class
    {
        T? parsed = null;
        var result = await OwnerRouteKit.ReadAsync<T>(request, ct, body =>
        {
            parsed = body;
            return Results.Empty;
        }, rejectDuplicateKeys: true, maxBytes: MaxBodyBytes);
        return parsed is null ? (null, result) : (parsed, null);
    }

    internal static IResult Guard(AuditLedger audit, string route, Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            return Unavailable(audit, route, ex);
        }
    }

    private static IResult Unavailable(AuditLedger audit, string route, Exception ex)
    {
        try
        {
            audit.Write("api", "trust.api.unavailable", "error", detail: $"route={route} error={ex.GetType().Name}");
        }
        catch (Exception)
        {
            // Best effort: the answer is the same either way. The gap stays visible as a count and a constant site id (STAB6).
            BackgroundErrors.AuditGaps.Record("trust.unavailable_audit");
        }

        return OwnerRouteKit.Error(StatusCodes.Status503ServiceUnavailable, "trust_unavailable", "Verifica non disponibile: riprova piu tardi.");
    }

    private static IResult InvalidText() => OwnerRouteKit.Error(StatusCodes.Status400BadRequest, "invalid_transaction_text", "Testo dell'operazione non valido.");

    private static bool TryOp(string? text, out ZoneOperation op)
    {
        op = default;
        return !string.IsNullOrEmpty(text) && char.IsAsciiLetter(text[0]) && Enum.TryParse(text, ignoreCase: true, out op) && Enum.IsDefined(op);
    }

    private static bool TryFactor(string? text, out FactorId factor)
    {
        factor = default;
        return text is "A" or "B" or "C" && Enum.TryParse(text, out factor);
    }

    private static string Lower<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();

    private sealed record ChallengeBody(string? Zone, string? Op, string? TransactionText);

    private sealed record ProofBody(string? Factor, string? Payload);

    private sealed record SuspectBody(string? Reason);

    private sealed record RulesBody(JsonElement Rules, string? Summary, string? ChallengeId);

    private sealed record DuressBody(string? Phrase, string? ChallengeId, string? Salt);

    private sealed record ChallengeRefBody(string? ChallengeId);
}
