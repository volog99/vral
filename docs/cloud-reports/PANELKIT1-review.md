# Review PANELKIT1 - revisore-sicurezza

Verdict: APPROVE
Head: 579b964466a332dc3a46079b792a0880ef68a080

Range: task/BATCH1128C...task/PANELKIT1, src + tests + scripts/smoke-panel.mjs (d345037 tests, 3578197 code, 579b964 review fixes).

## Round 1 (head 3578197) - summary
- M1 (medium, blocking): #hlStatus textContent became "Errore"+message with no separator, so smoke-panel.mjs:390 (exact
  equality on the 429 message) would fail on Windows. 
- L1 (low, optional): no test asserted that a 401/403 body never reaches the detail.
- Checked and sound: XSS (closed state map via Object.hasOwn, detail via textContent, classes only pk-<closed key>), token
  (authHeaders spread last, credentials same-origin, fixed /v1/assistant prefix, no storage), single script and TDZ order (kit after
  serverMessage/authHeaders, loadHealth only from the connect handler inside Promise.allSettled and the recheck click), no inline
  handlers, AbortError rethrown, 403/offline keep the previous table, C# raw strings.

## Round 2 (head 579b964) - focused re-review
- M1 RESOLVED. PanelStates.cs:26 adds a pk-sep span with the fixed text ": " (textContent, no markup) between label and detail;
  smoke-panel.mjs:290/390 now read "#hlStatus .pk-detail" (empty string if missing, so a lost detail fails) and assert
  data-pk-state "error". New browser test Health_rate_limit_message_is_read_as_label_then_detail asserts the detail, the full
  text "Errore: <message>" and that the table rows are kept. The kit tests were updated to expect 3 spans and "<label>: dettaglio".
- L1 RESOLVED. 401/403 routes now return a body carrying a marker; PkFetch_classifies_status_codes asserts detail === "" and the
  marker is absent from the whole result, and Health_card_uses_the_kit_states asserts the marker is absent from #health.
  No mutation run needed: the assertion is a direct equality on r.detail, the field any "read the body on 401" mutation would fill
  (PanelStates.cs:31 returns before r.text()).
- No new attack surface in the fix: the separator is a constant, the CSS change only drops a margin rule.
- Reviewer re-run at 579b964: PanelStatesTests + PanelBrowserTests 12 passed, 0 skipped (RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium).
- Remaining (not a finding, owner step): run the real scripts/smoke-panel.ps1 on Windows and quote its PASS line; the coordinator
  ran a Linux copy without -WindowStyle (PASS 187/187).

New class for RECURRING-FINDINGS: a shared UI helper changes the text of an element that an existing smoke/browser check compares
by exact equality; grep the smoke and browser tests for the element id before migrating it.
