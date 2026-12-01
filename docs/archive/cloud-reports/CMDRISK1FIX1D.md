# CMDRISK1FIX1D — ESITO ✅ criteri 1-4 verdi; SERVE DA TE: merge (coordinatore), nessuna decisione aperta
Base task/CMDRISK1FIX1C 518b2c1; head ad60b49 (+ questo rapporto). Ramo task/CMDRISK1FIX1D.
Red-first (righe rosse): `Failed ...EscapedSpace_GluedToCommand_StillReducesSecurity(command: "$x=(echo a` b)+(New-NetFirewallRule ...` e `"echo a` b|%{..."` (Expected ReducesSecurity, Actual None); `Failed ...EncodedPayload_InSubexpression_IsDecoded` x2; `Failed ...RootGlob_Variants_DeletePersonalData` x3 (C:\U*, C:\*\*, cmd /c del C:\*.*). Il 3o caso escaped (backtick dentro le virgolette) era gia' verde: resta come copertura.
Fix: vista mascherata semplice di nuovo candidato in piu'; MaskEscapedWhitespace chiude il token su ( ) { } | ,; Ungroup letto sia con sia senza '$' (solo aggiunte); nuova voce grow-only remove-root-wildcard (nessuna voce esistente toccata).
Review fix: 2 input della ri-review rossi con il ramo dei confini disattivato (mutazione temporanea, poi annullata), verdi ora; caso `-ep',$('/enc')` rosso prima, verde ora.
verify -Stage build: exit 0, BUILD PASS 0 errors 0 warnings
verify -Stage test -Filter CommandRisk: exit 0, Passed 212/212
verify -Stage fast -NoRestore: exit 0, TEST PASS fast, Passed 7668, Skipped 34
gitleaks scan origin/task/CMDRISK1FIX1C: exit 0, no leaks found
Files: CommandRiskClassifier.cs, command-risk-patterns.txt, CommandRiskClassifierTests.cs (circa 40 righe con i test)
revisore-codice: VERDICT: APPROVE. revisore-sicurezza: VERDICT: APPROVE (dopo il fix del medium: un test copriva solo una vista)
Aperti (low, accettati): MaskEscapedWhitespace modificata sul posto (`-DisplayName a` b,-Direction Outbound` torna None, era gia' None senza backtick); glob `[...]` (C:\[U]sers) non coperto. Slow: nessuna classe Slow toccata.
Nuova classe di finding per RECURRING-FINDINGS (proposta): "ramo del fix nascosto da un'altra vista": provare ogni ramo disattivandolo.
