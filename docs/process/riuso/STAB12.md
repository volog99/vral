# Riuso — STAB12 (stessa corsa di STAB10 negli altri test con base di audit)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** follow-up di STAB10 (`docs/cloud-reports/STAB10.md`, revisione: `WeeklySummaryEndpointsTests.cs:84-88`)
- **Cosa la task costruisce:** i test che prendono una base dell'audit subito dopo l'avvio di un host reale e poi contano tutte (o quasi tutte) le righe smettono di dipendere dal momento in cui arriva `audit_replication.purge`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Lavoro gia' fatto | STAB10: `AuditReplicationService.FirstRoundCompleted` + confronto per `seq` in `PolicySimulateTests` | schema da riusare; il branch e' impilato su `task/STAB10` (merge 644ed17) |
| Test del progetto | grep di file con host reale (`AssistantApiHost.Build`/`OwnerApiHost`) e conte audit (`ReadAll().Count`, `.Count(r =>`) | ~30 file candidati; la maggior parte filtra per azione specifica (non esposta); da classificare uno per uno |
| Test del progetto | `ResearchWebSwitchEndpointsTests.cs:91` | evita la corsa escludendo tutto il prefisso `audit_replication.` (piu' largo del necessario) |
| Online | non necessario | — |

## Decisione
- **Si riusa:** il segnale di STAB10 e il confronto per `seq`; se i file da correggere sono piu' di due, un solo helper di test condiviso (attesa del segnale + record nuovi dopo una base) invece di copie.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `WeeklySummaryEndpointsTests.cs:84-88`, `PolicySimulateTests.cs` (schema), l'elenco dei candidati da classificare.
