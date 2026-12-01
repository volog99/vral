# PANEL-P2B — «Mentre dormivi» in cima alla chat

Quando colleghi il pannello, in cima alla chat compare la scheda «Mentre dormivi» con il riepilogo del mattino.
Le cose da guardare diventano pulsanti che aprono la parte giusta del pannello (approvazioni, spesa, obiettivi…).
La scheda legge soltanto: non invia nulla e non cambia nulla; «Aggiorna» la ricarica, «Nascondi» la chiude.
Ora il pulsante «parla» spiega il motivo vero quando è spento (microfono spento oppure arresto di emergenza).
Revisione indipendente approvata; i test passano. Da provare a mano su Windows: passi in «Prova manuale».

## Spec della fetta
- **Cosa:** contenitore `#chMorning` tra il titolo della chat e `#chList` (fuori dalla lista, che `chRender` svuota). Una sola `GET /v1/assistant/summary/morning` per caricamento pagina, al primo `panel:connected`; «Aggiorna» ricarica; mai la POST (scrive il registro).
- **Rotte e tipi:** nessuna rotta nuova; contratto esistente `text`, `generated_at`, `cards[]{id,type,priority,text,goal_title,action{method,path}}`, `altre`.
- **Mappa fissa (solo GET):** `/v1/assistant/approvals`→`#permessi`, `/v1/assistant/missions`→`#orchestrator`, `/v1/assistant/budget`→`#budget`, `/v1/assistant/traces`→`#traces`, prefisso `/v1/assistant/goals/`→`#goals`; altro percorso o metodo → testo semplice. Al massimo 3 chip; «Tutte le schede» → `#mattino` se ce ne sono di più o `altre`>0.
- **Casi limite:** vuoto → «Niente da segnalare da ieri sera.»; `generated_at` non valido → «—»; testo tagliato a 600 caratteri, caratteri di controllo sostituiti.
- **Fail-closed:** 401 → «Accesso scaduto: inserisci di nuovo il token del proprietario.» e nessuna ricarica automatica; altri errori → «Riepilogo del mattino non disponibile ora.»; mai il testo grezzo della risposta; solo `textContent`, nessun href dal server.
- **Rilievi di P2A chiusi:** R1 il suggerimento di «parla» dipende dal motivo (`vcSync`); R2 test microfono acceso in Sistema → «parla» nel Filo invia una press e una release; R3 il test del telefono controlla che la pagina non scorra.
- **Percorsi e consumatori (PROC1127E):** `ChatPanel.SectionHtml` (`#chMorning`) → `DashboardEndpoints` (Filo); script `chMo*` ← `panel:connected` (da `refreshStatus`); chip → `location.hash` → `route()` del guscio → lente della sezione.

## File
- `src/Ryzhuk.Assistant.Api/Panels/ChatPanel.cs`, `tests/Ryzhuk.Assistant.Tests/Panel/FiloPanelBrowserTests.cs`, `docs/process/riuso/PANEL-P2B.md`
- Commit: 460d795d (test rossi), 6a96c595 (codice), 13f17240 (pulizia). `PREPR OK`, DIFF 286/400 (base task/PANEL-P2A).

## Gate
- `BUILD PASS (2.5s): 0 errors, 0 warnings`
- `TEST PASS fast (196.1s)` — `Passed!  - Failed: 0, Passed: 11220, Skipped: 34, Total: 11254`
- Classi Slow del pannello (Filo, PanelShell, ShellPage, ChatEndpoints, MattinoPanel, ReadOnlyPanels, chromium reale): Passed 118, Failed 0 (implementatore); FiloPanelBrowserTests 18/18 rieseguiti dal revisore.
- Gate completo non rieseguito: nessun percorso di sicurezza toccato (ChatPanel.cs soltanto). smoke-panel.ps1: non eseguibile su Linux, da fare su Windows.

## Revisione
Revisore: revisore-codice (scripts/pick-reviewer.ps1 -FromGit -Base task/PANEL-P2A). File: `docs/cloud-reports/PANEL-P2B-review.md`.
Verdict: APPROVE (Head 13f17240)

## Rilievi aperti (minori, facoltativi; da valutare in P2C)
1. Solo il chip `#permessi` ha un test di clic; mancano gli altri chip, «Tutte le schede» e `generated_at` non valido → «—».
2. Il controllo «nessuna seconda richiesta dopo 401» dipende da un giro di fetch in più (diventa comunque rosso senza `moStarted`).
3. Un «Aggiorna» fallito sostituisce l'ultima scheda buona con il messaggio d'errore.

## Prova manuale (Windows)
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → PASS.
2. Collega il pannello: in cima alla chat compare «Mentre dormivi» con l'ora; i pulsanti aprono la sezione giusta (es. approvazioni → lente Sicurezza).
3. «Nuova conversazione» e un messaggio non tolgono la scheda; «Nascondi» la chiude, «Aggiorna» la ricarica.
4. Con l'arresto di emergenza attivo e il microfono acceso, accanto a «parla» si legge «Arresto di emergenza attivo.».

ERRORE: l'implementatore ha riusato la classe `ch-hint` per un elemento nuovo (il test ha letto il nodo sbagliato) → una classe propria per ogni elemento nuovo.
