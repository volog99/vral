In breve: ci sono due nuovi gruppi di prove automatiche (domini eval) con 9 casi.
Il primo controlla la carta «drift» del punto del mattino: compare quando ieri gli errori o la lentezza superano la soglia, e tace se la soglia non è superata o se mancano ancora 14 giorni di storia.
Il secondo controlla che un'approvazione chiesta dall'esecutore risulti scaduta all'ora giusta, secondo l'orologio dell'assistente.
Tutte le 164 prove passano. Ognuna fallisce se la regola corrispondente viene cambiata di proposito.
Non coperto: la finestra del riepilogo (STAB9) richiede più righe di quelle rimaste; la stima è qui sotto.

# EVALS1128C — domini eval per FEATO3 e STAB8

- Ramo: `task/EVALS1128C`, impilato su `task/EVALS1128B` (80e1e55). Contiene quindi anche EVALS1128B.
- Commit: riuso (`docs/process/riuso/EVALS1128C.md`), poi quattro commit dell'implementatore; in cima 17df6ea.
- Diff: 342 righe su un tetto di 400. PREPR OK.

## File
- `tests/Ryzhuk.Assistant.Tests/Evals/DriftEvalDomain.cs`: il vero `DriftSentinel.Evaluate()` gira su un `SpanStore` temporaneo, con un orologio fisso.
- `tests/Ryzhuk.Assistant.Tests/Evals/ExecutorEvalDomain.cs`: `ExecutorRig` con l'orologio del servizio che si può far avanzare; `PollApproval` dà Pending prima della scadenza e NotGranted dopo.
- `evals/cases/drift.json` (6 casi), `evals/cases/executor.json` (3 casi).
- `EvalDomainTests.Drift.cs`, `EvalDomainTests.Executor.cs`: casi buoni, aspettative sbagliate e casi malformati.
- `EvalTestDomains.cs`: registra i due domini. In `EvalSuiteTests.cs:176` le categorie attese passano da 9 a 11.

## Rossi sotto mutazione (ripristinata ogni volta)
| Mutazione | Caso | Riga rossa |
|---|---|---|
| `ErrorPointsThreshold` 5.5 | drift-002 (esattamente +5 punti e 2x) | "cards [], expected [drift:errors]" |
| `BaseDays` 13 | drift-003 (13 giorni di base) | "cards [drift:errors], expected []" |
| `RatioThreshold` 1.9 | drift-004 (latenza 1.9x) | "cards [drift:latency], expected []" |
| `IsExpired` sull'ora reale (`ExecutionService.cs:365`) | executor-001 | "polls [Pending,Pending], expected [Pending,NotGranted]" |

## Non coperto
- STAB9 (una riga dopo `until` non entra nel conteggio): per il dominio servirebbe costruire `MorningSummaryService` con il ledger, le approvazioni, le conversazioni, le missioni e la sorgente delle proposte. La stima è 110-140 righe, oltre le 58 rimaste. Resta coperto da `WeeklySummaryEndpointsTests.HostAuditLine_AfterUntil_NotCounted`.

## Gate e revisione
- Build PASS, 0 avvisi.
- Eval|Drift|Executor: 932 passati, 0 falliti (eseguito dal coordinatore).
- `EVAL PASS 164/164 k=3`.
- Fast: 11240 passati e 1 fallito. Il fallito è il noto `RepositoryRoadmap_ParsesWithoutWarnings`, che viene dalla base 7c492fc ed è già corretto su BATCH1128C 2274e9b.
- revisore-codice (scelto da pick-reviewer): APPROVE, Head 17df6ea, nessun rilievo bloccante.
  - Il revisore ha ricontrollato le quattro mutazioni e la semina: 15 chiamate dell'esecutore più 5 del modello, quindi ogni chiamata fallita vale 5 punti.
  - Rilievo minore e facoltativo: `EvalTestDomains.TryInt` usa `TryGetInt32`, che lancia un'eccezione su un valore non numerico. `EvalRunner` la intercetta e il caso fallisce senza fermare la corsa.

## Errori
- ERRORE: ipotesi sbagliata sul tasso (25 chiamate invece di 20) -> calcolare i punti sul denominatore reale.
- ERRORE: una costante del sentinel usata nella validazione del dominio faceva fallire la mutazione per il motivo sbagliato -> i limiti dei dati di seme non devono leggere le costanti che si mutano.
- Perché non nel bot: nessuno script nuovo.
