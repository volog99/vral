# MODALITA-GUIDA — cosa Carlo dice e chiede col mezzo in marcia

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud MODALITA-GUIDA-SPEC1) |

L'owner fa l'autista e parla con Carlo soprattutto dal telefono (VOC D10). Questa spec decide che cosa succede quando
il mezzo è in marcia: un solo stato di guida (`IDrivingState`, proprietario per L1), quattro modi di presenza applicati
a **tutti** i canali (attivo, silenzioso, guida, notte; ex #47), i messaggi su Android Auto con `MessagingStyle`, e la
regola OD5 sulle approvazioni. Niente schermo, niente letture, niente conferme lunghe. È un **cancello sul canale**, non una sorgente e non un budget (L1, C5).

## Rapporti con codice e spec esistenti

**Codice** (`ref.ps1`, base `2bb8cf5a`):

| Simbolo | File:riga | Oggi | Qui |
|---|---|---|---|
| `PresenceMode` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:66-90` | Work/Focus/Silent/Private, «NOT YET ENFORCED» | riusato: `Active` = `Work`, `Quiet` = `Silent`; nessun valore nuovo nell'enum |
| `ConfigDto.PresenceMode` | `src/Ryzhuk.Assistant.Contracts/ConfigDto.cs:23-27` | stringa di configurazione | resta la scelta manuale dell'owner |
| `RiskClass` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:122-140` | G0-G4 | «livelli più bassi» di OD5 = G0 e G1 |
| `ApprovalsService` | `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521` (`ApproveAsync` :192, `Deny` :273) | coda delle approvazioni | `ApproveAsync` chiama `IDrivingApprovalGuard` prima di eseguire (GUI-16) |

**Non trovati**: `IDrivingState`, `QuietHoursPolicy`, `StopPolicy`, `EmergencyStopService`, `IOwnerClock`
(C13); in `android/` niente `IN_VEHICLE` né `MessagingStyle`. Tutto §3 è nuovo.

**Spec** (citate per ID, L27; progetto, non prova): **CAN** (CANALI-SPEC1): CAN D5 livelli P0-P3 e `PriorityTable`,
CAN D6 ore di silenzio e `QuietHoursPolicy`, CAN D12 e FR-15 modalità guida; GUI non ridefinisce né P0 né le ore di silenzio. **VOC** (VOCE-SPEC1): VOC D10 telefono
primo dispositivo, VOC D12 e FR-6 la voce non dà identità, FR-11, VS-S9, VP-16 `PhoneVoiceLink`. **PRE**: PRE D4 «mai
alla guida», PR-03 veti, §3.4 `MomentContext.Driving`; C5, C6 `StopPolicy`, C19. **CUR**: CUR D2 ore 561/2006 (L2),
CUR D4 nulla da guardare. **VER** (CASA-SPEC1): L0-L3. **SEN** (L14) microfono; **STP** (L10) stop; **FID** (C25).

**Righe dei confini:** possiede L1 (`IDrivingState`) e L35 (`ISafetyAlertLane`); usa L2, L10, L14 (`ISensorGate`), L24,
L28 (OD5), L29 (art. 173 è legge), L30; C5, C6, C13, C19, C25.

## 1. Decisioni

`OD5` è la decisione dell'owner (L28); `GUI-Dn` sono le decisioni di questa spec.

| ID | Decisione | Perché / fonte | p |
|---|---|---|---|
| GUI-D1 | **Un solo stato di guida.** `IDrivingState` fonde i segnali del telefono (attività `IN_VEHICLE`, Android Auto collegato, Bluetooth del mezzo) nello stato grezzo `Unknown`, `NotDriving`, `Driving`. Segnale assente o vecchio di oltre 5 minuti = `Unknown`, che dà `Current = Driving` (PRE D4). Le altre spec chiamano solo `AllowsChannel` (L1). | CAN FR-15; PRE D4; L1 | 0,90 |
| GUI-D2 | **Quattro modi effettivi per tutti i canali:** attivo, silenzioso, guida, notte. `DrivingMode Current` si calcola da `PresenceMode`, stato grezzo e `QuietHoursPolicy` con una precedenza fissa (§3.2); guida vince su tutto tranne lo stop d'emergenza. `Focus` e `Private` (RFC-020) si sommano. | ex #47; `Enums.cs:66-90`; CAN D6 | 0,85 |
| GUI-D3 | **OD5 applicato.** In marcia **ogni approvazione è rimandata alla sosta**. Dalla fase 3 (GUI3), solo dopo la prova di §9, la voce può approvare i livelli più bassi (`RiskClass` G0 e G1, identità L0). Mai G2-G4 né azioni che chiedono L1 o più (la voce non dà identità, VOC D12). | OD5 (owner 2026-11-02, L28); L. 177/2024 | 0,90 |
| GUI-D4 | **Android Auto solo tramite `MessagingStyle`**, con le azioni «rispondi» (`RemoteInput`, senza interfaccia) e «segna come letto». La risposta dettata diventa un messaggio di chat, **mai** un'approvazione, in nessuna fase (GUI-11). | Android for Cars, messaging (doc. ufficiale) | 0,85 |
| GUI-D5 | **Voce breve, un turno.** In marcia Carlo parla solo per P0 (CAN D12) o per rispondere all'owner che ha parlato per primo; frasi brevi, registro formale e neutro, nessun tema personale, nessuna domanda aperta. Un'approvazione vocale (fase 3) è una sola domanda sì/no. | Monk et al. 2026; Dittrich, Ko, Rieger 2025 (da verificare) | 0,75 |
| GUI-D6 | **Cancello, non budget.** GUI non emette candidati e non ha tetti: trattiene e rilascia. Il rimandato va al riepilogo di fine viaggio di CAN e, per i check-in, ai punti di pausa di PRE. | L1; C5 | 0,90 |
| GUI-D7 | **Sosta = fermo confermato**, non «velocità zero per un attimo»: `NotDriving` (prova positiva di fermo, §3.1) da `StopConfirmMinutes` (parametro di prodotto); l'inizio pausa del registro 561 di CUR vale solo **insieme** a quello, mai da solo (CUR lo riempie anche a voce). Al semaforo resta guida. | CUR D2 (L2); L. 177/2024, vedi §10 | 0,80 |
| GUI-D8 | **La corsia di sicurezza resta aperta durante lo stop d'emergenza.** `ISafetyAlertLane` (L35) informa e non agisce: lo stop (STP, L10) blocca le azioni, non l'avviso di STP che lo conferma né un divieto imminente di DIV. | L35; L10 | 0,85 |

## 2. Requisiti

| ID | Requisito |
|---|---|
| GUI-01 | `IDrivingState` è l'unica fonte dello stato di guida; CAN, PRE, VOC, CUR e le altre chiamano solo `AllowsChannel(ChannelKind, Urgency)` (L1); `Snapshot` (grezzo) lo usa solo GUI. |
| GUI-02 | Stato grezzo `Unknown` (nessun battito da 5 minuti, segnali discordanti, app chiusa) dà `Current = Driving` per ogni cancello. |
| GUI-03 | `Current` segue la precedenza di §3.2; ogni cambio emette `Changed` con `DrivingModeChanged` e scrive un evento (senza posizione). |
| GUI-04 | In guida nessun canale (Telegram, pannello, notifiche del telefono, Android Auto, voce) riceve contenuti diversi da P0, salvo la risposta breve a una domanda dell'owner (GUI-D5). |
| GUI-05 | In modo guida ogni richiesta d'approvazione va in `DeferredQueue` con stato `HeldForStop`; niente testo, pulsanti o suono. |
| GUI-06 | Alla sosta confermata (GUI-D7) le richieste trattenute arrivano come un solo riepilogo, col canale scelto da CAN D8, e solo allora si possono approvare. |
| GUI-07 | Una richiesta che scade mentre è trattenuta non si approva da sola: diventa `Expired` e l'owner la ritrova nel riepilogo. |
| GUI-08 | Fase 3: approvazione vocale in marcia solo se `VoiceDrivingApprovals` è acceso, `RiskClass` ∈ {G0, G1}, identità richiesta L0, la prova di §9 è superata e registrata e SEN concede il microfono con `ISensorGate.AcquireAsync(SensorKind.Microphone, purpose)` (L14). Ogni altra condizione, compreso un `SensorLease` nullo, ⇒ GUI-05. |
| GUI-09 | Un'approvazione vocale è una sola domanda di al massimo `MaxPromptWords` parole e una risposta sì/no; dubbio di riconoscimento, «ripeti», silenzio o seconda voce ⇒ rimandata alla sosta; il `SensorLease` (L14) si rilascia subito dopo la risposta. |
| GUI-10 | Su Android Auto solo notifiche `MessagingStyle` con azione «rispondi» (`SEMANTIC_ACTION_REPLY`, `setShowsUserInterface(false)`, un solo `RemoteInput`) e «segna come letto». |
| GUI-11 | Il testo di una risposta da Android Auto entra come messaggio di chat dell'owner con origine `car`, sempre a livello d'identità L0 qualunque sia la sessione VER aperta; in **nessuna fase** approva nulla (può dettarlo un passeggero, senza filtro del parlante). |
| GUI-12 | Override «sono passeggero» (CAN FR-15): solo a sosta, vale fino alla fine del viaggio successivo, scrive un evento. Allenta solo `AllowsChannel` per i canali testo da `Urgency.Normal` in su (§3.2); **non** cambia `DrivingSnapshot.State` (grezzo), **non** apre `Urgency.Low` (i check-in di PRE restano vietati) e **non** sblocca alcuna approvazione: con stato grezzo `Driving` o `Unknown` ogni approvazione resta `HoldForStop` (OD5). |
| GUI-13 | Modo notte: le ore di silenzio sono di CAN D6; GUI le legge, non le ridefinisce. |
| GUI-14 | Il «basta» detto in guida va allo `StopPolicy` di PRE (C6); lo stop d'emergenza resta di STP (L10) e vince su tutto. |
| GUI-15 | Classe d'accesso (C19): con stato **grezzo** `Driving` o `Unknown` (anche con l'override) nessun canale che si sente o si vede in cabina (voce, testo `MessagingStyle` che Android Auto legge, notifiche del telefono) porta `confidential`, `secret` o `caveau`, anche se P0 o risposta all'owner: solo il testo fisso dell'allarme o «ti dico alla sosta». `Access` mancante o sconosciuto vale `caveau`. |
| GUI-16 | **Il punto di decisione è chiuso, non solo l'uscita.** **Ogni** punto d'approvazione, da ogni canale, chiede a `IDrivingApprovalGuard`: oggi `ApprovalsService.ApproveAsync` (`ApprovalsService.cs:192`), `MissionService.Approve` (`MissionService.cs:477`, rotta `MissionsEndpoints.cs:119`) e `OpportunityExperimentService.DecideAction` (`OpportunityExperimentService.cs:215`, rotta `OpportunityExperimentsEndpoints.cs:63`) e `.Approve` (`OpportunityExperimentService.cs:90`, rotta `OpportunityExperimentsEndpoints.cs:84`), `/tool-calls/approve` (`ToolCallsEndpoints.cs:61`), `/chat/proposals/{id}/confirm` (`ChatEndpoints.cs:71`); elenco da completare nel piano. Ogni rotta che esegue una decisione dell'owner porta un attributo obbligatorio e un test d'architettura verifica che chiami la guardia. Con stato grezzo `Driving` o `Unknown` la guardia rifiuta e rimette la richiesta in `HoldForStop`, con evento. Eccezione: `IVoiceDrivingApproval` (fase 3, GUI-08). Una richiesta mostrata a sosta e approvata dopo la partenza è rifiutata. |
| GUI-17 | `ISafetyAlertLane` (L35) accetta solo `Source` ∈ {STP, EME, CRI, DIV}; ogni altra spec usa i Kind di L24. Sta fuori dal tetto C5 e dallo `StopPolicy` C6; con `Current = Driving` dà solo una voce breve (`MaxAlertWords`), niente testo da leggere; resta aperta durante lo stop d'emergenza (GUI-D8). Freno: dedup per (`Source`, `Text`, `ExpiresAt`) e tetto per `Source` all'ora (`SafetyAlertCapPerSourceHour`, configurazione, default 6; oltre: scarto e audit). Un `SafetyAlert` non porta mai azioni, approvazioni o link. |

