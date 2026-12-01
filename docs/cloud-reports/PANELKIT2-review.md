# Security review PANELKIT2 (revisore-sicurezza)

Verdict: APPROVE
Head: c6aaf485dfcb9828d862f2d40610464cc60dc48a

Round 1 range: task/PANELKIT1...2a02303 (src, tests). Round 2 range: 2a02303..c6aaf48 (f80dee7 red tests, c6aaf48 fix).

## Round 1 (head 2a02303) - superseded
- M1 (medium): a double-click or a held Enter skipped the two-step confirm (ApprovalsPanel.cs:54, :70-71), unlike the «Arresta» reference in BattitoPanel.cs:279/:290.
- M2 (medium): «Rischio» never had a real value. ApprovalItemDto has no risk field, and the fixture invented `"risk"`, so criterion 2 was green in the test and unmet in production.

## Round 2 (head c6aaf48)
### M1: resolved
- ApprovalsPanel.cs:54 adds `keydown` with `e.repeat` -> preventDefault, and passes the click event on. :75 drops a confirm with `ev.detail>1` or one sooner than apConfirmMinMs=400 after arming (apArmedAt is set when arming). This matches the Battito guard.
- The test Confirm_ignores_double_click_held_key_and_quick_second_click (tests/.../Panel/ApprovalsPanelTests.cs:266) covers the double-click, a second click 100 ms after arming, and a held Enter (second DownAsync = repeat, :290-293). It also checks that a deliberate click after 500 ms sends exactly one POST to ap-1.
### M2: resolved
- ApprovalsPanel.cs:56-58 apRisks reads GET /decisions. It keeps only items with source==="approval", a string source_id and a risk in the closed map (Object.hasOwn), and stores them in a Map, so no prototype keys get in. :59 rechecks apSeq after the second await. An unknown, missing or failed answer gives «non indicato», and the /decisions body is never shown.
- The fixtures are now serialized from the real ApprovalItemDto and DecisionListDto with RyzhukJson.Options. Risk_comes_from_decisions_and_the_list_survives_without_it covers 500, abort, an unknown value (g3) and a known value (external). The List test checks that a «request» item with the same id is not used.
- The server vocabulary matches the map: DecisionQueue.cs:23-26 (low/medium/high/external) and :39-43/:55.

### Optional (low, test gap; not blocking)
- L1: removing the `ev.detail>1` half of :75 would go unnoticed. In the test, DblClickAsync (:273) sends both clicks a few ms apart, so the 400 ms check alone already stops the second one. In real use the Windows default double-click time is 500 ms, so a slow double-click with the clicks 400-500 ms apart is stopped only by the detail check. Fix: arm, then RunForAsync(500), then DispatchEventAsync("click", new { detail = 2 }) -> no POST.

### Note (pre-existing, outside this diff)
- DecisionQueue gives the risk by ApprovalKind (every generic "approval" is medium) and ignores the stored RiskClass (g0..g5). The card now shows the same label as «Da decidere». Proof and zone gating stay on the server (ApproveRouteGuard). A possible follow-up is to make DecisionQueue use RiskClass.

### Deroga 557/400
Acceptable. The extra lines after round 1 are the two review-fix tests and their real-DTO fixtures; splitting them off would leave the fixes untested. One correction: the card file is 85 lines, not «~120».

## Checked and sound
Unchanged from round 1 and rechecked on c6aaf48:
- XSS: text is written only with textContent, through closed maps and a Map; no server text reaches markup.
- No response body is shown.
- Hash and id are taken from the row's own closure item; the id is encoded with encodeURIComponent.
- Double submits are blocked by apBusy/apLock.
- The token is not stored.
- Concatenation with PerchePanel is safe.
- There is no proof or zone bypass: the server enforces both (ApprovalsEndpoints.cs:67-77).
- CSP frame-ancestors 'none'.

## New recurring-finding classes
- "Two-step confirm without the double-click/auto-repeat/min-delay guard" (reuse the BattitoPanel pattern).
- "Panel test fixture invents fields absent from the production DTO" (serialize the real DTO).
