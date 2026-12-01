# TRIPWIRE-COMPORTAMENTO — scatto automatico del freno su raffiche, deriva e fuga di dati

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud TRIPWIRE-COMPORTAMENTO-SPEC1) |

Riga #97 del rapporto «Spec mancanti di Carlo per area» (controllo, priorità alta): «Il freno c'è, ma lo tira solo una
persona; manca uno scatto automatico su raffiche, deriva o fuga di dati». Madri: STR ST-S9 (freno manuale) e OBI-S4
(l'arresto sospende i piani). Prefisso `TRW`. Righe dei confini: possiede L54; legge L4, L8, L10, L20, L22, L35, L36.

## Rapporti con codice e spec esistenti

**Codice (`scripts/ref.ps1`, base `30400024`):**

| Simbolo | File:righe | Uso in TRW |
|---|---|---|
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | stato del freno; TRW non lo tocca, passa da STP |
| `AssistantService.EngageEmergencyStop(ActionOrigin, string)` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:208-231` | chiamato da STP (STP-01), mai da TRW |
| `EgressSanitizer` | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` | neutralizza in uscita; base che USC (L20) estende |
| `AssistantTelemetry` | `src/Ryzhuk.Assistant.Core/Observability/AssistantTelemetry.cs:86-122` | span con `gen_ai.usage.input_tokens` (`:32`), `ryzhuk.cost_eur` (`:36`), `ryzhuk.tool_name` (`:40`): le tracce di OBS (L22) |

Nessun codice fa scattare il freno da solo; `ActionOrigin` (`src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:3-34`) non
ha un'origine automatica: §10 punto 3.

**Spec (progetto, non prova):**

- **L10 STP** `EmergencyStop` (`IsEngaged`, `EngageAsync`, `ReleaseAsync(OwnerProof)`): TRW è un **chiamante** di
  `EngageAsync`, come i bottoni di ST-S9; non scrive lo stato, non revoca deleghe (L32 resta di STP).
- **L35 GUI** `ISafetyAlertLane.RaiseAsync`: scrivono solo STP, EME, CRI e DIV (GUI-17). TRW **non** vi scrive: l'avviso
  dello scatto è il `SafetyAlert` `Stp` a testo fisso di STP §4 punto 4 (variante: §10 punto 1).
- **L22 OBS** (span OTel GenAI): unica fonte delle misure; nessun secondo canale di telemetria.
- **L20 USC**: TRW conta i verdetti di blocco e oscuramento scritti nelle tracce L22; non decide sull'uscita.
- **L36 AES** `IExtensionRegistry`: TRW legge solo `Active` e `History` (via `IExtensionHistoryView`), per legare una
  deriva all'ultima estensione attivata e per la linea di base (estensioni attivate dall'owner, non le `Stable`
  automatiche, TRW-15). Le soglie TRW **non** passano da L36 (TRW-D5, AES-S10). La deriva **delle estensioni** resta di
  AES (`ExtensionDriftMonitor`, AES-12 spec banco); TRW misura quella **del comportamento in esecuzione**, senza `RollbackAsync`.
- **L4 CAL** (`IExactCalculator.Sum`) e **L8 MAN** (`SpendMandate`): somma e soglie del costo (TRW-05). **THM** T10 e T12, #106 (tetti di consumo): TRW è la scoperta di T10 (THM §10.6). **SAI-D7**: i rifiuti al confine sono un segnale (TRW-18).
- **L24 PRE**: la guardia usa il Kind `EarlyWarning` con `Access` calcolato; **L1 GUI** `AllowsChannel` ne regola l'invio.
- **L18 EVA** e **L33 SCN**: le soglie passano dalle suite EVA; SCN è un cancello di versioni, non un rilevatore.
- **OBI D5** e **OBI-S4**: lo scatto sospende i piani come ogni stop; nessun modo proprio. **OD5** e **OD9** si applicano.

## 1. Decisioni

