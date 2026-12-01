# PROC1127E — «Percorsi e consumatori» obbligatorio in spec e brief (2026-11-28)

In parole semplici: ogni nuova spec deve dire, per ogni nuovo tipo, rotta, tabella, flag o contatore, chi lo legge e dove; ogni nuova rotta deve avere la sua riga in TrustRouteTable.
Lo controlla una macchina: `scripts/lint-spec.py --percorsi-only <spec>` fallisce se manca la sezione «Percorsi e consumatori» (solo spec in `docs/superpowers/specs/` datate dal 2026-11-28; le vecchie non cambiano).
Anche i brief `Tipo: src` e `Tipo: sicurezza` ora devono avere il campo `Consumatori:`, altrimenti `scripts/lint-brief.ps1` stampa BRIEF FAIL; i brief `normale` restano come prima.
La revisione indipendente ha chiesto due giri di correzioni (controllo per singola rotta, rotte reali senza `/api`), poi ha approvato.
Restano due rilievi minori non bloccanti (8: blocco di codice chiuso da un marcatore più lungo; 9: rotta di un solo segmento senza verbo né apici).

Verdict: APPROVE (revisore-sicurezza, 3 giri; file `docs/cloud-reports/PROC1127E-review.md`)

## Cosa è cambiato (branch `task/PROC1127E`, base `470aea5`)
| File | Cambio |
|---|---|
| `scripts/lint-spec.py` | controllo «Percorsi e consumatori» (data dal nome del file, percorso normalizzato, blocchi di codice e commenti HTML esclusi, riga TrustRouteTable per ogni riga con una rotta), opzione `--percorsi-only` |
| `scripts/lint-brief.ps1` | campo `Consumatori` (etichetta, non tra gli otto obbligatori), obbligatorio e non vuoto con Tipo src/sicurezza |
| `docs/process/briefs/*.md` (non TESTA.txt) | `Consumatori:` in feature, bugfix, hook-security; nota nei template normale |
| `.claude/skills/spec-ricercata/SKILL.md`, `.claude/skills/batch-cloud/SKILL.md` | sezione citata; il passo 7 esegue `--percorsi-only`; campo nella lista del body |
| `scripts/tests/test_lint_spec.py`, `scripts/tests/lint-brief-consumatori-selftest.ps1`, `scripts/tests/pv2-agents-selftest.ps1` | self-test nuovi (rossi prima) e due fixture adattate |

## Verifica
- `python3 -I -m unittest discover -s scripts/tests -p "test_*.py"`: Ran 34, OK; `lint-brief-consumatori-selftest.ps1` e `pv2-agents-selftest.ps1`: ALL PASS.
- `scripts/verify.ps1 -Stage build`: BUILD PASS, 0 errori, 0 avvisi; `-Stage fast -NoRestore`: TEST PASS (nessun file C# toccato da questa task).
- Diff: 399 righe senza report e riuso (tetto 400).
- Nuove classi in RECURRING-FINDINGS: «nominal gate», «heuristic tuned to the example».