## 3. Pezzi

Area `Core/Driving` (nuova), app companion in `android/` (profilo owner, CAN D3). Nomi in inglese.

### 3.1 Stato di guida

```csharp
public enum DrivingMode { Active, Quiet, Driving, Night }              // firma minima L1
public enum ChannelKind { Unknown = 0, Voice, Text, PhoneNotification, CarMessage }  // 0 = Unknown: negato ovunque
public enum Urgency { Low, Normal, High, Critical, ReplyToOwner }       // Low-Critical = CAN P3-P0; zero = Low
public enum RawDrivingState { Unknown, NotDriving, Driving }            // grezzo; zero = Unknown (fail-closed)

public enum DrivingSignalKind { ActivityInVehicle, ActivityStill, CarConnected, CarDisconnected,
    VehicleBluetoothOn, VehicleBluetoothOff, PassengerOverride, Heartbeat }

public sealed record DrivingSignal(DrivingSignalKind Kind, DateTimeOffset At, string DeviceId, double? Confidence);

public sealed record DrivingSnapshot(
    RawDrivingState State, DateTimeOffset? LastSignalAt, DateTimeOffset? StateSince,
    DateTimeOffset? LastTripEndAt, bool PassengerOverride, string Reason);

public sealed record DrivingModeChanged(DrivingMode From, DrivingMode To, DateTimeOffset At, string Source);

public interface IDrivingState
{
    DrivingMode Current { get; }                           // grezzo Unknown ⇒ Driving (GUI-02); orologio C13
    event EventHandler<DrivingModeChanged> Changed;
    bool AllowsChannel(ChannelKind channel, Urgency urgency);   // l'unica chiamata delle altre spec (L1)
    DrivingSnapshot Snapshot(DateTimeOffset now);          // membro in più: grezzo, solo per GUI (approvazioni)
}

public sealed class DrivingStateTracker : IDrivingState     // regole fisse, senza modello
{
    public void Accept(DrivingSignal signal);                // solo dal telefono abbinato (GUI-S1)
}
```

