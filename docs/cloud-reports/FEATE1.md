# FEATE1 — Bozza accettata → caso proposto nella suite

Quando accetti una bozza nel pannello «Qualità», ora vedi prima il «Risultato atteso» e poi la bozza diventa un caso di prova «proposto».
Il caso vive solo nella cartella dati dell'assistente, mai nel progetto: nessuna modifica automatica al codice.
Ogni valutazione (`scripts\eval.ps1 -Publish`) prova anche i casi proposti, a parte: se falliscono non bloccano nulla, ma il pannello lo mostra.
Dopo 3 valutazioni verdi di fila un caso diventa «stabile»; spostarlo tra i casi fissi resta una tua scelta manuale.
Da controllare su Windows: il pannello nel browser (qui su Linux la prova del pannello non si avvia) e una corsa `eval.ps1 -Publish`.

## Spec (approvata dal coordinatore, DEC-050)

**Cosa.** All'accettazione la bozza (categoria, input, `expect`) diventa il file `<data>/evals/proposed/<idBozza>.json` (formato di
`evals/cases`, mai nel repository). `scripts/eval.ps1 -Proposed` (implicito con `-Publish`) esegue questi casi come gruppo separato
(report `evals/reports/proposed.json`, stato `evals/reports/proposed-status.json`); un caso proposto rosso non cambia il codice di uscita.
«Stabile» = 3 esecuzioni verdi di fila (un rosso azzera). `-Publish` copia lo stato nei dati; `GET /quality` (chiave `proposed`) e il
pannello lo mostrano separato dalla base.

**Rotte e tipi.** `POST /failures/review/{id}/drafts/{draftId}/accept` → 200 `{"status":"proposed","case":{id,category,input,expect}}`,
404 `not_found`, 422 `invalid_draft` «Bozza non valida: <motivo>. Non ho aggiunto nulla.»; reject 204/404. `DraftDecision`,
`ProposedCaseWriter`, `EvalProposed` (Load, UpdateStatus), `QualityProposed`/`QualityProposedCase` in `QualitySnapshot.Proposed`.

**Fail-closed e casi limite.** La bozza salvata è ricontrollata all'accettazione: id `^[a-z0-9-]{1,64}$` (unica fonte del nome file,
percorso contenuto nella cartella), categoria nota (`approvals` → dominio `approval`; `intent`/`italian` rifiutate: «categoria non
ancora verificabile in automatico»), input non vuoto ≤ 300 senza caratteri di controllo, `expect` oggetto ≤ 1000 caratteri in forma
compatta (`{}` è valido), massimo 200 file, mai sovrascrittura («caso già proposto»). Se il salvataggio della revisione fallisce, il file
appena scritto è cancellato. Cartella assente o vuota = «Nessun caso proposto.»; file proposto rotto = saltato e contato; stato rotto
(anche tipi sbagliati) = si riparte da zero; lettura del pannello con tetti di dimensione e solo id/categorie ripuliti.

## File
- `src/Ryzhuk.Assistant.Core/Evals/`: `FailureReviewService.cs`, nuovo `ProposedCaseWriter.cs`, nuovo `EvalProposed.cs`, `EvalModels.cs`, `EvalHistory.cs`
- `src/Ryzhuk.Assistant.Api/`: `Endpoints/FailureReviewEndpoints.cs`, `Endpoints/QualityEndpoints.cs`, `Panels/QualityPanel.cs`
- `scripts/eval.ps1`, nuovo `scripts/tests/eval-proposed-selftest.ps1`, `evals/README.md`, `docs/process/riuso/FEATE1.md`
- test: `FailureReviewTests`, `FailureReviewEndpointsTests`, `EvalProposedTests` (nuovo), `EvalHistoryProposedTests` (nuovo), `EvalSuiteTests`, `QualityEndpointsTests`

## Gate (Linux, 2026-11-27, testa 53f43ae + README)
- `verify.ps1 -Stage build`: `BUILD PASS (109.8s): 0 errors, 0 warnings`
- `-Stage test -NoRestore -Filter FailureReview|EvalProposed|EvalHistory|QualityEndpoints|EvalSuiteTests`: `Passed: 87, Failed: 0`
- `-Stage fast -NoRestore`: `Failed: 1, Passed: 10509, Skipped: 34` — l'unico rosso è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings`, già presente sulla base (legge `docs/ROADMAP.json` di task/BATCH1127, `missing_field: phases[13].tasks[*].issues[0]`; file non toccato, vietato a questa task)
- `scripts/eval.ps1 -NoBuild`: `EVAL PASS 142/142 k=3`; `eval-proposed-selftest.ps1`: `ALL PASS`; `prepr.ps1`: `PREPR OK` (per fetta)
- Prova rossa: ogni fetta ha il commit `test:` con almeno un'asserzione rossa citata dagli implementatori.

## Revisione
`revisore-sicurezza` (scelto da `pick-reviewer.ps1`, fail-closed: niente `main` nel clone). Round 1 S1+S2: REQUEST_CHANGES
(M1 lettura stato non fail-closed su tipi sbagliati; L1 tetto `expect` misurato sul testo indentato; L2 file proposto orfano se il salvataggio
fallisce; O1 categorie non eseguibili). Round 2 (correzione con implementatore nuovo): APPROVE. Round 3 S3: APPROVE.
Verdict finale: APPROVE, Head 53f43aef76fddc29fa0e7a9e24a798fec477ced5.

## Rilievi aperti (bassi, opzionali)
- R3-L1: con cartella proposta vuota/assente `-Publish` lascia nei dati il vecchio `proposed-status.json` (il pannello mostra casi vecchi).
- R3-L2: un blocco file/antivirus mentre il test proposto scrive i suoi file può rendere rossa la valutazione anche con la base verde.
- La prova del pannello nel browser (`smoke-panel.ps1`) non gira su Linux: da verificare su Windows.
- Le bozze `intent`/`italian` sono ancora proposte dal modello e rifiutate solo all'accettazione (DT: abilitarle quando esisteranno registrazioni per i casi proposti).
- `scripts/check-docs.ps1`: «STATUS STALE: docs/AI-HANDOFF.md» (generato; lo aggiorna il coordinatore all'integrazione).

## ERRORE
- ERRORE: `JsonElement.TryGetInt32` su una stringa lancia InvalidOperationException e sfugge a `catch (JsonException)` → controllare `ValueKind` prima (M1).
- ERRORE: tetto di lunghezza misurato su `GetRawText()` di JSON salvato indentato → misurare la forma compatta (L1).
- ERRORE: un implementatore ha messo `verify.ps1` in pipe e l'hook ha bloccato il comando → sempre redirezione su file.
- ERRORE: il self-test calcolava la radice del repo un livello troppo in alto → ricavarla dalla posizione dello script.
- ERRORE: il revisore si è fermato per il limite d'uso a metà; ripreso con SendMessage dopo il reset senza perdere lavoro.
