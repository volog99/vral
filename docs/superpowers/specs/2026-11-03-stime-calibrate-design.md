# STIME-CALIBRATE-DEL-LAVORO — stime di tempo e costo dallo storico misurato

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (coordinatore), run cloud STIME-CALIBRATE-DEL-LAVORO-SPEC1 |

Spec #148, proposta da Carlo e chiesta dall'owner. Carlo stima **tempo e costo di ogni lavoro** (task del repo, spec,
run di un agente, commissione per l'owner) dallo storico **misurato** di lavori simili, con un **intervallo a copertura
dichiarata** («di solito 40 min; fra 25 e 70 min con probabilità ≥ 81% per un caso nuovo, su 20 casi simili»), mai con un numero a occhio.
Confronta stima ed esito, ricalibra, e ogni deriva (uscite oltre il tasso atteso, STC-D5) diventa un incidente `Estimate` di SPECCHIO.
Sotto il numero minimo di casi simili dice «non so, prima volta» e dà la stima larga dichiarata. Solo documenti.

## Rapporti con codice e spec esistenti

Righe dei confini (`LACUNE-confini.md`): STC non possiede righe; legge L4, L22, L23, L24, L27 (e applica L1, L3, L35).

- **Codice di oggi** (localizzato con `scripts/ref.ps1`, base 30400024):
  - `RunItem` (`src/Ryzhuk.Assistant.Core/AgentActivity/IAgentActivityStore.cs:14-26`): `DurationMs`, `Model`,
    `AgentType`, `Outcome`, `Tokens`, `Cost` per ogni run; `TaskActivity` (stesso file, 28-36) per task;
    `CostTotal` (11-12) con `EstimatedUsd` nullo se nessuna chiamata ha prezzo e `CallsWithoutPrice`.
    `IAgentActivityStore` (105-142) è la sorgente misurata della fase 1. Regola già nel codice: nullo = sconosciuto, mai zero.
  - `UsageGuard` (`src/Ryzhuk.Assistant.Core/Budget/UsageGuard.cs:40-474`) e `MissionLimitsEvaluator`
    (`src/Ryzhuk.Assistant.Core/Autonomy/MissionLimitsEvaluator.cs:7-177`): tetti di spesa e di missione. Sono **tetti**,
    non stime: STC li mostra solo come «tetto» quando non ha casi (STC-06), mai li cambia.
  - `MissionStore` (`src/Ryzhuk.Assistant.Core/Missions/MissionStore.cs:101-481`): esiti delle missioni (chiusura del caso).
  - Nessun simbolo `IWorkEstimator`, `WorkEstimate` o `EstimateLedger` esiste oggi (cercati con `ref.ps1` e grep): tutto nuovo.
- **CAL (L4)** `IExactCalculator`: ogni conto di STC (rango, copertura dichiarata, somma dei costi, durate trascorse)
  passa da `IExactCalculator.Evaluate` o dai metodi tipizzati di CAL (`Elapsed`, `Sum`, `Subtract`, `Divide`, `Round`);
  `Money` e `CalcResult` sono di CAL. STC non fa aritmetica propria e non usa `double` per i valori mostrati.
- **OBS (L22)**, span OTel GenAI: durata e token delle chiamate vengono dalle tracce OBS. La spec OBS non esiste ancora
  sulla base: fase 1 legge `IAgentActivityStore` (già misurato); il passaggio a OBS è in §10.
- **P11 (L23)**: nessun deposito nuovo. Stime ed esiti sono un `kind` nuovo `estimate` di P11 più una tabella derivata
  ricostruibile (C18); proposta in §10.
- **PRE (L24)**: i messaggi spontanei di STC sono candidati con Kind esistenti (`EarlyWarning`, `Question`), `Access`
  il più alto degli input (C19); nessun Kind nuovo. Il resoconto periodico resta `Report` di EXP, che legge STC (§10).
- **SPECCHIO** (`origin/task/SPECCHIO-SPEC1`, spec metacognizione, riga «FR-16 … tipo `Estimate` o `Process`, così c'è
  un solo deposito degli errori», SPECCHIO D4): STC scrive nel registro di SPECCHIO solo tramite `ISelfObservationDetector` e
  `IncidentCandidate` con `IncidentKind.Estimate`; non ridefinisce `IncidentLog`, `IncidentRecord` né le `CauseKey`
  (estensione L27, citata per ID). Il rilevatore `BudgetOverrun` di SPECCHIO resta; il doppione si risolve in §10.
