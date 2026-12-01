# TRUST10B3 security review (revisore-sicurezza, read-only)

Verdict: APPROVE
Head: 83eddfbd79585d89213520e3eef46a06008ede47

Range: f37f8d2..83eddfb (3127cad tests, 83eddfb code). Gate run by reviewer:
`verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TrustEndpoints|FullyQualifiedName~OpportunityExperiment"` -> TEST PASS, Passed 168, Failed 0.

## Blocking findings
None.

## Optional findings (non-blocking)

F1 (low, correctness) src/Ryzhuk.Assistant.Api/Endpoints/OpportunityExperimentsEndpoints.cs:164
`content()` (service.Get / service.GetAction -> SQLite read + plan_json parse) now runs outside `OwnerRouteKit.Guard` (only the approve at :174 is guarded).
Scenario: DB file unreadable/locked (SqliteException) or a malformed plan_json row (JsonException) -> unhandled -> empty 500, where before this change the
same fault inside Approve was mapped by Guard to the documented 503 `unavailable`. Fails closed (nothing approved), no detail leak (no exception page
registered); same shape as MissionsEndpoints.cs:142 (TRUST10B2). Fix: evaluate `content()` inside `OwnerRouteKit.Guard(..., Map)` (or wrap the whole
check+approve in it) and add a broken-DB test expecting 503.

## Checked and sound
- Order: OwnerRouteKit.Authorize (owner_command only, audited experiment.denied) runs before ApproveRouteGuard.ReadBodyAsync (:146 -> :151).
- Enforce without Allowed -> 428 (Delayed/PhoneApproval/NeedsProof all map to 428; authorizer/stash fault -> 503 even in Shadow); deny audited by ZoneAuthorizer (trust.zone.needsproof).
- Record missing at check -> approve with null hash: Mutate/DecideAction then return null -> 404; reappearance needs a 48-bit CSPRNG server id (NewId/NewActionId), no client-chosen id, no delete/re-insert path; parity with missions.
- `$expected IS NULL OR` clause: expectedUpdatedAt is null only when the row is gone; the authoritative CAS is the in-transaction SHA-256 compare inside change/check under BEGIN IMMEDIATE (OpportunityExperimentService.cs:96-101, :228-233), so a null stamp is not a bypass. Format("O")/Parse(RoundtripKind) round-trips; all updated_at writers are in this store.
- Hash/text: route hash and service hash use the same ExperimentApprovalContent function on rows from the same ReadExperiment/ReadAction; fixed static options; TupleHash binds verb+id+payload so mission/experiment/action proofs cannot cross; replay -> 428 (proof consumed; RequestId grant reuse is per-request random and the text changes after approve).
- Side effects: MarkExperimenting after the Mutate commit; spend reservation in the same transaction after the CAS; 409 rolls everything back.
- Response JSON: same anonymous projection, now shared from Core, serialized by the same API options.
- F3: charset=bogus -> InvalidOperationException -> 400 on all four approve routes (theory test).
- Tests reach real conditions: AfterAllowedAuthorizer wraps the real ZoneAuthorizer; endpoint ContentChanged tests fail if the service hash check is removed (stamp re-read after the change), store CAS tests fail if the SQL clause is removed (trace confirmed).

## Note for the coordinator (design, not a finding against this diff)
TrustTransactionText caps the visible text at 500 runes with keys sorted; for an experiment the visible summary ends around `hypothesis`, so plan/stop_conditions/target are never on the confirmation screen (budget_eur and deadline are). The hash binds them. If the owner must see the plan when confirming, that is a plan-level change to the approval payload (2026-11-01 plan:993-1002), not to this task.