Fusione (fase 1, regole, chiusa in caso di dubbio): `Driving` se `CarConnected`, o `ActivityInVehicle` con `Confidence`
≥ soglia (anche senza Bluetooth del mezzo), o Bluetooth del mezzo acceso; `NotDriving` **solo con prova positiva di
fermo**: un `ActivityStill` fresco (per ora di ricezione) continuo per `StopConfirmMinutes`; `CarDisconnected` toglie
solo il motivo `CarConnected`, non prova il fermo; ogni
altro caso, compreso il solo `Heartbeat` o il permesso d'attività mancante, è `Unknown`. La freschezza si misura
dall'**ora di ricezione** sul PC (`IOwnerClock`), non da `At`; un `At` nel futuro si scarta; `DeviceId` viene dal canale
autenticato (FAB L25), non dal contenuto del segnale. Le soglie sono parametri di prodotto in configurazione, non valori di legge. `State` è sempre il segnale
**grezzo**: il segnale `PassengerOverride` imposta solo il campo `PassengerOverride`, mai `State`, così il veto di PRE
(§3.4, «modalità spenta ⇒ veto resta») non cambia.

### 3.2 Modi di presenza e `AllowsChannel`

`Current` è il modo, senza API separata. Precedenza (dall'alto): `Driving` (grezzo `Driving` o `Unknown`,
senza override) → `Night` (`QuietHours` di CAN D6) → `Quiet` (`PresenceMode.Silent`) → `Active` (`Work`). Con lo stop
d'emergenza (STP) `AllowsChannel` è `false` per tutto; la corsia L35 resta aperta (GUI-D8). `ChannelKind.Unknown` è negato in ogni modo e urgenza. `Focus` e `Private` di
RFC-020 restringono ancora `AllowsChannel`, non cambiano `Current`.

