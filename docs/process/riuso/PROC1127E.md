# Riuso — PROC1127E (sezione «Percorsi e consumatori» in spec e brief)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** studio `docs/process/ricerca/2026-11-27-migliorare-le-fasi.md` voce 8
- **Cosa la task costruisce:** un controllo in `scripts/lint-spec.py` (sezione obbligatoria nelle spec dal 2026-11-28) e un campo `Consumatori:` obbligatorio in `scripts/lint-brief.ps1` per `Tipo: src|sicurezza`, con self-test.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/lint-spec.py` (`HEADINGS`, controllo "extra heading") | si estende: una funzione in più, stesso formato `FAIL ...` / `SPEC FAIL` |
| Codice del progetto | `scripts/lint-brief.ps1` (`$labels`, `Body`, controllo `Tipo`) | il campo nuovo entra in `$labels`; controllo condizionato al `Tipo` già letto |
| Test esistenti | `scripts/tests/pv2-agents-selftest.ps1` (blocco lint-brief), `scripts/tests/test_brief_context.py` (stile unittest) | modello per i due self-test nuovi |
| Online (2026-11-28) | "architecture decision record consumers section", "spec lint required section" | nessun progetto da riusare: è una regola locale di poche righe |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Struttura `Check`/fixture temporanee di `pv2-agents-selftest.ps1` | repo | interno | copiata nel self-test di lint-brief | ~30 min | nessuno |
| R2 | `unittest` + `tempfile` come `test_brief_context.py` | repo | interno | self-test di lint-spec | ~20 min | nessuno |

## Decisione
- **Si riusa:** R1 e R2; nessun codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `scripts/lint-spec.py`, `scripts/lint-brief.ps1`, `docs/process/briefs/{feature,bugfix,hook-security}.md` (+ nota nei template `normale`), `.claude/skills/spec-ricercata/SKILL.md`, `.claude/skills/batch-cloud/SKILL.md` (una parola nella lista dei campi), due self-test nuovi.
