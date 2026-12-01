# Presenza spontanea di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud PRESENZA-SPEC1) |

Questa spec parla dei **check-in non richiesti** («com'è andata la
visita?»): **budget unico**, **momento** (mai alla guida), **valore atteso**, **raffreddamento**, **stop** e **classe
d'accesso**. Gli avvisi di lavoro restano in Canali e Obiettivi. Input: `docs/research/briefs/UMANO-comune.md`. Progetto, non prova.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `e06cd1eb`):

| Simbolo | Dove | Cosa fa oggi | Uso qui |
|---|---|---|---|
| `PresenceMode` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:66-90` (enum 72-90; `ConfigDto.cs:23-27`) | Work/focus/silent/private, «NOT YET ENFORCED»: solo configurazione. | Veto D6: **lo applica** (PRES1) per i check-in. |
| `TrayEventInterpreter` | `src/Ryzhuk.Assistant.Tray.Core/TrayNotifications.cs:19-116` (`rz.assistant.presence_changed`, r. 29) | Eventi del tray. | Segnale di momento (§3.4). |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | Riepilogo del mattino. | Candidato rifiutato ma fresco (PR-09). |
| `ChatService` | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:24-1128` | Giro della chat. | Pausa «conversazione chiusa», risposta. |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | Conversazioni. | Esito risposto / ignorato. |
| `MemoryService` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:13-814` | Memoria dell'owner. | Ancora dei temi; nessuna scrittura. |
| `OwnerRuleStore` | `src/Ryzhuk.Assistant.Core/OwnerRules/OwnerRuleStore.cs:7-256` | Regole firmate. | Budget massimo firmato (D9). |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | Freno d'emergenza. | Freno = nessun check-in. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Audit. | Decisioni e stop, mai testo (PR-12). |
| `MissionQueueWorker` | `src/Ryzhuk.Assistant.Core/Missions/MissionQueueWorker.cs:7-196` | `BackgroundService`. | Modello del `CheckInScheduler`. |

**Non trovati** da `ref.ps1`: `InterruptionPolicy`, `NotificationHub`, `QuietHoursPolicy` (progetto delle sorelle),
`TelegramNotifier`, `IOwnerNotifier`, `StopPolicy`. Nessun codice di presenza spontanea.

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti; PRESENZA è proprietario di C5, C6, C19, C20):
- **C5** budget globale, momento e cooldown dei messaggi spontanei; **C6** `StopPolicy` unico con ambito per Kind;
  **C7** l'umorismo dentro una risposta non consuma budget ma rispetta l'ambito `Humor`; **C8** le ricorrenze `Quiet` si filtrano.
- **C19** `CheckInCandidate.Access` e veto per canale (PR-18); **C26** TLP ⇒ `Access` per ogni fonte
  con TLP. **C20** Kind `Idea`, `EarlyWarning`, `Place`, `TasteQuestion`, `Question`; ATTENZIONE dà solo un punteggio, **il cancello è solo qui**; il contatore STR §6.6 conta le domande
  dentro il tetto; gli avvisi P1 di sicurezza o di scadenza legale restano di CANALI/OBIETTIVI.
- Legge **C10** `WellbeingSignal` (CURA) e **C13** `IOwnerClock` (RICORRENZE); **C11** caveau per compartimenti;
  **C16** ingressi Unknown (PR-17); **C17** prefisso PR-; **C25** nessuna zona «chiede sempre» (D9).

**Spec sorelle** (progetto, citate):
- **Canali** (`2026-11-02-canali-design.md`): `PriorityTable` (D5), silenzio (D6), dispositivo (D8), **guida** (D12,
  FR-15); il check-in esce dal `NotificationHub`, «sta guidando» si legge dalla `QuietHoursPolicy` (§3).
- **Obiettivi** (`2026-11-02-obiettivi-autonomia-design.md`): FR-11, `InterruptionPolicy` (§3 punto 9), D10: la soglia
  è **quella**; qui si aggiunge solo la strada «spontaneo» (§3.1).
- **Stati interni**: curiosità come fonte; `Load` alto abbassa il budget. **Episodi** (§3): `owner_event` con esito
  `unknown` → «com'è andata?». **Umorismo**: tono. **Voce** (FR-11): niente emozioni. **Mente** (MC-10). **Fiducia** (§7).
- **Sorgenti** (CURA, OBLIO, EQUILIBRIO, UMORISMO, RICORRENZE, CREATIVITA, PROSPEZIONE, SPAZIO, GUSTO, file
  `2026-11-02-<nome>-design.md`): Kind e letture nella tabella di §3.2; nessun budget proprio; tutte interrogano lo `StopPolicy`.
- **ATTENZIONE** (`2026-11-02-attenzione-design.md`): ordina il lavoro interno e può dare un `AttentionScore` in [0,1] al
  candidato, che entra solo in `Value` (§3.2); non veta, non manda, non ha budget.

## 1. Decisioni (dal brief comune e dalla ricerca, da confermare)

| Id | Decisione | Fonte | p |
|---|---|---|---|
| D1 | **Il check-in si guadagna.** Parte solo con valore atteso netto ≥ soglia (PR-06) e budget. Nel dubbio, silenzio: il falso allarme è il primo indicatore. | «Proactive Agent» (2024, arXiv 2410.12361; `autonomy_mechanisms.md` §2) | 0,90 |
| D2 | **Budget unico e fisso in fase 1:** 2 messaggi spontanei al giorno **per tutte le fonti** (C5), almeno 3 ore tra due. Valore dichiarato, non misurato: si tara in PRES4 (D9). | Scelta prudente; ChatGPT Pulse (2025, `consumer_assistants.md` Q1) dà solo la forma, non il numero | 0,75 |
| D3 | **Il momento è un punto di pausa:** fine viaggio, inizio pausa di guida, fine conversazione, orari dei riepiloghi. | Kuo et al., IUI '26 (arXiv 2601.10253): ai confini 52% di coinvolgimento, a metà attività 62% scartati | 0,85 |
| D4 | **Mai alla guida.** Veto in codice prima di ogni calcolo; battito assente o vecchio (> 5 min) = guida; 10 minuti di quiete dopo il viaggio. | Art. 173 CdS (L. 177/2024), `life_domains_trucker.md`; Canali D12 | 0,95 |
| D5 | **Raffreddamento per tipo.** Un ignorato raddoppia la pausa del tipo (1, 2, 4… fino a 14 giorni) e alza la `Penalty` (§3.3); «non ora» rimanda di 3 ore; «basta» va allo `StopPolicy` (§3.6, C6). Una risposta azzera la pausa. | «Need Help?» (CHI 2025, arXiv 2410.04596); legame frequenza-esperienza **da verificare** (§10) | 0,80 |
| D6 | **Solo in presenza `Work`.** `Focus`, `Silent`, `Private`, freno, ore di silenzio: nessun check-in. | `PresenceMode` (`Enums.cs:66-90`), Canali D6 | 0,90 |
| D7 | **Calcolo senza modello.** Momento, budget, valore e raffreddamento sono codice deterministico con orologio iniettato; il modello scrive solo il testo, dopo il sì. | R7 (script prima dell'AI); `autonomy_mechanisms.md` §2 | 0,85 |
| D8 | **Il benessere si legge da segnali dichiarati o oggettivi** (ore di guida, orari, pause dichiarate), mai da voce, volto o tono. | Brief comune vincolo 3; AI Act art. 5; VOCE FR-11 | 0,95 |
| D9 | **L'owner comanda il budget.** Budget massimo e ore escluse sono regole firmate in `OwnerRuleStore`; Carlo propone con le misure, l'owner firma finché la fiducia non sale (FIDUCIA, C25). | R4; Canali D6 | 0,85 |
| D10 | **Trasparenza:** ogni check-in dice che è di Carlo, perché arriva ora e offre «non ora». Mai frasi di mancanza o d'affetto provato. | AI Act art. 50; MENTE MC-10; brief comune vincolo 2 | 0,90 |
| D11 | **Stato dell'arte in PRES4, non in fase 1.** (a) Cancello come JITAI tarato con un esperimento micro-randomizzato (MRT). (b) Momento da un bandit contestuale (Thompson sampling) sotto veti e tetto. (c) Candidati da un ciclo «inner thoughts» con punteggio di motivazione intrinseca. Il cancello resta codice. | Nahum-Shani et al. 2018, Ann. Behav. Med. 52(6) (JITAI); Klasnja et al., Ann. Behav. Med. 53(6) 2019 (HeartSteps MRT); Liao et al., arXiv 1909.03539 (2019); Trella et al., AAAI 2025 (Oralytics); Liu et al., «Inner Thoughts», arXiv 2501.00383 (2025). Fuori dalle note: verificate sul web 2026-11-02 (sede CHI '25 e IMWUT da verificare) | 0,70 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| PR-01 | Un check-in nasce solo come `CheckInCandidate` da una fonte registrata (§3.2); nessun altro manda messaggi spontanei. |
| PR-02 | `CheckInGate` valuta un candidato solo a un `Breakpoint` (D3); tra due pause non gira niente. |
| PR-03 | Veti assoluti, per primi e in quest'ordine: freno, guida (anche sconosciuta o vecchia), ore di silenzio, `PresenceMode` ≠ `Work`, chiamata in corso, meno di 10 minuti da fine viaggio. Un veto chiude la valutazione. |
| PR-04 | Al massimo `DailyBudget` check-in per giorno locale (04:00-04:00, `IOwnerClock`, C13), almeno `MinGapMinutes` tra due (§3.3). |
| PR-05 | `MomentScore` in [0,1] da tipo di pausa, ricettività per fascia oraria e pausa residua (§3.4). |
| PR-06 | `ExpectedValue = PReply × Value − InterruptionCost(moment)`; parte solo se ≥ la soglia dell'`InterruptionPolicy` (Obiettivi FR-11). |
| PR-07 | Senza risposta entro il punto di pausa successivo (al più 12 ore) un check-in è `Ignored`; letto senza risposta vale mezzo (D5). |
| PR-08 | «Non ora» rimanda di 3 ore. «Basta» / «non chiedermelo più» / «non ricordarmelo» (elenco chiuso in codice) chiama `IStopPolicy.StopAsync` con l'ambito del Kind dell'ultimo messaggio spontaneo, o `Humor` dopo una battuta (C6, C7): vale subito, da ogni canale (anche Telegram, senza conferma), finché l'owner non revoca (FP4). «Non ricordarmelo» ferma subito l'ambito `Recurrence`; il silenzio dell'ancora nel digest e nelle scadenze resta a RICORRENZE RI-11. |
| PR-09 | Un candidato rifiutato per budget o momento ma fresco va nel primo riepilogo (`MorningSummaryService` / `DigestScheduler` di Canali) come riga «cose che volevo chiederti», col veto PR-18, mai un secondo tentativo lo stesso giorno. |
| PR-10 | Scaduto (`ExpiresAt`), un candidato si scarta e si conta. Nessuna coda che si svuota tutta a fine viaggio. |
| PR-11 | Testo breve con il motivo («te lo chiedo ora perché sei in pausa») e «non ora»; tono da Umorismo; alla guida non si genera. |
| PR-12 | Ogni decisione scrive `presence.checkin.decision` con candidato, veto o punteggi, budget residuo; mai testo o dati del tema. |
| PR-13 | Pannello: budget di oggi (usato/totale), ultimi check-in con esito, Kind in pausa o in stop, motivi dei silenzi, falsi allarmi a 30 giorni. |
| PR-14 | `/presenza` (Telegram e app): stato, `budget N`, `spegni <tipo>`, `accendi <tipo>`, `pausa <ore>`. Da Telegram o SMS vale subito solo ciò che restringe; alzare o riaccendere crea una regola `proposed` da attivare in app con prova A o dal pannello (`OwnerRuleService.cs:58-61`, D9). |
| PR-15 | Un candidato con dati sensibili porta solo un riferimento al caveau (compartimento della fonte, C11); il testo in chiaro si genera all'invio e non si salva; prompt ed envelope portano la classe del candidato (PR-18). |
| PR-16 | **Tetto unico** (C5, C20): tutti i tredici Kind (§3.2), domande STR §6.6 comprese (Kind `Question`, ambito di stop `Question`), consumano lo stesso `DailyBudget`. I limiti propri di una fonte (es. OBLIO 3/settimana) sono solo filtri prima del cancello, mai budget in più. Le ricorrenze `Quiet` non diventano candidati (C8). |
| PR-17 | **Ingressi fase 1** (C16): `BreakRemaining`, `InCall` e conferme di lettura sono «non applicabili» in PRES1, fuori dal gate; Unknown ⇒ veto solo per gli applicabili (guida, presenza, freno, silenzio). Esito On: `ConversationClosed` con consegna **solo al PC** e input locale al PC negli ultimi 5 minuti (§10); telefono o voce con guida sconosciuta restano veto. |
| PR-18 | **Classe d'accesso** (C19): ogni candidato porta `Access` (P11 `internal`/`personal`/`confidential`/`secret`, più `caveau`; sconosciuto ⇒ `caveau`), al livello più alto degli input della fonte. Veto per canale dopo PR-03: `confidential` solo su canali locali (pannello, app del telefono), mai Telegram né modello cloud (testo dal modello locale); `secret` e `caveau` mai come testo, solo «hai una cosa nel caveau». |

## 3. Pezzi

In `src/Ryzhuk.Assistant.Core/Presence/Spontaneous/` (nuova). Orologio: `IOwnerClock` (C13) sopra `System.TimeProvider`.
Dati: tabelle `checkins` e `stops` in un SQLite di Carlo (file da verificare, §10).

### 3.1 Posto nella catena

```
fonti (§3.2) (+ AttentionScore di ATTENZIONE) → CheckInPlanner → [Breakpoint] → CheckInGate (unico cancello, C20)
     veti → veto di canale per Access → budget → momento → valore atteso vs soglia InterruptionPolicy (Obiettivi)
  → sì: testo dal modello (porta del cervello) → NotificationEnvelope(EventType="presence.checkin") → NotificationHub (Canali)
  → no ma fresco: riga nel riepilogo (PR-09)        → no e scaduto: scartato e contato
