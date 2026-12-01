# Riuso — TRUST11B (filtro di fiducia sul gruppo `/v1/assistant`)

- **Data:** 2026-11-27 · **Autore:** coordinatore (sessione figlia TRUST11B) · **Ambito:** piano `docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md` Task 11, fetta B (filtro e collegamento; i flussi ricontrollati sono la fetta C)
- **Cosa la task costruisce:** un filtro di gruppo che, per ogni route del gruppo, prende la regola da `TrustRouteMap` (schema della route dall'endpoint), chiede la zona a `IZoneAuthorizer` con il testo di `TrustRequestText` e la prova indicata da `X-Ryzhuk-Trust-Challenge`; in `Shadow` lascia passare con audit.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ApproveRouteGuard.Check` (prova dallo stash, 428/503 di `ApiHelpers.ToHttpResult`), `OperationProofStash.TryTake/BindingOf`, `HttpTrustRequestContext.RequestId` | trovato: il filtro ripete lo stesso schema di `ApproveRouteGuard`, non uno nuovo |
| Codice del progetto | `ZoneAuthorizer.TryReuse/StoreGrant` (concessione per richiesta, audit `trust.zone.reused`), `ControlPlaneGate.CheckZone` | trovato: la concessione confronta zona, operazione **e testo**; il gate usa un testo suo e nessuna prova → senza un cambio la prova del filtro non basta al gate (vedi Decisione) |
| Codice del progetto | `RequirementOrder.IsAtLeastAsStrong`, `ZoneRuleSet.RequirementFor` | trovato: confronto di forza tra celle già usato da `RuleDiff` |
| Ricerca TRUST11A (stessa giornata) | canonical query signing, RFC 3986 §6, Unicode case folding | già fatta in `docs/process/riuso/TRUST11A.md`, R1-R3: non ripetuta |
| Online (generico) | endpoint filter di gruppo in ASP.NET Core minimal API, ordine dei filtri, `EnableBuffering` per rileggere il corpo | documentazione Microsoft: i filtri di gruppo girano nell'ordine di aggiunta; `EnableBuffering` + `Position = 0` prima di `next` |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Schema di `ApproveRouteGuard` | progetto | interna | stessa forma di 428/503 e stesso recupero della prova | nessun formato nuovo per il client | — |
| R2 | Concessione per richiesta di `ZoneAuthorizer` | progetto | interna | estesa: una concessione del filtro copre, nella stessa richiesta, una cella non più forte (`IsAtLeastAsStrong`) anche con un altro testo | una sola prova per le route col gate | allargamento: solo stessa `RequestId`, sessione, epoca, lockdown e cella non più forte |
| R3 | Host di test di `TrustEndpointsTests` / `TrustTestSupport` | progetto | interna | host con radice temporanea, firmatario e posto finti | niente infrastruttura nuova | — |

## Decisione
- **Si riusa:** R1, R2 (con estensione in Core), R3. **Dipendenze esterne nuove:** nessuna.
- **Fette:** B1 = estensione della concessione (Core, test unitari); B2 = filtro e collegamento con i test di esito; B3 = test di legame (query, corpo, prova unica) e passata ostile, più O1/L3 di TRUST11A.