| `Current` | `AllowsChannel` vero per | Approvazioni |
|---|---|---|
| Active | ogni canale e urgenza (CAN D5) | normali |
| Quiet | `Text`, `PhoneNotification` senza suono; `Voice` solo `Critical`, `ReplyToOwner` | normali, solo testo |
| Night | solo `Critical` (CAN D6) e `ReplyToOwner` | trattenute al mattino |
| Driving | `Voice` e `CarMessage` per `Critical` e `ReplyToOwner` (breve); override: anche `Text` da `Normal` | trattenute alla sosta (GUI-05); fase 3: GUI-08 |

### 3.3 Cancello e coda rimandata

```csharp
public enum GateVerdict { Deliver, DeliverVoiceShort, HoldForStop, HoldForMorning, Drop }

public sealed record OutboundItem(string Id, string Priority /* P0-P3 di CAN */, string Access /* C19 */,
    bool IsApproval, RiskClass? Risk, string? RequiredIdentity /* L0-L3 di VER */, bool OwnerInitiated);

public interface IDrivingGate { GateVerdict Evaluate(OutboundItem item, DateTimeOffset now); }   // usa IDrivingState

public enum DeferredState { HeldForStop, HeldForMorning, Released, Expired }

public interface IDeferredQueue
{
    void Hold(OutboundItem item, DeferredState state, DateTimeOffset now);
    IReadOnlyList<OutboundItem> ReleaseAtStop(DateTimeOffset now);   // GUI-06, un solo riepilogo
}
```

Per un `OutboundItem` con `IsApproval` il cancello guarda lo stato **grezzo** di `Snapshot(now)`, non
`Current`: `Driving` o `Unknown` ⇒ `HoldForStop` anche con l'override passeggero (GUI-12). Valori mancanti chiudono:
`Risk` nullo vale G4, `RequiredIdentity` mancante vale L3, `Access` sconosciuto vale `caveau`.

```csharp
public interface IDrivingApprovalGuard   // chiamato da ogni punto d'approvazione (GUI-16)
{
    // voiceTicketId: emesso solo lato server da IVoiceDrivingApproval.AskAsync, monouso, legato all'approvalId,
    // scade in pochi secondi; la guardia ricontrolla G0/G1, L0 e versione del motore. Nessun flag dal chiamante.
    bool MayApproveNow(string approvalId, string channel, DateTimeOffset now, string? voiceTicketId);
}
```

