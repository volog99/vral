## ESITO: CON AVVISI
✅ 7  🟡 3  🔴 0 · base 9bbe840 (main) · head: ultimo commit di task/LEAKGUARD1
## SERVE DA TE
Installare una volta da PowerShell amministratore: `powershell -NoProfile -File scripts/leak-guard/install-leak-guard.ps1`; serve la policy LocalMachine RemoteSigned (altrimenti exit 2, nulla cambiato). Lanciare su Windows `scripts/tests/leak-guard-selftest.ps1` e `install-sync-task-selftest.ps1` (Desktop-only, non eseguibile qui).
## DETTAGLI
- ✅ leak-guard-selftest (pwsh Linux): exit 0, "all PASS"; rosso prima: script mancante; mutazioni `-like`/`-match` → FAIL C2 AASSvcX; `-lt` soglia → FAIL C1; rate limit → FAIL C4; check cartella disattivato → FAIL T2/T3; trust utente fuori fake → FAIL S1.
- ✅ verify -Stage build: BUILD PASS 0 errori 0 warning; -Stage fast -NoRestore: TEST PASS fast, exit 0 (classi Slow non eseguite).
- ✅ Criteri 1-6 provati dal self-test; 🟡 criterio 7 (ACL) e T5/T6 solo su Windows: qui "SKIP acl (non-Windows)".
- 🟡 install-sync-task-selftest: `#Requires -PSEdition Desktop`, non gira su pwsh; file `install-sync-task.ps1`, `scripts/ram-guard/`, `scripts/rz/` senza diff.
- 🟡 Diff 453 righe (tetto 300): cresciuto per le correzioni di sicurezza (cartella ProgramData creabile da chiunque).
- File: scripts/leak-guard/{leak-guard,install-leak-guard}.ps1, scripts/tests/leak-guard-selftest.ps1, SECURITY-PATHS.txt + mirror reviewer-routing.json (+1 riga).
- Revisione: revisore-codice VERDICT: APPROVE; revisore-sicurezza VERDICT: APPROVE (dopo 2 giri: race/presa della cartella, SID utente non fidato). Aperti solo LOW: ramo execution-policy senza test.
- Nuova classe proposta per RECURRING-FINDINGS: installer che riusa una cartella ProgramData creabile da utenti (check per path, poi azione per path). Perché non nel bot: script di sistema SYSTEM installato una volta, fuori da `rz`.
