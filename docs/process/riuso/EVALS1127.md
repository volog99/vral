# Riuso — EVALS1127 (casi eval per i fix del BATCH1127)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore EVALS1127 · **Ambito:** task EVALS1127, piano `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`
- **Cosa la task costruisce:** 3-6 casi golden in `evals/cases/` per i comportamenti corretti oggi (TRUST10B2, EXPLAIN1), con prova che ogni caso può fallire; i fix non esprimibili dall'harness vanno nel resoconto con l'estensione necessaria.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `tests/Ryzhuk.Assistant.Tests/Evals/EvalTestDomains.cs` (`ApprovalEvalDomain`) | trovato: dominio a passi (`enqueue`, `fresh`, `approve`, `deny`) sopra `ApprovalsService` reale |
| Codice del progetto | `ApprovalsService.ApproveAsync(..., expectedPayloadSha256)`, `ContentHash.Sha256Hex`, `ApprovalStore.Update` | trovato: il controllo TRUST10B2 è nel servizio, raggiungibile senza HTTP |
| Codice del progetto | `ExplanationService.Explain("approval", id)` | trovato: costruibile con `MissionStore`, `ApprovalStore`, `AuditLedger` dello stesso temp dir |
| Codice del progetto | `EvalDomainTests.NewDomains.cs` `Approval_domain_outcomes` | trovato: modello delle prove "aspettativa sbagliata" |
| Librerie già nel progetto | xUnit, System.Text.Json | bastano |
| Online | non pertinente: estensione di un harness interno al progetto | niente |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | `ApprovalEvalDomain` e i suoi passi | `tests/Ryzhuk.Assistant.Tests/Evals/EvalTestDomains.cs` | progetto | estendere con 3 passi/campi (<60 righe) | nuovo dominio evitato (~200 righe) | il doppio di test non deve ricalcolare il controllo: l'hash atteso viene da `ContentHash` di produzione, il confronto lo fa `ApprovalsService` |
| R2 | prove wrong-expectation esistenti | `EvalDomainTests.NewDomains.cs` | progetto | copiare lo schema | ~30 min | nessuno |

## Decisione
- **Si riusa:** R1 (estensione), R2 (schema delle prove).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `EvalTestDomains.cs` 142-262, `EvalDomainTests.NewDomains.cs` 118-155, `ApprovalsService.cs` `ApproveAsync`, `ExplanationService.cs` 31-145, `evals/cases/approvals.json`.
