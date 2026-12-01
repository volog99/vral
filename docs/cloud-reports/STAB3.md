# STAB3 — scadenze affidabili anche se l'orologio del PC cambia

I controlli a tempo della scansione dei progetti e della chiusura dei processi non dipendono più dall'ora di sistema.
Se l'orologio del computer viene spostato, un compito di programmazione non fallisce più per un falso "tempo scaduto".
Le approvazioni scadono nello stesso istante su ogni percorso, con qualsiasi lingua di sistema (anche italiano).
Una data di scadenza illeggibile ora fa rifiutare l'approvazione invece di lasciarla passare (più sicuro).
Revisione di sicurezza: approvata (due giri). Da confermare su Windows solo l'attesa di chiusura del Job.

## Dettagli tecnici
- Branch `task/STAB3` (base `task/BATCH1127`), head con fix revisione `90533dc`.
- Slice A: `CloneTreeScanner.Scan/ScanGitDirectory` con `TimeProvider? time = null` (default System), `GetTimestamp/GetElapsedTime`, confronto invariato `elapsed > maxTime`; `WindowsProcessJob.WaitUntil` (monotono, ricontrollo alla scadenza), chiamante ancora `[SupportedOSPlatform("windows")]`. Test: `CloneTreeScannerTests` (+6), `WindowsProcessJobWaitTests` (6), orologio `VirtualTimestampClock`.
- Slice B: `ApprovalsService(..., TimeProvider? time = null)`, DI passa il `TimeProvider` registrato; un solo helper `IsExpiredOrUnparsable(expiresAt, now)` con `InvariantCulture`; nessun `UtcNow` nel file. Test `ApprovalsServiceClockTests` (prima/alla/dopo scadenza su legacy e strict, it-IT, DI). Cambio voluto: `..._UnparsableExpiresAt_LegacyBehaviourUnchanged` → `..._FailsClosedAsExpired`.
- Rosso prima: build non compilante dopo i commit `test:` (CS1501, CS0117, CS1729); mutazione `WindowsProcessJob.cs:244 return false` → `WaitUntil_ChecksOnceMoreAtDeadline` rosso.
- Revisione: `revisore-sicurezza` APPROVE a `0e6170a` (2 LOW corretti in `90533dc`), ri-revisione APPROVE a `90533dc`.
- Gate completo (`verify.ps1`, a `0e6170a`): BUILD PASS 0 warning; TEST FAIL 2/13663: `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` preesistente sulla base del lotto (righe fase-13 di `ae53b48`, `docs/ROADMAP.json` non toccato) e `EventsSseHeadersTests...(token: null)` [12 s] sotto carico, verde al rerun. Rerun classi toccate a `90533dc`: 153 passati, unico rosso il roadmap.
- Seguito proposto (fuori scopo): il claim legacy in `ApprovalsService` (~:264) non controlla la scadenza durante l'esecuzione del provider di hash; nuova classe di rilievo "test che non raggiunge il ramo di cui porta il nome".
