In breve: ci sono 7 nuove prove automatiche («casi eval») per le funzioni aggiunte questa settimana.
Le prove di FEATS2 controllano che il tempo di decisione venga salvato e che le decisioni rapide vengano contate. Un riferimento falsificato non riesce a inserire un tempo inventato.
Le prove della memoria (FEATM3B/C) controllano due cose: un ricordo usato di recente sale, ma solo fino al tetto; le caselle di scoperta vanno solo a ricordi mai usati.
In più l'anteprima di una chiamata a uno strumento ora mostra la stessa scadenza che poi viene applicata davvero.
Tutte le 153 prove passano. Alcune correzioni di questa settimana non sono ancora sul ramo e sono elencate sotto.

# EVALS1128 — casi eval per i fix della settimana (BATCH1128B)

- Ramo: `task/EVALS1128`, con base `task/BATCH1128B` (a3593ab). Riuso: `docs/process/riuso/EVALS1128.md`.
- Commit:
  - `090a5a9`: riuso.
  - `1190e06`, `e2c22be`, `a9d97e1`: WIP.
  - `66ab214`: chiusura.
- Diff: 370 righe.
- Deviazione: non c'è un commit `test:` rosso separato. Ogni criterio però ha una riga rossa provata con una mutazione del codice di produzione (vedi sotto).

## File
- `evals/cases/approvals.json`: casi approval-013..015.
- `evals/cases/memory.json`: casi memory-009..012.
- `tests/Ryzhuk.Assistant.Tests/Evals/EvalTestDomains.cs`:
  - Approvazioni, su un orologio manuale: nuovi passi `wait`, `decide:n:ms`, `forge:ms`; nuovi campi `expectDecideToken`, `expectDecisions`, `expectQuick`, `expectStreaks`. I valori sono letti dal vero `DecisionFatigueService` e dal ledger.
  - Memoria: il seme accetta `uses` e `usedDaysAgo`; nuovi controlli `blockBefore`, `blockAll`, `blockItems`.
- `tests/Ryzhuk.Assistant.Tests/Evals/EvalDomainTests.NewDomains.cs`: `Approval_domain_decision_timing_and_fatigue` e `Memory_domain_usage_boost_and_discovery`, con casi buoni e aspettative sbagliate.
- Prodotto:
  - `Core/Registries/ToolCallPreviewStore.cs` riceve `TimeProvider`, e `Add` restituisce `(Id, ExpiresAt)`.
  - `Api/Endpoints/ToolCallsEndpoints.cs` mostra quella `ExpiresAt` invece di «ora reale + 10 minuti».
  - Test `RegistryIntegrationTests.Tool_preview_expires_at_follows_injected_clock`: approve dopo 10 minuti e 1 secondo dà 404, dopo 9 minuti passa.

## Righe rosse (mutazione del codice di produzione, poi ripristino)
| Fix | Caso | Rosso |
|---|---|---|
| FEATS2 lettura del secondo token | approval-015 | lettura dell'ultimo `decide_ms=`: "expectQuick: expected 2 got 3" |
| FEATS2 soglia di 3 s | approval-014 | soglia portata a 6 s: "expectQuick: expected 5 got 6" |
| FEATM3B spinta | memory-009 | spinta azzerata: ordine del blocco invertito |
| FEATM3B tetto | memory-010 | tetto tolto da `Boost()`: ordine del blocco invertito |
| FEATM3C scoperta solo per ricordi mai usati | memory-011, memory-012 | filtro `NeverUsed` tolto: "prompt block holds '…archivio'", "expected 4 got 6" |
| ExpiresAt dell'anteprima | test della route | prima del codice: "Expected 2031-03-04T05:16:07, Actual 2026-11-28T02:28:16" |

## Non coperti
- FEATO3 (carta drift): nessun caso. Servirebbe un dominio nuovo con `SpanStore` seminato su 14 giorni, circa 100 righe. È già coperto da `DriftSentinelTests`.
- APPROVECLAIM1, STAB8, STAB11, STAB9: non sono su `task/BATCH1128B` né su main, quindi nessun caso. Vanno aggiunti dopo l'integrazione.