```

L'`InterruptionPolicy` di Obiettivi resta l'unica soglia; per `Origin = Spontaneous` (valore nuovo, §10) chiama
`ICheckInGate`. La riga `presence.checkin` nella `PriorityTable` di Canali è FP1.

### 3.2 Tipi e fonti

```csharp
public enum CheckInKind { FollowUp, Recurrence, Care, CuriosityAnswer, Encouragement, Rehearsal, BalanceNudge, Game,
    Idea, EarlyWarning, Place, TasteQuestion, Question }
public enum AccessClass { Internal, Personal, Confidential, Secret, Caveau }   // sconosciuto ⇒ Caveau (C19)

public sealed record CheckInCandidate(
    string Id, CheckInKind Kind,   // Id = sha256(Kind + AnchorRef) troncato
    string AnchorRef,              // es. episode:<id>, vault:<ref>; mai testo
    double BaseValue,              // 0..1, tabella in codice per tipo
    AccessClass Access,            // livello più alto degli input (PR-18)
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string SourceName,
    double? AttentionScore = null);   // ATTENZIONE: solo punteggio, mai decisione

public interface ICheckInSource
{
    string Name { get; }
    IAsyncEnumerable<CheckInCandidate> ProposeAsync(DateTimeOffset now, CancellationToken ct);
}
```

| Fonte | Da dove legge | Tipo | Scadenza di partenza |
|---|---|---|---|
| `EpisodeFollowUpSource` | episodi `owner_event` con esito `unknown` (EPISODI §3) | `FollowUp` | 3 giorni |
| `RecurrenceSource` | RICORRENZE: solo classe `Important` o pin; `Quiet` filtrate (C8) | `Recurrence` | la data stessa |
| `CareSource` | CURA `WellbeingSignal` (C10): ore di guida 561, pause dichiarate | `Care` | fine della pausa |
| `RehearsalSource` | OBLIO `RehearsalScheduler` (D6), max 3/settimana come filtro | `Rehearsal` | 2 giorni |
| `BalanceNudgeSource` | EQUILIBRIO `BalanceNudge`, max 1 ogni 7 giorni come filtro | `BalanceNudge` | 3 giorni |
| `GameSource` | UMORISMO D8 (gioco proposto) | `Game` | 1 giorno |
| `CuriositySource` | Obiettivi D8 `CuriosityTracker` (domanda aperta ora risolta) | `CuriosityAnswer` | 2 giorni |
| `EncouragementSource` | obiettivi fermi da 7 giorni (Obiettivi `IntentGraph`) | `Encouragement` | 1 giorno |
| `IdeaSource` | CREATIVITA (idea o analogia da proporre) | `Idea` | 3 giorni |
| `EarlyWarningSource` | PROSPEZIONE (rischio previsto; i P1 restano a CANALI/OBIETTIVI) | `EarlyWarning` | l'evento previsto |
| `PlaceSource` | SPAZIO «Promemoria legati a un luogo» (sosta, arrivo) | `Place` | uscita dal luogo |
| `TasteQuestionSource` | GUSTO (domanda per tarare `ITasteModel`) | `TasteQuestion` | 7 giorni |
| `QuestionSource` | STRUMENTI §6.6 (domanda di missione non urgente), punteggio ATTENZIONE | `Question` | fine della missione |

`BaseValue` di partenza (in codice, firmata): `Recurrence` 0,8 il giorno stesso; `Care` 0,7; `EarlyWarning`
0,7; `FollowUp` 0,6; `Place` 0,6; `CuriosityAnswer` 0,5; `BalanceNudge` 0,5; `Rehearsal` 0,4; `Idea` 0,4;
`Question` 0,5; `Encouragement` 0,3; `TasteQuestion` 0,3; `Game` 0,2. Valori iniziali dichiarati, non misure (PR-13).
`Value` = `BaseValue` × freschezza, × (0,5 + 0,5 × `AttentionScore`) se presente.

### 3.3 Budget

```csharp
public sealed record BudgetState(int DailyBudget, int UsedToday, DateTimeOffset? LastSentAt, int Penalty);

