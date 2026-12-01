## ESITO: CON AVVISI
✅ 6  🟡 2  🔴 0 — aggiornamento automatico pronto (Stage → VerifyStaged → applicatore), base adad974, head 0770c9a.
## SERVE DA TE
Decidi se anche la modalità `sandbox` o lo stato in pausa devono bloccare l'aggiornamento (oggi lo bloccano solo arresto di emergenza, `locked`, `safe_mode`).
## DETTAGLI
- verify -Stage build: exit 0, BUILD PASS 0 errors 0 warnings. -Stage test -Filter "InstallUpdate|Update": 118/118 passed (rosso prima: `owner-confirmation-required`). -Stage fast: TEST PASS, 7492 passed 34 skipped.
- Classe Slow `UpdateCheckEndpointTests` (Kestrel) eseguita qui con -Filter: 3/3 verdi (401 senza token e con token sbagliato, due richieste simultanee = un solo giro).
- Mutazioni rosse poi ripristinate: senza VerifyStaged → "applied"; senza gate a giro unico → test concorrenza rosso; Halted() senza modalità → 5 rossi; senza audit prima di apply → rosso.
- File: UpdateCheckWorker.cs, UpdateSettingsStore.cs (nuovi), UpdateService.cs, UpdateModel.cs, AssistantDataPaths.cs, DependencyInjection.cs, InstallUpdateEndpoints.cs (nuovo), AssistantApiHost.cs, 4 file di test; 12 file, +724 −31.
- revisore-codice: VERDICT: APPROVE (dopo fix). revisore-sicurezza: VERDICT: APPROVE (dopo fix di M1 locked/safe_mode, M2 audit prima di apply, M3 test stop per passo).
- 🟡 Diff 755 righe contro il tetto di 280 del brief: worker + store + test richiesti non stavano nel tetto.
- 🟡 Aperti (bassi): TASK033FIXB deve tenere aperto l'handle verificato o ri-hashare dentro Apply; ogni giro ri-prepara il pacchetto finché l'applicatore è vuoto; nessun test per `;event-error`.
- UpdateService costruito a ogni giro da update.json (non singleton), così una modifica vale senza riavvio.
