# Riuso — FEATP1A (carte d'azione del mattino, fetta a)

- **Data:** 2026-11-27 · **Autore:** sessione figlia di BATCH1127 · **Ambito:** ricerca `docs/research/2026-11-27-funzioni-avanzate.md` §2 P1 (a)
- **Cosa la task costruisce:** nel riepilogo del mattino una lista `cards` (al massimo 7, il resto contato in `altre`) di carte a tipo fisso con un'azione verso una route esistente.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Summary/OpportunitySource.cs` (interfaccia sorgente + implementazione interna che non fa fallire il riepilogo) | schema da copiare per `IActionCardSource` |
| Codice del progetto | `MorningSummaryService.SnapshotOrchestrator` (`null` = non disponibile, mai uno zero inventato) | stessa regola per `cards` |
| Codice del progetto | `GoalService.ListGoals`/`ListActivities`, `ApprovalsService.ListPending`, `MissionStore.ListAll`, `BudgetService.GetSpendAgainstLimits` | letture già esistenti, nessuna nuova query |
| Codice del progetto | `MorningSummaryEndpoints` (JSON con null esplicito), route `/v1/assistant/goals/{id}`, `/approvals`, `/missions`, `/budget` | azioni delle carte = route GET esistenti |
| Online (ricerca 2026-11-27 già fatta) | ChatGPT Pulse, Pu et al. CHI'25, Fitz et al. 2019 | idee: poche carte, orientate all'azione, governabili |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Schema sorgente di `OpportunitySource` | codice del progetto | interno | copia della forma (interfaccia + classe interna + `null` su errore) | progetto già fatto | nessuno |
| R2 | Pulse: 5-10 schede curate | https://openai.com/index/introducing-chatgpt-pulse/ | solo idea | tetto 7 + `altre` | — | troppe carte |

## Decisione
- **Si riusa:** R1 (forma della sorgente e regola del `null`), le letture dei servizi esistenti. Nessun codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i percorsi sopra e le regole del testo del titolare (titolo solo nel JSON, tagliato a 80, mai nel testo del vassoio né nell'audit).
