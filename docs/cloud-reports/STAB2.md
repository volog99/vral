# STAB2 — test che dipendevano dal tempo (2026-11-27)

In parole semplici: sette test decidevano l'ordine delle cose aspettando qualche millisecondo, o correvano contro un timer del programma, quindi su un computer carico a volte fallivano senza un vero difetto.
Ora ogni test aspetta un segnale preciso (per esempio "il comando è partito" o "il turno vecchio è finito") invece di un'attesa fissa.
Un test (limiti delle missioni) prima passava anche con il difetto presente: ora fallisce davvero se il difetto torna, e lo abbiamo provato.
Il comportamento dell'assistente non cambia: abbiamo aggiunto solo due contatori interni, letti soltanto dai test.
Resta da fare: togliere le due voci da `docs/process/FLAKY.txt` (le gestisce un'altra sessione) e far girare i test su Windows.

## Cosa è cambiato (branch `task/STAB2`, base `44b3589`, testa `5186e6f`)
| Test | Prima | Ora | Prova del rosso |
|---|---|---|---|
| `OpportunityExperimentsEndpointsTests.A_run_with_a_manual_step…` | runner guidato a mano mentre `ExperimentSupervisor` avanza ogni 10 s | host di test con `OwnerApiHost.WithoutExperimentSupervisor`; nuovo test `Production_host_registers_the_experiment_supervisor_and_the_test_option_removes_it` | supervisore a 1 ms: `Expected: Waiting Actual: Idle`; riga 536 di DependencyInjection.cs commentata: `Assert.Single() Failure: The collection was empty` |
| `OpportunityScoutWorkerTests.Refused_weekly_waits_for_next_slot` | già su orologio finto | `ScoutFixture.Audit` legge dal ledger della fixture invece di creare un `AuditLedger` nuovo a ogni chiamata | NON RIPRODOTTO (30 cicli + 50 cicli sotto carico tutti verdi): indurimento, non causa provata |
| `MissionServicePauserTests.An_owner_takeover_queued…` | due `Task.Delay(300)` | contatore interno `MissionService.StopGateWaiters` (le 6 attese sul cancello passano da `EnterStopGate(Async)`) | `RequestStop` tolto da `Pause`: `Expected: (Paused, "messa in pausa dal proprietario") Actual: null` |
| `CodingTaskLifecyclePauseTests` (4 test) | attese di 300-600 ms | `TimeProvider` che conta le rivalutazioni del cancello + task sonda nel worker sequenziale | cancello di pausa forzato a falso: 4/16 rossi, `settled as Cancelled (assistant_paused) instead of staying held` |
| `BrokerEmergencyStopTests.Stop_engaged_before_the_command_returns…` | `Task.Delay(300)` prima di `Engage` | lo stop parte dopo il file marcatore scritto dallo script | broker che ignora lo stop: `TimeoutException` |
| `VoiceSessionTests.BargeIn_StopsTtsAndListens` | `Task.Delay(50)` | attesa su `VoiceSession.FinishedTurnPipelines` (interno, `finally` di `RunTurnAsync`) | guardie del turno vecchio tolte: `Expected: Listening Actual: Idle` (3/3) |
| `MissionLimitsApiTests.RaiseDoesNotAutoResume` | `Task.Delay(300)`, passava anche col difetto | missione sentinella in coda FIFO dopo l'aumento del tetto | PUT dei limiti che riprende la missione: `condition not reached in 30 s` |

Nessuna asserzione tolta o indebolita, nessun `Skip`, nessun timeout più grande. Mutazioni ripristinate (`git diff src` = solo i due contatori).

## Stress (50 cicli, 4 bruciatori di CPU in processi dedicati, 22 casi per ciclo)
- Prima (base `44b3589`): `STRESS before pass 50 fail 0 of 50 (burners 4)`.
- Dopo (testa `0003df0`, stessi binari IL di `5186e6f`, che cambia solo commenti): `STRESS after pass 50 fail 0 of 50 (burners 4)`.
- Lettura onesta: i rossi originali erano rari (1 volta in molte esecuzioni) e non si sono ripresentati nemmeno prima; il guadagno è che ora l'ordine è imposto e un test (limiti) può davvero fallire.
- `scripts/load-repro.ps1` non funziona su Linux (`Start-Process -WindowStyle` non supportato): usato uno script di sessione equivalente (bruciatori `python3` per core, `verify.ps1 -Stage test -NoRestore` per ciclo, output su file).

## Revisione
- `revisore-sicurezza` (scelto da `pick-reviewer.ps1`, fail-closed): giro 1 `Verdict: APPROVE` a `6adc338` con un rilievo non bloccante (l'attesa della voce non provava la fine del turno) → corretto da un implementatore nuovo (`0003df0`); giro 2 `Verdict: APPROVE` a `0003df0`; due note di commento applicate in `5186e6f`.

## Verifica (2026-11-27, Linux)
- `verify.ps1 -Stage build`: `BUILD PASS (114.4s): 0 errors, 0 warnings`.
- `verify.ps1 -Stage fast -NoRestore`: `Failed: 1, Passed: 10467, Skipped: 34` — l'unico rosso è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`docs/ROADMAP.json`), rosso anche sulla base `44b3589` (`TEST FAIL`): preesistente, non di STAB2.
- Classi toccate, comprese le Slow: `Passed: 154, Failed: 0`.
- Windows: non eseguito.

## Lezioni
- `verify.ps1 -Stage test` non ricompila: dopo una mutazione serve `-Stage build`, altrimenti il test gira sui binari vecchi e sembra verde.
- Un'attesa prima di un'asserzione «non succede niente» va sostituita da un segnale che prova la fine del lavoro controllato, non da uno qualsiasi.
