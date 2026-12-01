# Riuso — DOCLINT1 (controllo dei link nei documenti)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task DOCLINT1, piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`
- **Cosa la task costruisce:** `rz docs --links` e `--index` in Python standard, chiamati da `scripts/check-docs.ps1` in prova.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/rz/docs.py` (`--check`), `scripts/lint-spec.py`, `scripts/docs-search.py` | stile della riga di comando e lettura dei file da riusare in `docs.py` |
| Librerie già nel progetto | Python standard (`re`, `pathlib`) | basta |
| Online (ricerca 2026-11-27) | offline markdown link checker, relative link check docs-as-code | trovato lychee (sotto) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | lychee `--offline`: controlla solo file locali e link relativi | https://github.com/lycheeverse/lychee | MIT/Apache-2.0 (non verificata) | solo idea (sarebbe un programma esterno nuovo: no) | — | dipendenza |
| R2 | Scansione dell'inventario del 2026-11-27 (link markdown e percorsi tra apici inversi, salto dei blocchi di codice) | sessione del coordinatore | interno | riscritta dentro `docs.py` | circa 1 ora | falsi allarmi sui segnaposto: esclusi nel brief |

## Decisione
- **Si riusa:** la logica R2 dentro `scripts/rz/docs.py`; R1 solo come idea.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `scripts/rz/docs.py`, `scripts/rz/__main__.py`, `scripts/rz/tests/`, `scripts/check-docs.ps1`.