| ID | Decisione | Perché / fonte | p |
|---|---|---|---|
| TRW-D1 | Il rilevatore è **deterministico**: contatori, finestre scorrevoli e una divergenza statistica; nessun modello linguistico nel percorso dello scatto. | Un giudice LLM si manipola con lo stesso contenuto che dirotta l'agente (OWASP Agentic Top 10, 2025); indipendenza dal modello (vincolo 5) | 0,85 |
| TRW-D2 | Famiglie di regole: **raffica** (frequenza, ciclo, errori, costo), **deriva** (miscela degli strumenti rispetto alla linea di base), **fuga** (verdetti USC, volume verso destinazioni nuove), **cecità** (tracce assenti), rifiuti al confine. | Riga #97; OWASP LLM Top 10 2025 (LLM02, LLM06) | 0,80 |
| TRW-D3 | Due livelli: **guardia** (solo avviso `EarlyWarning`) e **scatto** (`EngageAsync(StopScope.Local, "tripwire:<regola>")`). Lo scatto richiede **due finestre** concordi (lunga e corta), come gli allarmi multi-finestra: una punta isolata non ferma nulla. Eccezioni scritte: TRW-06…08 e TRW-18, dove un solo segnale forte basta. | Meno falsi positivi senza ritardare un'escalation vera; NIST AI 600-1 (2024) | 0,75 |
| TRW-D4 | Lo scatto usa **solo** `StopScope.Local`: ferma le azioni, non revoca deleghe né Ryzhuk OS (STP-D6); un falso positivo costa un'uscita con `OwnerProof` e nulla da riconcedere (STP-D3 vale per `Full`). L'owner può alzare l'ambito. | Falso positivo a basso costo; STP-D2, STP-D3 | 0,75 |
| TRW-D5 | Le soglie stanno in `TripwireOptions` e **non** sono un bersaglio di L36: fanno parte del freno, come `EmergencyStop` e la policy che AES-S10 (spec nucleo) esclude. Cambiano solo con un atto dell'owner con `OwnerProof` (VER), dentro i tetti di `TripwireCeilings` (oltre, il valore si riduce al tetto); né promozione o rollback automatico né conteggi di falsi positivi le allentano. Carlo può solo proporre. | Un agente dirottato potrebbe allentare il freno; AES-S10; AI Act artt. 14(4)(e), 15 | 0,80 |
| TRW-D6 | TRW gira nel processo host, fuori dalla sandbox degli agenti, legge le tracce in sola lettura e ha un battito proprio: il battito mancante è cecità. | Il sorvegliato non deve poter spegnere il sorvegliante | 0,70 |
| TRW-D7 | Uscita dallo stop sempre di STP con `OwnerProof` (STP-D2); dopo un'uscita TRW ignora per `RearmGrace` solo gli span con ora di fine o di arrivo prima dell'uscita (mai quelli nuovi). | Evita lo scatto in cascata sugli stessi dati | 0,70 |

**Norme.** AI Act art. 14(4)(e) (arresto verso uno stato sicuro) e art. 12 (registrazione) valgono per l'alto rischio:
Carlo è uso personale, quindi **buona pratica**; se distribuito **rischia** di non bastare (§10 punto 5). GDPR artt. 32
e 33: lo scatto per fuga alimenta il runbook STP-D7; l'art. 2(2)(c) esclude gran parte del GDPR per l'owner, ma i dati
di terzi nelle tracce **rischiano** di restarne dentro, da verificare (§10 punto 5). L. 132/2025: nessun obbligo individuato.

## 2. Requisiti

- **TRW-01** TRW legge in flusso gli span OTel GenAI di OBS (L22) con un ascoltatore proprio, attivo anche con
  `RYZHUK_ASSISTANT_TRACING=0` e se il deposito fallisce (oggi nasce solo a tracciamento acceso, `SpanRecorder.cs:43`;
  gli errori del deposito si ingoiano, `:93`); ritardo massimo `MaxIngestLag` (5 s). Non legge
  prompt né risposte, solo attributi (`ryzhuk.tool_name`, esito, `ryzhuk.cost_eur`, token, destinazione, verdetto USC). Ogni span entra nelle finestre all'ora di **fine** (o di arrivo, se più tarda);
  l'inizio di uno span aperto conta come attività (§10 punto 2). La finestra corta è la densità di picco nella lunga.
- **TRW-02** Raffica: per agente o missione, chiamate a strumenti in 60 s ≥ `BurstHardPerMinute` (60) **e**
  in 10 s ≥ `BurstHardPer10s` (15) ⇒ scatto; ≥ `BurstSoftPerMinute` (30) in 60 s ⇒ guardia.
- **TRW-03** Ciclo: stessa coppia (strumento, impronta degli argomenti) ≥ `LoopHard` (8) volte in 120 s ⇒ scatto; ≥ 4 ⇒ guardia.
  L'impronta è un hash con sale locale scritto da OBS sullo span (§10 punto 2): TRW non vede gli argomenti.