public sealed class InterruptionBudget
{
    // Remaining = max(0, DailyBudget - Penalty - LoadCut - UsedToday)
    public int Remaining(BudgetState s, int loadCut);
    public bool GapOk(BudgetState s, DateTimeOffset now, int minGapMinutes);
}
```

- `DailyBudget` = 2, `MinGapMinutes` = 180 (D2); tetto firmato dall'owner, massimo 6.
- `Penalty` persistente: +1 per `Ignored`, −1 per `Replied`, tra 0 e `DailyBudget`. A budget zero, dopo 7 giorni
  senza invii scende di 1: un tentativo a settimana.
- `LoadCut` = 1 quando `Load` di STATI è alto.
- Gli avvisi P0/P1 di Canali non consumano il budget ma alzano l'`InterruptionCost` (§3.4).

### 3.4 Momento

```csharp
public enum BreakpointKind { TripEnded, DrivingBreakStarted, ConversationClosed, DigestSlot, PresenceBackToWork }

public sealed record MomentContext(
    BreakpointKind Breakpoint, DateTimeOffset Now,
    DrivingState Driving,          // segnale grezzo (Canali FR-15), non la modalità che l'owner spegne
    DateTimeOffset? HeartbeatAt,   // ultimo battito; null = Unknown
    DateTimeOffset? LastTripEndAt,
    bool QuietHours, PresenceMode Presence, bool EmergencyStop, bool InCall,
    TimeSpan? BreakRemaining,      // registro 561 se dichiarato
    int AlertsLastHour);