## Eval, gate, revisione
- Implementatore: build PASS 0 avvisi; `Eval|ToolCall` Passed 534, Failed 0; `EVAL PASS 153/153 k=3`, stampato da `scripts/eval.ps1 -NoBuild`.
- Coordinatore: fast Passed 11222, Failed 0; PREPR OK (DIFF 370/400). Gate completo non eseguito.
- Revisore-sicurezza: APPROVE senza rilievi, Head 66ab214. Il revisore conferma:
  - le aspettative sono lette dal codice di produzione, non ricalcolate;
  - i passi accettano solo nomi noti con numeri limitati;
  - `Consume` resta rimozione e poi controllo stretto, quindi una voce scaduta o sconosciuta dà 404.

## Nota di integrazione (per il coordinatore)
`task/STAB11` cambia anche `ToolCallPreviewStore`, con `TimeProvider? time = null` e `Add` che restituisce una stringa. Unite così, le due versioni non compilano. Il revisore propone di:
- tenere `Add` di EVALS1128, che restituisce `(Id, ExpiresAt)` e chiude anche il seguito di sola visualizzazione di STAB11;
- tenere eventualmente il default `= null` di STAB11;
- aggiornare `ToolCallPreviewStoreClockTests` di STAB11 perché usi `.Id`.

## Errori
- ERRORE: i casi 009-012 erano scritti supponendo che a parità di punteggio l'ordine fosse stabile e che il campo `reason` non contasse -> prima di fissare un'aspettativa verificare l'ordinamento e il testo che entra nell'embedding (corretto dopo due rossi).
- ERRORE: `TryGetInt32` lancia un'eccezione su una stringa -> controllare `ValueKind` prima.
- Perché non nel bot: nessuno script nuovo.

## Copia lineare su BATCH1128C (task/EVALS1128B, 2026-11-28)
- Questa copia applica gli stessi commit sopra `origin/task/BATCH1128C` (7c492fc), che contiene già STAB8, STAB9, STAB11 e APPROVECLAIM1.
- Conflitto su `ToolCallPreviewStore` (commit 77b5df1), risolto così:
  - resta il costruttore `TimeProvider? time = null` di STAB11;
  - resta `Add` di EVALS1128, che restituisce `(Id, ExpiresAt)`;
  - un solo orologio `_time` serve sia `Add` sia `Consume`;
  - `ToolCallPreviewStoreClockTests` di STAB11 ora usa `.Id`.
- Casi nuovi approval-016/017 per la scadenza sull'orologio iniettato (STAB3/STAB11) e per il controllo di scadenza al claim (APPROVECLAIM1). Su una voce da 60 s:
  - approvata dopo 59 s: Approved, 1 esecuzione;
  - approvata dopo 61 s: Expired, 0 esecuzioni, la voce resta pending.
- Prova del rosso: con i controlli di scadenza rimessi sull'ora reale, l'eval stampa "FAILED approval-016 (0/3): expected 'Expired' got 'Approved'". Il codice è stato poi ripristinato.
- Senza caso:
  - STAB8: la scadenza in `ExecutionService` è già coperta da `ExecutionServiceClockTests`, e un caso eval richiederebbe un dominio dell'esecutore.
  - STAB9: la finestra del riepilogo settimanale non ha un dominio eval.
  - FEATO3: vedi sopra.
- Gate:
  - build PASS, 0 avvisi;
  - Eval|ToolCall|Approval: 953 passati, 0 falliti;
  - EVAL PASS 155/155 k=3;
  - fast: 11238 passati, 1 fallito. L'unico rosso è `RepositoryRoadmap_ParsesWithoutWarnings` ("truncated: phases[13].tasks"): viene dalle righe della roadmap aggiunte sulla base in 7c492fc, e questo ramo non tocca `docs/ROADMAP.json`.
- Revisione mirata: APPROVE senza rilievi, Head c03625f.
