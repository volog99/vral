# PANEL-P4A — palette dei comandi (Ctrl K): apri e chiedi

Premi Ctrl K (o scrivi «/» nel campo vuoto della chat) e si apre una finestra di ricerca.
Scrivi qualche lettera, anche senza accenti: trovi tutte le lenti e le sezioni del pannello e le apri con Invio.
«Chiedi all'assistente: …» scrive la domanda nella chat ma non la invia: decidi tu quando premere Invia.
La palette non fa nessuna azione che cambia qualcosa; Esc la chiude e ti riporta dov'eri.
Revisione di sicurezza approvata dopo due correzioni; i test passano. Da provare a mano su Windows: passi in «Prova manuale».

## Spec della fetta
- **Cosa:** nuovo `PalettePanel.cs` (`Css`, `Html`, `Script`): finestra modale `role="dialog"` con campo `combobox` e elenco `listbox` (`aria-activedescendant`), strato di `Layers` (resto della pagina `inert`, Esc chiude solo lo strato in cima, il focus torna a chi l'ha aperta). Apertura: Ctrl K / Cmd K; `/` nel composer vuoto. Chiusura: Esc, Ctrl K, clic sullo sfondo (evento `click` sullo sfondo stesso), esecuzione di una voce.
- **Voci:** «Apri» costruite dal DOM all'apertura (ogni lente `.sheet[data-lens]`, ogni `section.card[id]` con `h2`, più «Filo (chat)»); «Chiedi all'assistente: «…»» se la query non è vuota → scrive nel composer, focus, nessun invio. Filtro per parole, senza maiuscole né accenti; al massimo 60 voci; «Nessun risultato.».
- **Rotte e tipi:** nessuna rotta nuova, nessuna chiamata di rete dalla palette.
- **Fail-closed:** nessuna azione che modifica; titoli solo con `textContent`; un tocco sullo sfondo non arriva al bottone sotto (F1); Invio tenuto premuto non invia (F2, `e.repeat` ignorato nel composer).
- **Rilievi di P2C chiusi:** C1 la scheda del piano si disegna solo sul primo turno con quella proposta; C2 test a 390 px e regola CSS che lascia spazio alla lista sotto la scheda del mattino.
- **Percorsi e consumatori (PROC1127E):** `PalettePanel.Css/Html/Script` → `DashboardEndpoints` (segnaposto `/*PALETTE_CSS*/`, `<!--PALETTE-->` prima dello `<script>`, `/*PALETTE_SCRIPT*/` dopo `/*SHELL_SCRIPT*/`); voce scelta → `location.hash` → `route()` del guscio.
- **Base:** ribasata su `task/BATCH1128E` (contiene già P2 e il kit a 9 stati; la palette non fa fetch, quindi `pkSet/pkFetch` serviranno da P4B).

## File
- `src/Ryzhuk.Assistant.Api/Panels/PalettePanel.cs` (nuovo), `src/Ryzhuk.Assistant.Api/Panels/ChatPanel.cs`, `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs`
- `tests/Ryzhuk.Assistant.Tests/Panel/PaletteBrowserTests.cs` (nuovo, Slow), `FiloPanelBrowserTests.cs`
- Diff: `DIFF DEROGA` / `PREPR OK` (493 con la revisione; 435 codice e test; 393 senza i 2 test chiesti dalla revisione). Motivo della deroga nel commit 3e185d03, accettato dal revisore.

## Gate
- Dopo la ribasatura su task/BATCH1128E: `BUILD PASS (140.1s): 0 errors, 0 warnings`
- Classi del pannello (Palette, Filo, PanelShell, ShellPage, ChatEndpoints, chromium reale): `TEST PASS (243.6s)` — `Passed! - Failed: 0, Passed: 137`
- `TEST PASS fast (155.5s)` — `Passed!  - Failed: 0, Passed: 11336, Skipped: 34, Total: 11370`
- Gate completo (percorso sensibile) sulla testa prima delle correzioni F1/F2 e della ribasatura: `TEST PASS (2900.2s)` — `Passed: 14546, Failed: 0`. Le correzioni toccano solo PalettePanel.cs e ChatPanel.cs (non sensibili), rieseguite sopra.
- smoke-panel.ps1: non eseguibile su Linux, da fare su Windows.

## Revisione
Revisore: revisore-sicurezza (DashboardEndpoints è un percorso sensibile). File: `docs/cloud-reports/PANEL-P4A-review.md`.
Giro 1: REQUEST_CHANGES — F1 (medio) tocco sullo sfondo premeva il bottone sotto, es. «Conferma»; F2 (basso) Invio tenuto premuto dopo «Chiedi» inviava.
Giro 2: Verdict: APPROVE (Head 3e185d03).

## Rilievi aperti
nessuno.

## Prova manuale (Windows)
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → PASS.
2. Ctrl K: si apre la palette, il campo ha il cursore; scrivi «sicurezza» e premi Invio → si apre la lente Sicurezza.
3. Scrivi «pulizia ricòrdi»: compare la sezione Pulizia ricordi. Frecce su/giù spostano la scelta.
4. Scrivi «quanto ho speso», scegli «Chiedi all'assistente»: il testo è nel campo della chat, non inviato.
5. Nel campo vuoto della chat digita «/»: si apre la palette. Esc la chiude e il cursore torna nella chat.
6. Su un touchscreen: con un piano da confermare sotto, tocca lo sfondo della palette → si chiude e NON crea la missione.

ERRORE: un overlay che si chiude su `pointerdown` lascia passare il clic dello stesso tocco al controllo sotto → chiudere su `click` e provare con un contesto touch (nuova classe per RECURRING-FINDINGS).
