# Riuso — STAB11 (decisioni di scadenza e finestra temporale sul clock iniettato)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore STAB11 · **Ambito:** seguiti elencati in `docs/cloud-reports/STAB8.md`
- **Cosa la task costruisce:** scadenza delle approvazioni di capacità (`FileCapabilityApprovalStore`), durata delle anteprime delle chiamate agli strumenti (`ToolCallPreviewStore`) e istante dell'autorizzazione di zona in `ControlPlaneGate` presi dal `TimeProvider` iniettato invece che da `DateTimeOffset.UtcNow`. Le date mostrate soltanto (per esempio `ToolCallPreview.ExpiresAt` nella risposta) restano invariate.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `new AuthorizationContext(text, time.GetUtcNow(), ...)` in `Api/Trust/ApproveRouteGuard.cs:29`, `TrustEndpoints.cs:232`, `RuleChangeService.cs:160` | trovato: gli altri chiamanti usano già il clock iniettato; `ControlPlaneGate.cs:171` è l'unico rimasto |
| Codice del progetto | STAB3 `ApprovalsService.IsExpiredOrUnparsable(expiresAt, now)`, STAB8 `ExecutionService(… TimeProvider? time = null)` | trovato: schema di parametro opzionale in coda |
| DI | `DependencyInjection.cs:117` (`AddSingleton<ToolCallPreviewStore>()`), `:165` (`AddSingleton<ICapabilityApprovalStore, FileCapabilityApprovalStore>()`), `:253` (`AddSingleton<ControlPlaneGate>()`), `:134` (`TryAddSingleton(TimeProvider.System)`) | un parametro opzionale `TimeProvider?` viene iniettato senza cambiare la registrazione |
| Online | nessuna ricerca: refactor interno di uno schema già presente | — |

## Decisione
- **Si riusa:** lo schema STAB3/STAB8. **Dipendenze nuove:** nessuna.
