# PANEL-P2C — i piani da confermare diventano schede

Quando l'assistente propone un piano, nella chat compare una scheda «Piano da confermare» con i passi e lo stato.
Il pulsante «Conferma» c'è solo se il piano aspetta te; dopo la conferma la scheda dice «confermato» con il numero della missione.
Se la conferma non riesce, compare il motivo e la scheda si aggiorna con lo stato vero.
Nella scheda «Mentre dormivi», un «Aggiorna» fallito non cancella più l'ultima scheda buona.
Revisione indipendente approvata; i test passano. Da provare a mano su Windows: passi in «Prova manuale».

## Spec della fetta
- **Cosa:** dentro la bolla dell'assistente, scheda `.ch-prop` «Piano da confermare» con etichetta mono dello stato (awaiting_owner_confirmation o stato assente nella risposta di POST /chat → «aspetta te»; confirming → «in conferma»; confirmed o mission_id → «confermato»; altro → «stato sconosciuto»), passi numerati (al massimo 12, poi «e altri N passi»), «Repository: …», aiuto «Conferma crea una missione con questi passi. Nulla parte prima.».
- **Rotte e tipi:** nessuna rotta nuova; `POST /chat`, `GET /chat/{id}`, `POST /chat/proposals/{id}/confirm` come oggi.
- **Fail-closed:** «Conferma» solo in attesa e senza missione; stato sconosciuto o proposta assente da `proposals[]` dopo un ricaricamento → nessun bottone; una sola POST per clic (bottone disabilitato, guardia `busy`); errore → ricaricamento dello stato vero, poi messaggio di sistema; solo `textContent`.
- **Rilievi di P2B chiusi:** B1 test di clic per ogni chip e «Tutte le schede»; B2 `generated_at` non valido → «—»; B3 un «Aggiorna» fallito tiene l'ultima scheda buona con la riga d'errore.
- **Percorsi e consumatori (PROC1127E):** `ChatPanel.Script` (`chPush`, `chRender`, `chConfirm`) → Filo; stato da `GET /chat/{id}` `proposals[].status` (`ProposalStatus` in Core/Chat/ChatModels.cs).

## File
- `src/Ryzhuk.Assistant.Api/Panels/ChatPanel.cs`, `tests/Ryzhuk.Assistant.Tests/Panel/FiloPanelBrowserTests.cs`, `docs/process/riuso/PANEL-P2C.md`
- Commit: 042e9295 (test rossi), c0a82584 (codice). `PREPR OK`, DIFF 237/400 (base task/PANEL-P2B).
- Prova delle mutazioni per i test già verdi sul codice vecchio (rapporto dell'implementatore): B1 hash del chip budget cambiato → caso `#budget` rosso; B2 tolto il controllo NaN → «Invalid Date»; B3 tolto il flag della scheda buona → rossi; tolta la guardia `busy` → rosso.

## Gate
- `BUILD PASS (139.2s): 0 errors, 0 warnings`
- `TEST PASS fast (156.4s)` — `Passed!  - Failed: 0, Passed: 11220, Skipped: 34, Total: 11254`
- Classi Slow del pannello (Filo, PanelShell, ShellPage, ChatEndpoints, MattinoPanel, ReadOnlyPanels, chromium reale): Passed 131, Failed 0 (implementatore); FiloPanelBrowserTests 31/31 rieseguiti dal revisore.
- Gate completo non rieseguito: nessun percorso di sicurezza toccato (ChatPanel.cs soltanto). smoke-panel.ps1: non eseguibile su Linux, da fare su Windows.

## Revisione
Revisore: revisore-codice (scripts/pick-reviewer.ps1 -FromGit -Base task/PANEL-P2B). File: `docs/cloud-reports/PANEL-P2C-review.md`.
Verdict: APPROVE (Head c0a82584)

## Rilievi aperti (minori)
1. Dopo una conferma il turno «Missione creata» porta sia proposal_id sia mission_id (ChatService.cs:299): al ricaricamento compare una seconda scheda «confermato» con gli stessi passi, senza bottone. Solo estetico; da decidere se nascondere la scheda sui turni con missione.
2. Nessun test della scheda su un telefono (390 px).

## Prova manuale (Windows)
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → PASS.
2. Scrivi un obiettivo in chat: compare «Piano da confermare · aspetta te» con i passi e «Conferma».
3. Premi «Conferma» (anche due volte): una sola missione; la scheda dice «confermato» e «Missione …».
4. Ricarica la pagina e riapri la conversazione: nessun bottone «Conferma» sui piani già confermati.

ERRORE: l'implementatore ha scritto un `Assert.Empty` su una lista filtrata (analizzatore xUnit2029) → usare `Assert.DoesNotContain`.
