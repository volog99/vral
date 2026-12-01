# Riuso — PERMREAL1E2 (permesso `memory_delete` + regola sullo store dal codice compilato)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`); qui solo le query della slice.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** PERMREAL1E2 (seconda metà di PERMREAL1E), spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.2 righe `memory_delete` e "Copertura completa", §5 riga PERMREAL1E
- **Cosa la task costruisce:** controllo `memory_delete` su `Archive` e `ArchiveConfirmed` (nessun archivio e nessuno snapshot se negato); test architetturale dello store basato sulle istruzioni IL dell'assembly compilato (rilievo R1 di PERMREAL1E: le regole regex non seguono gli alias locali).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryWriteGate`, `MemoryReadGate`, `MemoryService.Archive/ArchiveConfirmed` | trovato: stessa forma |
| Test | `MemoryReadSourceRuleTests`, `MemoryWriteSourceRuleTests` (elenchi classificati di letture/scritture, elenco consentito per metodo) | riusare le classificazioni e l'elenco consentito |
| Runtime .NET | `MethodBody.GetILAsByteArray`, `Module.ResolveMethod`, `OpCodes` (System.Reflection, nella BCL) | sufficiente per leggere `call`/`callvirt`/`newobj`/`ldftn`/`ldvirtftn` senza dipendenze nuove |
| Librerie | `Directory.Packages.props` (nessun Mono.Cecil / System.Reflection.Metadata dedicato necessario) | nessuna dipendenza nuova (spec §8) |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `MemoryWriteGate` | `src/Ryzhuk.Assistant.Core/Policy/MemoryWriteGate.cs` | progetto | forma del controllo `memory_delete` (G2) | — | — |
| R2 | elenchi classificati in `MemoryWriteSourceRuleTests` | `tests/Ryzhuk.Assistant.Tests/Architecture/` | progetto | stessa classificazione per la regola IL | — | due regole parallele: tenere la regex o sostituirla, deciderlo nel rapporto |
| R3 | lettura IL con reflection BCL | `System.Reflection.MethodBody` | MIT (.NET) | trovare ogni chiamata a `MemoryStore` nei tipi degli assembly `src` | segue alias, partial, await, lambda (metodi generati dal compilatore) | metodi asincroni/lambda stanno in tipi annidati generati: attribuire al tipo dichiarante esterno |

## Decisione
- **Si riusa:** R1-R3.
- **Dipendenze esterne nuove:** nessuna.
