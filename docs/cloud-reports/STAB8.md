# STAB8 — report (scadenza delle approvazioni dell'esecutore sul clock iniettato)
Le approvazioni chieste dall'esecutore ora controllano la scadenza con lo stesso orologio che le ha create.
In uso reale non cambia niente: l'orologio è sempre quello di sistema.
Nei test un orologio finto ora governa davvero la scadenza, così un'approvazione scaduta non può essere riusata per errore e una valida non viene data per negata.
È il punto minore rimasto aperto dalla revisione di FEATS2.
SERVE DA TE: niente; restano solo seguiti tecnici elencati sotto.

## Esito
- Commit su task/STAB8 (da task/BATCH1128B a3593ab):
  - bd05eec: ricerca di riuso.
  - 15fff18: test rossi.
  - ac1ee99: correzione.
  - In tutto 84 righe in 3 file.
- Cambio:
  - `ExecutionService` riceve `TimeProvider? time = null` come ultimo parametro; il DI esistente inietta `TimeProvider.System`.
  - `IsExpired` ora confronta con `_time.GetUtcNow()` e resta chiuso su un `expires_at` non leggibile.
  - Lo usano tre punti: `PollApproval`, il riuso della richiesta al titolare e il riuso dell'esecuzione in attesa.
- Test nuovi `ExecutionServiceClockTests`:
  - `Poll_expiry_follows_injected_clock`
  - `Owner_request_reuse_follows_injected_clock`
  - `Waiting_run_approval_reuse_follows_injected_clock`
  - Tutti e tre rossi per asserzione prima della correzione, per esempio `Assert.NotEqual() Failure: Strings are equal "appr-48b8..."`.
- Verifica:
  - build PASS con 0 avvisi;
  - filtro Executor: Passed 427, Failed 0;
  - fast: Passed 11223, Failed 0 (eseguito anche dal coordinatore).
  - Gate completo non eseguito.
- Revisione revisore-sicurezza: APPROVE senza rilievi, Head ac1ee99.

## Usi dell'ora reale rimasti in percorsi di approvazione o scadenza (solo elenco, fuori da questa famiglia di classi)
- `Capabilities/CapabilityApprovalStore.cs:46,65,83`: scadenza delle approvazioni di capacità.
- `Registries/ToolCallPreviewStore.cs:19,30` e `Api/Endpoints/ToolCallsEndpoints.cs:56`: durata delle anteprime delle chiamate agli strumenti (10 minuti).
- `Runtime/ControlPlaneGate.cs:171`: l'istante dell'autorizzazione di zona.
- `Missions/MissionService.cs`: `UpdatedAt` è segnato con l'ora reale, mentre `decide_ms` (FEATS2) usa l'orologio iniettato. I due orologi si mescolano solo negli host di test; in uso reale è lo stesso orologio.
- `ExecutionService.cs`: le date dei risultati, dei messaggi agente e di `DeferredRun` (:291, 440, 446, 466, 720, 742, 789, 1125, 1182, 1215). Sono date e non scadenze; restano come seguito.

## Note
- ERRORE: nessuno.
- Perché non nel bot: nessuno script nuovo.
