In sintesi: abbiamo aggiunto 4 nuove prove automatiche ("casi eval") per due errori corretti oggi.
La prima famiglia controlla che un'approvazione esegua solo esattamente il contenuto che hai autorizzato: se il contenuto cambia, non parte nulla.
La seconda controlla che la spiegazione «Perché?» di una voce non venga sporcata da un'altra voce che si limita a citarla nel testo.
Il codice del prodotto non è stato toccato: abbiamo cambiato solo il banco di prova, e tutte le prove passano (146 su 146).
Due correzioni di oggi (controllo dei link nei documenti e un test instabile) non si possono provare con questo banco: sotto spieghiamo perché.

# EVALS1127 — casi eval per i fix del BATCH1127

- Branch: `task/EVALS1127` (base `task/BATCH1127`), riuso: `docs/process/riuso/EVALS1127.md`.
- Commit: `02d7fa0` riuso; `a453ae0` casi ed estensione dell'harness.

## File
- `evals/cases/approvals.json`: approval-009..012 (8 → 12 casi nella categoria approval).
- `tests/Ryzhuk.Assistant.Tests/Evals/EvalTestDomains.cs`: `ApprovalEvalDomain` +44/-5 righe. Passi nuovi: `approve:<h>:sha=enqueued|other` (hash atteso calcolato con `ContentHash.Sha256Hex` di produzione), `edit` (cambia il payload salvato) e `mention` (una voce estranea cita l'id e viene negata). Campo nuovo: `expectExplainSteps` (conteggio fatto dal vero `ExplanationService`).
- `tests/Ryzhuk.Assistant.Tests/Evals/EvalDomainTests.NewDomains.cs`: il test `Approval_domain_content_hash_and_explain` copre i casi buoni e le prove con aspettativa sbagliata per ciascun caso, più i passi fuori posto.

## Mappatura dei fix
| Fix | Caso | Comportamento provato |
|---|---|---|
| TRUST10B2 | approval-009 | hash del payload approvato uguale: Approved, 1 esecuzione (controllo) |
| TRUST10B2 | approval-010 | prova per un altro payload: ContentChanged, 0 esecuzioni, voce ancora pending |
| TRUST10B2 | approval-011 | payload cambiato dopo il controllo: ContentChanged, 0 esecuzioni, pending |
| EXPLAIN1 | approval-012 | una voce estranea che cita l'id nel testo libero non aggiunge passi alla spiegazione (1 passo, solo la sua negazione) |
| DOCLINT1 | nessuno | Il fix è Python (`scripts/rz/docs.py`), fuori dall'harness C#. Già coperto da `scripts/rz/tests/test_docs_links.py`. Per renderlo esprimibile servirebbe una categoria eval «docs» che lanci `rz docs --links` su un albero temporaneo: costa più di 60 righe e il costo non si giustifica. |
| LOADFIX1 | nessuno | Non è unito alla base. Inoltre corregge la costruzione di un test (variante maiuscola di un id casuale), non un comportamento del prodotto, quindi non c'è un caso eval che abbia senso. |

Nota su approval-012: `expectDenyCalls` vale 1 perché `ApprovalsService.Deny` chiama il gancio di rifiuto solo per le voci strict (lo ha confermato il revisore).

## Eval e gate
- Implementatore: BUILD PASS 0 warnings; EvalDomainTests 58/0; `EVAL PASS 146/146 k=3`; fast 10440/0. Riga rossa prima del dominio: `Approval_domain_content_hash_and_explain` TEST FAIL.
- Coordinatore (2026-11-27): `TEST PASS fast` Passed 10440, Failed 0, Skipped 34.
- Baseline (`evals/baseline.json`, 142/142) non aggiornata. L'harness non lo richiede: nessun test confronta il totale con la baseline. `-SetBaseline` resta una scelta esplicita del proprietario.

## Revisione
- revisore-sicurezza: **APPROVE** (Head a453ae0), nessun rilievo bloccante. Il doppio di test non re-implementa il controllo, e i casi 010, 011 e 012 fallirebbero se i fix regredissero.

## Rilievi aperti (facoltativi)
- approval-011 prova il controllo dell'hash prima del claim, ma non il compare-and-swap dentro l'UPDATE del claim. Quella parte è già coperta da `TrustEndpointsApproveTests` e `ApprovalStoreCasTests`; per esprimerla nell'eval servirebbe un gancio che cambi il payload tra la lettura e la transizione.
- Il commento di riepilogo di `ApprovalEvalDomain` (EvalTestDomains.cs:137-142) non elenca i passi nuovi né `expectExplainSteps`.

## Errori
- ERRORE: l'implementatore ha fissato `expectDenyCalls` 2 senza leggere `Deny` -> verificare il gancio nel codice prima di fissare un'aspettativa; corretto al primo giro rosso.
- ERRORE: il coordinatore ha lanciato `pick-reviewer -FromGit` senza un `main` locale (fail-closed) -> nel cloud creare prima `main` da `origin/main`.
