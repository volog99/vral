# SSELOAD1 — il test del 401 sullo stream eventi non fallisce più sotto carico

Il controllo di sicurezza "lo stream eventi rifiuta chi non ha il token" falliva solo con il computer molto carico.
Causa: la prima richiesta a un server appena avviato prepara l'elenco delle rotte, e sotto carico ci vogliono 6-9 secondi; il test dava 10 secondi in tutto.
Il prodotto era già corretto: il rifiuto (401) arriva prima che lo stream parta, in meno di 0,05 secondi.
Il test ora prepara le rotte prima della prova, tiene il limite di 10 secondi sul rifiuto e controlla di più (niente stream, nessun token nella risposta).

## Dettagli tecnici
- Branch `task/SSELOAD1` (base `task/BATCH1127C` = `2ba0c01`). Unico file di codice: `tests/Ryzhuk.Assistant.Tests/EventsSseHeadersTests.cs`. `src/` non è toccato. Riuso: `docs/process/riuso/SSELOAD1.md`.
- Causa (prova): sonda temporanea non committata, `DiagnosticListener` "Microsoft.AspNetCore", 32 thread CPU dedicati (`new Thread`, niente `Task.Run`) su 4 core. Sulla prima richiesta a un host nuovo: `Hosting.BeginRequest` a 0,00-0,42 s, `Routing.EndpointMatched` a 5,96-8,77 s, `EndRequest` entro 0,03 s dopo il match. Il tempo va tutto nella costruzione lazy della tabella di routing, non nell'auth. `OwnerBearerAuthMiddleware` (righe 45-50) scrive il 401 e non chiama `next`, quindi `/events` (`AssistantApiHost.cs:418`) non viene mai eseguito.
- Conteggi (50 host nuovi, 32 burner, budget 10 s):
  - **Prima:** 401 entro il budget 34, fallimenti 16. Prima richiesta: p50 8,61 s, max 10,12 s. Seconda richiesta: p50 0,11 s.
  - **Dopo** (riscaldamento GET `/assistant`, poi il 401): 401 entro il budget 50, fallimenti 0. 401: p50 0,01 s, max 0,05 s.
- Correzione:
  - `StartAsync` riscalda il routing con GET `/assistant`: rotta già esente da auth, nessuna credenziale, budget `StepTimeout`, assert 200. Se il riscaldamento fallisce, l'host viene fermato.
  - Il test 401 mantiene `AuthBudget` di 10 s, che ora copre anche la lettura completa del corpo. Asserzioni aggiunte: Content-Type diverso da `text/event-stream`; JSON `error=unauthorized`; nel corpo né il token vero né `wrong-token`.
  - Nessun retry, nessuno sleep, nessun budget aumentato.
- Mutazione: riscaldamento su `/assistant-nope`, risultato rosso "Expected: OK Actual: Unauthorized", poi ripristinato. Non provata rossa: la mutazione sulle asserzioni del token.
- Revisione revisore-sicurezza (head `6d8c012`): nessun finding bloccante. Il finding low (host non fermato se il riscaldamento fallisce) è corretto in `8873f5a`.
  Verdict: APPROVE
- Gate:
  - classe `EventsSseHeadersTests`: TEST PASS, "Passed: 4, Failed: 0", 3 esecuzioni dell'implementatore più 1 dopo `8873f5a`.
  - Gate completo: (`verify.ps1`, head `8873f5a`): LINT PASS, RESTORE PASS, BUILD PASS (101.3s): 0 errors, 0 warnings, TEST PASS (1904.2s) "Failed: 0, Passed: 14065, Skipped: 122, Total: 14187".
