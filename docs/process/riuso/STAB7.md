# Riuso — STAB7 (attese bloccanti su codice asincrono nei percorsi di richiesta e di sfondo)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-27 · **Autore:** coordinatore STAB7 · **Ambito:** audit `docs/audits/2026-11-27-stabilita.md` sezione E
- **Cosa la task costruisce:** togliere `GetAwaiter().GetResult()` da OwnerRequestService (:200), MissionDeferredResultSink (:70), ExperimentService.Promotion (:588); ZoneRuleSetProvider (:217/:228) resta sincrono per contratto, con motivo scritto e un test che ne protegge l'ipotesi.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice | grep `GetAwaiter().GetResult()`, `.Wait()`, `.Result` in `src` | 13 siti reali; `.Result` restanti sono campi di tuple/record, non Task |
| Codice | `ExecutionService.Deferred.cs:66` `SettleDeferredAsync` | già async: il sink può diventare `DeliverAsync` senza altro cambio a monte |
| Codice | `ExperimentService.StartAsync` (:206) → `ReconcileOnStartup` → `SettlePromotionsOnStartup` → `ReconcileClaimed` | catena di avvio di un servizio ospitato: può diventare async fino a `StartAsync` |
| Codice | `OwnerRequestService` Answer/MarkDone/ExpireOverdue/Get/List; chiamanti `OwnerRequestsEndpoints.cs:65,69`, `CoordinatorCards.cs:112` (dentro `lock`), `DecisionQueue.cs:95` (List) | endpoint: async fino in fondo; chiamanti sincroni (lock, List/Get con sweep): ripresa della missione affidata a un compito di sfondo tracciato |
| Codice | `ZoneRuleSetProvider.Save` dentro `lock (_gate)` (`System.Threading.Lock`), chiamato da `Reload()` (sincrono, contratto) e `RuleChangeService` | i firmatari di produzione completano in linea (`Ed25519RuleSetSigner.SignAsync` = `ValueTask.FromResult`, `NoRuleVersionAnchor.AdvanceAsync` lancia subito) |
| Codice | modello di attesa asincrona già nel progetto: `MissionService.TryResumeAsync` (`_stopGate.WaitAsync`), `ExperimentService.WhenIdleAsync` (compiti tracciati per test e spegnimento) | riuso del modello «compiti in corso tracciati + WhenIdleAsync» |

## Candidati
| # | Cosa | Fonte | Uso proposto | Rischi |
|---|---|---|---|---|
| R1 | `ExperimentService._running` + `WhenIdleAsync()` | `src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentService.cs:191` | stesso modello per le riprese di OwnerRequestService avviate da percorsi sincroni | ripresa persa a crash: già così oggi tra commit e ripresa |
| R2 | `SettleDeferredAsync` già async | `ExecutionService.Deferred.cs:66,177` | `IDeferredResultSink.DeliverAsync(..., ct)` | fake di test da aggiornare (`ExecutorTestSupport.cs:83`) |
| R3 | `IHostedService.StartAsync` async | `ExperimentService.cs:206` | `ReconcileOnStartupAsync` | nessuno |
| R4 | Guida .NET: niente sync-over-async nei percorsi ASP.NET Core | https://learn.microsoft.com/aspnet/core/fundamentals/best-practices | motivazione | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3. ZoneRuleSetProvider: resta sincrono (Reload non può attendere; `lock` non ammette `await`; i firmatari di oggi completano in linea, quindi `GetResult` non blocca mai); un test prova che firmatario e ancora di produzione completano in modo sincrono, così un futuro firmatario TPM asincrono rompe il test e impone la conversione.
- **Dipendenze esterne nuove:** nessuna.
- **Restano (con motivo, nel rapporto):** avvio di `AssistantApiHost` (escluso dalla task), `VelopackUpdater.cs:38` (aggiornatore, fuori dai percorsi di richiesta), `_gate.Wait()` / `_stopGate.Wait()` sincroni in Identity* e MissionService (semafori in metodi sincroni, non attese su Task).
