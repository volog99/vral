STAB4 fatto: il registro di audit ora prende l'ora da un orologio iniettabile (default: orologio di sistema).
In produzione non cambia nulla: il contenitore passa l'orologio di sistema, Tray ed Eval restano sull'orologio di sistema.
Catena, MAC, checkpoint, ricevute e ancora sono invariati; Verify e ordine sono provati da test.
I test del riepilogo mattutino non dormono più: guidano un orologio di test avanzabile.
Gate completo verde, revisione di sicurezza: APPROVE senza rilievi.

## File
- src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs (ultimo parametro `TimeProvider? time = null`, `At` da `_time.GetUtcNow()`)
- tests/Ryzhuk.Assistant.Tests/AuditLedgerTests.cs (`At_comes_from_the_injected_clock_and_follows_it`)
- tests/Ryzhuk.Assistant.Tests/CoreCompositionTests.cs (DI reale `AddRyzhukAssistantCore`: TimeProvider registrato usato; senza override, System)
- tests/Ryzhuk.Assistant.Tests/Chat/ChatTestSupport.cs (`AdvanceableTimeProvider`)
- tests/Ryzhuk.Assistant.Tests/Summary/MorningSummaryServiceTests.cs (nessun Task.Delay/Thread.Sleep: grep vuoto)
- docs/process/riuso/STAB4.md, docs/cloud-reports/STAB4-review.md
- DependencyInjection.cs invariato: `AddSingleton<AuditLedger>()` risolve già il TimeProvider registrato.

## Gate (full, verify.ps1, task/STAB4 @ 1366c43)
LINT PASS
BUILD PASS (100.6s): 0 errors, 0 warnings
TEST PASS (2214.8s)
SBOM PASS
Mirati (implementatore): Audit 986/0, Summary|CoreComposition 195/0, fast 10869/0 (34 skipped).

## Revisione
Verdict: APPROVE (revisore-sicurezza, Head 1366c4372f74ca45df9e36be44560dd8b1936b83)

## Rilievi aperti
- Nessuno bloccante. Nota: il rosso-prima dei criteri 1 e 4 è un errore di compilazione (parametro assente); il criterio 3 ha un rosso di asserzione (mutazione DI).
- Altri test in MorningSummaryServiceTests usano ancora UtcNow reale per le finestre (verdi, senza sleep).

## ERRORE
ERRORE: implementatore ha usato `result.Reason` su AuditVerifyResult (il campo è `Why`) -> grep del record prima di scrivere l'asserzione.
ERRORE: nessuno (coordinatore).
