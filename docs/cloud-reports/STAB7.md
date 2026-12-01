STAB7 fatto: tolte le attese bloccanti su codice asincrono nei percorsi di richiesta e di sfondo (audit stabilità, sezione E).
Richieste del titolare: risposta, «fatto» e scadenza sono asincrone fino all'endpoint; i percorsi che devono restare sincroni affidano la ripresa della missione a un compito di sfondo tracciato, atteso allo spegnimento.
Risultato differito e riconciliazione degli esperimenti all'avvio ora sono asincroni; ZoneRuleSetProvider resta sincrono per contratto, con un test che ne protegge l'ipotesi.
Revisione di sicurezza approvata al terzo giro: corretti la ripresa persa per annullamento dopo il commit e l'attesa allo spegnimento.
Gate completo verde: 14076 test passati, 0 falliti.

## File
- src/Ryzhuk.Assistant.Core/OwnerRequests/OwnerRequestService.cs (AnswerAsync, MarkDoneAsync, ExpireOverdueAsync; ScheduleResume + WhenResumesIdleAsync; nessun token dopo il commit)
- src/Ryzhuk.Assistant.Core/OwnerRequests/OwnerRequestResumeDrain.cs (nuovo, IHostedService: StopAsync attende le riprese in corso); src/Ryzhuk.Assistant.Core/DependencyInjection.cs
- src/Ryzhuk.Assistant.Api/Endpoints/OwnerRequestsEndpoints.cs, OwnerRouteKit.cs (GuardAsync / ReadAndRunAsync; autenticazione e mappatura errori invariate)
- src/Ryzhuk.Assistant.Core/Executors/ExecutionService.Deferred.cs, Missions/MissionDeferredResultSink.cs (IDeferredResultSink.DeliverAsync; ripresa con CancellationToken.None dopo il commit)
- src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentService.cs, ExperimentService.Promotion.cs (ReconcileOnStartupAsync attesa da StartAsync)
- src/Ryzhuk.Assistant.Core/Security/Trust/ZoneRuleSetProvider.cs (solo commenti)
- test: OwnerRequestServiceTests, OwnerRequestResumeDrainTests (nuovo, Slow), MissionServicePauserTests, OwnerRequestStoreMigrationTests, CoordinatorCardsTests, MissionDeferredResultSinkTests, ExecutorTestSupport, ExperimentPromotionTests, ZoneRuleSetProviderTests
- docs: docs/process/riuso/STAB7.md, docs/reviews/STAB7-security.md, docs/process/RECURRING-FINDINGS.md (+1 classe: punto di annullamento dopo il commit)

## Gate
- BUILD PASS (99.1s): 0 errors, 0 warnings
- TEST PASS (1981.6s) — Failed: 0, Passed: 14076, Skipped: 122, Total: 14198 (gate completo, HEAD 1fb7d02 = 82e29ca dopo il rebase, log /tmp/ryzhuk-verify-20261127-211630.log)
- SBOM PASS

## Revisione
- Round 1 Verdict: REQUEST_CHANGES (M1 ripresa persa per token dopo il commit; L1 WhenResumesIdleAsync mai atteso; L2 controllo del token dopo il commit)
- Round 2 Verdict: REQUEST_CHANGES (R2-M1: controllo del token all'inizio di DeliverAsync, dopo la chiusura del run)
- Verdict: APPROVE (Head: 82e29ca = 1fb7d02 prima del rebase lineare, stesso albero; revisore-sicurezza)

## Finding aperti
- nessuno bloccante. Test «StartAsync non blocca» di ExperimentService non scritto: CodingTaskBranchMerger è creato con `new` nel costruttore (non iniettabile senza nuovo codice di produzione); coperto dai test reali `Startup_ClaimedPromotion_*`.

## Attese sincrone rimaste (con motivo)
- src/Ryzhuk.Assistant.Core/Security/Trust/ZoneRuleSetProvider.cs:218,230 — Save gira dentro `lock (_gate)` e Reload è sincrono per contratto; firmatario Ed25519 e ancora assente completano in linea (test `Save_blocking_waits_are_safe_today_...`); un firmatario TPM asincrono richiede prima la conversione di Save.
- src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:144,158,175,183,191,242 — avvio dell'host, prima di servire richieste (escluso dalla task).
- src/Ryzhuk.Assistant.Host/VelopackUpdater.cs:38 — aggiornatore, fuori dai percorsi di richiesta.
- `_gate.Wait()` in Identity* (IdentityStore:532, IdentityProfileFacade:217, IdentityProposalService:110, .Decide:37) e `_stopGate.Wait()` in MissionService:446,592 — semafori in metodi sincroni, non attese su Task; convertirli è una task a parte.
- OwnerRequestService.MarkDone sincrono resta solo per CoordinatorCards.Resolve (dentro `lock`): non blocca, rimanda la ripresa allo sfondo.

## Errori
ERRORE: il brief del giro 1 chiedeva `ThrowIfCancellationRequested` all'inizio di DeliverAsync, che gira dopo la chiusura del run -> un controllo del token va solo prima del commit (nuova voce in RECURRING-FINDINGS).
ERRORE: il primo gate completo in background è stato fermato al limite di 30 minuti -> il gate completo va lanciato con timeout lungo (≥ 1 h).
ERRORE: implementatore STAB7B ha scritto il codice prima del test (cambio di interfaccia) -> righe rosse recuperate con mutazioni temporanee.
