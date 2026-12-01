# Review FEATO3B - revisore-sicurezza, independent, read-only

Verdict: APPROVE
Head: 6c2371a7e429c43ecfde34201926c69ca6666248

Scratch evidence dir: /tmp/claude-0/-home-user-RyzhukAssistant/6b007c16-3698-5dfb-a42b-f7409ab82914/scratchpad

## Round 1 - range task/BATCH1128B...a8484de - summary
APPROVE, no blocking finding. Signals byte-identical old vs new on 12 randomized production-shaped datasets; row cap still
newest-first; no dynamic SQL; allocation test deterministic, spread under 3 KB around 34.19 MB vs 50 MiB budget, red on the old
path; no span text leaks. Two optional lows: L1 leftover FEATO3B_MEASURE write in DriftSentinelCostTests.cs:45-46; L2 rows with
non-string attribute values read as stringified text, contrary to the doc at SpanStore.cs:184 and untested. INFO: time per
Evaluate still above the 250 ms spec threshold, not a criterion.

## Round 2 - range a8484de..6c2371a, commits 8d2fff1 and 6c2371a - focused on L1 and L2
- L1 RESOLVED. DriftSentinelCostTests.cs: the AppendAllText and the env var are gone; the warm-up call stays; the numbers moved
  into the assert message, numbers only, no span text.
- L2 RESOLVED. SpanStore.cs:197-199 wraps each attribute in CASE json_type of the same path WHEN 'text' THEN json_extract END:
  a number, boolean, null, object or array value, a missing key and a non-object document all read as SQL NULL = absent.
  Paths are still the three compile-time constants as parameters, reused by name; CommandText still constant; json_valid in
  WHERE unchanged, so no new exception path. Doc at SpanStore.cs:184-185 now states the contract exactly.
- Test DriftSentinelTests.Non_string_attribute_values_are_absent_never_counted: 60 odd rows on day 0 placed so that counting
  them moves TOWARD the thresholds. Outcome true or 1 alone gives errors 2% to 18%; numeric tokens 900 alone gives 6x tokens;
  each alone trips Count == 0, so removing either the outcome gate or the tokens gate turns it red. Red proven in the
  implementer trx /tmp/ryzhuk-verify-20261128-021628-*.trx on 8d2fff1: "drift:errors ... dal 2% al 18% | drift:tokens ...
  6 volte". Green with the cost test in /tmp/ryzhuk-verify-20261128-021905-*.trx, 10 of 10. The system:true row cannot detect a
  missing system gate - a non-string can never equal "ollama" - so that gate is harmless and needs no test.
- Re-ran the scratch harness on 6c2371a: the 12 datasets give signals byte-identical to the pre-FEATO3B code, out-head2.txt vs
  out-red.txt; allocations 34,189,284 / 34,189,019 / 34,192,118 B per Evaluate, unchanged; mean 324-367 ms on this machine.
- Unrelated to this diff: the later fast runs show only Broker.SecretPatternsParityTests.Copia_locale_uguale_alla_fonte_del_sito_se_raggiungibile
  failing, a reachability-dependent parity test outside Observability.

Blocking: none. Optional: none left. INFO from round 1 on the 250 ms time threshold stands for the coordinator.
