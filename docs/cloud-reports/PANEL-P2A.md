# PANEL-P2A — il Filo al centro del pannello

La chat ora occupa il centro del pannello: i messaggi usano tutta l'altezza e il campo per scrivere resta sempre in basso.
Sotto il campo si legge quale modello risponde («Modello: … · contesto: tutto»).
L'interruttore del microfono e il Profilo sono passati nella lente Sistema; il pulsante per parlare resta vicino al campo.
Una revisione indipendente di sicurezza ha approvato; tutti i test passano.
Da provare a mano su Windows: i passi sono qui sotto, in «Prova manuale».

## Spec della fetta
- **Cosa:** la chat diventa il centro del pannello. La lista dei messaggi occupa tutta l'altezza libera del Filo; il composer (campo, Invia, Nuova conversazione, pulsante «Tieni premuto per parlare» con lo stato della voce) resta fisso in basso, con una riga mono «Modello: <nome> · contesto: tutto». Il riquadro Voce (interruttore del microfono, messaggi) e il riquadro Profilo escono dalla sezione chat e diventano sezioni della lente Sistema (`#voce`, `#profilo`). Stile con i token §7.1 (nessuna ombra, sfocatura o bagliore).
- **Rotte e tipi:** nessuna rotta nuova, nessun tipo nuovo. Usa `POST /chat`, `GET /chat/{id}`, `POST /chat/proposals/{id}/confirm`, `/voice/*`, `/capabilities/voice-microphone`, `/profile` come oggi; il nome del modello arriva da `GET /status` già letto da `refreshStatus`.
- **Casi limite:** modello vuoto o assente → «Modello: non rilevato» (mai vuoto); nome del modello ostile → solo testo; prima del collegamento la riga dice «Modello: non rilevato»; microfono spento → «parla» disabilitato con aiuto «Accendi il microfono in Sistema · Voce»; telefono (390×844) → composer visibile sopra la barra delle lenti, nessuno scorrimento della pagina intera.
- **Fail-closed:** nessun cambiamento ai permessi; gli id esistenti restano, così ogni ascoltatore resta collegato; testo solo con `textContent`.
- **Testo visibile (italiano semplice, COM9):** «Modello: …», «contesto: tutto», «Accendi il microfono in Sistema · Voce», «Nessun messaggio. Scrivi qui sotto: una domanda, un ordine o un obiettivo.»
- **Percorsi e consumatori (PROC1127E):** `ChatPanel.Css/SectionHtml` → `DashboardEndpoints` (segnaposto `<!--CHAT_SECTION-->` nel Filo); nuove costanti `ChatPanel.VoiceHtml`, `ChatPanel.ProfileHtml` → nuovi segnaposto `<!--VOICE_SECTION-->`, `<!--PROFILE_SECTION-->` nella lente Sistema; `#chModel` ← `refreshStatus`. Deep link `#voce`, `#profilo` → `route()` → lente Sistema; `#chat` → Filo.
- **Fette seguenti:** P2b riepilogo del mattino come primo messaggio («Mentre dormivi», schede azione come chip); P2c proposte come schede con passi e «Conferma».

## File
- `src/Ryzhuk.Assistant.Api/Panels/ChatPanel.cs` (Css, SectionHtml, nuove VoiceHtml e ProfileHtml), `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` (segnaposto in Sistema, `chModel` in `refreshStatus`), `src/Ryzhuk.Assistant.Api/Panels/ShellPanel.cs` (`.filo` colonna flex)
- `tests/Ryzhuk.Assistant.Tests/Panel/FiloPanelBrowserTests.cs` (nuovo, Slow), `PanelShellBrowserTests.cs` (deep link `#voce`, `#profilo`)
- Diff: `PREPR OK`, DIFF 292/400. Commit: 845cc7d6 (test rossi), 4faf8abc (codice).

## Gate
- `BUILD PASS (2.6s): 0 errors, 0 warnings`
- `TEST PASS (3462.3s)` — `Passed!  - Failed: 0, Passed: 14513, Skipped: 122, Total: 14635` (gate completo, percorso sensibile toccato)
- smoke-panel.ps1: NON eseguibile su Linux (`-WindowStyle` non supportato da Start-Process): da eseguire su Windows.

## Revisione
Revisore: revisore-sicurezza (scripts/pick-reviewer.ps1 -FromGit -Base task/BATCH1128B). File: `docs/cloud-reports/PANEL-P2A-review.md`.
Verdict: APPROVE (Head 4faf8abc)

## Rilievi aperti (bassi, non bloccanti; da chiudere in P2b)
1. Con arresto di emergenza e microfono acceso il composer dice «Accendi il microfono in Sistema · Voce»: motivo sbagliato (ChatPanel.cs `vcSync`). Il server blocca comunque.
2. Nessun test committato per: microfono acceso in Sistema, poi «parla» nel Filo (verificato dal revisore con un test temporaneo).
3. Il test del telefono non controlla che la pagina intera non scorra.

## Prova manuale (Windows)
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → PASS.
2. Apri il pannello, collega con il token: la chat riempie il centro, il campo resta in basso anche con molti messaggi; sotto c'è «Modello: <nome> · contesto: tutto».
3. Restringi la finestra a telefono (≤ 820 px): il campo resta sopra la barra delle lenti, la pagina non scorre.
4. «Parla» è spento e dice «Accendi il microfono in Sistema · Voce»; apri Sistema → Voce, accendi il microfono, chiudi con Esc: «Tieni premuto per parlare» ora funziona.
5. Apri `#profilo` e `#voce` dall'indirizzo: si apre la lente Sistema sulla sezione giusta; `#chat` torna al Filo.

ERRORE: nessuno