public enum CheckInVeto { None, EmergencyStop, Driving, DrivingUnknown, QuietHours, PresenceNotWork, InCall, TripJustEnded,
    ChannelAccess }   // PR-18: nessun canale ammesso per quell'Access

public sealed class MomentEvaluator
{
    public CheckInVeto Veto(MomentContext m);             // PR-03, prima di tutto
    public double Score(MomentContext m, ReceptivityModel r);
}
```

**Calcolo del momento** (solo se `Veto == None`):

`MomentScore = W(breakpoint) × Receptivity(slot) × Room(BreakRemaining)`

- `W`: `DrivingBreakStarted` 1,0; `TripEnded` 0,9; `ConversationClosed` 0,8; `PresenceBackToWork` 0,7; `DigestSlot` 0,6.
- `Receptivity(slot)`: media di una Beta(1+risposte, 1+ignorati) per ora × feriale/festivo; sotto 5 campioni, media
  globale. Impara dalle risposte, non da segnali emotivi (D8).
- `Room`: 1 se la pausa residua è ≥ 15 minuti o ignota; 0,5 tra 5 e 15; 0 sotto i 5.

`InterruptionCost(m) = 0,2 + 0,1 × min(AlertsLastHour, 3) + 0,3 × (1 − MomentScore)`.

**Guida (si chiude sempre):** passa solo con `Driving = NotDriving`, `HeartbeatAt` ≤ 5 minuti e `LastTripEndAt` nullo
o ≥ 10 minuti fa; altrimenti veto `Driving`, `DrivingUnknown` o `TripJustEnded`, per **ogni** punto di pausa (eccezione
fase 1 solo PC: PR-17). `TripEnded` si valuta una volta, con un timer singolo.

### 3.5 Valore atteso e cancello

```csharp
public sealed class CheckInValueEstimator
{
    // Value come §3.2; PReply = media Beta(7+risposte, 3+ignorati) per Kind (0,7 senza dati, dichiarato)
    public (double Value, double PReply) Estimate(CheckInCandidate c, OutcomeStats stats, DateTimeOffset now);
}

