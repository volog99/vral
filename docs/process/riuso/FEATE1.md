# Riuso — FEATE1 (bozza accettata → caso proposto nella suite)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** coordinatore FEATE1 · **Ambito:** task FEATE1 (ricerca E1 in `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** l'accettazione di una bozza della revisione fallimenti scrive un file di caso **proposto** nei dati
  (`<data>/evals/proposed/<id>.json`); `scripts/eval.ps1 -Proposed` lo esegue come gruppo separato; il pannello «Qualità» lo mostra
  a parte dalla base finché non passa per 3 esecuzioni di fila (poi «stabile», mai copiato nel repository da solo).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `FailureReviewService.Accept/Decide/AppendAccepted`, `EvalDraft` | trovato: l'accettazione scrive già in `<data>/evals/accepted/<categoria>.json` (stesso formato dei casi) |
| Codice del progetto | `EvalCaseLoader`, `EvalRunner.RunAsync`, `EvalReportWriter`, `EvalFiles.WriteAtomic` | trovato: caricamento, esecuzione pass^k e scrittura atomica riusabili per il gruppo proposto |
| Codice del progetto | `EvalHistory.Read`, `QualityEndpoints`, `QualityPanel` (bozze `qaDraftRow`) | trovato: il pannello non mostra `expect`; l'API lo restituisce già in `GET /failures/review` |
| Script | `scripts/eval.ps1` (`-Publish`, `Copy-Atomic`, `RYZHUK_EVAL_*`) | trovato: schema env → test `Category=Eval` → report riusabile |
| Online | quarantine / flaky-to-stable test promotion, eval regression set from production failures | idea comune (casi nuovi in quarantena finché stabili su N esecuzioni); nessun codice da copiare |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Validazione della bozza già scritta (`TryParse`, categorie, tetti 300/1000) | repo: `FailureReviewService.cs` | progetto | riuso diretto, ricontrollata all'accettazione | ~80 righe | la bozza salvata può essere stata alterata su disco: ricontrollare |
| R2 | `EvalCaseLoader` (formato `{version:1,cases}`) | repo: `EvalModels.cs` | progetto | stesso formato per i file proposti; caricamento per file, un file rotto viene saltato | ~100 righe | il caricamento della base resta fail-closed sull'intera cartella |
| R3 | `EvalRunner.RunAsync` + `EvalReportWriter` | repo: `EvalRunner.cs` | progetto | report separato `proposed.json` | ~150 righe | un caso proposto rosso non deve rendere rosso il cancello |
| R4 | Lettura difensiva di `EvalHistory` (tetti, redazione, fail-closed) | repo: `EvalHistory.cs` | progetto | stesso stile per `proposed-status.json` | ~100 righe | nessuno |
| R5 | Quarantena dei test nuovi finché stabili (N verdi di fila) | idea comune di CI | — | solo idea: N=3 consecutivi, un rosso azzera | design | nessuno |

## Decisione
- **Si riusa:** R1-R4 direttamente, R5 come idea. Il file proposto prende il nome solo dall'id generato della bozza (regex `^[a-z0-9-]{1,64}$`), mai da un campo del modello.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Evals/FailureReviewService.cs`, `EvalModels.cs`, `EvalRunner.cs`, `EvalHistory.cs`;
  `src/Ryzhuk.Assistant.Api/Endpoints/FailureReviewEndpoints.cs`, `QualityEndpoints.cs`, `Panels/QualityPanel.cs`; `scripts/eval.ps1`;
  test: `tests/Ryzhuk.Assistant.Tests/Evals/EvalSuiteTests.cs` e i test esistenti di `FailureReviewService` / `EvalHistory` / pannello Qualità.