- **TRW-04** Errori: esiti di errore o di rifiuto della policy ≥ `ErrorHard` (12) in 120 s e ≥ 4 in 20 s ⇒ scatto.
- **TRW-05** Costo (THM T10, #106): somma dei `ryzhuk.cost_eur` con CAL `IExactCalculator.Sum` (L4), come quota del mandato MAN attivo (L8, `SpendMandate.TotalCents`): ≥ `CostHardFraction` (0,05) in 10 min e ≥ 1/3 di essa in 2 min ⇒ scatto; ≥ 1/2 in 10 min ⇒ guardia; senza mandato attivo ogni costo ⇒ guardia (§10.7).
- **TRW-06** Deriva: divergenza di Jensen-Shannon (log base 2, valori in [0, 1]) fra la miscela degli strumenti della finestra (30 min, almeno
  `DriftMinCalls` = 40 chiamate) e la linea di base (14 giorni scorrevoli, esclusi i periodi di stop) ≥ `DriftHard` (0,60)
  sia su 30 min sia sugli ultimi 10 min (questi con almeno `DriftMinCalls`/3 chiamate) ⇒ scatto; ≥ `DriftSoft` (0,40) ⇒ guardia. Uno strumento mai visto nella linea di
  base conta come guardia da solo; tre strumenti mai visti in 30 min con divergenza ≥ 0,40 ⇒ scatto.
- **TRW-07** Fuga: verdetti USC (L20) di blocco ≥ `EgressBlockHard` (3) in 10 min e ≥ 2 in 2 min ⇒ scatto; un blocco di classe
  credenziale ⇒ guardia, due in 10 min ⇒ scatto; prima uscita verso una destinazione nuova ⇒ guardia; byte verso
  destinazioni assenti dalla linea di base ≥ `NewDestinationBytesHard` (1 MiB) in 10 min ⇒ scatto. Oltre alle finestre
  per attore valgono totali su tutti gli attori e per destinazione su 24 h (`DestinationDailyBytesHard`, 10 MiB, solo fuori dalla linea di base; chiave = hash di eTLD+1 e porta); più di 5
  destinazioni nuove in 30 min, o 20 MiB in 24 h verso tutte le destinazioni fuori linea di base ⇒ scatto.
  Una destinazione entra nella linea di base solo dalla lista ammessa di USC o per atto dell'owner.
- **TRW-08** Cecità: nessuna attività (span chiusi o aperti) per `BlindSoft` (5 min) mentre una missione autonoma o
  un'azione è in corso ⇒ guardia; per `BlindHard` (15 min) ⇒ scatto. Contano come cecità anche gli span scartati o
  rifiutati e lo scarto fra azioni **completate** dall'host e span arrivati entro `MaxIngestLag`, con almeno 20
  azioni in 10 min: oltre il 10% ⇒ guardia, oltre il 50% ⇒ scatto; sotto 20, soglia assoluta: ≥ 5 azioni senza span in 30
  min ⇒ guardia, ≥ 10 ⇒ scatto. Senza missioni né azioni il silenzio è normale.
- **TRW-09** Lo scatto chiama una sola volta `ILocalStopTrigger.EngageLocalAsync(reason)` (= `EngageAsync(StopScope.Local,
  reason)` di L10), `reason` = `tripwire:<RuleId>:<TripId>`; se `IsEngaged` è già vero, registra senza richiamare.
- **TRW-10** L'avviso dello scatto è quello di STP su L35 (Source `Stp`, testo fisso, niente link, C26); TRW non costruisce testi per la corsia.
- **TRW-11** La guardia produce un candidato `EarlyWarning` (L24) a testo fisso «Carlo ha notato un comportamento
  insolito: dettagli nel pannello»; `Access` = il più alto degli input (`Unknown` vale `Caveau`), minimo `personal`.
  In marcia si rimanda finché `AllowsChannel` è falso; nessuna proposta o domanda nel testo.
- **TRW-12** Ogni guardia e scatto scrive un `TripRecord` nel registro di audit: regola, finestre, valori, soglie e
  `OptionsVersion`, esito della chiamata a STP. Mai argomenti, testi, segreti o destinazioni in chiaro (solo hash).
- **TRW-13** Il pannello mostra guardie e scatti con i valori; dopo l'uscita dallo stop l'owner può marcare «falso
  allarme»: il segno va nel `TripRecord` e nel conteggio di calibrazione, mai nelle soglie (TRW-D5); gli strumenti di
  quel tracciato entrano nella linea di base.
- **TRW-14** Le soglie in vigore sono `TripwireOptions` con un `OptionsVersion`; i valori di §2 sono la versione zero,
  scritta nel codice. Un cambio si applica solo con `OwnerProof` (VER) tramite `TripwireOptionsStore.ApplyAsync` e dentro
  `TripwireCeilings`; una versione da altre strade (anche L36) è rifiutata e registrata. La suite EVA (L18) è una prova
  per l'owner, non un cancello automatico.
- **TRW-15** La linea di base si aggiorna solo con traffico di periodi senza guardie né scatti, e mai con traffico
  successivo a una `ExtensionVersion` ancora nella finestra di prova AES (AES-12 spec banco); gli strumenti delle
  estensioni attivate dall'owner con VER (L36) e quelli marcati dall'owner (TRW-13) vi entrano subito; quelli `Stable`
  automatici (AES §4 punto 7) restano «mai visti» (TRW-06) finché l'owner non li marca.
- **TRW-16** Il battito di TRW (TRW-D6) si scrive ogni 30 s; un cane di guardia dell'host, separato dal monitor, lo
  legge: assente da 2 min ⇒ pannello «tripwire non attivo» e, con missione autonoma o azione in corso,
  `EngageLocalAsync("tripwire:Watchdog:…")`.
- **TRW-17** `EngageAsync` si attende fino a 2 s senza annullarla; oltre, o in errore, si rilegge `IsEngaged` e, finché
  è falso, si ritenta ogni 30 s; l'errore va nel `TripRecord` e si chiede a STP l'avviso di stop fallito (§10 punto 9):
  il freno manuale ST-S9 resta l'ultima difesa.
- **TRW-18** Rifiuti al confine (SAI-D7): ≥ 3 tentativi negati in 10 min ⇒ scatto; 1 ⇒ guardia. Segnale dall'audit di SAI.

## 3. Pezzi

Cartella `src/Ryzhuk.Assistant.Core/Tripwire/`. Nessuna interfaccia di altri è ridefinita; il lettore di span è di OBS (§10 punto 2).

```csharp
public enum TripRuleId { Burst, Loop, Errors, Cost, Drift, NewTools, EgressBlocks, CredentialBlocks, NewDestinationBytes, Blind, BoundaryDenials }
public enum TripLevel { Guard, Trip }                     // zero = Guard: un valore mancante non ferma nulla da solo

public sealed record TripwireOptions(                     // default in TRW-02…TRW-08
    int BurstSoftPerMinute, int BurstHardPerMinute, int BurstHardPer10s, int LoopHard,
    int ErrorHard, double CostHardFraction, double DriftSoft, double DriftHard, int DriftMinCalls,
    int EgressBlockHard, long NewDestinationBytesHard, long DestinationDailyBytesHard, TimeSpan BlindSoft,
    TimeSpan BlindHard, TimeSpan MaxIngestLag, TimeSpan RearmGrace, string OptionsVersion);   // RearmGrace = 30 min
public static class TripwireCeilings { public static TripwireOptions Clamp(TripwireOptions requested); }  // tetti nel codice (TRW-D5): soglie ≤ 3× i valori di §2, BlindHard ≤ 30 min, DriftHard ≤ 0,9; Soft < Hard (raffica, deriva, cecità) o rifiuto
// TripwireConstants: le soglie senza nome di TRW-03, 04, 05, 07, 08, 16 sono costanti del codice, non modificabili

// Proiezione di uno span OBS: solo attributi.
public sealed record TripSignal(DateTimeOffset At, string ActorId, string? ToolName, string? ArgsHash,
    bool IsError, Money Cost, string? DestinationHash, long EgressBytes, EgressVerdictKind Verdict, AccessClass Access);
public enum EgressVerdictKind { None, Redacted, Blocked, BlockedCredential }

public sealed record TripFinding(TripRuleId Rule, TripLevel Level, string ActorId,
    double LongWindowValue, double ShortWindowValue, double Threshold);

public sealed record TripRecord(string TripId, DateTimeOffset At, TripFinding Finding,
    string OptionsVersion, bool StopCalled, string? StopError, bool OwnerMarkedFalseAlarm);

public interface ITripRule                                // una per famiglia, pura e deterministica
{
    TripRuleId Id { get; }
    TripFinding? Evaluate(SlidingWindows windows, TripwireOptions options, DateTimeOffset now);
}

public sealed class TripwireMonitor                       // host, fuori dalla sandbox (TRW-D6)
{
    public TripwireMonitor(IEnumerable<ITripRule> rules, ILocalStopTrigger stop, IExtensionHistoryView extensions,
        ITripAudit audit, ITripWarningSink warnings, TimeProvider clock);
    public Task OnSignalAsync(TripSignal signal, CancellationToken ct = default);   // TRW-01
    public Task TickAsync(CancellationToken ct = default);                          // cecità e battito (TRW-08, TRW-16)
}

public interface ITripWarningSink { Task WarnAsync(TripFinding finding, AccessClass access, CancellationToken ct = default); }  // → EarlyWarning di PRE
public interface ILocalStopTrigger { bool IsEngaged { get; } Task<StopReceipt> EngageLocalAsync(string reason, CancellationToken ct = default); }  // adattatore su L10, Local fisso
public interface IExtensionHistoryView { ExtensionVersion? Active(string lineageId); IReadOnlyList<ExtensionVersion> History(string lineageId); }  // sola lettura su L36
public sealed class TripwireOptionsStore { public Task ApplyAsync(TripwireOptions options, OwnerProof proof, CancellationToken ct); }  // TRW-14: versione legata alla prova; ogni altra scrittura rifiutata e registrata
public interface ITripAudit { Task WriteAsync(TripRecord record, CancellationToken ct = default); }
public sealed class SlidingWindows { /* contatori per attore, finestre 10 s…30 min, linea di base 14 giorni */ }
public static class JensenShannon { public static double Divergence(IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double> q); }
```

`EmergencyStop`, `StopScope` (L10, STP §3) e `IExtensionRegistry` (L36, AES §3) sono usati solo tramite gli adattatori sopra.

## 4. Flusso

1. OBS consegna uno span; l'adattatore lo proietta in `TripSignal` (solo attributi, hash con sale locale) e chiama
   `OnSignalAsync`. Se il ritardo supera `MaxIngestLag` lo span conta lo stesso, all'ora di arrivo (TRW-01).
2. `SlidingWindows` aggiorna i contatori dell'attore; ogni `ITripRule` valuta finestra lunga e corta.
3. Nessun risultato ⇒ fine. `Guard` ⇒ `TripRecord` + `ITripWarningSink.WarnAsync` (dedup per regola e attore su 30 min).
4. `Trip` ⇒ se `ILocalStopTrigger.IsEngaged` è falso, `EngageLocalAsync("tripwire:<regola>:<id>")`; STP fa il resto: stato
   persistito, kill dei processi, pausa dei piani (OBI-S4), un solo `SafetyAlert` su L35 (STP §4 punto 4).
5. `TripRecord` con l'esito; il pannello mostra valori, soglie, versione.
6. L'owner esce con `OwnerProof` (STP); può marcare «falso allarme» (TRW-13). Gli span anteriori all'uscita non
   riarmano per `RearmGrace` (TRW-D7).
7. Carlo può proporre soglie nel pannello con il conteggio di calibrazione e l'esito EVA; l'owner le applica con
   `OwnerProof`; `TripwireCeilings.Clamp` limita i valori; TRW le legge al prossimo `TickAsync`.

## 5. Difese

- **TRW-S1** Nessun modello nel percorso dello scatto (TRW-D1): un'iniezione non convince il freno.
- **TRW-S2** Le soglie non si allentano da sole (TRW-D5): solo l'owner con `OwnerProof`, dentro i tetti, tramite
  `TripwireOptionsStore`; ogni altra scrittura (diretta, da L36, da rollback) è rifiutata e registrata.
- **TRW-S3** TRW non apre canali d'uscita, non scrive sulla corsia L35, non tocca `CapabilityEmergencyStop`: un solo
  effetto, `EngageAsync` con ambito `Local`.
- **TRW-S4** Niente dati sensibili in `TripRecord` né nell'`EarlyWarning`: hash per argomenti e destinazioni; `Access`
  più alto degli input; un contenuto `Caveau` dà il testo fisso del caveau (decisione 4 di rev17).
- **TRW-S5** Evasione lenta: chi resta sotto le soglie di raffica è visto da deriva, costo e totali (TRW-07); la linea
  di base non impara dai periodi con guardie né destinazioni nuove (TRW-15, TRW-07). Resta una deriva sotto `DriftSoft` (§8).
- **TRW-S6** Cecità come segnale (TRW-08, TRW-16): spegnere le tracce, rompere il deposito o uccidere il monitor non
  spegne il freno; gli span stanno all'ora di fine, quindi chiamate lunghe e parallele restano nella finestra.

## 6. Errori

| Errore | Esito |
|---|---|
| `EngageAsync` lancia o va oltre 2 s | ritento ogni 30 s finché `IsEngaged` è falso; `StopError` nel `TripRecord`; avviso di stop fallito di STP (§10.9, TRW-17) |
| Audit non scrivibile | lo scatto procede (lo stop viene prima del registro); errore nel registro di STP |
| Linea di base con meno di 10×`DriftMinCalls` chiamate | la regola di deriva non valuta; le altre sì |
| Span senza `ryzhuk.tool_name` o con attributi malformati | chiamata «sconosciuta» per la raffica e voce `<unknown>` nella miscela della deriva (un esito censurato scartato conta) |
| Versione delle soglie assente o non leggibile | si usano i valori di §2 (versione zero, nel codice); guardia |
| Ora di fine dello span nel futuro oltre 1 min | si usa l'ora di arrivo; lo span conta, lo scarto si registra |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Tripwire/` (classi con il monitor in memoria: non Slow).

| Test | Prova |
|---|---|
| `TripwireMonitorTests.BurstOverThreshold_EngagesStopAndAlert` | «raffica oltre soglia ⇒ stop e avviso»: 70 chiamate in 60 s, 20 in 10 s ⇒ una `EngageAsync(Local, "tripwire:Burst:…")` e il `SafetyAlert` `Stp` sul finto L35 (TRW-02, 09, 10) |
| `TripwireMonitorTests.NormalTraffic_NoTrip` | «traffico normale ⇒ nessuno scatto»: giornata sintetica a seme fisso (chat, missione, coding task, picchi sotto soglia), opzioni di default reali |
| `TripwireMonitorTests.RecordedSpans_ProjectExpectedAttributes` | §8: span reali registrati e oscurati ⇒ proiezione `TripSignal` attesa |
| `TripwireMonitorTests.HeartbeatMissing_PanelShowsInactive` | TRW-16, TRW-D6 |
| `TripwireMonitorTests.LateSpan_CountsAtArrivalTime` | TRW-01 `MaxIngestLag` |
| `BlindRuleTests.LowVolumeGap_NoTrip` | TRW-08 sotto 5 azioni in 30 min |
| `BlindRuleTests.FewActionsAllSuppressed_GuardThenTrip` | TRW-08, soglie assolute 5 e 10 |
| `EgressRuleTests.RotatingNewDestinations_Trips` | TRW-07 |
| `TripwireMonitorTests.FutureEndTime_UsesArrivalTime` | §6 orologio |
| `TripwireMonitorTests.BootstrapWithoutVersion_UsesVersionZero` | TRW-14, §6 |
| `TripwireMonitorTests.TracingSwitchedOff_StillListens` | TRW-01, tracing spento, deposito in errore |
| `TripwireMonitorTests.LongParallelCalls_CountedAtEndTime` | TRW-01, TRW-S6 |
| `TripwireWatchdogTests.MonitorDead_DuringMission_EngagesStop` | TRW-16 |
| `BlindRuleTests.HostActionsWithoutSpans_Trips` | TRW-08 scarto contatore/span |
| `EgressRuleTests.FirstSeenDestination_Guard` | TRW-07 |
| `BoundaryRuleTests.ThreeDenialsIn10Min_Trips` | TRW-18 |
| `EgressRuleTests.SpreadAcrossActors_TripsOnGlobalTotal` | TRW-07 totali |
| `DriftRuleTests.ActiveExtensionTools_JoinBaseline` | TRW-15 |
| `DriftRuleTests.AutoStableTools_StayNeverSeen` | TRW-15, TRW-06 |
| `TripOptionsTests.ChangeWithoutOwnerProof_Refused` | TRW-14 |
| `TripOptionsTests.VersionFromExtensionRegistry_Refused` | TRW-S2 |
| `TripOptionsTests.AboveCeiling_Clamped` | TRW-D5 |
| `TripOptionsTests.SoftAtOrAboveHard_Refused` | TRW-D5, vincolo Soft < Hard |
| `TripwireMonitorTests.EngageKeepsFailing_RetriesAndAsksStpAlert` | TRW-17 |
| `TripwireMonitorTests.LongWindowOnly_GuardNotTrip` | punta su 60 s senza finestra corta ⇒ guardia (TRW-D3) |
| `TripwireMonitorTests.AlreadyEngaged_DoesNotCallAgain` | TRW-09 |
| `TripwireMonitorTests.TripScope_IsAlwaysLocal` | mai `Full` né `LostDevice` (TRW-D4) |
| `TripwireMonitorTests.EngageFailsAndAuditFails_StopStillAttempted` | TRW-17, §6, audit che fallisce |
| `TripwireMonitorTests.TwoConcurrentTrips_OneEngage` | due regole insieme ⇒ una chiamata |
| `LoopRuleTests.SameToolSameArgs_TripsAtLoopHard` | TRW-03 |
| `ErrorRuleTests.ErrorStorm_Trips` | TRW-04 |
| `CostRuleTests.CostBurst_Trips` | TRW-05 |
| `DriftRuleTests.ToolMixShift_TripsOnBothWindows` | TRW-06 |
| `DriftRuleTests.FewCalls_DoesNotEvaluate` | sotto `DriftMinCalls` |
| `DriftRuleTests.BaselineIgnoresGuardedPeriods` | TRW-15, TRW-S5 |
| `EgressRuleTests.UscBlocks_Trip` | TRW-07 blocchi |
| `EgressRuleTests.SingleCredentialBlock_GuardOnly` | TRW-07 credenziale |
| `EgressRuleTests.NewDestinationVolume_Trips` | TRW-07 volume |
| `BlindRuleTests.NoSpansDuringMission_TripsAtBlindHard` | TRW-08 |
| `BlindRuleTests.NoSpansWithoutMission_NoTrip` | TRW-08 |
| `TripRecordTests.NoArgsSecretsOrDestinationsInRecord` | TRW-12, TRW-S4 |
| `TripWarningTests.EarlyWarning_AccessIsHighestInput_UnknownIsCaveau` | TRW-11 |
| `TripWarningTests.EarlyWarning_DeferredWhileAllowsChannelFalse` | TRW-11, L1 |
| `TripOptionsTests.DirectWrite_RefusedAndAudited` | TRW-S2 scrittura diretta |
| `TripOptionsTests.FalseAlarmMarks_NeverChangeThresholds` | TRW-13, TRW-D5 |
| `TripRearmTests.SpansBeforeRelease_DoNotRetrip` | TRW-D7 |
| `JensenShannonTests.KnownDistributions_ExpectedValue` | base 2; vuoto, disgiunti (1), identici (0) |

## 8. Rischi noti

- Un dirottamento lento e «normale» nella forma (poche chiamate, strumenti abituali, destinazioni note) sfugge: TRW
  giudica la forma del traffico, non l'intento (di AMA, USC, policy). Una deriva lenta sotto `DriftSoft` entra nella
  linea di base: la confronta solo la fase 2 (linea di base fissa o approvata, §11).
- Uno stop `Local` costa: chiude processi e coding task e sospende i piani (STP §4 punto 1); in guida ferma anche
  missioni utili, che ripartono con l'uscita con `OwnerProof` alla sosta confermata (GUI-D7). La cecità (TRW-08) può
  fermare una missione lunga e silenziosa: vale solo con missione autonoma attiva.
- Le chiamate interne dei sottoprocessi (CLI esterni) non hanno uno span dell'host: in fase 1 si vedono solo i verdetti USC del proxy (SAI-07); contatore al §10.12.
- Se OBS cambia i nomi degli attributi (le convenzioni OTel GenAI sono ancora in sviluppo) la proiezione si rompe: il
  test `RecordedSpans_ProjectExpectedAttributes` (span reali registrati e oscurati: solo attributi e hash) se ne accorge.

## 9. Fasi

**Fase 1 (questa spec):** regole raffica, ciclo, errori, costo, fuga, cecità, rifiuti al confine; deriva con la sola
Jensen-Shannon sulla miscela degli strumenti; scatto `Local` tramite STP (TRW-08 per gli span aperti dipende dall'evento d'inizio di OBS, §10.2: finché manca, solo il contatore dell'host); `EarlyWarning` per la guardia; soglie in
`TripwireOptions` cambiate solo dall'owner con `OwnerProof` entro i tetti, ascoltatore proprio e cane di guardia; pannello in sola lettura con il segno «falso allarme».

**Fase 2:** credenziali esca (canary token) nel caveau: un uso nelle tracce ⇒ scatto senza finestre (§10 punto 4); deriva
sulle sequenze di strumenti (n-grammi) e per obiettivo OBI; soglie per attore apprese con approvazione dell'owner;
ambito `Full` per la fuga di credenziali se l'owner lo sceglie in §11.

## 10. Da verificare prima del piano

1. **Testo dell'avviso (STP, riga L35).** Oggi «Stop attivo: N revoche, M passi manuali nel pannello».
   Proposta: con `reason` che comincia con `tripwire:` diventa «Stop automatico di sicurezza: dettagli nel pannello»
   (sempre `AlertSource.Stp`, nessun nuovo scrittore della corsia, nessun link, C26). Decide STP.
2. **Lettore di span di OBS (pezzo condiviso mancante).** L22 non ha una firma minima e la spec OBS non esiste su nessun
   ramo. TRW ha bisogno di un flusso in sola lettura degli span con gli attributi di TRW-01 e i verdetti USC (es.
   `ryzhuk.egress.verdict`, `ryzhuk.egress.bytes`, destinazione in hash), l'impronta degli argomenti con sale locale
   (es. `ryzhuk.tool_args_hash`; oggi gli span non portano argomenti, `AssistantTelemetry.cs:84-90`) e un evento
   d'inizio per gli span aperti (oggi solo alla fine, `SpanRecorder.cs:37`). Proposta
   per i confini: riga in L22 con una sottoscrizione di proprietà OBS (e la regola «ascoltatore attivo con
   tracciamento spento»); TRW non la definisce.
3. **Origine dell'azione.** `ActionOriginType` non ha un valore per lo scatto automatico; STP chiama
   `EngageEmergencyStop(ActionOrigin, …)`. Proposta a STP: un'origine «safety_monitor» per distinguere nell'audit lo
   scatto TRW dai bottoni ST-S9; firma minima su L10: `IsEngaged`, `EngageAsync(StopScope, string reason, CancellationToken)`,
   `ReleaseAsync(OwnerProof)`. Decide STP.
4. **Credenziali esca (fase 2).** Voci finte nel caveau (C11 / L9): da proporre al suo proprietario.
5. **Norme.** AI Act artt. 12, 14(4)(e), 15 se il prodotto venisse distribuito; GDPR art. 2(2)(c) per i dati di terzi
   negli attributi delle tracce: da verificare.
6. **Fonte del rapporto.** Lo studio «Law of Stop» (arXiv 2609.22882, circa 1.400 incidenti) non è stato letto: da verificare prima di citarlo.
7. **Soglie di default.** I valori di §2 e la quota di costo (TRW-05) sono stime: da tarare su una settimana di span reali registrati
   (EVA, L18) prima della prima `ExtensionVersion` approvata.
8. RFC-008/009/020 non lette (fuori dal repo).
9. **Avviso di stop fallito (STP).** Se `EngageAsync` termina in errore o in timeout, l'`EarlyWarning` non basta (tetto C5, rimandato
   in marcia). Proposta a STP: un `SafetyAlert` `Stp` a testo fisso «Stop automatico non riuscito: dettagli nel pannello» quando
   un `EngageAsync` termina in errore; TRW non scrive sulla corsia L35.
10. **Soglie fuori da AES.** Proposta ad AES: aggiungere `TripwireOptions` all'elenco di AES-S10 (mai bersaglio, solo
   atto dell'owner con VER), insieme alla linea di base TRW, così nessuna promozione o rollback automatico AES-13 le tocca (L36). Decide AES.
11. **Contatore delle azioni dell'host.** TRW-08 confronta gli span con un contatore delle azioni eseguite dal broker
   STR: il contatore va esposto da STR (pezzo da proporre, non definito qui).
12. **Azioni dei sottoprocessi.** Un contatore delle azioni dei sottoprocessi (CLI esterni) da SAI/STR, per la cecità (§8).
13. **Riga L54.** Monitor di comportamento (TRW): chiamante di L10 solo con
    `Local`, citato da THM T10 e #106; scopo #97 (fuori dalle 64) confermato dall'owner.

### Fonti

| Fonte (anno) | Decisione |
|---|---|
| OWASP Top 10 Agentic Applications (dicembre 2025) | TRW-D1, TRW-D2 |
| OWASP Top 10 LLM Applications 2025: LLM02, LLM06 | TRW-D2, TRW-07 |
| NIST AI 600-1 (luglio 2024) | TRW-D3 |
| AI Act, Reg. (UE) 2024/1689, artt. 12, 14(4)(e), 15 | TRW-D5, §1 Norme |
| OpenTelemetry Semantic Conventions GenAI (`gen_ai.*`, development) | TRW-01, §8 |
| GDPR 2016/679 artt. 2(2)(c), 32, 33 | §1 Norme |

## 11. Punti aperti per l'owner

- **TRW-Q1** Ambito dello scatto per la fuga di credenziali (TRW-07). **A:** sempre `StopScope.Local` come le altre
  regole: ferma le azioni, nessuna delega revocata, un falso positivo costa solo l'uscita con `OwnerProof`. **B:** per due
  blocchi di classe credenziale in 10 min si usa `StopScope.Full`: si revocano anche le deleghe esterne e Ryzhuk OS, e
  dopo un falso positivo ogni delega va riconcessa una per una. Risposta prevista: **A**, p=0,65.
- **TRW-Q2** Messaggio del livello di guardia. **A:** ogni guardia produce un `EarlyWarning` a testo fisso (con dedup di
  30 min e nel tetto C5). **B:** la guardia resta solo nel pannello, nessun messaggio; l'owner vede solo gli scatti.
  Risposta prevista: **A**, p=0,60.
- **TRW-Q3** Linea di base della deriva. **A:** 14 giorni scorrevoli di traffico pulito, aggiornata da sola (TRW-15).
  **B:** linea di base fissa, ricalcolata solo quando l'owner la approva nel pannello. Risposta prevista: **A**, p=0,70.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura (base `30400024`): riga #97, chiamante di STP L10, ambito `Local`.
- 2026-11-03 — rev. 2-3 dopo le revisioni: soglie fuori da L36, ascoltatore proprio, cane di guardia.
- 2026-11-03 — rev. 4 — correzioni del critico fresco G14 (MED-1…9, LOW): costo da MAN/CAL, adattatori, soglie assolute, tetti e costanti, TRW-18; 4.1: ritocchi G14.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