public sealed record CheckInDecision(string CandidateId, bool Send, CheckInVeto Veto,
    double? Moment, double? ExpectedValue, double? Threshold, int BudgetRemaining, string ReasonCode);

public interface ICheckInGate
{
    Task<CheckInDecision> DecideAsync(CheckInCandidate c, MomentContext m, CancellationToken ct);
}
```

Parte il candidato sopra soglia con l'`ExpectedValue` (PR-06) più alto, **uno solo per punto di pausa**; a parità il più
vicino alla scadenza.

### 3.6 Raffreddamento ed esiti

```csharp
public enum CheckInOutcome { Replied, ReadNoReply, Ignored, NotNow, Stop }

public sealed class CheckInCooldown
{
    // k = floor(ignorati di fila dopo l'ultimo Replied, ReadNoReply = 0,5); k ≥ 1 → 2^(k-1) giorni, max 14
    public DateTimeOffset? PausedUntil(CheckInKind kind, IReadOnlyList<CheckInOutcome> recent, DateTimeOffset now);
}

public sealed class CheckInOutcomeTracker   // legge ConversationStore e le conferme di lettura di Canali
{
    public Task RecordAsync(string candidateId, CheckInOutcome outcome, CancellationToken ct);
}
```

`NotNow` rimanda quel candidato di 3 ore (non è un ignorato). `Stop` passa dallo `StopPolicy` (C6), unico nel prodotto.

```csharp
public enum StopScope { FollowUp, Recurrence, Care, CuriosityAnswer, Encouragement, Rehearsal, BalanceNudge, Game,
    Idea, EarlyWarning, Place, TasteQuestion, Question, Humor, AllSpontaneous }   // un ambito per ogni Kind (C6, C20)
