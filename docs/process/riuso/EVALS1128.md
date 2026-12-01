# Riuso — EVALS1128 (casi eval per i fix della settimana 2026-11-28)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore EVALS1128 · **Ambito:** casi eval nello stesso formato di EVALS1127
- **Cosa la task costruisce:** casi in `evals/cases/*.json` e passi o campi minimi dei domini in `tests/Ryzhuk.Assistant.Tests/Evals/EvalTestDomains.cs`, per fissare i comportamenti già presenti su `task/BATCH1128B`: FEATS2 (tempo di decisione e fatica), FEATM3B/C (spinta d'uso e caselle di scoperta della memoria) ed, eventualmente, FEATO3 (carta drift). Più un piccolo seguito: `ToolCallsEndpoints.cs:56` usa il clock iniettato per `ExpiresAt`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Report | `docs/cloud-reports/EVALS1127.md` | schema da copiare: passi del dominio `approve:…`, `edit`, `mention`; campo `expectExplainSteps`; test buono/sbagliato in `EvalDomainTests.NewDomains.cs` |
| Harness | `EvalTestDomains.cs` (`MemoryEvalDomain` :49, `ApprovalEvalDomain` :143) | trovato: i due domini da estendere |
| Fix sulla base | `git log task/BATCH1128B`: FEATS2 (anche su main), FEATM3C (949fb09, include FEATM3B), FEATO3 (dbc040b) | coperti |
| Fix non sulla base | APPROVECLAIM1, STAB8, STAB11, STAB9 | assenti da BATCH1128B e da main: si elencano soltanto |
| Online | nessuna ricerca: si estende un harness interno | — |

## Decisione
- **Si riusa:** lo schema di EVALS1127 (stessi file e stesso stile di test buono/sbagliato). **Dipendenze nuove:** nessuna.
