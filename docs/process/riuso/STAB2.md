# Riuso — STAB2 (test che dipendono dal tempo)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`.

- **Data:** 2026-11-27 · **Autore:** coordinatore STAB2 · **Ambito:** task STAB2 (audit `docs/audits/2026-11-27-stabilita.md`, correzioni 3 e 9)
- **Cosa la task costruisce:** test host che parte senza il supervisore degli esperimenti (opzione solo per i test, default di produzione invariato e testato); test scout e 5 test di ordine (Pauser, Lifecycle, Broker, Voice, MissionLimits) con segnali espliciti invece di `Task.Delay`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ExperimentSupervisor` (`src/.../OpportunityExperiments/ExperimentRunnerAdapters.cs:121`), registrazione `DependencyInjection.cs:536` | trovato: `PeriodicTimer(TickInterval)` a orologio vero, 10 s; nessuna opzione per spegnerlo |
| Codice del progetto | `OwnerApiHost.StartAsync(dataRoot, configureServices)` (`tests/.../OwnerRules/OwnerApiHost.cs:32`) | trovato: accetta già un `Action<IServiceCollection>`: si può togliere il servizio ospitato senza toccare `src` |
| Codice del progetto | `OpportunityScoutWorker` (già su `TimeProvider` + `PeriodicTimer(TickInterval, time)`), `ScoutFixture.ScoutClock` | trovato: test già a orologio finto; causa del rosso da dimostrare sotto carico |
| Codice del progetto | `MissionServicePauserTests` `FakeQueue.Entered/Release` (TaskCompletionSource) | trovato: modello di cancello già presente da estendere agli altri passi |
| Codice del progetto | `scripts/load-repro.ps1 -Filter -Cycles -Burners` | trovato: ripetizioni con bruciatori di CPU, da usare per le misure prima/dopo |
| Librerie già nel progetto | `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) in `Directory.Packages.props` | non presente (grep 2026-11-27): si usano i fake esistenti (`ScoutClock`) o un `TimeProvider` finto locale al test |
| Online | non necessario: modelli standard .NET (`TaskCompletionSource`, `TimeProvider`, rimozione di un `IHostedService` nei test) | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | `configureServices` di `OwnerApiHost` per togliere `ExperimentSupervisor` | `tests/.../OwnerRules/OwnerApiHost.cs` | progetto | copia del modello | nessun codice di produzione nuovo | un test deve provare che la produzione lo registra ancora |
| R2 | Cancelli `Entered`/`Release` di `FakeQueue` | `tests/.../OwnerRequests/MissionServicePauserTests.cs:319-321` | progetto | stesso schema negli altri fake | ~ore di progettazione | nessuno |
| R3 | `scripts/load-repro.ps1` | repo | progetto | misura 50 cicli con bruciatori | nessuno script nuovo | durata |

## Decisione
- **Si riusa:** R1, R2, R3. Niente codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file sopra con le righe; la regola `.claude/rules/tests.md` (cancelli espliciti, niente sleep come ordinamento, nessuna asserzione indebolita).
