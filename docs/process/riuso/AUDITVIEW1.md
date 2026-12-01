# Riuso — AUDITVIEW1 (rotta di sola lettura del registro di audit)

- **Data:** 2026-11-28 · **Autore:** sessione figlia BATCH1128C · **Ambito:** AUDIT2-G4, solo la rotta

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger.ReadVerified`/`ReadRecent`/`Verify`, `AuditRecord`, `ExplainEndpoints` (rotta del titolare in sola lettura con `ledger_verified` e 503), `OwnerRouteKit.Authorize`/`Error`, `SecretRedactor.Redact`, `TrustRouteTable.JobsRead`, test `tests/Ryzhuk.Assistant.Tests/ExplainEndpointsTests.cs` | trovato: schema della rotta, verifica della catena e oscuramento esistono |
| Online | paginazione a cursore (keyset) contro offset | idea nota: cursore su `n` decrescente (numero proprio della vista), stabile mentre il registro cresce; nessuna fonte esterna da copiare |

## Decisione
- **Si riusa:** `ExplainEndpoints` come stampo (autorizzazione, 400/503, audit best effort), `ReadVerified` per la verifica in una sola lettura, `SecretRedactor` dell'host, la riga `JobsRead`.
- **Dipendenze esterne nuove:** nessuna.