- **FID §13** (`origin/task/FIDUCIA-SPEC1`, «Previsioni calibrate … con una probabilità, poi registra l'esito; …
  indice di Brier»): sono previsioni **sulle entità** (risposta, puntualità, scelta). STC stima **il lavoro** (tempo,
  costo) con intervalli: pezzo diverso, nessuna ridefinizione. Nemmeno `SelfForecast` di SPECCHIO (p di accettazione).
- **OBIETTIVI FR-15** (`origin/task/OBIETTIVI-SPEC1`: «Ogni piano registra le stime: costo, durata, probabilità di
  riuscita per traguardo»): le stime **dei piani** restano di OBIETTIVI. STC copre task, spec, run e commissioni;
  che OBI3 usi `IWorkEstimator` è una proposta in §10, non una decisione di qui.
- **DOM (L3)**: un importo legale (tassa, diritto, bollo) di una commissione non si stima: si legge da `IDomainCorpus`;
  ogni stato di `DomainLookup` diverso da `Found` dà «da verificare» e nessun conto CAL (decisione 5).
- **GUI (L1, L35)**: con il mezzo in marcia vale `IDrivingState.AllowsChannel`; STC non scrive mai nella corsia
  `ISafetyAlertLane` (una stima non è un'urgenza di sicurezza).

## 1. Decisioni

- **STC-D1 — Classe di riferimento, non opinione.** La stima viene solo da casi chiusi e misurati della stessa classe
  (reference class forecasting, Flyvbjerg). Un numero detto dal modello non è un ingresso (`SourceKind.Model` scartato).
- **STC-D2 — Intervallo per statistiche d'ordine (conformal banale).** Con n casi scambiabili ordinati X(1)≤…≤X(n) e
  obiettivo 1−α, si prende j = ⌊(α/2)·(n+1)⌋ e l'intervallo [X(j), X(n+1−j)]; la copertura garantita in campione finito
  è ≥ 1 − 2j/(n+1) (Angelopoulos, Barber, Bates 2024). La copertura **dichiarata** è quel numero, calcolato da CAL,
  non l'obiettivo. Il valore tipico è la mediana bassa X(⌈n/2⌉). Nessuna ipotesi di normalità: le code dei lavori sono pesanti.
- **STC-D3 — Minimo di casi.** j ≥ 1 richiede n ≥ ⌈2/α⌉ − 1 (9 casi con α = 0,2). Sotto il minimo: «non so, prima
  volta» e la stima larga dichiarata (STC-05, STC-06). Il minimo è un valore di configurazione, non un letterale nei test.
- **STC-D4 — Tempo e costo separati.** Due intervalli indipendenti (durata trascorsa e `Money`); un costo sconosciuto
  (chiamate senza prezzo) toglie il caso dal calcolo del costo, non dalla durata.
- **STC-D5 — Le uscite previste non sono incidenti.** Ogni esito è registrato nelle statistiche STC; le uscite attese
  arrivano fino a circa 2α (≈38-40% con α = 0,2: durata o costo), previste per costruzione. Regola di fase 1: finché
  SPECCHIO non approva la proposta di §10.5, STC emette l'incidente `Estimate` (registro unico di SPECCHIO) solo con
  `Drifting` (STC-10); la ricalibrazione scatta quando il tasso di uscite supera quello atteso.
- **STC-D6 — Finestra recente.** Solo gli ultimi casi della classe (fase 1: 40 casi entro 120 giorni, configurabili):
  la scambiabilità regge meglio su dati vicini; i pesi per la deriva sono fase 3.
- **STC-D7 — Copertura per sottogruppo in fase 3.** La garanzia di STC-D2 è marginale sulla classe; la garanzia per
  sottogruppi (modello, area, dimensione) è il metodo di Gibbs, Cherian, Candès 2025, dichiarato fase 3.

## 2. Requisiti

| ID | Requisito |
|---|---|
| STC-01 | `IWorkEstimator.Estimate` accetta un `WorkRequest` (tipo di lavoro e caratteristiche dichiarate) e restituisce un `WorkEstimate` con durata e costo, o lo stato «prima volta». Tipi: `Task`, `Spec`, `Run`, `Errand`. |
| STC-02 | `ReferenceClassSelector` sceglie la `ClassKey` con regole deterministiche sulle caratteristiche (per `Run`: tipo d'agente e modello; per `Task`: area e taglia dichiarata nel brief; per `Spec`: serie; per `Errand`: tipo di commissione). Stesse caratteristiche ⇒ stessa chiave. |
| STC-03 | Con n ≥ minimo casi nella classe: intervallo, mediana bassa X(⌈n/2⌉) e copertura dichiarata come in STC-D2; ogni numero mostrato porta `n`, la finestra e il `TraceId` CAL. |
| STC-04 | Ogni conto (1 − 2j/(n+1), somma dei costi di una task, durata trascorsa da inizio e fine) passa da `IExactCalculator` (L4: `Divide`, `Subtract`, `Sum`, `Elapsed`). CAL `Round` accetta solo `Money`: per ⌊(α/2)(n+1)⌋ e il quantile binomiale serve una proposta a CAL (§10.6). La mediana bassa X(⌈n/2⌉) è un indice, senza conti. |
| STC-05 | Sotto il minimo nella classe, se la classe madre (stesso tipo, tutte le chiavi) ha almeno il minimo: risposta «non so, prima volta» per la classe e stima larga = intervallo della madre, con la copertura della madre, non garantita per la classe. |
| STC-06 | Se anche la madre ha meno del minimo ma almeno 2 casi: «non so, prima volta» e stima larga [X(1), X(n)] della madre con copertura dichiarata (n−1)/(n+1), detta più bassa dell'obiettivo. Con meno di 2 casi: nessun intervallo, solo il tetto di `UsageGuard`/`MissionLimitsEvaluator`, scritto «tetto, non stima». |
| STC-07 | Casi dalla fase 1: `RunItem` e `TaskActivity` di `IAgentActivityStore`; durata nulla ⇒ il caso non entra nella durata; `CallsWithoutPrice` > 0 o `EstimatedUsd` nullo ⇒ costo sconosciuto (STC-D4). Fase 2: span OBS (L22) e commissioni con esito dichiarato dall'owner (`SourceKind.Owner`). |
| STC-08 | Ogni stima si registra prima dell'inizio del lavoro (`IEstimateLedger.Record`) e si chiude con l'esito misurato (`Resolve`). Una stima scritta dopo l'inizio è marcata `Late` e non conta nella copertura. |
| STC-09 | Esito fuori intervallo (durata o costo) con la dimensione `Drifting` (STC-D5, fase 1) ⇒ un solo `IncidentCandidate(IncidentKind.Estimate, …, SourceRef "stc:<estimateId>", IncidentDetection.Monitor)` dal rilevatore `EstimateOutOfIntervalDetector`; esito dentro ⇒ nessun incidente. |
| STC-10 | `CoverageMonitor` lavora **per dimensione** (durata e costo separati, ognuna con la sua copertura dichiarata, STC-D4) sulle ultime 20 stime chiuse della classe: se le uscite di quella dimensione superano la soglia binomiale sul tasso atteso 1−min(copertura) delle 20 stime, perché n e coperture differiscono (prima versione: quantile 95% calcolato da CAL su tabella fissa), la dimensione passa a `Drifting`: j scende di 1 ma mai sotto 1 (con j = 1 si resta a [X(1), X(n)]) e la finestra riparte dai casi dopo il punto di deriva; se così n scende sotto il minimo vale il ramo STC-05/STC-06. Ogni cambio è un evento d'audit. |
| STC-11 | Durante un lavoro, se il tempo trascorso o il costo supera il limite alto dell'intervallo, STC emette un candidato PRE `EarlyWarning` (L24) con `Access` il più alto degli input; mai un secondo per la stessa stima. |
| STC-12 | Con il mezzo in marcia, l'avviso STC-11 attende finché `AllowsChannel` è falso; con `AllowsChannel` vero un solo turno breve senza proposte (L1). Una proposta (es. cambiare l'obiettivo di copertura) è una `Question` presentata alla sosta confermata (GUI-D7). |
| STC-13 | Una commissione con un importo legale legge l'importo da `IDomainCorpus` (L3); solo con `Found` lo somma via CAL; altrimenti «da verificare» per quella parte, e l'intervallo copre solo la parte variabile. |
| STC-14 | La risposta in conversazione dice sempre: tipico, intervallo, copertura dichiarata, n, finestra; oppure «non so, prima volta» e la stima larga con la sua copertura. Mai un numero solo. |
| STC-15 | Stime ed esiti restano nel prodotto (P11, L23), dietro `IWorkEstimator`: cambiare modello non cambia lo storico né la calibrazione. |

## 3. Pezzi

`Money`, `CalcResult`, `IExactCalculator` sono di CAL (L4); `AccessClass`, `CheckInKind` di PRE (L24);
`IncidentKind`, `IncidentCandidate`, `IncidentDetection`, `ISelfObservationDetector` di SPECCHIO. Qui solo i tipi nuovi.

```csharp
namespace Ryzhuk.Assistant.Core.Estimates;

public enum WorkKind { Task, Spec, Run, Errand }
public enum CaseSource { Activity, Trace, Owner }            // Activity = IAgentActivityStore (fase 1), Trace = OBS (L22)
public sealed record WorkCase(string Id, WorkKind Kind, string ClassKey, TimeSpan? Elapsed, Money? Cost,
    DateTimeOffset ClosedAt, CaseSource Source, AccessClass Access); // null = sconosciuto, mai zero
public interface IWorkCaseSource { IReadOnlyList<WorkCase> Cases(WorkKind kind, DateTimeOffset since); }

public sealed record WorkFeature(string Name, string Value, SourceKind Source); // SourceKind di CAL; Model ⇒ scartato
public sealed record WorkRequest(WorkKind Kind, string WorkRef, IReadOnlyList<WorkFeature> Features, AccessClass Access);
// WorkRef = RunItem.Id, TaskId, id della spec o della commissione: lega stima ed esito misurato
public sealed class ReferenceClassSelector { public ClassChoice Select(WorkRequest r); }
public sealed record ClassChoice(string ClassKey, string ParentKey);

public enum EstimateStatus { Calibrated, FirstTimeWideFromParent, FirstTimeMinMax, FirstTimeCeilingOnly }
public sealed record EstimateRange<T>(T Low, T Typical, T High, string DeclaredCoverage, int Cases,
    int Rank, string CalcTraceId);                       // DeclaredCoverage = valore canonico CAL, es. "0.8095"
public sealed record WorkEstimate(string Id, string WorkRef, string? Supersedes, WorkKind Kind, string ClassKey, EstimateStatus Status,
    EstimateRange<TimeSpan>? Duration, EstimateRange<Money>? Cost, string? CeilingNote,
    IReadOnlyList<string> ToVerify, DateTimeOffset At, AccessClass Access);
public interface IWorkEstimator { WorkEstimate Estimate(WorkRequest request, DateTimeOffset now); }

public sealed record EstimateOutcome(string EstimateId, string WorkRef, DateTimeOffset? StartedAt, TimeSpan? Elapsed,
    Money? Cost, DateTimeOffset At, SourceKind Source); // Run/Task: letto da IAgentActivityStore per WorkRef, mai dal chiamante
public sealed record EstimateCheck(string EstimateId, bool? DurationInside, bool? CostInside, string DurationCoverage,
    string? CostCoverage, bool Late, bool Abandoned);   // coperture dichiarate di quella stima
public interface IEstimateLedger
{
    void Record(WorkEstimate estimate);
    EstimateCheck Resolve(EstimateOutcome outcome);
    IReadOnlyList<EstimateCheck> Recent(WorkKind kind, string classKey, int count);
}

public enum ClassCalibration { Normal, Drifting }
public enum EstimateDimension { Duration, Cost }
public sealed class CoverageMonitor { public ClassCalibration Evaluate(EstimateDimension dimension, IReadOnlyList<EstimateCheck> recent); }
public sealed class EstimateOutOfIntervalDetector : ISelfObservationDetector { /* EstimateCheck fuori ⇒ IncidentCandidate Estimate */ }
public sealed class EstimateOverrunSource       { /* lavoro in corso oltre High ⇒ CheckInCandidate EarlyWarning (L24) */ }
public sealed record EstimatorOptions(decimal Alpha, int WindowCases, int WindowDays, int MonitorWindow); // 0.2, 40, 120, 20
// MinimumCases non è un campo: si deriva da Alpha (⌈2/α⌉ − 1) via CAL; i test lo leggono dall'estimatore, non lo scrivono
```

Il conteggio j e la copertura passano a CAL come ingressi testuali in cultura invariante; CAL restituisce valore e
`Trace`. L'ordinamento dei casi è un confronto, non un conto: lo fa STC.

## 4. Flusso

1. **Richiesta.** L'owner chiede «quanto ci vuole?», oppure si avvia una task, una spec, un run o una commissione: il
   chiamante costruisce `WorkRequest` dalle caratteristiche dichiarate (brief, tipo d'agente, tipo di commissione).
2. **Classe.** `ReferenceClassSelector` dà `ClassKey` e `ParentKey`. `IWorkCaseSource` dà i casi della finestra (STC-D6).
3. **Conto.** Con n ≥ minimo: CAL calcola j e la copertura; STC ordina e legge X(j), mediana, X(n+1−j) (STC-03).
   Sotto il minimo: ramo STC-05 o STC-06. Parti legali dal corpus DOM (STC-13).
4. **Registro.** `IEstimateLedger.Record` prima dell'inizio (STC-08), come voce P11 `estimate` (L23).
5. **In corso.** Superato `High`: `EstimateOverrunSource` emette un `EarlyWarning` (STC-11, STC-12).
6. **Esito.** A chiusura (run finito, task chiusa, esito dichiarato dall'owner) `Resolve`; fuori intervallo ⇒
   `EstimateOutOfIntervalDetector` ⇒ registro di SPECCHIO (STC-09).
7. **Ricalibrazione.** `CoverageMonitor` sulle ultime 20; `Drifting` allarga e riparte dai casi recenti (STC-10).

## 5. Difese

- **STC-S1 — Niente numeri del modello.** Ogni `WorkFeature` ed ogni `EstimateOutcome` porta la sua `SourceKind`:
  `Model` (e un contenuto non fidato, es. un esito riportato da una mail) non entra né nella scelta della classe né
  nei casi né in `Resolve` (CAL-S8 resta di CAL). La taglia di una task viene dal brief solo se il brief è dell'owner o
  del coordinatore (`Owner`/`Document`); esiti di `Run`/`Task` si leggono dalla sorgente misurata per `WorkRef`.
- **STC-S2 — Niente segreti né nomi.** `ClassKey` si compone da un vocabolario chiuso (tipo d'agente, modello, area,
  taglia, serie, tipo di commissione), mai da `RunItem.Description` o testo libero; `ToVerify` e `CeilingNote` sono
  testi fissi con chiave DOM. Mai testo del brief, prompt, token o il nome del datore di lavoro dell'owner (OD3:
  «dipendente a tempo indeterminato»).
- **STC-S3 — Accesso.** `Access` di stima, risposta e avviso = il più alto degli input (casi e richiesta; `Unknown`
  vale `Caveau` nel confronto, decisione 23, mai `Max()` sull'enum). Casi `Activity` del repo: `Internal`; commissioni:
  almeno `Personal`. Per **ogni** `WorkKind` un `Access` `Caveau` dà solo il testo fisso «hai una cosa nel caveau» (C19),
  anche in conversazione (eccezione a STC-14).
- **STC-S4 — Registro onesto.** Solo aggiunte, sempre: una stima non si cancella né si riscrive; una correzione è una
  nuova voce con `Supersedes`; per un `WorkRef` conta la prima stima scritta prima di `StartedAt`, le altre `Late`.
  Una stima `Abandoned` con tempo trascorso oltre `High` conta come uscita e, con `Drifting` (fase 1, STC-D5), genera l'incidente (esito censurato, non scartato).
- **STC-S5 — Incidenti senza dati.** `What` dell'`IncidentCandidate` è un modello fisso («stima fuori intervallo:
  <WorkKind>, <dimensione>»); con `Access` ≥ `Confidential` solo il rimando `stc:<id>`, mai tipo di commissione o importi.

## 6. Errori

| Caso | Comportamento |
|---|---|
| CAL restituisce `Ok = false` | Nessun intervallo; «non so» con il motivo; nessun numero calcolato a parte. |
| Durata o costo nullo in un caso | Il caso non entra in quel conto (STC-07); n mostrato è quello effettivo. |
| Valuta diversa fra i casi | CAL `CurrencyMismatch`; intervallo di costo assente finché la conversione con tasso di CAL (decisione 11) non è disponibile. |
| `DomainLookup` diverso da `Found` | «da verificare» per la parte legale (STC-13); nessun conto su quella parte. |
| Esito mai arrivato dopo 3× `High` | Stima chiusa come `Abandoned`: conta come uscita e, con `Drifting` (fase 1, STC-D5), genera l'incidente `Estimate` (STC-S4). |
| P11 non disponibile | La stima si mostra ma porta «non registrata»; non conta nella copertura. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Estimates/`, con un `IExactCalculator` reale di CAL quando esiste, altrimenti un falso
che registra le chiamate (mai una seconda aritmetica nel test).

| Test | Prova |
|---|---|
| `WorkEstimatorTests.History_Of_20_Cases_Gives_Interval_With_Declared_Coverage` | **storico di 20 casi ⇒ intervallo con copertura dichiarata**: α = 0,2 ⇒ j = 2, intervallo [X(2), X(19)], copertura dichiarata 17/21 (0,8095), n = 20 nel risultato. |
| `WorkEstimatorTests.Fewer_Cases_Than_Minimum_Says_First_Time` | **meno casi del minimo ⇒ non so**: minimo − 1 casi nella classe (minimo letto dall'estimatore, 9 con α = 0,2) ⇒ stato `FirstTime…`, testo «non so, prima volta». |
| `WorkEstimatorTests.First_Time_Uses_Parent_Interval_With_Its_Coverage` | Madre con 20 casi ⇒ stima larga = intervallo della madre con la sua copertura (STC-05). |
| `WorkEstimatorTests.Parent_With_5_Cases_Declares_MinMax_Coverage` | Madre con 5 casi ⇒ [X(1), X(5)], copertura dichiarata 4/6, detta sotto l'obiettivo (STC-06). |
| `WorkEstimatorTests.No_Cases_Shows_Ceiling_Not_Estimate` | Nessun caso ⇒ solo il tetto di missione, «tetto, non stima». |
| `WorkEstimatorTests.All_Arithmetic_Goes_Through_Calculator` | Rango, copertura e somme passano da `IExactCalculator`; nessun `double` nei valori mostrati. |
| `WorkEstimatorTests.Model_Guess_Is_Ignored` | Una caratteristica `SourceKind.Model` con un numero non cambia la stima (STC-S1). |
| `WorkEstimatorTests.Legal_Fee_Not_Found_Is_To_Verify` | `DomainLookup` `Expired` ⇒ «da verificare», nessuna somma CAL di quella parte. |
| `ReferenceClassSelectorTests.Same_Features_Give_Same_ClassKey` | Determinismo della chiave (STC-02). |
| `CoverageSimulationTests.Exchangeable_Cases_Cover_At_Least_Declared` | Seme fisso, 2000 prove con code pesanti (lognormale e Pareto): frequenza di copertura ≥ dichiarata − 0,03 (circa 3,4 σ, robusto a un cambio di seme). |
| `CoverageMonitorTests.Drift_Widens_Then_Restarts_Window` | 20 esiti con 9 uscite di durata ⇒ `Drifting`, j − 1, finestra dal punto di deriva, evento d'audit. |
| `CoverageMonitorTests.Duration_And_Cost_Are_Monitored_Separately` | 4 uscite di durata e 4 di costo su stime diverse (8 «una delle due») ⇒ nessuna deriva. |
| `CoverageMonitorTests.Threshold_Uses_Min_Coverage_Of_The_Estimates` | Stime con coperture 0,81 e 0,90 nella finestra ⇒ soglia sul tasso atteso 0,19 (1−min). |
| `EstimateLedgerTests.Without_Specchio_Amendment_Only_Drift_Is_Incident` | Senza la modifica di §10.5: uscite in classe `Normal` ⇒ nessun incidente `Estimate`, solo statistiche; con `Drifting` ⇒ incidente. |
| `CoverageMonitorTests.Rank_Never_Below_One` | Deriva con j = 1 ⇒ resta [X(1), X(n)]; finestra sotto il minimo ⇒ ramo «prima volta». |
| `EstimateLedgerTests.Outside_Interval_Is_Recorded_And_Incident_Only_When_Drifting` | Esito fuori ⇒ contato nelle statistiche; con `Drifting` un solo `IncidentCandidate` `Estimate` con `SourceRef` `stc:<id>`, la seconda scansione non lo ripete. |
| `EstimateLedgerTests.Inside_Interval_Emits_No_Incident` | Esito dentro ⇒ nessun incidente. |
| `EstimateLedgerTests.Late_Estimate_Does_Not_Count` | Stima scritta dopo l'inizio ⇒ `Late`, esclusa dalla copertura (STC-S4). |
| `ActivityCaseSourceTests.Run_Without_Duration_Is_Not_A_Duration_Case` | `DurationMs` nullo ⇒ escluso dalla durata. |
| `ActivityCaseSourceTests.Unpriced_Calls_Make_Cost_Unknown_Not_Zero` | `CallsWithoutPrice` > 0 ⇒ costo nullo, non 0. |
| `EstimateMessageTests.Overrun_Is_EarlyWarning_With_Highest_Access` | Avviso STC-11: Kind `EarlyWarning`, `Access` = massimo degli input, uno solo per stima. |
| `EstimateMessageTests.Caveau_Errand_Gives_Fixed_Caveau_Text` | Ingresso `Caveau` ⇒ solo «hai una cosa nel caveau». |
| `EstimateMessageTests.Driving_Holds_Warning_While_Channel_Closed` | `AllowsChannel` falso ⇒ l'avviso attende; vero ⇒ un turno breve senza proposte. |
| `EstimateMessageTests.Task_With_Unknown_Input_Is_Treated_As_Caveau` | `Task` con un ingresso `Unknown` ⇒ testo fisso del caveau, nessun numero. |
| `EstimateLedgerTests.Abandoned_Over_High_Counts_As_Miss` | Nessun esito dopo 3× `High` ⇒ uscita contata; l'incidente `Estimate` solo con `Drifting` (fase 1). |
| `EstimateLedgerTests.Outcome_From_Model_Or_Untrusted_Is_Rejected` | `Resolve` con `SourceKind.Model` ⇒ rifiutato, copertura invariata. |
| `EstimateLedgerTests.Confidential_Incident_What_Is_Only_Reference` | `Access` `Confidential` ⇒ `What` = solo `stc:<id>`. |
| `EstimateRedactionTests.Stored_Estimate_Has_No_Secret_Or_Employer` | Voce `estimate` serializzata senza token, prompt, testo del brief né nome del datore. |

## 8. Rischi noti

- **Scambiabilità falsa.** Modelli e processo cambiano (METR 2025: l'orizzonte dei compiti degli agenti raddoppia in
  circa 7 mesi); la garanzia di STC-D2 vale solo se i casi recenti somigliano al nuovo. Mitigazione: finestra recente
  (STC-D6), deriva (STC-10), pesi in fase 3.
- **Classe sbagliata.** Una chiave troppo larga dà intervalli inutili, una troppo stretta resta «prima volta» a lungo.
  Mitigazione: madre come ripiego dichiarato; la regola delle chiavi si rivede con i dati.
- **Intervalli larghi.** Con code pesanti l'intervallo onesto può essere ampio; è un'informazione, non un difetto.
  La larghezza si mostra nel resoconto EXP.
- **Rumore nel registro.** Le uscite previste (fino a circa 2α, ≈38-40%: durata o costo) generano incidenti `Estimate`
  attesi; senza la regola di fase 1 (STC-D5) e la soglia in §10.5 il RICORRENTE di SPECCHIO («stesso tipo 2 volte in
  14 giorni», SP-10(a)) scatterebbe quasi sempre e il critico obbligatorio sarebbe quasi continuo.
- **Costi stimati.** `EstimatedUsd` è già una stima dal listino (`PriceListVersion`): l'intervallo di costo eredita
  quell'errore e lo dice («stima», mai fattura).

## 9. Fasi

1. **STC1 — fase 1 (dichiarata semplice).** `Run` e `Task` da `IAgentActivityStore`; intervallo per statistiche
   d'ordine (STC-D2), minimo e ripieghi, registro P11, rilevatore `Estimate`, `CoverageMonitor` (dipende solo dal registro delle stime di STC1), risposta in
   conversazione. Niente avvisi spontanei. Gli incidenti `Estimate` partono solo con `Drifting` (STC-D5) finché SPECCHIO non approva §10.5; le uscite restano nel registro STC. Dipende da CAL1 (L4) e dalla fase 1 di SPECCHIO.
2. **STC2.** Span OBS (L22) come sorgente; `Spec` e `Errand` con esiti dichiarati dall'owner; avviso `EarlyWarning`
   (STC-11, STC-12); dati al resoconto EXP.
3. **STC3.** Copertura per sottogruppo (Gibbs, Cherian, Candès 2025), pesi per la deriva, conformal adattivo online;
   stime dei piani con OBIETTIVI se l'owner approva il punto 3 di §10.

## 10. Da verificare prima del piano

1. OBS (L22) non ha ancora una spec: serve una lettura minima delle tracce per lavoro (inizio, fine, token, costo per
   `TaskId`/run). Proposta: OBS espone una query per `WorkCase`; fino ad allora `IAgentActivityStore` (fase 1).
2. P11 (L23): proposta di un `kind` `estimate` (stima ed esito) e della tabella derivata `estimate_history`,
   ricostruibile; da approvare nella spec P11.
3. OBIETTIVI FR-15: proposta che OBI3 legga `IWorkEstimator` per costo e durata dei traguardi, lasciando a OBIETTIVI
   la probabilità di riuscita e il punteggio; senza approvazione le stime dei piani restano solo di OBIETTIVI.
4. SPECCHIO: `BudgetOverrun` (oltre il doppio) e `EstimateOutOfIntervalDetector` segnalano lo stesso esito con
   `SourceRef` diversi. Proposta: `BudgetOverrun` usa `stc:<estimateId>` quando una stima STC esiste, così `SelfObserver`
   scarta il doppione.
5. SPECCHIO: `CauseKey` proposta `estimate-outside-interval` (resta `unreviewed` fino al critico). SP-10(a) fa scattare
   RICORRENTE con «stesso tipo 2 volte in 14 giorni»: proposta che le uscite `Estimate` contino per RICORRENTE solo
   sopra il tasso atteso 1 − copertura (fino a circa 2α, durata o costo); modifica della madre, non di qui. Finché non
   è approvata vale la regola di fase 1 di STC-D5 (incidente solo con `Drifting`).
6. CAL (L4): `Round` accetta solo `Money`. Proposta: `Floor`/`Round` su decimal per j = ⌊(α/2)(n+1)⌋ e
   `BinomialQuantile` per STC-10 (tabella fissa da controllare con CAL); eventuale `OrderRank`.
7. EXP: il resoconto `Report` legge le coperture per classe da STC; da scrivere nella spec EXP.
8. Il valore α = 0,2 e il minimo derivato sono una scelta di questa bozza (punto STC-Q1); la finestra 40/120 è da
   misurare sui dati reali di `IAgentActivityStore` prima del piano.
9. L'anno e la rivista dello studio di Flyvbjerg e coautori su 23 tipi di progetto (code pesanti, IT con α ≤ 1) sono da
   verificare; qui si usa solo come motivo per non assumere la normalità.
10. Norme: nessuna norma specifica sulle stime di lavoro è stata trovata; AI Act art. 50(1) verso l'owner non serve
    quando è ovvio che risponde un'AI (dire «stima di Carlo» resta buona pratica); i dati delle commissioni sono dati
    personali dell'owner per uso personale (GDPR art. 2(2)(c), da verificare se il prodotto venisse distribuito: rischia).

### Fonti

- Angelopoulos, Barber, Bates, «Theoretical Foundations of Conformal Prediction», arXiv 2411.11824, 2024 (rev. 2026;
  Cambridge University Press) → STC-D2, STC-D3: garanzia in campione finito per statistiche d'ordine.
- Gibbs, Cherian, Candès, «Conformal prediction with conditional guarantees», JRSS Serie B, 2025 (doi
  10.1093/jrsssb/qkaf008, da verificare sulla pagina della rivista) → STC-D7: copertura per sottogruppi in fase 3.
- METR (Kwa, West e altri), «Measuring AI Ability to Complete Long Tasks», arXiv 2503.14499, 2025 → STC-D6, rischio
  della scambiabilità: le capacità degli agenti cambiano in mesi.
- OpenTelemetry, «Semantic conventions for generative AI spans» (stato Development, 2024-2025; `gen_ai.usage.input_tokens`,
  `gen_ai.usage.output_tokens`) → STC-07 fase 2, sorgente OBS (L22).
- Flyvbjerg, Gardner, «How Big Things Get Done», 2023 (fuori dalla finestra 2024-2026, contesto) → STC-D1: classe di riferimento.

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| STC-Q1 | Quale copertura deve dichiarare Carlo? | A: circa 80% (α = 0,2): bastano 9 casi simili per una stima calibrata, intervalli più stretti, una stima su cinque esce. | B: circa 90% (α = 0,1): servono 19 casi simili, intervalli più larghi, una stima su dieci esce. | A, p = 0,7 |
| STC-Q2 | Ogni esito fuori intervallo va nel registro degli incidenti? | A: sì, ogni uscita è un incidente `Estimate`; richiede che SPECCHIO approvi §10.5 (RICORRENTE solo sopra il tasso atteso). | B: solo la deriva (uscite oltre il tasso atteso) diventa incidente; le uscite previste restano nelle statistiche. | B, p = 0,7 (fase 1; A solo dopo §10.5) |
| STC-Q3 | Quando mostrare la stima senza che l'owner la chieda? | A: solo all'avvio di una task, spec, run o commissione, nella risposta stessa; spontaneo solo l'avviso di superamento. | B: anche un messaggio spontaneo `EarlyWarning` con la stima prima di ogni lavoro più lungo di un'ora. | A, p = 0,65 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — bozza creata dal run cloud STIME-CALIBRATE-DEL-LAVORO-SPEC1 (serie LACUNE, spec #148), base 30400024.
- 2026-11-03 — correzioni dopo le revisioni indipendenti: monitor per dimensione e j ≥ 1 (STC-10); provenienza di
  caratteristiche ed esiti, `WorkRef`, `Supersedes`, `Abandoned` come uscita, caveau per ogni tipo, `What` fisso (STC-S1..S5).
- 2026-11-03 — rev. 1 — correzioni del critico fresco G7 (H1, M1, M2, M3, L1)
- 2026-11-03 — rev. 2 — correzioni del ricontrollo G7 (MED §9, allineamento uscite, STC-03)
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