La coda contiene solo riferimenti (id della richiesta in `ApprovalsService`, id del messaggio), mai il testo: il
contenuto resta dove sta (P11, coda di CAN). Nessun deposito nuovo (L23).

### 3.4 Approvazione vocale (fase 3)

```csharp
public sealed record VoiceApprovalEligibility(bool FlagOn, string? TrialEngineVersion, string CurrentEngineVersion,
    RiskClass? Risk, string? RequiredIdentity);   // prova valida solo per la stessa versione del motore vocale

public interface IVoiceDrivingApproval
{
    bool IsEligible(VoiceApprovalEligibility e);   // G0/G1, L0, prova superata (GUI-08)
    Task<VoiceApprovalOutcome> AskAsync(string approvalId, CancellationToken ct);  // una domanda, sì/no
}

public enum VoiceApprovalOutcome { Approved, Denied, DeferredToStop }
```

`Approved` chiama `ApprovalsService.ApproveAsync` come ogni altra approvazione; `DeferredToStop` torna in GUI-05.

### 3.5 Corsia di sicurezza (L35)

```csharp
public enum Severity { Critical, Danger, Warning }      // zero = Critical: un valore mancante non abbassa l'avviso
public enum AlertSource { Stp, Eme, Cri, Div }          // unici scrittori (L35, GUI-17)
public sealed record SafetyAlert(AlertSource Source, Severity Severity, string Text, DateTimeOffset ExpiresAt);
public sealed record AlertReceipt(DateTimeOffset? DeliveredAt, ChannelKind Channel, bool Acknowledged);
public interface ISafetyAlertLane { Task<AlertReceipt> RaiseAsync(SafetyAlert alert, CancellationToken ct); }
```

Regole in GUI-17. `MaxAlertWords` è un parametro di prodotto; fuori marcia il canale è di CAN D8. Il testo è una
frase fissa di chi scrive, mai `confidential` o superiore (GUI-15), senza strada né ora (C26: può finire su Telegram); a mezzo fermo chi scrive usa un Kind di L24. `ExpiresAt` passato ⇒ `DeliveredAt` nullo. `Source`
fuori elenco ⇒ rifiuto e audit; un test d'architettura verifica che solo STP, EME, CRI e DIV riferiscano l'interfaccia.

### 3.6 Android Auto (companion, Kotlin)

`CarMessagingNotifier` costruisce una `NotificationCompat.MessagingStyle` per conversazione («Carlo»), con
`Action.SEMANTIC_ACTION_REPLY` + `RemoteInput` e `SEMANTIC_ACTION_MARK_AS_READ`, entrambe `setShowsUserInterface(false)`;
le gestisce un `Service` in background, mai un'`Activity`. Pubblica solo ciò che `IDrivingGate` ha reso `Deliver` o
`DeliverVoiceShort`. `DrivingSignalReporter` manda i `DrivingSignal` al PC sul canale già abbinato (CAN, FAB L25).

## 4. Flusso

1. Il telefono manda segnali e battito; `DrivingStateTracker` aggiorna lo stato; `Changed` avvisa CAN, PRE e VOC.
2. Ogni uscita verso l'owner passa da `IDrivingGate` (`AllowsChannel`) prima del canale di CAN; gli avvisi
   di STP, EME, CRI e DIV passano da `ISafetyAlertLane` (L35).
3. In guida: P0 ⇒ voce breve (CAN D12) col testo fisso dell'allarme; risposta a una domanda dell'owner ⇒ un turno breve;
   approvazione ⇒ `HoldForStop`; tutto il resto ⇒ `HoldForStop` (in fase 1 anche le risposte vocali dell'owner che
   chiederebbero una conferma).
4. Sosta confermata (GUI-D7) ⇒ `ReleaseAtStop` ⇒ un solo riepilogo sul dispositivo in uso (CAN D8); le approvazioni si
   decidono lì, con la prova d'identità che chiedono (VER).
5. Fine viaggio ⇒ riepilogo di CAN D12; PRE vede il punto di pausa `TripEnded` con i suoi 10 minuti di quiete (PRE D4).

## 5. Difese

- **GUI-S1 Segnale falso di «non guido».** Solo il telefono abbinato (identità di dispositivo FAB, L25) manda segnali;
  un segnale può portare a `NotDriving` solo se fresco e coerente; un dubbio porta a `Unknown` = guida.
- **GUI-S2 Approvazione strappata in marcia.** Non basta filtrare l'uscita: `IDrivingApprovalGuard` chiude anche il
  punto di decisione (GUI-16), così un pulsante visto a sosta e premuto in marcia non esegue. Dalla fase 3 solo G0/G1
  con L0 via voce. Una voce clonata non ottiene nulla sopra L0 (VOC D12, VS-S3).
