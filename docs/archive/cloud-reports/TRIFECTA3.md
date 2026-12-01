# TRIFECTA3 report
Base 0fa37ff (origin/main); code head 514df23; the report commit follows it on task/TRIFECTA3.
Verify results:
- `-Stage build`: exit 0, "BUILD PASS 0 errors, 0 warnings".
- `-Stage test -Filter Chat`: before the code, exit 1 with 2 failures (crit 1 "Expected: 1 Actual: 2"; crit 2 "Expected: PrivateData | UntrustedInput Actual: UntrustedInput"). After the code, exit 0 with "Passed: 315, Failed: 0".
- `-Stage fast -NoRestore`: exit 0, "Passed: 7231, Failed: 0, Skipped: 34".
- gitleaks scan origin/main: "no leaks found".
- Slow classes were not run. The touched one is ChatExecutorRoutingTaintProductionTests.
Files: ConversationStore.cs (+30), ChatService.cs (+19/-24), ChatExecutorRoutingTaintTests.cs (+120); total 165 insertions, 28 deletions.
Design: new additive table `chat_session_taint` with a one-statement OR (`INSERT ... ON CONFLICT DO UPDATE SET bits = bits | excluded.bits RETURNING bits`). The `_sessionTaint` map and `SessionTaintCell` are removed, so the store is the only source (crit 5). On `SqliteException`, read or write returns PrivateData|UntrustedInput.
Criteria and tests:
- 1: `Split_trifecta_across_a_restart_asks_always_like_one_step`.
- 2: `Private_data_bit_survives_a_restart_with_the_untrusted_bit`.
- 3: `Concurrent_callers_never_lose_a_session_taint_bit` (store, 16 writers).
- 4: `Unwritable_/Unreadable_session_taint_fails_closed_with_both_bits`.
- 5: `Session_taint_of_a_thousand_conversations_is_read_from_the_store_after_restart`.
- 6: `Database_from_the_previous_schema_opens_and_records_session_taint`.
- 7: Chat filter 315/315.
Mutations (all reverted):
- Read and write as separate statements: crit 3 red, "Expected: PrivateData | UntrustedInput Actual: UntrustedInput".
- Fail-closed returning None: crit 4 red, "Actual: None" and "Expected: 0 Actual: 1".
- Table removed from the schema: crit 6 red.
Reviews: revisore-codice VERDICT: APPROVE; revisore-sicurezza VERDICT: APPROVE (no high findings).
Open (low, not fixed):
- Bits of a failed taint write are not persisted. That step fails closed, but a later step after the DB recovers can lack PrivateData. Fixing it needs memory state (crit 5) or a retry.
- Only `SqliteException` fails closed. Other exceptions abort the request, so nothing runs.
- Rows are never purged, same as chat_untrusted.
- The 1000-conversation test is slow-ish.
- The schema uses CREATE IF NOT EXISTS, not a version row, matching this store.
Why not in the bot: no new script added.
