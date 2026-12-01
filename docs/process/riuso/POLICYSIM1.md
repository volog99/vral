# Riuso — POLICYSIM1 («Prova un permesso»)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task POLICYSIM1, piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`
- **Cosa la task costruisce:** una rotta di sola lettura che chiede al motore delle regole cosa deciderebbe per un permesso, senza eseguire nulla.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `PolicyEngine.Decide` (statico, puro), costruzione delle richieste in `AssistantService.cs` (~:666, ~:918) e `AutonomyGuard.cs` (~:170), `PermissionCatalog.NotYetEnforced` | trovato: si riusa il costruttore reale delle richieste, mai una copia |
| Librerie già nel progetto | nessuna serve | — |
| Online (ricerca 2026-11-27) | policy simulator dry run authorization, "what-if" access evaluation | idee sotto |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Simulatore di regole: valuta una richiesta ipotetica con le regole attive e spiega quale regola decide, senza effetti | https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies_testing-policies.html | solo idea | forma della risposta (decisione + regola + motivo) | design già pensato | nessuno |
| R2 | Livelli di rischio e decisione spiegata (OpenHands: LOW/MEDIUM/HIGH, la più severa vince) | https://docs.openhands.dev/sdk/guides/security | MIT, solo idea | campo `risk` con valore predefinito del catalogo | — | — |
| R3 | Il codice del progetto stesso (R0): costruttore delle richieste reali | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs` | interno | estrarre un metodo condiviso e chiamarlo da entrambe le parti | evita una seconda copia delle regole | un test doppio che ricopia la regola è vietato (AGENTS.md, Evals) |

## Decisione
- **Si riusa:** R3 (costruttore estratto e condiviso); R1 e R2 solo come idee per la risposta.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `PolicyEngine.cs`, `PolicyEvaluationRequest.cs`, `PermissionCatalog.cs`, `AssistantService.cs` (costruttori), `AutonomyGuard.cs`, `PoliciesEndpoints.cs`.
