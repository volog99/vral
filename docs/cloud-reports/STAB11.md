# STAB11 — report (scadenze e finestre temporali sul clock iniettato)

Tre decisioni legate al tempo ora usano lo stesso orologio del resto dell'assistente:
- la scadenza delle approvazioni di capacità;
- la durata (10 minuti) delle anteprime delle chiamate agli strumenti;
- l'istante passato al controllo di zona.

In uso reale non cambia niente: l'orologio è quello di sistema.
Nei test un orologio finto ora governa davvero queste decisioni.

SERVE DA TE: niente; resta solo un seguito di sola visualizzazione (sotto).

## Esito
- Commit su task/STAB11 (da task/BATCH1128B a3593ab): riuso, 7552e61 (test rossi), e68bfed (correzione).
- Cambio: `FileCapabilityApprovalStore`, `ToolCallPreviewStore` e `ControlPlaneGate` ricevono come ultimo parametro opzionale `TimeProvider? time = null`. Il DI esistente inietta `TimeProvider.System`. Ogni `DateTimeOffset.UtcNow` in queste tre classi diventa `_time.GetUtcNow()`. I confronti non cambiano e il comportamento resta chiuso in caso di errore.
- Test nuovi, quattro su cinque prima rossi per asserzione:
  - `CapabilityApprovalStoreClockTests.Approval_expiry_follows_injected_clock`, rosso: "Expected 2026-11-22T08:00:00 / Actual 2026-11-28T02:01:49".
  - `CapabilityApprovalStoreClockTests.RevokeAll_skips_approvals_expired_on_injected_clock`, rosso: "Expected 1 / Actual 2".
  - `ToolCallPreviewStoreClockTests.Preview_ttl_follows_injected_clock`, rosso: "Value is not null".
  - `ControlPlaneGateClockTests.Zone_authorization_uses_injected_clock`, rosso: "Expected 2031-03-04T05:06:07 / Actual 2026-11-28…".
  - `Preview_with_default_clock_is_consumable_once` usa l'orologio di produzione.
- Verifica: build PASS con 0 avvisi; filtrati 267 passati, 0 falliti; fast 11225 passati, 0 falliti (rieseguito dal coordinatore). Gate completo non eseguito.
- Revisione di revisore-sicurezza: APPROVE senza rilievi, Head e68bfed. `ZoneAuthorizer` prende «adesso» dal proprio orologio (`ZoneAuthorizer.cs:99,139,144`), quindi l'istante del gate non può allargare la freschezza di una prova, una sessione o un ritardo. L'istante del gate arriva solo alla visualizzazione sotto coercizione (`:195`).

## Seguiti
- `Api/Endpoints/ToolCallsEndpoints.cs:56`: `ToolCallPreview.ExpiresAt` nella risposta usa ancora l'ora reale. Serve solo alla visualizzazione: la scadenza vera la decide lo store.
- `MissionService` scrive `UpdatedAt` con l'ora reale, mentre `decide_ms` di FEATS2 usa l'orologio iniettato; le due ore differiscono solo negli host di test (vedi STAB8).
- ERRORE: nessuno. Perché non nel bot: nessuno script nuovo.
