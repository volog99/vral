# GATESTALE1 — rapporto (blocco dei test su binari vecchi)
In parole semplici: oggi per quattro volte i test sono stati lanciati senza ricompilare prima, e hanno dato risultati falsi.
Ora lo script di verifica se ne accorge da solo: se un file sorgente è più recente del programma compilato, si ferma e dice di ricompilare.
Non lancia nessun test in quel caso ed esce con un codice nuovo (6), così nessuno scambia il problema per un test rotto.
C'è un interruttore `-AllowStale` solo per diagnosi. Due revisioni indipendenti hanno approvato; resta da provare una volta su Windows.

## File
- `scripts/verify.ps1`: `Test-StaleBinaries` / `Invoke-StaleGuard`, switch `-AllowStale`, exit 6 nell'intestazione, seam `RYZHUK_VERIFY_STALE_ROOT` (solo con `RYZHUK_SELFTEST=1`, solo sotto la cartella temp). Controllo per gli stage `test` e `fast` (con o senza `-NoRestore`), dopo l'attesa del gate / il lock, prima di ogni test; ogni progetto si confronta con la propria DLL nella cartella di uscita dei test.
- `scripts/tests/verify-stale-selftest.ps1` (nuovo, casi a-k), `docs/process/PROCESSO.md` §5 (una riga), `docs/process/riuso/GATESTALE1.md`.

## Verifica
- `verify-stale-selftest.ps1`: ALL PASS, exit 0 (12 casi). Red prima: 10/10 FAIL (commit `test:` 24cac68), poi j FAIL (8e7d492).
- Repo reale: `STALE CHECK OK (8 projects, 1285 files, 107 ms)`. `lint-automazioni.ps1`: AUTOMAZIONI OK.
- Gate completo (head 52de0d0, `verify.ps1 -Force`): LINT PASS, RESTORE PASS (8.3s), BUILD PASS (148.4s): 0 errors, 0 warnings, TEST FAIL (2868.3s) "Failed: 2, Passed: 13487, Skipped: 122" — `SandboxServicesTests.Servizio_mai_pronto_da_esito_esplicito_entro_il_timeout_e_il_comando_non_parte` e `EventsSseHeadersTests.Events_stream_rejects_missing_or_invalid_bearer_with_401(token: "wrong-token")`, test a tempo, nessun file src/tests toccato.
- Riesecuzione delle due classi (`-Stage test -NoRestore -Filter ...`): STALE CHECK OK (172 ms), TEST PASS (14.3s) "Failed: 0, Passed: 44" -> classificati instabili sotto carico (gate di 47 minuti), non regressioni.

## Copia lineare task/GATESTALE1B (su origin/task/BATCH1127B, main 251b38c)
- Cherry-pick dei commit in ordine; un conflitto in `param` di `scripts/verify.ps1` (`-BuildSlots` di PROC1127D + `-AllowStale`): tenuti entrambi. Commit a30a3d2: il controllo stale ora gira prima di `Enter-BuildSlot`, così le sue uscite (6, 2, 0 del seam) non lasciano mai uno slot occupato.
- Self-test: verify-stale ALL PASS (12), verify-buildslot ALL PASS (35), verify-changed ALL PASS (27), verify-filter 14 PASS exit 0, flaky-registry 13 PASS exit 0. verify-lock / verify-ram / gate-selftest escono 1 su Linux con righe PASS/FAIL identiche alla base (solo Windows; gate-selftest: 14 FAIL E5/F6 identici sulla base).
- `verify.ps1 -Stage build`: LINT PASS, RESTORE PASS (2.5s), BUILD PASS (138.8s): 0 errors, 0 warnings. Gate completo non rieseguito sulla copia lineare.
- revisore-sicurezza (risoluzione del conflitto, a30a3d2): Verdict: APPROVE. 2 LOW opzionali: nessun self-test prova che un'uscita stale non lasci file di slot; il controllo precede un'attesa dello slot fino a 60 min (un .cs modificato durante l'attesa non viene visto; idea: ricontrollare dopo lo slot).

## Review
- revisore-sicurezza r1 (8f4462a): APPROVE, 1 MEDIUM (controllo legato a `-NoRestore`, che per test/fast non fa nulla) + 2 LOW. Corretti MEDIUM e LOW 2 (d02ed1d).
- revisore-sicurezza r2 (d02ed1d): APPROVE, nessun nuovo rilievo.

## Rilievi aperti
- LOW 3 (seguito): i file copiati in uscita (es. `Broker/secret-patterns.json`) non sono controllati; idea: confrontarli con la propria copia in uscita.
- Da provare su Windows: `verify-ram-selftest.ps1`, `verify-lock-selftest.ps1`, `auto1` sezione G, `proc2` (escono 1 su Linux anche sulla base, non per questa task); Windows PowerShell 5.1 solo letto, non eseguito.

## ERRORE
- ERRORE: gate completo rosso per 2 test a tempo (verdi alla riesecuzione) -> candidati a quarantena/lezione flaky, da decidere dal coordinatore.
- ERRORE: un implementatore ha scritto "dotnet test" nel testo di un comando Bash e l'hook l'ha bloccato -> testo dei documenti con lo strumento Edit.
- ERRORE: un caso del self-test, scritto prima della correzione, ha lanciato la suite fast vera sul repo mentre girava il gate completo (processi propri fermati, gate non toccato) -> un self-test di guardia non deve mai poter cadere nel percorso reale: copia di verify.ps1 in un albero finto.
- ERRORE: il primo gate completo è stato fermato dal limite di 30 minuti dei comandi in background -> lanciare il gate con `timeout` 7200000.
