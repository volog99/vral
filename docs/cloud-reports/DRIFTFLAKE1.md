DRIFTFLAKE1 — il test della sentinella di deriva che falliva a caso: causa trovata e corretta, approvato.
Il problema era nei test, non nel programma: alcuni test aprivano il database in un modo che altri test, girando in parallelo, potevano chiudere a metà.
Ora quei test aprono il database come fa il programma vero, e il conflitto non può più accadere.
Il programma vero non era toccato dal problema; altri 35 punti dei test hanno lo stesso rischio e sono elencati per una task successiva.
Nessuna ripetizione automatica né attesa aggiunta.

Verdict: APPROVE (revisore-sicurezza, head 10105a78; review: docs/cloud-reports/DRIFTFLAKE1-review.md)

## Spec breve
- Causa: gli aiuti dei test aprivano `new SqliteConnection(...)` con il pool attivo, mentre 38 classi chiamano `SqliteConnection.ClearAllPools()` nel `Dispose`, in parallelo tra classi xUnit; la produzione apre sempre con `Pooling=false` (`SqliteConnectionFactory.cs:24`).
- Correzione: gli aiuti aprono con `SqliteConnectionFactory.Open` in `DriftSentinelTests.cs`, `DriftSentinelCostTests.cs:51`, `ActionCardSourceTests.cs:477`; nessuna asserzione, retry o attesa cambiati.

## Evidenze
- Riproduzione (test temporaneo, non committato: 16 thread × 1500 inserimenti con un ciclo di `ClearAllPools`): con pool «8 errors; first: ObjectDisposedException Cannot access a disposed object. Object name: 'SQLitePCL.sqlite3'»; stesso carico con `Pooling=false`: 0 errori, nella stessa corsa.
- Lettore di produzione `SpanStore.ListDriftSamplesSince`: connessione propria per enumerazione (`SpanStore.cs:194` → `:297` → factory con `Pooling=false`), unico chiamante `DriftSentinel.cs:39` (foreach completo): non coinvolto.
- cmd: `-Stage build` → `BUILD PASS: 0 errors, 0 warnings`; tre corse filtrate `DriftSentinel|ActionCardSourceTests` → `Passed: 29, Failed: 0` ciascuna; `-Stage fast -NoRestore` → `Passed: 11336, Failed: 0, Skipped: 34`.
- Diff: 3 file di test, +5/-10.
- Altri punti a rischio (stesso schema, da una task successiva con un aiuto comune): FailureMemoryStoreTests:357; RecoveryHostedServiceTests:38; CardFeedbackStoreTests:107,161; UsageGuardAlertAuditTests:132; ModelCapTests:112; PolicyVersionTests:398,430; MemoryTemporalTests:47,71; MemoryDeleteTriggerTests:30; CodingTaskLifecycleChecksTests:19; CodingTaskLifecycleWorkOrderTests:17; CodingTaskStoreTests:70,84,237,279; CodingTaskDatasetExporterTests:191; CodingTaskLifecycleTestBase:459,578; OrchestratorStepRunnerTests:114,248; CoordinatorCostCrashTests:27,45; CoordinatorCostEndpointTests:123; CoordinatorCostLedgerTests:24,82; AgentMessageStoreTests:57; AgentMessageRecordingTests:214,236; ExperimentPromotionTests:308; McpServerHardeningTests:212; OpportunityScoutServiceTests:58,75; OpportunityScoutAnalyzerTests:398.
