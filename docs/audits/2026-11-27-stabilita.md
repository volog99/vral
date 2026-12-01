# Controllo di stabilità — 2026-11-27 (BATCH1127)

**In parole semplici.** Abbiamo cercato i punti dove l'assistente o i suoi test possono comportarsi in modo diverso da una volta all'altra, soprattutto quando il computer è carico. I problemi principali: tre test sono nell'elenco dei test «da ritentare», ma una regola li esclude dal secondo tentativo, quindi l'elenco per loro non serve; in circa 100 punti il programma legge l'orologio vero invece di un orologio che i test possono controllare; alcuni errori vengono ignorati senza lasciare traccia; alcuni test decidono l'ordine delle cose aspettando qualche millisecondo. Sotto c'è l'elenco tecnico con le correzioni, ognuna piccola.

Metodo: lettura del codice (solo lettura) da un agente `Explore`, 2026-11-27, base `task/BATCH1127`. Evidenza: file:riga citati; nessuna correzione è applicata da questo documento.

## A. Registro dei test instabili (`docs/process/FLAKY.txt`)
- 6 voci, nessuna con scadenza. **3 voci non vengono mai ritentate**: la regola `$flakyNeverRetry` di `scripts/verify.ps1:652` le esclude (OpportunityExperimentsEndpointsTests «Endpoint/Owner», McpServerHardeningTests «Mcp», TracingTests «mission»).
- Cause probabili: `TrayControllerTests.cs:492` (annullamento a 30 ms contro timeout a 200 ms, entrambi a orologio vero); `HealthDoctorTests.cs:513` (timeout fisso di 2 s in `HealthProbes.cs:29`); `OpportunityExperimentsEndpointsTests.cs:278` (il test avanza a mano mentre il supervisore del host avanza col suo timer); `TracingTests.cs:32` (`SpanRecorder` ingoia gli errori, probabile SQLite occupato); `OpportunityScoutWorkerTests.cs:115`; `McpServerHardeningTests.cs:207` (apertura SQLite sotto carico).

## B. Ancora aperti in `NEXT.md` (FLAKE-LOAD)
- `MissionAuditRegressionTests.A012`; `RepositorySelfInspectionTests:922` (`Thread.Sleep(100)` contro un timeout); `HealthDoctorTests:177` (sonda finta di 250 ms). `EgressSanitizerTests` è già sistemato (`_scales_linearly`).

## C. Orologio vero nel codice
- 98 usi di `DateTime(Offset).(Utc)Now` in `src` (107 file usano già `TimeProvider`). Più numerosi: Missions 16, Executors 12, Registries 10, Memory 10, Mcp 8, Audit 8.
- Più importanti: `AuditLedger.cs:133` (l'ora del registro: i test che contano per finestra di tempo devono dormire davvero); `ApprovalsService.cs:159,223,408,456` (scadenza e confronto delle approvazioni; `:223` interpreta senza `InvariantCulture`); `MissionService.cs`, `ExecutionService.cs`.

## D. Scadenze misurate con l'orologio vero
- `CloneTreeScanner.cs:52/90, :149/183` (decide `ScanLimitExceeded`); `WindowsProcessJob.cs:220-230` (`DateTime.UtcNow` che salta se si cambia l'ora, attesa con `Thread.Sleep(20)`). Stesso schema del `DockerSandbox` corretto oggi (LOADFIX1).

## E. Stato condiviso e attese bloccanti
- `PendingChangeQueue.cs:38` semaforo statico condiviso da tutti gli host di test; `GitHardening.cs:38/40` radice dati «vince il primo» per tutto il processo; `TrustEndpoints.cs:23` lock statico (basso).
- 22 attese bloccanti su codice asincrono (`GetAwaiter().GetResult()`, `.Wait()`): `MissionService.cs:333,505`, `OwnerRequestService.cs:200`, `MissionDeferredResultSink.cs:70`, `ExperimentService.Promotion.cs:588`, `ZoneRuleSetProvider.cs:217,228`. Possono affamare il pool di thread sotto carico. Nessun `async void`.

## F. Errori ingoiati
- `AuditReplicationService.cs:120`, `PermissionSyncService.cs:154` (cicli di invio senza traccia); `ApprovalsService.cs:468` `RecordBestEffort`, `MissionQueueWorker.cs:70`, `TrustEndpoints.cs:382` (scrittura di audit fallita senza contatore).

## G. Test
- Circa 7000 attributi di test (10461 casi nell'ultimo giro veloce), 173 marcati Slow; 34 salti dinamici, tutti per piattaforma Windows.
- Ordine deciso dal tempo: `MissionServicePauserTests.cs:283/285`, `CodingTaskLifecyclePauseTests.cs:161-269`, `BrokerEmergencyStopTests.cs:164`, `VoiceSessionTests.cs:153`, `MissionLimitsApiTests.cs:448` (attesa negativa che passa anche con il difetto).
- I test più lenti avviano un host intero per caso (`RedAlarmTests` 24 s, `ChatExecutorRoutingTaintTests` 22 s, `CoordinatorHostedServiceTests` 17 s): un host condiviso per classe dove lo stato lo permette.

## Le 10 correzioni (ognuna ≤ 300 righe)
| # | Correzione | Dimensione | Task |
|---|---|---|---|
| 1 | Togliere le 3 voci morte di FLAKY, controllo automatico che rifiuta voci escluse dal ritento, scadenza obbligatoria | S | STAB1 |
| 2 | Tray CallerCancellation e sonda della porta con timeout iniettabile; togliere 2 voci | S | STAB1 |
| 3 | Test di esperimenti e scout senza supervisore o con orologio finto; togliere 2 voci | S-M | STAB2 |
| 4 | `CloneTreeScanner` e `WindowsProcessJob` su `TimeProvider` / tempo monotono | S | STAB3 |
| 5 | `AuditLedger.At` da un `TimeProvider` iniettato; via le attese vere nei test del riepilogo | M | STAB4 |
| 6 | `ApprovalsService` scadenza e confronto su `TimeProvider` + `InvariantCulture` | S-M | STAB3 |
| 7 | Semaforo di `PendingChangeQueue` per istanza; radice di `GitHardening` per host | M | STAB5 |
| 8 | Contatori visibili per gli errori ingoiati (replica, sincronizzazione permessi, audit best effort) | S | STAB6 |
| 9 | Ordine dei test con segnali espliciti invece di attese (Pauser, Lifecycle, Broker, Voice) | M | STAB2 |
| 10 | Contatore degli span persi e `busy_timeout` in SpanStore; `MissionService.ReleaseWorktreeIfTerminal` asincrono | M | STAB6 |
