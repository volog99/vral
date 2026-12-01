# CERVELLO1FIX1 report (base 2ff57d1 task/CERVELLO1, head: branch tip)
Status: DONE, tests only, no src change. Slow classes: none touched.
- verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings". verify -Stage fast -NoRestore: exit 0, "Passed: 7175, Failed: 0, Skipped: 34, Total: 7209".
- C1 [modifica-test] ExecutorSelfCheckTests.Checker_free_text_never_reaches_the_fix_package: scripted reply now schema-valid `{"pass":false,"failed":["amounts"]}`, Runs 2 asserted. New: Schema_invalid_checker_reply_gives_no_fix_round_and_propagates_no_free_text, Checker_reply_breaking_only_the_enum_... (Runs 1, no free text in reply).
- C1 mutation: ChatModelInvoker.cs:80 `&& !reply.ContextTruncated && ConformsToSchema(...)` removed -> 8 red incl. Schema_invalid_checker_reply_gives_no_fix_round_and_propagates_no_free_text; reverted (git diff empty on src).
- C2 Rejected_reply_is_never_written_to_the_cache (schema-invalid and truncated cases) + Reply_rejected_by_the_caller_validator_...: same mutation -> both Rejected_reply... cases red ("Failed ... Rejected_reply_is_never_written_to_the_cache"). Src already cached only accepted replies; no src change needed.
- C3 Invoker_logger_resolves_from_the_real_container: real ServiceCollection + AddRyzhukChat, truncation warning reaches the provider. Green; DI wiring already correct.
- C4 ConformsToSchema validates the ModelJson.TryParseObject view (think/fence/BOM stripped), same tolerance as the callers' own parsing; behavior unchanged. Reason: the reply text handed to callers is parsed by them through the same helper, so validating the raw text would reject replies the callers accept.
- Reviews: revisore-codice APPROVE (optional: old test's DoesNotContain(Injected) is now non-failing, covered by the new tests). revisore-sicurezza APPROVE WITH FIXES, 2 low coverage gaps (enum-only break, caller-validator reject): both fixed with the two extra tests above.
- Open: none. Why not in the bot: no script added.
