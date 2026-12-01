# Riuso — TRUST10B3 (approve degli esperimenti di opportunità con testo di transazione e CAS)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** coordinatore TRUST10B3 · **Ambito:** task TRUST10B3
- **Cosa la task costruisce:** le ultime due route approve (`/opportunity-experiments/{id}/approve`, `.../actions/{actionId}/approve`) ricevono la stessa protezione che TRUST10B2 ha dato ad approvals e missions (zona jobs/Write, testo dal record salvato, prova legata allo SHA-256 del testo, compare-and-swap all'approve, 409 `content_changed`); correzione F3 del lettore del corpo (charset fasullo -> 400).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Ricerca precedente | `docs/process/riuso/TRUST10B2.md` | copre già questa task (R1-R8): stessa zona, stesso testo, stesso CAS; nessuna nuova ricerca web necessaria |
| Codice del progetto | `ApproveRouteGuard` (Check, ReadBodyAsync, ChallengeIdOf) | trovato: riuso diretto, nessuna seconda copia |
| Codice del progetto | `MissionsEndpoints` `/missions/{id}/approve`, `MissionService.ApprovalContentJson`, `MissionStore.TryApprove` (`WHERE ... AND updated_at=$expected`) | trovato: lo schema da copiare per gli esperimenti |
| Codice del progetto | `OpportunityExperimentStore.Mutate` / `DecideAction` (BEGIN IMMEDIATE), `OpportunityExperimentsEndpoints.ToJson` / `ActionJson` | punto di aggancio del CAS e del contenuto |
| Test | `TrustEndpointsApproveTests.cs` (fixture, prova, corpo chunked), `MissionStoreCasTests.cs` | trovato: helper e forma del test CAS da riusare |
| .NET | `HttpRequest.ReadFromJsonAsync` con charset sconosciuto | lancia `InvalidOperationException` (finding F3 della revisione TRUST10B2): va presa e resa 400 |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `ApproveRouteGuard` | repo `src/Ryzhuk.Assistant.Api/Trust/ApproveRouteGuard.cs` | progetto | riuso diretto | ~150 righe | nessuno |
| R2 | Schema mission approve (contenuto con opzioni fisse, hash, CAS su `updated_at`) | repo `MissionService.cs:478-508,616-620`, `MissionStore` TryApprove | progetto | copia il pattern | ~100 righe | il JSON del contenuto deve avere una sola definizione (ToJson delega) |
| R3 | Test helper approve | repo `tests/.../Security/Trust/TrustEndpointsApproveTests.cs` | progetto | riuso diretto | ~120 righe test | file già 425 righe: nuovi test in un file partial nuovo |
| R4-R8 | Idee e modello di minaccia | `docs/process/riuso/TRUST10B2.md` | vedi lì | solo idea | — | — |

## Decisione
- **Si riusa:** R1, R2, R3; R4-R8 come in TRUST10B2.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file di R1-R3, `OpportunityExperimentService.cs` (Approve :90, DecideAction :215, Mutate :414), `OpportunityExperimentStore.cs` (Mutate :95, DecideAction :172, WriteExperiment ~:303), `OpportunityExperimentsEndpoints.cs` (:63, :84, ToJson :154, ActionJson :177), `OpportunityExperimentsEndpointsTests.cs`.
