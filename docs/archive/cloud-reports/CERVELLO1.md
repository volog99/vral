# CERVELLO1 report (base 8af08ba, head: see branch tip)
Status: PARTIAL, 1 existing test red (needs owner decision). Slow classes not run (none touched).
- Files: ChatModelInvoker.cs (+num_ctx, truncation, schema check, cache key v2), ChatServiceCollectionExtensions.cs (logger in DI), ChatSettings.cs (NumCtx), new tests/.../Chat/ChatContextWindowTests.cs (+233/-6).
- verify -Stage build: PASS 0 warnings. verify -Stage fast -NoRestore: Failed 1, Passed 7168, Skipped 34, Total 7203.
- RED: ExecutorRoutingTests.Checker_free_text_never_reaches_the_fix_package (Runs expected 2, actual 1). Its scripted self-check reply has free text in `failed` and an extra `problems`; the self-check schema forbids both, so the reply is now correctly rejected (criterion 3) and no fix round runs. Not touched (existing test, brief). Fix: make the scripted reply schema-valid or mark [modifica-test].
- C1 num_ctx on every request: Every_request_carries_num_ctx. C2 truncation: three tests incl. boundary 4096/4095 and null usage. C3 schema: 4-case Theory. C5 range: Theory 0/2047/131073 reject, 2048/131072 accept. All red before code (7/15 failed).
- C4 mutations: schema check removed -> 4 Theory cases red; `>=` to `>` -> Structured_reply_with_input_tokens_at_num_ctx_is_invalid_and_consumes_attempts red. Both reverted.
- C6 Chat tests: only the one red above; the rest of Tests.Chat is green.
- Existing behavior kept: caller isValid still runs on every reply (it records the model); truncation and schema only veto it.
- Reviews: revisore-codice APPROVE WITH FIXES (logger not wired in DI: fixed). revisore-sicurezza APPROVE WITH FIXES (old cache entries could be served: key now model_structured_v2).
- Open (low, not done): no test that a vetoed reply is never cached; schema check validates the ModelJson view (think-stripped) not the raw text; no DI-resolution test for the logger.
- Why not in the bot: no new script added.
