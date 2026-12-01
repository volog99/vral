# PANEL-P2B review

Verdict: APPROVE
Head: 13f17240e6a36ac96a63b041872343bb7f96e620

Checked: diff vs task/PANEL-P2A, ChatPanel.cs script/CSS/HTML, FiloPanelBrowserTests.cs; ran FiloPanelBrowserTests (18 passed, 0 skipped, real chromium).

## Blocking
None.

## Optional (minor, no failing scenario against the brief)
- ChatPanel.cs moTarget: `/v1/assistant/goals/../x` or `/goals/g1?x` still yield `#goals` (prefix match, as the brief asks). Harmless: the path is never used, only the fixed hash. Exact-path entries with a query string (`/approvals?x`) correctly fall to plain text.
- FiloPanelBrowserTests.cs: no test clicks the goals/budget/orchestrator/traces chips, «Tutte le schede» (#mattino), or checks generated_at invalid -> «—» / valid -> hh:mm. A regression in those map entries would not fail any test (only #permessi is clicked). Not a brief criterion.
- Morning_card_errors_are_plain_and_401_stops: the "no second request" check runs right after dispatchEvent, relying on one extra fetch round trip for the request event to arrive; weak negative but red if moStarted is removed (moBusy is false by then).
- moLoad via «Aggiorna» that fails replaces the last good card with the error text (no stale-keeping). Acceptable per brief.

## Verified
- Races: double panel:connected guarded by moStarted; Aggiorna while loading ignored by moBusy (reset in finally). panel:connected is only dispatched after a successful refreshStatus, so hasAuth() holds and moStarted is not burned early.
- chMorning is outside #chList; chRender/«Nuova conversazione» only touch #chList (test Morning_card_survives_a_new_conversation).
- textContent/createElement only; no innerHTML; one fetch GET, never POST (test tracks methods incl. Aggiorna). 401 -> message, no auto reload; 500/network/bad JSON -> plain message, raw body not shown (test checks SECRET-RAW-BODY absent).
- R1 vcSync sets text/title/hidden by reason (emergency precedence over mic-off); R2 press/release exactly once each; R3 scrollHeight <= innerHeight asserted. Script is after the legacy core (hasAuth/authHeaders used at call time); tests assert no page errors in the card tests.
- All 6 hash targets exist as section ids (permessi, orchestrator, budget, traces, goals, mattino).