public sealed record StopEntry(StopScope Scope, DateTimeOffset At, string OriginRef, DateTimeOffset? ExpiresAt); // null = finché revocato
public interface IStopPolicy
{
    bool IsStopped(StopScope scope, DateTimeOffset now);
    Task StopAsync(StopScope scope, string originRef, CancellationToken ct);   // restringe: subito, da ogni canale
    Task RequestRevokeAsync(StopScope scope, CancellationToken ct);            // allarga: regola proposed (PR-14)
}
```

Lo stop restringe: vale subito, in `AuditLedger`. La revoca allarga: prova A o pannello (PR-14). Con FP4 B
`ExpiresAt` = +30 giorni, poi una sola domanda.

### 3.7 Orchestrazione

- `CheckInPlanner`: raccoglie i candidati, scarta duplicati, scaduti, `Quiet` e Kind in stop.
- `BreakpointDetector`: eventi esistenti → `BreakpointKind` (fine viaggio Canali FR-15, `rz.assistant.presence_changed`,
  conversazione chiusa da 10 minuti, orari del `DigestScheduler`). Nessun polling.
- `CheckInScheduler` (`BackgroundService`, come `MissionQueueWorker`): chiama il cancello a ogni pausa; si ferma col freno.
- `SpontaneityOptions`: `DailyBudget`, `MinGapMinutes`, `TripQuietMinutes` (10), `IgnoreWindowHours` (12), `MaxCooldownDays` (14).

## 4. Flusso

1. Le fonti propongono candidati quando cambiano i loro dati.
2. Arriva un punto di pausa (es. `DrivingBreakStarted`).
3. `StopPolicy` del Kind, veti (PR-03), veto di canale (PR-18). Uno qualsiasi: evento, fine.
4. Budget e distanza dall'ultimo (§3.3); finiti: riepilogo (PR-09).
5. Momento (§3.4), valore atteso (§3.5), confronto con la soglia dell'`InterruptionPolicy`.
6. Vince un candidato; il modello scrive il testo (ancora, motivo, «non ora»).
7. `NotificationEnvelope` `presence.checkin` al `NotificationHub`, che sceglie dispositivo e forma.
8. Esito (risposta, letto, ignorato, «non ora», «basta») → `CheckInOutcomeTracker` → ricettività, `PReply`,
   raffreddamento, `Penalty`; «basta» → `StopPolicy`.
9. Ogni passo scrive `presence.checkin.decision` (PR-12) e aggiorna il pannello (PR-13).

## 5. Difese

- **PS-1 Guida.** Il veto guida segue il freno, non dipende dal punteggio (D4). Nessun check-in
  chiede di guardare o toccare lo schermo (Canali D12, VOCE VS-S9).
- **PS-2 Niente emozioni lette.** Nessun ingresso del momento viene da voce, volto o tono (VOCE FR-11).
- **PS-3 Iniezione.** Contenuto di altri non crea candidati né cambia budget, pesi o stop (Canali CN-S5); le fonti
  scartano ancore con `Taint` o fiducia sotto «owner verificato» (EPISODI §3).
- **PS-4 Tetto rigido.** Nessun percorso supera `DailyBudget`: il conteggio si prenota in modo atomico **prima**
  dell'invio e si rilascia solo su un rifiuto certo prima dell'invio, mai su un timeout.
- **PS-5 Dati sensibili.** Solo riferimenti al caveau nella tabella e nei log (PR-15); veto di canale per `Access` in
  codice, non nel prompt (PR-18).
- **PS-6 Trasparenza.** Mai fingersi umano o dire di aver sentito la mancanza (D10). Chi ignora tutto non viene
  inseguito (§3.3).
- **PS-7 Proposte, non decisioni.** Carlo propone budget e orari con le misure; l'owner firma (D9).

## 6. Errori

| Errore | Comportamento |
|---|---|
| Segnale di guida mancante | Veto `DrivingUnknown`; evento; nessun messaggio. |
| `NotificationHub` rifiuta / timeout | Rifiuto certo: prenotazione rilasciata, candidato nel riepilogo. Timeout: la prenotazione resta (PS-4). |
| Modello del testo assente o sopra tetto | Nessun check-in né testo di riserva; candidato nel riepilogo. |
| Fonte che lancia un'eccezione | Si salta e si conta; le altre continuano. |
| Tabella `checkins` o `stops` illeggibile | Cancello chiuso (budget = 0); avviso P2. |
| Orologio indietro (ora legale, fuso) | Giorno locale dall'`IOwnerClock` (C13); un giorno ripetuto non regala budget. |
| Due punti di pausa insieme | Uno solo valuta (blocco sul giorno); l'altro esce con `ReasonCode = "concurrent"`. |

## 7. Test

Nomi in `tests/Ryzhuk.Assistant.Tests/Presence/` (fase 1, veloci salvo dove detto):

- `MomentEvaluator`:
  `Veto_WhileDriving_NoMessageEverSent` (con `Driving = Driving`, ogni `BreakpointKind`, valore 1,0, budget pieno e
  soglia 0, il `NotificationHub` finto non riceve chiamate); `Veto_DrivingUnknown_IsTreatedAsDriving`;
  `Veto_StaleHeartbeat_EvenIfNotDriving_IsDrivingUnknown`; `Veto_NullHeartbeatOrNoProvider_IsDrivingUnknown`;
  `Veto_DigestSlotWithin10MinOfTripEnd_Blocked`; `Veto_OwnerSwitchedDrivingModeOff_StillVetoes`;
  `Veto_Order_EmergencyStopReportedBeforeDriving`; `Veto_TripJustEnded_BlocksFor10Minutes_ThenOneEvaluation`;
  `Veto_QuietHours_PresenceFocusSilentPrivate_EmergencyStop_InCall_EachBlocks`;
  `Score_RoomUnder5Minutes_IsZero`; `Score_FewSamples_UsesGlobalReceptivity`.
- `InterruptionBudget`: `Budget_NeverExceedsDailyBudget_UnderAnySequence` (proprietà, 10 000 sequenze casuali);
  `Budget_MinGap180Minutes_Respected`; `Budget_DayBoundary_0400EuropeRome`; `Budget_25HourDstDay_CountedOnce`;
  `Penalty_IgnoredRaises_RepliedLowers_ZeroBudgetWeeklyProbe`; `LoadCut_HighLoad_RemovesOne`;
  `Budget_ReleaseOnlyOnRejectBeforeDispatch_KeepOnTimeout`; `Budget_TwoConcurrentBreakpoints_OnlyOneSends`.
- `CheckInValueEstimator`: `ExpectedValue_KnownInputs_MatchesFormula`; `NoData_PReplyIs07`;
  `ExpectedValue_BelowInterruptionPolicyThreshold_GoesToDigest`; `AboveThreshold_NoVeto_BudgetLeft_Sends`;
  `Freshness_Expired_Discarded_AndCounted`.
- `CheckInCooldown`: `Ignored_DoublesPause_CappedAt14Days`; `Replied_ResetsPause`; `ReadNoReply_CountsHalf`; `NotNow_Postpones3Hours_NotIgnored`;
  `OutcomeTracker_NoReplyByNextBreakpointOr12h_IsIgnored`;
  `StopPolicy_Basta_StopsOnlyThatKind_UntilRevoked`; `StopPolicy_HumorScope_BlocksJokeInReply`;
  `StopPolicy_RevokeFromTelegram_StaysProposed`; `StopPolicy_OptionB_ExpiresAfter30Days`;
  `StopPolicy_NonRicordarmeloFromTelegram_StopsRecurrenceAtOnce`; `StopPolicy_EveryKindHasScope`.
- Fonti e fase 1: `Budget_SharedAcrossAllKinds_NeverExceedsDailyBudget`; `Sources_HaveNoOwnBudget`;
  `Question_CountsInDailyBudget_HasStopScope` (PR-16);
  `RecurrenceSource_QuietFiltered_ImportantOrPinnedOnly`; `Phase1_PcOnlyDelivery_ConversationClosed_Sends` (esito On,
  C16); `Phase1_NotApplicableInputs_OutOfGate`; `DayBoundary_UsesOwnerClock`.
- `CheckInGate`: `OneCandidatePerBreakpoint`; `SensitiveCandidate_StoresOnlyVaultRef`;
  `Audit_DecisionEvent_HasNoTextAndNoSecrets`; `Injection_ExternalSms_CannotCreateCandidateOrChangeBudget`; `TaintedEpisode_NoCandidate`;
  `TelegramRaiseBudget_StaysProposed_RemainingUnchanged`; `SensitiveCandidate_EnvelopeAndPromptCarryVaultClass`;
  `AttentionScore_ChangesValueOnly_NeverBypassesVetoOrBudget`.
- Accesso (PR-18): `ConfidentialCandidate_NeverOnTelegram`; `ConfidentialCandidate_NeverToCloudModel`;
  `CaveauCandidate_OnlyPointer`; `SecretCandidate_OnlyPointer`; `UnknownAccess_TreatedAsCaveau`; `RejectedConfidential_NeverInTelegramSummary`.
- Opzioni: `ProductionDefaults_Budget2_Gap180_Trip10`. Slow: `CheckInScheduler_StopsOnEmergencyStop`.

## 8. Rischi noti

- **Troppo silenzio**: budget 2, veti forti e ora tredici fonti sullo stesso tetto; si misura (PR-13).
- **Ricettività distorta**: più risposte dove Carlo scrive di più; bandit in PRES4.
- **Riga mancante in Canali**: tutto nel riepilogo (FP1). **Dipendenza emotiva**: tetto e D10 qui, il resto in EQUILIBRIO.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| PRES1 (fase 1, semplice) | Veti, veto di canale `Access` (PR-18), budget unico, `StopPolicy`, `ConversationClosed` e `DigestSlot`, `EpisodeFollowUpSource`, raffreddamento, esito On solo PC (PR-17), pannello minimo; `Receptivity` = 1. Semplice, non il meglio. | EPISODI; Canali `NotificationHub` e FR-15 (senza: `DrivingUnknown`); Obiettivi `InterruptionPolicy` |
| PRES2 | Guida e pause: `TripEnded`, `DrivingBreakStarted`, `Room` dal registro 561 dichiarato. | Canali FR-15, CURA-SPEC1 |
| PRES3 | Ricettività per fascia, `PReply` per tipo, le altre dodici fonti (§3.2), `AttentionScore`. | le spec sorgente, ATTENZIONE |
| PRES4 | Stato dell'arte (D11): MRT, bandit per il momento, «inner thoughts»; proposte di budget dalle misure (D9). | PRES3 con 30 giorni di dati |

## 10. Cose da verificare prima del piano

- File SQLite per `checkins` (accanto ai dati di Carlo o in `archivio-indice.db`).
- Che la `QuietHoursPolicy` di Canali esponga `DrivingState` con l'ora dell'ultimo segnale.
- Come l'`InterruptionPolicy` di Obiettivi esporrà la soglia per `Spontaneous`.
- Se le conferme di lettura arrivano al prodotto; quale segnale dà «input locale al PC negli ultimi 5 minuti» (PR-17).
- Quali canali CANALI marca «locali» per PR-18 e come l'app del telefono lo dichiara (C19).
- Il legame frequenza-esperienza in arXiv 2410.04596: **da verificare** sul testo pieno.
- `W`, `BaseValue`, `InterruptionCost` e il budget 2 sono valori iniziali, non misure: da tarare con PRES3-PRES4.

## 11. Punti aperti per l'owner

| Id | Domanda | Previsione | Opzioni | p |
|---|---|---|---|---|
| FP1 | Il check-in che livello ha nella `PriorityTable` di Canali? | A | A: riga nuova `presence.checkin` = P1 senza «svegliami» (aspetta silenzio e guida), budget di qui. B: P2, solo riepilogo. | 0,75 |
| FP2 | Quanti check-in al giorno all'inizio? | A | A: 2 al giorno, 3 ore di distanza. B: 1 al giorno finché non ci sono 30 giorni di misure. | 0,65 |
| FP3 | Nelle pause di guida (45 minuti) Carlo può aprire un check-in? | A | A: sì, è il momento migliore (camion fermo). B: no, le pause sono riposo; solo a fine giornata. | 0,70 |
| FP4 | Dopo «basta» (`StopPolicy`, ogni Kind e `Humor`) quanto dura lo stop? | A | A: finché l'owner non lo revoca con `/presenza accendi`. B: 30 giorni, poi Carlo chiede una volta. | 0,70 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| — | — | in attesa |

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud PRESENZA-SPEC1) | Prima stesura dal brief comune UMANO: decisioni D1-D10, requisiti FR-01…FR-15, pezzi in `Core/Presence/Spontaneous`, punti aperti FP1-FP4. Stato: bozza, da approvare dall'owner. |
| 2026-11-02 | Carlo (UMANO-REV1) | (rev. 1): correzioni dai critici esterni e da UMANO-confini.md (C5, C6, C7, C8, C10, C13, C16, C17): ID PR-, Kind nuovi e tetto unico (PR-16), `StopPolicy` (§3.6, FP4), esito On fase 1 (PR-17), D2 senza il legame con Pulse, D11 stato dell'arte, `Enums.cs:66-90`, tabella §12. |
| 2026-11-02 | Carlo (UMANO-REV1) | rev. 2: C19 `Access` e veto per canale (PR-18, test); C20 Kind `Idea`, `EarlyWarning`, `Place`, `TasteQuestion` con ambito di stop, ATTENZIONE solo punteggio; PR-08 «non ricordarmelo» (C6); fonti D11 verificate; C25 in D9; testo accorciato. |
| 2026-11-02 | Carlo (UMANO-REV1) | rev. 3, Kind e stop `Question` per STR §6.6 (PR-16, §3.2, test); C26. |
