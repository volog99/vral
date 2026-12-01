# Riuso — DOCS1 (riordino della documentazione)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task DOCS1, piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`
- **Cosa la task costruisce:** spostamenti in archivio, indice completo, riferimenti rotti sistemati, regola di nome per i file nuovi. Nessun codice.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `docs/archive/README.md`, `.claude/rules/docs.md`, `scripts/check-docs.ps1` | convenzione d'archivio già presente: si riusa |
| Librerie già nel progetto | — | non serve codice |
| Online (ricerca 2026-11-27) | documentation taxonomy Diátaxis, ADR lifecycle, docs archive policy, docs-as-code freshness metadata | trovato (sotto) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Diátaxis: quattro tipi di documento, da non mescolare in una pagina | https://diataxis.fr/start-here/ | testo, solo idea | mappa delle cartelle in cima all'indice | struttura già pensata | nessuno |
| R2 | ADR immutabili, superati con un rimando | https://adr.github.io/madr ; https://www.martinfowler.com/bliki/ArchitectureDecisionRecord.html | solo idea | è già la regola del progetto (CHANGELOG-DECISIONS) | — | — |
| R3 | Archivio datato, di sola lettura, con data di ritiro | https://docs.document360.com/docs/documentation-lifecycle-create-maintain-retire | solo idea | righe nel README dell'archivio | — | — |

## Decisione
- **Si riusa:** la convenzione esistente di `docs/archive/README.md`; le idee R1-R3 per la mappa delle cartelle e la regola di nome. Nessun codice copiato.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `docs/archive/README.md`, `.claude/rules/docs.md`, l'inventario del 2026-11-27 riassunto nel brief.
