# Riuso — APPROVECLAIM1 (scadenza dentro la rivendicazione legacy)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** follow-up di STAB3 (`docs/cloud-reports/STAB3.md`)
- **Cosa la task costruisce:** il percorso legacy di approvazione (`ApprovalsService.ApproveAsync`, claim Pending → Approved) decide la scadenza nello stesso UPDATE che rivendica la voce, così una voce scaduta durante il provider di hash lento non viene mai approvata.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ApprovalStore.TryTransitionState(..., notExpiredAt, expectedPayloadJson)` | trovato: la condizione `julianday(expires_at) > julianday($now)` esiste già nello stesso UPDATE (usata da `ClaimAndExecuteAsync`) |
| Codice del progetto | `ApprovalsService.ClaimAndExecuteAsync` | trovato: schema da copiare (ricontrollo in C#, claim con `_time.GetUtcNow()`, esito "voce scaduta" se resta Pending) |
| Test del progetto | `ApprovalsServiceLegacyClaimTests`, `ApprovalStoreCasTests`, `ApprovalsServiceStrictTests` | trovato: fixture store/servizio e TimeProvider finto riusabili |
| Online | non necessario: nessun algoritmo nuovo, solo cablaggio di una funzione esistente | — |

## Decisione
- **Si riusa:** l'overload esistente del negozio con `notExpiredAt` e la logica di esito di `ClaimAndExecuteAsync`; nessun SQL nuovo da scrivere (il test del negozio deve però fallire se la condizione di scadenza viene tolta).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `ApprovalsService.cs:229-300` e `:406-430`, `ApprovalStore.cs:113-145`, i tre file di test sopra.
