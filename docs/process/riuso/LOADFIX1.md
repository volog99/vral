# Riuso — LOADFIX1 (due test di sicurezza instabili sotto carico)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only: URLs, licences, short descriptions in our words and the decision.

- **Data:** 2026-11-27 · **Autore:** agente di ricerca · **Ambito:** task LOADFIX1 (brief body.md)
- **Cosa la task costruisce:** rende deterministici due test (timeout di prontezza del servizio sandbox misurato sull'orologio reale; rifiuto di una delega dell'orchestratore) senza indebolire le asserzioni, con prova di diagnosi sotto carico.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `DockerSandbox.cs:381` `Stopwatch.StartNew()`, `:408` `Task.Delay(wait, ct)` nel percorso di attesa prontezza | dipendenza dall'orologio reale confermata da grep (causa da provare) |
| Codice del progetto | `CommandBroker.cs` | nessun Stopwatch/Task.Delay/DateTime trovato |
| Test del progetto | `grep "class .*: TimeProvider"`: `ManualTimeProvider` (BackupServiceTests-area), `FakeClock` (:625), `MutableClock`, `QuarantineTestClock`, `ManualClock` | orologi finti già in uso; scegliere quello più vicino |
| Librerie già nel progetto | `Directory.Packages.props`: NESSUN `Microsoft.Extensions.TimeProvider.Testing` (c'è solo `Mvc.Testing`) | `FakeTimeProvider` non disponibile |
| Registro | `docs/process/FLAKY.txt` (solo lettura) | non toccare |
| Online | FakeTimeProvider e Advance; test deterministici di timeout; xUnit race con segnali | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Orologi finti già nel repo (`MutableClock`, `ManualTimeProvider`) | `tests/Ryzhuk.Assistant.Tests/` (grep `MutableClock`) | progetto | copia e adatta: iniettare `TimeProvider` in `DockerSandbox` e guidare il tempo dal test | ~2 h | il codice usa `Stopwatch` e `Task.Delay`: servono `time.GetTimestamp()` e `Task.Delay(wait, time, ct)` |
| R2 | `FakeTimeProvider.Advance`: asserire "non completato", avanzare, asserire l'esito; avanzare a passi perché un grande salto fa scattare un timer una volta sola; rischio di blocco con `ConfigureAwait(false)` | https://learn.microsoft.com/dotnet/core/extensions/timeprovider-testing, https://github.com/dotnet/extensions/issues/5722 | MIT | solo idea (pacchetto non aggiunto) | design | un'altra dipendenza per due test: non giustificata |
| R3 | Sostituire attese a tempo con un segnale (`TaskCompletionSource`, `TrySetResult`) che il test attende; ogni `Task.Delay` residuo riporta il rischio; xUnit v2 ha un contesto di sincronizzazione: attendere sempre, mai `.Result` | https://learn.microsoft.com/dotnet/standard/asynchronous-programming-patterns/async-coordination-primitives, https://blog.ploeh.dk/2025/08/04/testing-races-with-a-synchronizing-decorator/ | MIT / CC BY (blog) | solo idea per ORCHLOAD1 | design | non nascondere una vera corsa nel prodotto con un segnale nel test |

## Decisione
- **Si riusa:** R1 (orologio finto del progetto, nessun avviso esterno); R2 e R3 solo come idea.
- **Dipendenze esterne nuove:** nessuna (`Microsoft.Extensions.TimeProvider.Testing` non è referenziato; se ne propone l'aggiunta al proprietario solo se R1 non basta).
- **Cosa entra nel brief:** `tests/Ryzhuk.Assistant.Tests/Broker/SandboxServicesTests.cs` (~:280-360), `src/Ryzhuk.Assistant.Core/Broker/DockerSandbox.cs` (~:370-415), `src/Ryzhuk.Assistant.Core/Broker/CommandBroker.cs`, `tests/Ryzhuk.Assistant.Tests/Orchestration/OrchestratorTests.cs` (~:60-130), `src/Ryzhuk.Assistant.Core/Orchestration/Orchestrator.cs`, `docs/process/FLAKY.txt` (sola lettura).
