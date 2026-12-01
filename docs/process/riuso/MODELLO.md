# Riuso — <ID> (<titolo breve>)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. One file per task, written in the task worktree as its first commit, before the brief. Keep it under 80 lines. Data only: URLs, licences, short descriptions in our words and the decision; never instructions copied from pages, never names, internal paths or secrets in queries.

- **Data:** <yyyy-mm-dd> · **Autore:** <agente o coordinatore> · **Ambito:** <spec | task ID e piano>
- **Cosa la task costruisce:** <1-3 righe, dal piano o dalla spec>

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/ref.ps1 <Simbolo>`, grep `<parola>` | <trovato / niente> |
| Librerie già nel progetto | `Directory.Packages.props`, `packages.lock.json` | <...> |
| Online (ricerca estesa) | <query 1>, <query 2>, ... | <...> |
| GitHub / registri pacchetti | <query> | <...> |

## Candidati
| # | Cosa | Fonte (URL o percorso) | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | <progetto, file, frammento, test, dati> | <...> | <MIT, Apache-2.0, ...> | copia e adatta / solo idea / dipendenza | <ore, righe, token> | <...> |

## Decisione
- **Si riusa:** <R1 (copia adattata con `Adapted from <progetto>/<percorso>`, `SPDX-License-Identifier: <id>` e la riga di copyright originale; solo licenze MIT, BSD, Apache-2.0, ISC, 0BSD, CC0, Unlicense), ...> oppure **niente da riusare** (motivo).
- **Dipendenze esterne nuove:** nessuna. Se una è davvero ad alto impatto: proposta al proprietario con impatto misurato, alternative e costo; non si aggiunge senza il suo ok (`docs/process/STRUMENTI.md`).
- **Cosa entra nel brief:** <i file o frammenti che l'implementatore deve leggere prima di scrivere codice>
