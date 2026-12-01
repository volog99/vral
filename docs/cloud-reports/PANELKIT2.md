PANELKIT2 — una scheda «Approvazioni» unica nel pannello: fatto e approvato.
Le approvazioni in attesa si vedono tutte in un posto, con cosa chiedono, il rischio (preso da «Da decidere») e la scadenza, e i pulsanti Approva e Nega.
Approva e Nega chiedono due clic distinti: un doppio clic o un tasto tenuto premuto non approvano niente per sbaglio.
Se per approvare serve la prova d'identità, la scheda lo dice invece di fallire in silenzio; il controllo resta sul servizio.
Da fare su Windows: la prova di fumo del pannello e i passi a mano qui sotto.

Verdict: APPROVE (revisore-sicurezza, round 2, head c6aaf48; review: docs/cloud-reports/PANELKIT2-review.md)
Deroga: 557 righe, di cui ~480 di test nel browser (fixture dai DTO reali); la scheda è ~120 righe; giudicata accettabile dal revisore.

## Spec breve
- Nuovo `src/Ryzhuk.Assistant.Api/Panels/ApprovalsPanel.cs` (`Css`, `SectionHtml`, `Script`), sezione `#approvals` nella lente Adesso subito dopo «Da decidere».
- Lista: `pkFetch("/approvals")` (pagina 1, limite del server); per voce: tipo di azione, rischio, scadenza (ora locale), stato; il rischio viene da `pkFetch("/decisions")` (voci con `source` = `approval`, per `source_id`, vocabolario chiuso low/medium/high/external → BASSO/MEDIO/ALTO/ESTERNO); se `/decisions` fallisce o la voce manca: «Rischio: non indicato» e l'elenco funziona lo stesso; testo solo con `textContent`. Stati del kit: `loading`, `empty` («Nessuna approvazione in attesa»), `error`, `no-permission`, `offline`, `connected`.
- Approva/Nega: conferma in due passi sul pulsante (come «Arresta»), con la stessa guardia di Battito: nessun doppio clic (`event.detail>1`), nessun tasto tenuto premuto, nessuna conferma prima di 400 ms, POST con le intestazioni di origine del proprietario e, per approva, `{ "current_hash": <hash mostrato> }` se la voce lo ha; durante la chiamata `saving` e pulsanti disabilitati; dopo `saved` e nuova lettura della lista.
- Esiti: 409 (già risolta, scaduta, hash cambiato) → messaggio italiano e nuova lettura; 428/503 della prova d'identità → «Serve la prova d'identità: approva dal telefono o dal flusso di conferma» (nessun flusso di prova in questa fetta); 401/403 → `no-permission`.
- `rollback`: non usato in questa scheda (nessun ripristino da qui).

## Percorsi e consumatori
- Nessuna rotta nuova: `GET /v1/assistant/decisions` (esistente, solo per il rischio), `GET /v1/assistant/approvals`, `POST /v1/assistant/approvals/{id}/approve`, `POST /v1/assistant/approvals/{id}/deny` (esistenti, solo `owner_command`).
- Iniezione: `DashboardEndpoints.cs` righe 89-91, `PerchePanel.X + ApprovalsPanel.X` sui segnaposto esistenti; nessun cambio al modello HTML. Il kit (iniettato con la Salute, riga 64) è definito prima.
- Consumatori: il proprietario nel pannello; nessun nuovo tipo, tabella, flag o contatore lato server.

## Evidenze
- Commit: riuso, spec, 2d2e398 test rossi, 2a02303 scheda, f80dee7 test rossi della revisione, c6aaf48 correzioni.
- Test: `ApprovalsPanelTests` (7, nel browser), rossi prima (es. «Expected: 1 Actual: 0»; «a POST went out»; «Sub-string not found»); `PanelStatesTests` e `PanelBrowserTests` invariati.
- cmd: filtro `ApprovalsPanelTests|PanelStatesTests|PanelBrowserTests` con `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium` → `Passed: 19, Failed: 0, Skipped: 0`.
- cmd: `scripts/verify.ps1 -Stage build` → `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `TEST PASS fast`, `Passed: 11237, Failed: 0, Skipped: 34`.
- Prova di fumo: su Linux tramite copia temporanea senza `-WindowStyle` (poi cancellata) → `PASS smoke-panel 187/187 checks`; `smoke-panel.ps1` vero NON eseguito.
- Revisione: round 1 CHANGES (doppio clic approvava; rischio sempre «non indicato» e fixture inventata), round 2 APPROVE.
- Aperti (facoltativi): L1 un test con clic `detail=2` dopo 500 ms renderebbe il controllo del doppio clic non aggirabile da una modifica futura; preesistente: il rischio di «Da decidere» viene dal tipo di approvazione (le generiche sono MEDIO), non dalla classe di rischio salvata.

## Prova a mano su Windows
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → riga `PASS`.
2. Pannello su dati di prova, lente Adesso: la scheda «Approvazioni» sta sotto «Da decidere e missioni»; senza voci «Nessuna approvazione in attesa».
3. Crea un'approvazione in attesa e premi Aggiorna: la riga mostra tipo, «Rischio: …» e «Scade: …» in ora locale.
4. Approva: un clic arma («Conferma: approva»); un doppio clic veloce non approva; un secondo clic dopo mezzo secondo mostra «Salvataggio…» e poi «Salvato».
5. Un'approvazione che chiede la prova d'identità: compare «Serve la prova d'identità…»; una già risolta: «Voce già risolta, scaduta o cambiata».
