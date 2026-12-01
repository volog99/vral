# FEATS4 — «Perché?» per le risposte in chat

Ora ogni risposta della chat porta con sé un codice del turno (`turn_id`).
Con quel codice il titolare può chiedere «Perché?» e vedere quali ricordi sono stati usati (solo codice e area), quale modello ha risposto e perché è stato scelto.
Non viene mai salvato né mostrato il testo dei messaggi, delle risposte o dei ricordi: solo codici ed etichette fisse.
La revisione di sicurezza ha trovato un difetto (un client poteva far collidere due turni), che è stato corretto e riverificato: APPROVE.
Il pulsante «Perché?» nel pannello non c'è ancora: questa task prepara il servizio.

## Spec breve (approvata dal coordinatore, DEC-050)
- Id del turno = trace id dello span `chat_turn`, una trace radice per turno; `ChatReply.turn_id` lo restituisce (null a tracing spento).
- Fetta A: lo span registra solo `ryzhuk.memory_ids` (≤ 20 id validati, altrimenti `redacted`), `ryzhuk.memory_count`, `gen_ai.request.model`, `ryzhuk.route_reason` (solo etichette di `RouteReasons.All`, insieme chiuso dei router).
- Fetta B: `GET /v1/assistant/explain/chat_turn/{turnId}`: stessa forma JSON; passi `memory:<id>` con area chiusa, `model:<id>` con motivo; riassunto italiano deterministico; stesso 404 per id sconosciuto, malformato o non `chat_turn`; auth del titolare come le altre; `ledger_verified=false` (fonte: traccia locale).
- Fuori ambito: pannello, decisioni DT del titolare.

## Evidenze
- Commit: 491dfcb riuso · 50e1ff4 test (rosso) + 54e045e fetta A (350 righe) · 372af7b test (rosso) + 6c2e496 fetta B (355 righe) · ba77ea0 test deterministico · aeb44fc correzioni revisione · 99673db lezioni.
- Rosso prima: A "turn_id missing from the reply while tracing is on", "Expected: redacted, Actual: null"; B "Assert.NotNull() Failure: Value is null", "Expected: NotFound Actual: BadRequest"; fix "Assert.NotEqual() Failure: Strings are equal ... 0af76519…".
- Gate completo su aeb44fc (+ solo doc): BUILD PASS 0 errori 0 warning; test Passed 13541, Failed 1, Skipped 122. L'unico fallimento è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`docs/ROADMAP.json`, file non toccato da questo ramo: preesistente sulla base).
- Revisione: revisore-sicurezza CHANGES (1 media: span radice agganciato al `traceparent` del chiamante → turn_id collidenti; 1 bassa: id ricordi di prompt non inviati) → corretto in aeb44fc → APPROVE, Head aeb44fc.

## Aperto
- Bassa, non bloccante: nessun test sul ramo esecutore (`ChatService.cs:419-422`: id ricordi registrati solo se la corsa non è Refused/ApprovalRequired).
- `RepositoryRoadmap_ParsesWithoutWarnings` rosso sulla base (`phases[13].tasks[*].issues[0]`): da sistemare in integrazione.
- Non verificato su Windows; il criterio auth della fetta B era già verde sugli stub (guardia di regressione, non rosso-prima).
- Nuovo finding ricorrente «Ambient-parent root span» e 2 lezioni aggiunte.

## Riallineamento sul lotto spostato (task/FEATS4B)
- Copia lineare su `task/FEATS4B` da `origin/task/BATCH1127B`; conflitto in `Memory/MemoryService.cs` con FEATM3A risolto tenendo la tupla (Block, UsedIds) di FEATM3A e restituendo `MemoryPromptBlock` con id senza duplicati; conflitti di sola aggiunta in LEZIONI e RECURRING-FINDINGS: tenuti entrambi.
- Nuova riga `GET /explain/{kind}/{id}` in `MemoryRead` di `Api/Trust/TrustRouteTable.cs` (la route EXPLAIN1 non aveva riga).
- Verdict: APPROVE (revisore-sicurezza, nuova revisione mirata), Head 63ec02e.
- Gate: BUILD PASS 0 errori 0 warning; `-Stage fast -NoRestore` Passed 10677, Failed 0; filtro Explain|Chat|Memory|TrustRouteMap|Tracing Passed 1203, Failed 1: `TrustRouteMapTests.EveryRoute_IsMapped` per 4 route di altre task senza riga anche sulla base (`GET /memory/hygiene`, `GET /policies/simulate`, `GET /summary/week`, `GET /working-memory/usage`); la route explain non è più nell'elenco.

## Secondo riallineamento (task/FEATS4C)
- Copia lineare su `task/FEATS4C` da `origin/task/BATCH1127C` (FEATM4B, GATESTALE1B, PROC1127B2, righe di rotta del coordinatore). Codice applicato senza conflitti; conflitti di sola aggiunta in LEZIONI e RECURRING-FINDINGS tenuti entrambi. Tolta la mia riga `MemoryRead`: la route explain resta solo in `JobsRead` della base.
- Verdict: APPROVE (revisore-sicurezza, revisione mirata: storia di FEATM4B e id d'uso di FEATM3A intatti, uso registrato una volta), Head 2b298b8.
- Gate: BUILD PASS 0 errori 0 warning; filtro Explain|Chat|Memory|TrustRouteMap Passed 1210, Failed 0.
