# Riuso — DOCLINT1L3 (il controllo dei collegamenti non segue cartelle collegate fuori dal progetto)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** finding L3 aperto di DOCLINT1 (commit b324b19)
- **Cosa la task costruisce:** in `scripts/rz/docs.py`, prima di `os.path.exists` su un bersaglio, ogni componente già esistente del percorso dentro il progetto viene controllato con `lstat`; un collegamento simbolico o una giunzione = «outside repo», senza mai toccare il percorso fuori.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `scripts/rz/docs.py` `_resolve`, `check_links` | contenimento solo lessicale; `os.path.exists` segue i collegamenti |
| Codice del progetto | `_md_files` (`os.path.islink` sui file .md) | stesso schema da riusare |
| Test del progetto | `scripts/rz/tests/test_docs_links.py` `test_symlinked_md_file_is_skipped_and_reports_nothing` (skipTest se i symlink mancano) | struttura del test |
| Libreria standard | `os.path.islink`, `os.path.isjunction` (Python ≥ 3.12), `os.lstat` | nessuna dipendenza |
| Online | https://docs.python.org/3/library/os.path.html#os.path.isjunction | solo documentazione |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Schema `islink` di `_md_files` | progetto | progetto | stesso controllo, per componente | ~1 h | |
| R2 | `os.path.realpath` + contenimento | stdlib | PSF | scartato: `realpath` fa `lstat` anche sui componenti fuori dal progetto, cioè proprio la sonda da evitare | — | |

## Decisione
- **Si riusa:** R1 e la stdlib (`islink`, `isjunction` se presente). Nessuna dipendenza nuova.
- **Cosa entra nel brief:** `scripts/rz/docs.py`, `scripts/rz/tests/test_docs_links.py`.
