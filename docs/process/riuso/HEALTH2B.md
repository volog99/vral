# Riuso — HEALTH2B (medico: segnalibro del registro in ritardo; nota della simulazione per ogni origine)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-27 · **Autore:** coordinatore figlio HEALTH2B · **Ambito:** due seguiti delle revisioni AUDITANCHOR1 e POLICYSIM1 (L3)
- **Cosa la task costruisce:** (A) il controllo `audit_chain` legge `AuditLedger.AnchorLagging` e dà Avviso; una sola riga di registro `audit.anchor.lagging` quando il segnale si accende. (B) `note_it` della simulazione anche per `untrusted_content`, mai per `owner_command` senza motivo.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `HealthDoctor.OwnerChecks.cs` `CheckAuditChain`, `HealthDoctorOptions` (sonde `Func<...>?`), `HealthServiceCollectionExtensions.cs:46` | pattern sonda opzionale già usato 10 volte |
| Codice del progetto | `AuditLedger.AdvanceAnchor` (~riga 921), `Append`/`AppendCore` sotto `_lock`; `Verify` già cita il ritardo nel motivo | punto unico dove il segnale cambia |
| Codice del progetto | `PolicySimulation.NoteFor` (~riga 110), costanti `AutonomyGuardNote`/`AllowCaveatNote` | estendere, non riscrivere |
| Test del progetto | `HealthOwnerChecksTests.cs`, `Audit/AuditAnchorTests.cs` (store che fallisce, righe 180-205), `Policy/PolicySimulateTests.cs:224` | fake già pronti |
| Online | non necessario: nessuna nuova libreria né algoritmo | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Sonda opzionale nelle opzioni del medico | `HealthDoctorOptions.cs` | progetto | copia (nuova `AuditAnchorLaggingProbe`) | ~0,5 h | nessuno |
| R2 | Store di ancora che fallisce | `AuditAnchorTests.cs` | progetto | riuso nei test della riga unica | ~0,5 h | nessuno |
| R3 | Test note_it per origine | `PolicySimulateTests.PolicySimulate_ReportsPathAndAssumptions` | progetto | estendi con una asserzione per origine | ~0,5 h | nessuno |

## Decisione
- **Si riusa:** R1-R3 (solo codice del progetto). **Dipendenze esterne nuove:** nessuna.
