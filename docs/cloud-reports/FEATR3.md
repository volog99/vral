FEATR3: Carlo ora conta, ogni settimana, quante risposte instradate dal router hai dovuto correggere o far rifare al modello forte.
Una risposta conta come «rifatta» se entro 2 minuti scrivi nella stessa chat un messaggio che inizia con «no», «sbagliato», «non è così» o «riprova», oppure se approvi la salita al modello forte.
Si salvano solo l'id del turno, il motivo del router e un sì/no: mai il testo dei messaggi e mai l'id della conversazione.
Il riepilogo settimanale mostra il blocco `routing` per motivo e una frase in italiano, da leggere solo come tendenza.
Verdict: APPROVE (revisore-sicurezza, 2 giri; Head 2e05bfc)

## Spec (breve)
- Nuovo `RoutingRegretStore` (tabella `chat_route_regret`: turn_id, reason chiuso, redone, answered_at, approval_id; id conversazione solo in memoria) e `CorrectionMarkers` (lista chiusa, maiuscole e accenti ignorati, solo inizio del messaggio, parola intera).
- `ChatService`: osserva il messaggio successivo del titolare prima di gestirlo; registra il turno instradato (con turn id di FEATS4); la risposta forte approvata segna rifatto via approval id. Un errore del registro non rompe mai la chat.
- `WeeklySummaryService` / `GET /v1/assistant/summary/week`: blocco `routing` `{reasons:[{reason,answers,redone,rate}],answers,redone,rate}` + una frase in `text_it`; un errore del registro toglie solo il blocco. Nessuna rotta nuova (nessuna riga TrustRouteTable).

## Evidenza
- Base task/BATCH1128A 470aea5; commit 0cdfc30 (riuso), 5cf9d4a (test rossi), cb79bfa (codice), 57efcf9 (test guardia), 2e05bfc (fix review).
- Righe rosse prima del codice: `RoutingRegretStoreTests.Correction_WindowBoundary(seconds: 120)`, `Aggregate_PerReason`, `ChatModelRoutingTests.RoutingRegret_CorrectionCounted`, `WeeklySummaryEndpointsTests.Routing_Block`, `CorrectionMarkersTests.Marker_Counts`; giro 2: `Routing_StoreFailure_SummaryStillServed` Expected OK / Actual InternalServerError.
- Gate: `verify.ps1 -Stage build` BUILD PASS 0 errori 0 warning; filtro (CorrectionMarkers, RoutingRegretStore, ChatModelRouting, WeeklySummaryEndpoints) TEST PASS 94/0; `-Stage fast -NoRestore` TEST PASS 11017/0 (skipped 34) su cb79bfa; dopo il fix filtro TEST PASS 48/0 e `-Stage fast -NoRestore` TEST PASS 11017/0 su 2e05bfc (WeeklySummaryEndpointsTests è Slow, eseguita col filtro).
- prepr: `DIFF 771/400`, `DIFF DEROGA` (riga nel brief: fetta unica store+lettore; test oltre il minimo per concorrenza, input anomali, riapertura), PREPR OK; deroga accettata dal revisore.
- Review: revisore-sicurezza giro 1 APPROVE con 2 low (blocco settimanale non protetto → 500; frase vuota falsa con tracing spento), entrambi corretti, giro 2 APPROVE.
- Rischio osservato: una sola esecuzione intermedia di `WeeklySummary_Endpoint_CountsAndBudget` (Expected 8 / Actual 7) prima del fix del test; verde in tutte le esecuzioni successive, possibile flake da osservare.
- Nuovo finding ricorrente in `docs/process/RECURRING-FINDINGS.md` (blocco opzionale su endpoint di lettura senza guardia propria).
