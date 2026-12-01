PANELKIT1 — un modo unico per mostrare lo stato delle schede del pannello: prima fetta fatta e approvata.
La scheda «Salute» ora dice chiaramente «Caricamento…», «Collegato», «Permesso negato», «Assistente spento» o «Errore: …».
Se il token è sbagliato o il servizio è spento, la tabella già mostrata resta visibile invece di sparire.
Le altre schede useranno lo stesso «kit» nelle prossime task (AUDIT2-G1..G4).
Da fare su Windows: la prova di fumo del pannello (`scripts/smoke-panel.ps1`) e i 4 passi a mano qui sotto.

Verdict: APPROVE (revisore-sicurezza, round 2, head 579b964 prima del rebase su 2274e9b; review: docs/cloud-reports/PANELKIT1-review.md)

## Spec breve
- Nuovo `src/Ryzhuk.Assistant.Api/Panels/PanelStates.cs` (classe statica `PanelStates` con `Css` e `Script`), nessun HTML proprio.
- Stati chiusi (RFC-008 D11): `loading`, `empty`, `error`, `no-permission`, `offline`, `connected`, `saving`, `saved`, `rollback`; etichetta italiana fissa; uno stato sconosciuto diventa `error`.
- `pkSet(el, state, detail)`: `data-pk-state`, etichetta, separatore «: » e dettaglio come solo testo; `role="status"`.
- `pkFetch(path, opts)`: `fetch` con `authHeaders()` e `credentials: "same-origin"`: 401/403 → `no-permission` (corpo mai mostrato), rete assente → `offline`, altro non-2xx → `error`, vuoto → `empty`, dati → `connected`; `AbortError` rilanciato.
- «Salute» migrata a `pkFetch`/`pkSet`.

## Percorsi e consumatori
- Nessuna rotta nuova; legge solo `GET /v1/assistant/health`.
- Iniezione: `DashboardEndpoints.cs` righe 62/64 (`PanelStates.Css + HealthPanel.Css`, `PanelStates.Script + HealthPanel.Script`); nessun cambio al modello HTML.
- Consumatori: oggi `HealthPanel`; in seguito le schede di AUDIT2-G1..G4. `scripts/smoke-panel.mjs:390` adattato (legge `#hlStatus .pk-detail` e controlla `data-pk-state="error"`).

## Evidenze
- Commit (dopo il rebase su `origin/task/BATCH1128C` 2274e9b): riuso, spec, test rossi, kit + Salute, correzioni della revisione, review.
- Test: `PanelStatesTests` (5: kit servito una volta, 9 stati ed escape, classificazione dei codici, Salute con gli stati, messaggio 429 «Errore: …»), rossi prima (es. «Expected: 1, Actual: 0»; «Expected: connected, Actual: null»; «ErroreControllo…»); `PanelBrowserTests` invariati.
- cmd: filtro `PanelStatesTests|PanelBrowserTests` con `RYZHUK_TEST_BROWSER=/opt/pw-browsers/chromium` → `Passed: 12, Failed: 0, Skipped: 0`.
- cmd: `scripts/verify.ps1 -Stage build` → `BUILD PASS: 0 errors, 0 warnings`; `-Stage fast -NoRestore` → `TEST PASS fast`, `Passed: 11237, Failed: 0, Skipped: 34`.
- Prova di fumo: su Linux tramite una copia temporanea senza `-WindowStyle` (poi cancellata) → `PASS smoke-panel 187/187 checks`; lo script vero `smoke-panel.ps1` NON eseguito (opzione solo Windows).
- Revisione: round 1 CHANGES (etichetta e dettaglio attaccati rompevano un controllo della prova di fumo; corpo 401/403 non verificato), round 2 APPROVE.

## Prova a mano su Windows
1. `powershell -NoProfile -File scripts/smoke-panel.ps1` → riga `PASS`.
2. Apri /assistant con un token valido: Salute mostra la tabella e «Collegato»; «Ricontrolla» → «Collegato» e «Controllo aggiornato.».
3. Con un token sbagliato: «Permesso negato»; la tabella già mostrata resta.
4. A servizio spento premi «Ricontrolla»: «Assistente spento»; la tabella resta.
