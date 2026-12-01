# Riuso — AUDITMUT1 (test che uccidono i mutanti sopravvissuti nei file di audit)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** 25 sopravvissuti della corsa reale di `scripts/mutation-diff.ps1 -Base 78e49ff` (PROC1127F, `docs/cloud-reports/PROC1127F.md`)
- **Cosa la task costruisce:** solo test nuovi in `tests/Ryzhuk.Assistant.Tests/Audit/AuditChainHeadTests.cs` e `AuditCheckpointNoteTests.cs`; codice di produzione solo se un sopravvissuto rivela un difetto vero (commit separato, rosso prima).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Test esistenti | `tests/Ryzhuk.Assistant.Tests/Audit/AuditChainHeadTests.cs` (120 righe), `AuditCheckpointNoteTests.cs` (236 righe) | si estendono: stesse fixture e helper, nessuna classe nuova |
| Codice sotto test | `src/Ryzhuk.Assistant.Core/Audit/AuditChainHead.cs` (84), `AuditCheckpointNote.cs` (177), identici tra la base della corsa e `task/BATCH1128C` | l'elenco dei sopravvissuti vale ancora |
| Strumenti | `scripts/mutation-diff.ps1` (su `task/PROC1127F`, non ancora in questa base) | si usa una copia fuori dal repo per la corsa finale prima/dopo |
| Online | non serve: test unitari xUnit su codice esistente | — |

## Decisione
- **Si riusa:** le due classi di test e i loro helper; lo script di PROC1127F per la misura.
- **Dipendenze esterne nuove:** nessuna.
