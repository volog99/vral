# PATHROOT1 — ESITO ✅ criteri verdi, solo test (DEC-040 punto 8, GAP-S4)
SERVE DA TE: merge locale; valuta la nota sul DEC-040 punto 8 sotto.
Base origin/main 8b06914; head test d4ea43d (+ questo rapporto).
File: tests/Ryzhuk.Assistant.Tests/Security/CommandAllowlistWorktreeRootTests.cs (1 file, +92); nessuna modifica in src/.
verify -Stage build: exit 0, "BUILD PASS: 0 errors, 0 warnings".
verify -Stage test -Filter CommandAllowlist|PathScope: exit 0, "Passed: 142, Failed: 0"; classe nuova da sola: 11/11.
verify -Stage fast -NoRestore: exit 0, "TEST PASS fast; Passed: 8110, Failed: 0, Skipped: 34".
C1 `.` e radice assoluta ammesse, risolto = radice: rosso con mutazione "rifiuta radice" -> Worktree_root_is_admitted...(form: ".") [FAIL] e (form: "ROOT") [FAIL].
C2 `..`, `../altro`, assoluto esterno, fratello `<root>-x` (anche con radice con separatore finale) -> false "fuori dal worktree": rosso con mutazione "prefisso nudo" -> 5 [FAIL], es. Paths_outside_the_worktree_are_refused(form: "SIBLING_ABS") [FAIL]. Mutazioni ripristinate.
C4 commento in testa presente. Slow: nessuna classe Slow toccata.
revisore-codice: VERDICT: APPROVE (solo low). revisore-sicurezza: VERDICT: APPROVE (solo low; applicata: assert IsDangerousRawPath false).
Aperti (low, preesistenti): CommandBroker scarta il percorso risolto (out _) e passa il testo originale; la radice è ammessa per OGNI voce `<path>` (es. futuro `git clean -fd <path>`): utile una riga nel DEC-040 punto 8.
Proposta RECURRING-FINDINGS: "test fissa un valore restituito che nessun chiamante di produzione usa".
