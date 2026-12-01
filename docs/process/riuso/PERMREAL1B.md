# Riuso — PERMREAL1B (precondizione del permesso + IPermissionCheck)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`: OWASP, Agents SDK, Semantic Kernel); qui solo le query della slice.

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** PERMREAL1B, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.1
- **Cosa la task costruisce:** funzione pura di precondizione estratta dai passi di `DecideCore`, metodo di servizio con la config corrente, servizio di sito con audit dei rifiuti.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `PolicyEngine.DecideCore`, `ApplyOwnerRule`, `AssistantService.EvaluateForGate`, `PausedDenial`, `AssistantExecutorPolicyGate`, `AuditLedger.Write` | trovato: si estrae e si riusa |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna necessaria |
| Online | coperto dalla spec | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | passi 0.5-4 di `DecideCore` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:56-130` | progetto | estrarre in funzione privata comune | nessuna copia dei passi | rifattorizzazione: test esistenti come rete |
| R2 | `EvaluateForGate` / `ResolvePermission` / `PausedDenial` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:886-960` | progetto | stessa config, stesso lock | — | — |
| R3 | `AssistantExecutorPolicyGate` | `src/Ryzhuk.Assistant.Core/Executors/ExecutorServiceCollectionExtensions.cs:86-90` | progetto | forma del servizio iniettato | — | — |

## Decisione
- **Si riusa:** R1-R3.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** R1-R3, spec §4.1.
