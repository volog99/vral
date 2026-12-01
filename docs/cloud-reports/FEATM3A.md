FEATM3A — l'assistente ora tiene il conto di quali ricordi usa davvero nelle risposte.
Ogni volta che prepara il blocco "Memoria" per la chat, segna in una tabella a parte quali ricordi ci sono finiti: quando e quante volte.
Salva solo l'identificativo, la data e il conteggio, mai il testo del ricordo. Se il salvataggio fallisce la chat risponde lo stesso.
Una nuova lettura, solo per il titolare, mostra l'elenco e quanti ricordi non sono stati usati negli ultimi 90 giorni.
Non cambia ancora l'ordine dei ricordi e non propone di mettere a riposo quelli dormienti: sono la fetta b (M3b).

## Spec (fetta a di M3, approvata dal coordinatore secondo DEC-050)
- Tabella `memory_usage(item_id TEXT PRIMARY KEY, last_used_at TEXT NOT NULL, uses INTEGER NOT NULL)` nel database di `MemoryStore`, aggiunta dalla migrazione versionata v3 → v4 (stessa transazione IMMEDIATE) con il trigger no-delete D6.
- `MemoryService.BuildPromptBlockAsync`, compreso il ramo di ripiego: un solo upsert in blocco per costruzione, in una transazione. Registra solo gli item la cui riga resta nel blocco dopo il taglio a PromptMaxChars. Best effort: un errore incrementa `UsageWriteFailures` e la chat non si ferma. Il `BuildPromptBlock()` sincrono non registra.
- Route `GET /v1/assistant/working-memory/usage?limit=` (1..200, predefinito 50), solo titolare (`Deny` auditato), risposta `{ items: [{item_id,last_used_at,uses}], never_used_90d }`.
- **Scostamento motivato:** il prefisso è `/working-memory` e non `/memory`, perché `/memory` è il namespace della memoria condivisa di Ryzhuk OS (commento di `WorkingMemoryEndpoints`). Tutte le altre route della memoria di lavoro usano `/working-memory`.

## Evidenza
- Riuso: `docs/process/riuso/FEATM3A.md` (commit 6165002). Pattern interni riusati: `Migrate`, l'upsert di `SaveEmbedding`, le route GET di snapshots e search. Nessuna dipendenza nuova.
- Test rossi: 80aed2d `test: FEATM3A red tests`, con `Failed: 17, Passed: 63`. Un test è fallito alla creazione del trigger di test (tabella assente), quindi con un errore e non su un'asserzione: è un'eccezione alla regola "rosso per asserzione".
- Codice: cb24a77. Fix di copertura: f9aa2ba (solo test, ciascuno rosso per mutazione del codice, poi ripristinato).
- Criteri → test: (1) `BuildPromptBlockAsync_RecordsEachIncludedItemOncePerBuild`, `_ItemCutByBudget_IsNotRecorded`, `_CandidateNotInBlock_IsNotRecorded`; (2) `_TwoConcurrentBuilds_CountBoth`; (3) `_UsageWriteFails_BlockStillReturnedAndFailureCounted`, `_RankerThrows_FallbackRecordsOnce`; (4) `MigrationV4_FromV3Database_AddsUsageTableIdempotently`; (5) `RecordUsage_StoresIdsAndTimesOnly`; (6) `Usage_CountsNeverUsedIn90Days`; (7) `WorkingMemoryEndpointsTests.Usage_Route_OwnerOnlyAndValidatesLimit`.
- Test esistenti adattati alla versione 4 dello schema (cambiano le asserzioni, nessun test rimosso): `MemorySchemaV2Tests`, `MemoryDeleteTriggerTests` (5 trigger), `MemoryTemporalTests`.
- Gate: `-Stage build`: BUILD PASS, 0 errori e 0 warning. `-Stage test -Filter MemoryUsageTests`: Passed 18, Failed 0. `-Stage fast -NoRestore`: Passed 10467, Failed 1.
- L'unico test rosso è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings`, che c'era già prima: fallisce anche sull'albero pulito e questo diff non tocca `docs/ROADMAP.json`. Va sistemato dal coordinatore.
- Revisione: `revisore-sicurezza` (scelto da `pick-reviewer -FromGit`) ha dato APPROVE su cb24a77 con 2 rilievi bassi, entrambi test mancanti, chiusi da f9aa2ba. La revisione mirata conferma APPROVE con Head f9aa2ba.
- Diff: codice di produzione +193 / −21. Con i test sono circa 650 righe, oltre il tetto di 400. Lo sforamento viene quasi tutto dai test (+374 in `MemoryUsageTests`): lo segnalo invece di tagliare copertura.
- Lezioni: ordinare entrambi i lati quando si confrontano insiemi; prima di alzare la versione dello schema, cercare con grep `MAX(version)` e il numero di trigger nei test; `verify.ps1` va rediretto su file, mai in pipe.