- **GUI-S3 Risposta di Android Auto come «sì».** GUI-11: chat a L0, mai un'approvazione.
- **GUI-S4 Fuga di dati nell'abitacolo.** C19, GUI-15: in cabina possono esserci terzi (L14, SEN).
- **GUI-S5 Pressione sull'owner.** Nessuna urgenza inventata per sbloccare un'approvazione: una richiesta non P0 che «non può
  aspettare la sosta» è un errore della sorgente e va nell'evento (AMA L13).
- **GUI-S6 Posizione.** Gli eventi di guida non registrano coordinate (di SPZ).
- **GUI-S7 Valori mancanti.** Rischio, identità o classe d'accesso assenti chiudono (G4, L3, `caveau`), mai il primo
  valore dell'enum.
- **GUI-S8 Accensione della voce.** `VoiceDrivingApprovals` si accende solo dal pannello con il livello VER richiesto
  per le impostazioni di sicurezza (da verificare in VER §6), e decade se cambia la versione del motore vocale.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Telefono spento o app chiusa | `Unknown` ⇒ guida. |
| Segnali discordanti (Android Auto collegato, attività `STILL`) | Guida finché non c'è sosta confermata. |
| Sosta brevissima (semaforo, coda) | Nessun rilascio: serve `StopConfirmMinutes`. |
| Approvazione scaduta in coda | `Expired`, riga nel riepilogo, nessuna esecuzione (GUI-07). |
| Riconoscimento vocale incerto (fase 3) | `DeferredToStop`, senza seconda domanda. |
| Android Auto rifiuta la notifica | Resta la voce P0 dal telefono (CAN D12); evento. |
| Override passeggero chiesto in marcia | Rifiutato con frase breve; si dà a sosta (GUI-12). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Driving/`, orologio finto (`IOwnerClock`, C13), opzioni di produzione (RF «Always»).

- `DrivingStateTrackerTests`: `NoHeartbeatForFiveMinutes_IsUnknown`; `UnknownIsTreatedAsDriving_ByEveryGate`;
  `CarConnected_IsDriving`; `StillForLessThanStopConfirm_StaysDriving`; `SignalFromUnpairedDevice_IsIgnored`;
  `InVehicleWithoutCarBluetooth_IsDriving`; `HeartbeatOnly_IsUnknown`; `FutureTimestamp_DoesNotExtendFreshness`;
  `Break561WithoutStill_IsNotAStop`.
- `DrivingApprovalGuardTests`: **`ApproveWhileDriving_IsRefused_EveryChannel`** (pannello, Telegram, telefono);
  `ShownAtStopApprovedAfterDeparture_IsRefusedAndReheld`; `ApproveWhileUnknown_IsRefused`; `ForgedVoiceTicket_IsRefused`;
  `ExpiredOrReusedVoiceTicket_IsRefused`; `EveryApproveRoute_CallsDrivingGuard` (architettura: missioni, esperimenti,
  approvazioni); `CarDisconnectedWithHeartbeat_IsUnknown`.
- `DrivingModeTests`: `UnknownRaw_CurrentIsDriving`; `AllowsChannel_DrivingMatrix`; `AllowsChannel_Unknown_AlwaysFalse`; `ChangedCarriesFromToAtSource`;
  `PassengerOverride_LowUrgencyStillDenied`; `EmergencyStop_AllowsNothing`; `Driving_BeatsNightAndQuiet`;
  `FocusAndPrivate_AreAddedNotReplaced`; `QuietHoursComeFromChannels_NotRedefined`.
- `DrivingGateTests`: **`ApprovalWhileDriving_IsHeldForStop`** (ogni `RiskClass` G0-G4, ogni canale, flag spento);
  `ApprovalWhileDrivingUnknown_IsHeldForStop`; `P0WhileDriving_IsVoiceShort`; `P1P2P3WhileDriving_AreHeld`;
  `ConfidentialP0WhileDriving_NeverReadAloud`; `ConfidentialOwnerReply_NotInMessagingStyleText`;
  `UnknownAccess_IsCaveau`; `PassengerOverride_StillNoConfidentialInCab`; `GateHasNoBudget_NoCountersExist` (C5).
- `DeferredQueueTests`: `ReleaseAtStop_SingleSummary`; `ExpiredWhileHeld_IsNotApproved`;
  `QueueStoresIdsOnly_NoTextNoSecrets`; `TwoConcurrentReleases_DeliverOnce`.
- `VoiceDrivingApprovalTests` (fase 3): `G2OrHigher_NeverEligible`; `IdentityAboveL0_NeverEligible`;
  `TrialNotPassed_NeverEligible`; `TrialOnOldEngineVersion_NeverEligible`; `NullRisk_NeverEligible`;
  `MissingIdentity_NeverEligible`; `UncertainRecognition_DefersToStop`; `SecondVoice_DefersToStop`;
  `NoSensorLease_DefersToStop` (L14).
- `SafetyAlertLaneTests`: `OnlyStpEmeCriDivMayWrite` (architettura + `Source` fuori elenco rifiutato);
  `DuringEmergencyStop_StaysOpen` (GUI-D8); `WhileDriving_VoiceShortOnly`; `NotCountedInC5_NotStoppedByC6`;
  `Expired_NotDelivered`; `DefaultSeverity_IsCritical`; `SafetyAlert_WithAction_Rejected` (testo con link o azione); `DuplicateAlert_Deduplicated`; `SourceOverHourlyCap_Dropped`.
- `CarReplyTests`: `CarReplyYes_IsChatNotApproval_AllPhases`; `CarOrigin_IsL0_EvenWithOpenL2Session`; `PassengerOverrideWhileMoving_IsRefused`;
  `PassengerOverride_LeavesRawStateDriving`; `PassengerOverride_ApprovalsStillHeldForStop` (ogni G0-G4, ogni canale).
- Android (strumentali, Slow): `MessagingStyleNotification_HasReplyAndMarkAsRead_NoUi`.

## 8. Rischi noti

- **GUI-R1 Falsi positivi** (treno, passeggero): approvazioni ritardate; override a sosta (GUI-12), misura CAN D14.
- **GUI-R2 Falsi negativi** (telefono in tasca, Android Auto spento): `Unknown` = guida, Bluetooth del mezzo come
  secondo segnale; resta un rischio legale dell'owner.
- **GUI-R3 Anche la voce distrae.** La ricerca 2026 mette un agente vocale LLM al livello di una telefonata in vivavoce:
  per questo la voce resta un turno e solo P0 in fase 1.
- **GUI-R4 Ritardi utili persi:** un'azione G2 urgente aspetta la sosta (OD5).
- **GUI-R5 Android Auto cambia API:** documentazione Google da ricontrollare a ogni rilascio.

## 9. Fasi

| Fase | Contenuto |
|---|---|
| GUI1 (**fase 1, dichiarata semplice**) | `IDrivingState` a regole, `ISafetyAlertLane`, `IDrivingGate`, `DeferredQueue`; in marcia **tutto** rimandato alla sosta, voce solo per P0 (CAN D12); Android Auto con `MessagingStyle`, risposte come chat. |
| GUI2 (prova) | **Prova per la voce**, senza approvazioni reali in marcia: a mezzo fermo l'owner riceve almeno 30 domande sì/no di prova G0/G1 lette a voce, stesse frasi e stesso motore; superata con 0 riconoscimenti sbagliati, 0 risposte attribuite a un'altra voce e durata mediana di domanda + risposta sotto `MaxVoiceTurnSeconds`. Esito e data si registrano (REG); `VoiceDrivingApprovals` si accende solo dopo e la prova si ripete a ogni cambio di motore vocale (VOC). |
| GUI3 | Approvazione vocale in marcia per G0/G1 con L0 (GUI-08, GUI-09), crescita con la fiducia (FID, C25) misurata, mai oltre G1. |
| GUI4 (avanguardia) | Fusione probabilistica dei segnali (modello a stati nascosti sui sensori del telefono), sosta prevista dal piano di viaggio e dal registro 561 per anticipare il riepilogo; misura del carico con le metriche della ricerca (DRT) su prove reali. |

## 10. Da verificare prima del piano

- Il collegamento in Gazzetta del rapporto (`eli/id/2024/11/29/24G00195/sg`) apre il D.Lgs. 179/2024, non la L. 177/2024:
  serve il riferimento corretto (GU n. 280 del 29/11/2024) e il testo dell'art. 173 CdS.
- Durata della sospensione e veicolo fermo (comma 3-bis, semaforo) secondo la L. 177/2024: le fonti secondarie non
  concordano; GUI-D7 tratta il semaforo come guida anche se la norma fosse più larga.
- Se il vivavoce per un'approvazione vocale breve sia lecito per un autista professionale (art. 173, regole aziendali):
  da verificare prima di GUI3.
- API Android per Android Auto collegato (`CarConnection` di androidx.car.app) e Activity Recognition Transition
  (`IN_VEHICLE`): esistenza, permessi e precisione da verificare.
- Dittrich, Ko, Rieger 2025 (stile informale più distraente): letto solo dal riassunto, testo da verificare.
- **Modifiche alle madri** (L27): CAN `QuietHoursPolicy` e FR-15 devono leggere `IDrivingState` invece di riconoscere
  la guida da sole; PRE §3.4 `MomentContext.Driving` va alimentato da `AllowsChannel(…, Urgency.Low)`, non dallo stato grezzo (veto anche
  con l'override); CAN `PriorityTable` espone il livello come `OutboundItem.Priority`.
- `ApprovalsService` non porta oggi un `RiskClass` per richiesta: da verificare come ottenerlo (policy o tipo d'azione);
  finché manca vale G4 (GUI-S7).
- Il requisito GUI-16 entra in `ApprovalsService.ApproveAsync` (`ApprovalsService.cs:192`): da verificare che pannello, Telegram e
  telefono passino tutti da lì e non da un altro percorso d'esecuzione.

## 11. Punti aperti per l'owner

OD5 è deciso; restano dettagli d'applicazione.

- **GUI-Q1 Quando consegnare il rimandato.**
  - A: appena il mezzo è fermo da `StopConfirmMinutes` (per esempio 3), anche in coda o al carico.
  - B: solo a inizio pausa nel registro 561 di CUR o a fine viaggio.
  - Risposta prevista: **A**, perché le soste di carico sono il momento naturale, p 0,60.
- **GUI-Q2 Override «sono passeggero».**
  - A: l'owner lo dà a sosta dal telefono, vale fino alla fine del viaggio successivo.
  - B: nessun override sul telefono; la modalità guida si spegne solo dal pannello del PC.
  - Risposta prevista: **A**, perché l'owner guida Carlo dal telefono (VOC D10), p 0,70.
- **GUI-Q3 Risposte di Carlo alle domande dell'owner in marcia.**
  - A: Carlo risponde subito a voce in un turno breve, se la risposta non chiede di leggere né di decidere.
  - B: Carlo dice solo «ti rispondo alla sosta» e risponde dopo.
  - Risposta prevista: **A**, perché VOC D10 fa della voce il modo naturale, p 0,70.
- **GUI-Q4 Soglia della prova di §9.**
  - A: 30 domande di prova a mezzo fermo, zero errori.
  - B: 50 domande in almeno 2 settimane, zero errori.
  - Risposta prevista: **B**, perché la voce in cabina cambia col rumore e col tempo, p 0,55.

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Fonti

| Fonte (primaria) | Anno | Decisione |
|---|---|---|
| Legge 25 novembre 2024, n. 177, «Interventi in materia di sicurezza stradale e delega al Governo per la revisione del codice della strada» (GU n. 280 del 29/11/2024, in vigore dal 14/12/2024) | 2024 | GUI-D3, GUI-D7 (art. 173 CdS; dettagli in §10) |
| Android Developers, «Build messaging apps for Android Auto» (`developer.android.com/training/cars/messaging`, consultata il 2026-11-02, AndroidX Core 1.19.1) | 2026 | GUI-D4, GUI-10, §3.6 |
| Monk, Ayala, Yu, Fitch, Gruber, «Visual and Cognitive Demands of a Large Language Model-Powered In-vehicle Conversational Agent», arXiv 2601.15034, **preprint non revisionato** (Exponent con Google, strada, 32 conducenti) | 2026 | GUI-D5, GUI-R3, prova di §9 |
| Regolamento (UE) 2024/1689 (AI Act), art. 50 e art. 5 | 2024 | GUI-S5 (buona pratica per uso personale, art. 2(10); rischia se distribuito); frase di dichiarazione di TRZ/EQU (L12), non ridefinita |
| Dittrich, Ko, Rieger, simulatore, stile conversazionale degli assistenti vocali (ACM) | 2025 | GUI-D5 (da verificare, §10) |
| Reg. (CE) 561/2006 | 2006 | GUI-D7 tramite CUR D2 (L2), non calcolato qui |

## Storico

- 2026-11-02 — prima bozza (run cloud MODALITA-GUIDA-SPEC1), dal rapporto riga #2, OD5 e confini L1.
- 2026-11-02 — dopo le revisioni indipendenti: override senza effetto su stato grezzo e approvazioni, fusione chiusa in
  caso di dubbio, guardia sul punto di decisione (GUI-16), risposte `car` sempre L0, valori mancanti chiusi, prova legata
  alla versione del motore vocale.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 1: `IDrivingState` alla firma minima (tolto `EffectiveMode`), `ISafetyAlertLane` (L35, GUI-17, GUI-D8), microfono da `ISensorGate` (L14), GUI-16, Monk preprint, OD5.
- 2026-11-02 — rev. 3: `ChannelKind.Unknown = 0` negato ovunque (GUI-17, §3.5, test), freno della corsia L35 (dedup, tetto per `Source` all'ora, mai azioni o link; confini rev. 1.3).
- 2026-11-02 — rev. 4: corsia senza strada né ora (C26, L35 rev. 1.5); AI Act art. 2(10); GUI-S4..S6 in ordine; contratto rev. 1.5.
