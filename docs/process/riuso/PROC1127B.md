# Riuso — PROC1127B (brief mirato + tetto di diff unico)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore PROC1127B · **Ambito:** task PROC1127B (study `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md`, items 4 and 10)
- **Cosa la task costruisce:** (A) `scripts/brief-context.py`, a deterministic selector of at most 15 lessons + recurring-finding lines per brief, used by `brief-from-body.py` and `plan-brief.sh`; (B) one diff cap (400 lines with tests) written once in PROCESSO §3, cited elsewhere, enforced by `scripts/prepr.ps1` (`DIFF <n>/<cap>`, `Deroga:` escape), one fix-loop rule.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/make-brief.ps1` (area filter of LEZIONI), `scripts/plan-brief.sh` (awk section filter of RECURRING-FINDINGS) | trovato: area parsing `- <date> \| <area> \| ...` and section filter to adapt |
| Codice del progetto | `scripts/pick-reviewer.ps1` (reads `<Base>:docs/process/SECURITY-PATHS.txt` via git show) | trovato: pattern for reading a policy value from the base, not from the branch |
| Codice del progetto | `scripts/prepr.ps1` + `scripts/tests/prepr-selftest.ps1` | trovato: merge-base, git helpers, throwaway repo self-test to extend |
| Librerie già nel progetto | Python stdlib only (`scripts/*.py`), PowerShell 5.1/7 | sufficiente, nessuna dipendenza |
| Online | not searched: study of 2026-11-27 already cites diff-size literature (300-400 lines); the selector is a 100-line keyword filter with no external equivalent worth a dependency | n/a |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | area filter of lessons | `scripts/make-brief.ps1` | progetto | solo idea, riscritto in Python | ~20 righe | aree con alias (test/tests, sicurezza/security) |
| R2 | section filter of findings | `scripts/plan-brief.sh` awk | progetto | sostituito dal selettore | ~10 righe | — |
| R3 | git helpers, merge-base, throwaway repo | `scripts/prepr.ps1`, `prepr-selftest.ps1` | progetto | esteso in place | ~60 righe | cap letto dalla base, non dal branch |

## Decisione
- **Si riusa:** R1 (idea), R2 (sostituito), R3 (esteso in place).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file e le righe sopra.
