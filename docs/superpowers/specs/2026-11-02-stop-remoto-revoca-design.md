# STOP-REMOTO-E-REVOCA — stop d'emergenza persistente, verso Ryzhuk OS, con revoca dei permessi esterni

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud STOP-REMOTO-E-REVOCA-SPEC1) |

Riga #30 del rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md` (estensione di CON C5; comprende il
runbook degli incidenti, ex #41). Prefisso **STP**. Proprietario di L10 (`EmergencyStop`) e di L32 (`DelegationRegistry`).

## Rapporti con codice e spec esistenti

**Codice esistente (localizzato con `scripts/ref.ps1`, letto):**

| Simbolo | File:righe | Cosa fa oggi |
|---|---|---|
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | Flag in memoria, `Engage`/`Reset` interni; riga 18: «this flag is a MIRROR of the persisted autonomy mode (AutonomyMode.EmergencyStop)». `LinkTo` cancella i lavori in corso. |
| `AutonomyMode` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:40-64` | Contiene `EmergencyStop`: è lo stato **persistito**. |
| `AssistantService` (ctor) | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:97-180` | All'avvio legge lo stato persistito; «A persisted emergency_stop is in force from the first instant of this process» e chiama `MirrorEmergencyStop`. |
| `AssistantService.EngageEmergencyStop` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:208-231` | «A stop is never refused by the policy engine, whatever the origin»; idempotente. |
| `AssistantService.LeaveEmergencyStop` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:237` | Uscita solo via ciclo `Resume`, con decisione di policy. |
| `AssistantService.ApplyEmergencyStopUnversioned` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs:806-841` | Persistenza «best effort» se la scrittura versionata fallisce. |
| endpoint `/emergency-stop` | `src/Ryzhuk.Assistant.Api/Endpoints/CapabilitiesEndpoints.cs:23-60` | GET stato, POST entra (origine facoltativa), DELETE esce (origine obbligatoria). |
| `AssistantApiHost` (avvio) | `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:138-145` | Con stop attivo mette in pausa le missioni prima di riaccodarle. |
| `RyzhukOsEmergencySummary` | `src/Ryzhuk.Assistant.Contracts/RyzhukOsAdapterModels.cs:104-110` | Ryzhuk OS espone indicatori di emergenza **in sola lettura**; nessun comando di stop verso Ryzhuk OS. |
| `RyzhukOsPeerTokenStore` | `src/Ryzhuk.Assistant.Core/RyzhukOs/RyzhukOsPeerTokenStore.cs:7-65` | Token del peer Ryzhuk OS. |
| `OwnerTokenStore` | `src/Ryzhuk.Assistant.Core/Security/OwnerTokenStore.cs:6-179` | Token owner del prodotto. |
| test `PanelSessionEmergencyStopTests` | `tests/Ryzhuk.Assistant.Tests/PanelSessionRevocationTests.cs:191` | Lo stop chiude già ogni sessione del pannello. |

**Correzione al rapporto (#30, GAP-S8):** «oggi lo stop vive solo in memoria» non è più esatto per lo stato locale: dopo
SECFIX1 lo stop è persistito come `AutonomyMode.EmergencyStop` e sopravvive al riavvio (righe sopra). Restano vere le
due lacune: (1) lo stop **non raggiunge Ryzhuk OS** (solo lettura di `RyzhukOsEmergencySummary`); (2) **nessun passo
revoca** mandati, token OAuth, sessioni web e deleghe esterne. Terza lacuna (revisione di sicurezza): oggi si **esce**
dallo stop col solo bearer owner da quattro strade (POST `/resume` `AssistantApiHost.cs:330` → `AssistantService.cs:451-457`;
DELETE `/emergency-stop`; PATCH `/config` `autonomy_mode` `AssistantService.cs:746`; POST `/rollback/{id}`
`AssistantService.cs:990`), e il vassoio entra con PATCH `/config` (`TrayController.cs:111-120`). STP-14 e STP-15 le chiudono.

**Spec (progetto, non prova):**
- L10: «Distinto da PRE `StopPolicy` («basta» ai messaggi). CON C5 «PC perso» chiama STP.» Firma minima L10:
  `bool IsEngaged`; `Task<StopReceipt> EngageAsync(StopScope, string reason)`; `Task ReleaseAsync(OwnerProof)`.
- C6 (UMANO): `StopPolicy` unico «con ambito per Kind»; PRE PR-08 «"Basta" … chiama `IStopPolicy.StopAsync`». STP non lo
  tocca e non lo usa: «basta» zittisce un tipo di messaggio, `EmergencyStop` ferma le azioni.
- L32: «STP revoca chiamando il titolare, poi segna la riga»; CPA, MAN, NEG, ACQ e LEG «implementano `IDelegationRevoker`».
- CON (ramo `origin/task/CONTINUITA-SPEC1`): C5 «Carlo revoca il PC, ruota tutti i token, alza il contatore di epoca»;
  CC-S7 «ruota la chiave del corpo, gli slot e i token del prodotto»; C10 «Carlo ricorda di ruotarle presso ogni fornitore».
  STP non ripete la rotazione: CON la tiene, STP aggiunge la revoca esterna e il registro.
- L35: corsia `ISafetyAlertLane` (GUI); «Solo STP, EME, CRI e DIV vi scrivono». L1: in marcia avviso vocale breve.
- L7 (SPID/CIE, CPA), L8 (mandati, MAN), L9 (credenziali, ECO-D4 e STR ST-S2): titolari delle voci revocate.
- C11 caveau, C13 `IOwnerClock`, C19 classe d'accesso, C25 autonomia, L28 (OD1-OD13 decise, non riaperte).

## 1. Decisioni

| ID | Decisione | Fonte | Fiducia |
|---|---|---|---|
| STP-D1 | `EmergencyStop` è una **facciata** sopra lo stato esistente: lo stato vero resta `AutonomyMode.EmergencyStop` persistito e `CapabilityEmergencyStop` ne resta lo specchio. Nessun secondo flag, nessun secondo deposito dello stato. | Codice SECFIX1 (tabella sopra); AI Act art. 14(4)(e) | 0,90 |
| STP-D2 | Lo stop entra **da ogni canale autenticato** (pannello, telefono, Telegram, voce) senza conferma; esce **solo** con `OwnerProof` (VER). Entrare porta a uno stato sicuro; uscire è l'atto di sorveglianza umana, quindi tocca all'owner con la prova. | `CapabilitiesEndpoints.cs:26-29` (stop mai rifiutabile); OWASP Agentic Top 10 (2025) | 0,85 |
| STP-D3 | Lo stop **revoca** ogni voce attiva di `DelegationRegistry` (L32) chiamando il titolare; l'uscita dallo stop **non** ripristina nulla: ogni delega si riconcede una per una. | Dir. (UE) 2024/2853; L32 | 0,80 |
| STP-D4 | Ryzhuk OS riceve lo stop con un comando firmato sul canale peer; finché Ryzhuk OS non conferma, il comando si ripete a ogni ripresa del collegamento e il token peer serve solo per stop e stato. | `RyzhukOsEmergencySummary` (oggi sola lettura) | 0,70 |
| STP-D5 | Token OAuth di terzi: revoca all'endpoint del fornitore dove esiste, altrimenti voce nella lista manuale; i token di refresh dell'agente vanno ruotati o vincolati al mittente. | RFC 9700 (2025) | 0,80 |
| STP-D6 | Ambiti: `Local` (azioni), `Full` (Local + Ryzhuk OS + revoca esterna), `LostDevice` (Full + CON C5). Il bottone d'emergenza usa `Full` (STP-Q1). | L10, CON C5 | 0,75 |
| STP-D7 | Runbook incidenti (ex #41) come **macchina a stati** registrata: isola → revoca/ruota → avvisa → rapporto all'owner. | OWASP Agentic Top 10 (2025); GDPR art. 33 | 0,70 |
| STP-D8 | Fase 2: ricevere e mandare eventi CAEP (sessione revocata) via Shared Signals Framework, dove il fornitore li supporta. | OpenID SSF 1.0 / CAEP 1.0 (2025) | 0,60 |

## 2. Requisiti

| ID | Requisito | Prova |
|---|---|---|
| STP-01 | `EngageAsync` scrive `AutonomyMode.EmergencyStop` tramite `AssistantService.EngageEmergencyStop` **prima** di qualunque revoca, con `StopId` e ambito **nella stessa transazione** dello stato persistito. All'avvio «fermo con `StopId` o ricevuto mancante» (anche dopo `ApplyEmergencyStopUnversioned`) vale `Full` e avvisa. | `Engage_PersistsModeBeforeRevocations`, `Restart_StoppedWithoutReceipt_TreatedAsFull`. |
| STP-02 | Lo stop resta in vigore dopo riavvio, crash o spegnimento finché non arriva `ReleaseAsync(OwnerProof)` valido. | §7 `RestartAfterStop_StaysStopped`. |
| STP-03 | Ogni `EngageAsync` produce uno `StopReceipt` persistito con le deleghe revocate, quelle in attesa e gli errori. | Test sul ricevuto riletto dopo riavvio. |
| STP-04 | Revoche fallite o non ancora confermate restano in una coda persistita e si riprovano all'avvio e a intervalli crescenti. | `RestartAfterStop_ResumesPendingRevocations`. |
| STP-05 | Con ambito `Full`, Ryzhuk OS riceve lo stop; senza conferma lo `StopReceipt` lo dice, mai «fermato» inventato. | `Engage_RyzhukOsUnreachable_RetriesOnReconnect`. |
| STP-06 | `DelegationRegistry.Register` rifiuta una voce senza `ExpiresAt` e senza `NoExpiryReason` (L32). | `Register_WithoutExpiryAndReason_Rejected`. |
| STP-07 | `ReleaseAsync` senza `OwnerProof` valido non cambia nulla; con prova valida usa `LeaveEmergencyStop` (ciclo `Resume`). | `Release_WithoutOwnerProof_Refused`. |
| STP-08 | Dopo l'uscita nessuna delega revocata torna attiva da sola. | `Release_DoesNotRestoreRevokedDelegations`. |
| STP-09 | L'avviso all'owner è **un solo** `SafetyAlert` della corsia L35 a testo fisso, senza link né strada o ora del viaggio (C26), anche con Ryzhuk OS irraggiungibile; in marcia è vocale e breve (L1). | `Alert_RaisesFixedTextSafetyAlert_NoLinks`. |
| STP-10 | «Basta» (C6) non tocca `EmergencyStop`, e lo stop non scrive nello `StopPolicy`. | `StopPolicyBasta_DoesNotEngageEmergencyStop`. |
| STP-11 | `LostDevice` delega la rotazione a CON (CC-S7) una sola volta; STP non ruota i token del prodotto. | `LostDevice_DelegatesRotationToContinuity`. |
| STP-12 | Le voci senza revoca via API (deleghe INPS, token del bot Telegram) finiscono in una lista di passi manuali per l'owner, con promemoria finché non sono segnate. | Test sulla lista. |
| STP-13 | Nessun segreto in ricevuto, registro, log o avviso: solo `OwnerRef`, tipo e stato. `StopError.Code` è un insieme chiuso; `ManualStep.Instruction` viene da un modello fisso per `Kind`, mai dal testo del fornitore. | `Receipt_ContainsNoSecrets`, `ProviderErrorText_NeverReachesInstruction`. |
| STP-14 | Ogni uscita dallo stop (POST `/resume`, DELETE `/emergency-stop`, PATCH `/config` `autonomy_mode`, POST `/rollback/{id}`, vassoio) passa da `ReleaseAsync(OwnerProof)` o è rifiutata mentre lo stop è attivo; l'origine `OwnerCommand` da Telegram o voce non basta. | Un test negativo per strada. |
| STP-15 | Ogni entrata nello stop (POST `/emergency-stop`, PATCH `/config` dal vassoio, rollback verso uno stato fermo) passa da `EngageAsync` con l'ambito di default (STP-Q1). | Un test per strada. |
| STP-16 | Prima della chiamata remota la riga è sospesa in locale (`Suspend`); i titolari rifiutano le righe non attive; `Register` è rifiutato mentre lo stop è attivo; la coda delle revoche continua anche dopo l'uscita. | `PendingRevocation_RowUnusableAfterRelease`, `Register_DuringStop_Rejected`. |
| STP-17 | `OwnerProof` per l'uscita è legato allo `StopId` e vale una volta sola. | `Release_ReplayedProof_Refused`. |

## 3. Pezzi

Nomi in inglese; firme minime di L10 e L32 non modificate, solo membri aggiunti (proprietario STP). Il `CancellationToken ct`
è quello «sottinteso negli `Async`» dei confini e ha `= default`: chi chiama con la firma minima compila.

```csharp
public enum StopScope { Local, Full, LostDevice }

public sealed class EmergencyStop                       // L10, facciata (STP-D1)
{
    public bool IsEngaged { get; }                      // = CapabilityEmergencyStop.IsActive
    public Task<StopReceipt> EngageAsync(StopScope scope, string reason, CancellationToken ct = default);
    public Task ReleaseAsync(OwnerProof proof, CancellationToken ct = default);
    public StopReceipt? LastReceipt { get; }            // aggiunto
}

public sealed record StopReceipt(DateTimeOffset At, StopScope Scope,
    IReadOnlyList<string> RevokedDelegations, IReadOnlyList<StopError> Errors)
{
    public string StopId { get; init; } = "";                              // aggiunto (STP-01, STP-17)
    public IReadOnlyList<string> PendingDelegations { get; init; } = [];   // aggiunto
    public IReadOnlyList<ManualStep> ManualSteps { get; init; } = [];      // aggiunto
    public RyzhukOsStopState RyzhukOs { get; init; }                       // aggiunto
}

public enum RyzhukOsStopState { NotRequested, Sent, Confirmed, Unreachable }
public sealed record StopError(string Target, string Code);               // Code senza segreti
public sealed record ManualStep(string DelegationId, string Kind, string Instruction, DateTimeOffset RemindFrom);

public sealed class DelegationRegistry                  // L32, indice
{
    public void Register(Delegation d);
    public void Revoke(string id, string reason);
    public IReadOnlyList<Delegation> Active();
    public void Suspend(string id);                     // aggiunto: prima della chiamata remota (STP-16)
}

public interface IDelegationRevoker                     // L32, implementato dai titolari
{
    string Kind { get; }                                // dichiarato dal titolare; uno solo per istanza
    Task RevokeAsync(string ownerRef, CancellationToken ct = default);
    RevocationMode Mode { get; }                        // aggiunto: Api o Manual
}
public enum RevocationMode { Api, Manual }

public interface IRyzhukOsStopChannel                   // nuovo, solo STP
{
    Task<bool> SendStopAsync(StopScope scope, string stopId, CancellationToken ct = default);   // solo stop, mai uscita
}
```

`Delegation` resta quello di L32. STP **non** tiene un elenco chiuso di `Kind`: ogni titolare dichiara il suo (MAN
`spend-mandate`; CPA `spid`, `cie`, `inps-delegation`, `ade-intermediary`); un titolare con più Kind registra un'istanza
per Kind e due revoker con lo stesso `Kind` sono un errore all'avvio. Il ricevuto porta `StopId`. Persistenza: due tabelle in `SqliteAssistantStore` (`stop_receipts`, `delegations` come
indice con `OwnerRef`), stato operativo e non memoria (L23 non toccato). `IRyzhukOsStopChannel` è usato solo da STP:
non è un pezzo condiviso. Il suo messaggio è firmato, porta `StopId`, nonce e scadenza; `Confirmed` solo con una ricevuta
firmata di Ryzhuk OS legata allo `StopId` (un 2xx qualsiasi non basta). Il canale porta solo lo stop: Ryzhuk OS esce dal
proprio stop con la propria prova owner (§10).

## 4. Flusso

**Entrata (`EngageAsync`).**
1. `AssistantService.EngageEmergencyStop` (STP-01): modo persistito, audit, kill dei processi e dei coding task, pausa
   delle missioni: tutto codice esistente.
   `StopId` e ambito nella stessa transazione.
2. Si scrive lo `StopReceipt` vuoto (persistito).
3. Ambito `Full` e `LostDevice`: comando a Ryzhuk OS (STP-D4); per ogni riga `Suspend` locale, poi revoca dal titolare, in
   parallelo, ognuna con timeout; l'esito aggiorna il ricevuto. `LostDevice` chiama poi CON §6.1 (epoca, rotazione CC-S7).
   Le strade d'entrata esistenti (STP-15) arrivano tutte qui.
4. A esito o timeout del primo giro di revoche, anche con Ryzhuk OS `Unreachable`, **un solo** `SafetyAlert(Source: AlertSource.Stp,
   Severity: Severity.Critical, Text: «Stop attivo: N revoche, M passi manuali nel pannello», ExpiresAt: At + 24 h)` (L35;
   enum `AlertSource` e `Severity` di GUI §3.5). Testo fisso: niente link né strada o ora del viaggio (C26). `Reported`, `ManualStep`
   e gli esiti successivi stanno nel pannello; dopo `ReleaseAsync` arrivano come Kind `Report` di L24 (`Access` `personal`).

**Permessi revocati (elenco completo della fase 1):**

| # | Permesso | Titolare | Come | Ambito |
|---|---|---|---|---|
| R1 | Capacità locali, processi, coding task, missioni | codice esistente | `CapabilityEmergencyStop`, `PauseMissionsForEmergencyStop` | tutti |
| R2 | Sessioni del pannello | codice esistente | chiusura (`PanelSessionEmergencyStopTests`) | tutti |
| R3 | Stop su Ryzhuk OS e uso del token peer | STP | `IRyzhukOsStopChannel`; poi `RyzhukOsPeerTokenStore` vale solo per stop e stato | Full, LostDevice |
| R4 | Mandati di spesa (AP2 e simili) | MAN (L8) | `IDelegationRevoker`; ECO blocca il budget | Full, LostDevice |
| R5 | Autorizzazione SPID/CIE data a Carlo | CPA (L7) | revoca dell'autorizzazione nel registro, chiusura delle sessioni aperte | Full, LostDevice |
| R6 | Deleghe PA (INPS e simili) | CPA | `Manual`: passo per l'owner (STP-12) | Full, LostDevice |
| R7 | Token OAuth di terzi (Google, GitHub, altri) | caveau Credenziali (L9) | endpoint di revoca del fornitore (STP-D5) o passo manuale | Full, LostDevice |
| R8 | Sessioni web dell'agente (profilo browser, ChromeBridge) | STR / SSB (L9) | chiusura, cancellazione di cookie e storage del profilo agente | Full, LostDevice |
| R9 | Deleghe di trattativa, acquisto, legali | NEG, ACQ, LEG (L32) | `IDelegationRevoker` | Full, LostDevice |
| R10 | Token del prodotto, bot Telegram, chiavi API dei modelli | CON C5, CC-S7, C10 | rotazione di CON; dove non c'è API, passo manuale | LostDevice |

Il token owner (`OwnerTokenStore`) **non** si ruota con `Full`, così l'owner può uscire dallo stop (STP-Q2).

**Riavvio.** Il costruttore di `AssistantService` rilegge il modo persistito e attiva lo specchio prima di ogni worker;
l'avvio dell'host mette in pausa le missioni prima di riaccodarle (`AssistantApiHost.cs:138-145`). STP aggiunge: rilettura
dell'ultimo `StopReceipt`, ripresa della coda delle revoche in attesa (STP-04) e nuovo invio a Ryzhuk OS se lo stato non è
`Confirmed`. Il riavvio **non** esce mai dallo stop: solo `ReleaseAsync(OwnerProof)`.

**Uscita (`ReleaseAsync`).** Verifica di `OwnerProof` (VER, legata allo `StopId`, una volta sola, STP-17); solo dopo,
`LeaveEmergencyStop` con la decisione di policy esistente (202/403 restano per le origini non owner). Le altre strade
d'uscita (STP-14) rifiutano mentre lo stop è attivo. Nessun messaggio d'uscita a Ryzhuk OS; `PermissionSyncService` non
spinge permessi finché lo stop non è uscito con la prova. Rapporto finale. Le deleghe restano revocate (STP-08); quelle in
attesa restano sospese e la coda continua (STP-16).

**Runbook incidenti (STP-D7).** Stati: `Isolated` (stop `Full`; `LostDevice` se è trapelata una credenziale) → `Revoked` (ricevuto senza voci in attesa o solo voci
manuali) → `Notified` (l'avviso unico di §4 punto 4) → `Reported` (rapporto nel pannello: cosa, quando, revocato,
manuale, cosa resta; dopo l'uscita come Kind `Report`). Ogni passaggio va nel registro azioni (REG C1). Obblighi verso terzi o autorità: §10.

## 5. Difese

- **Fail-closed:** ogni errore di revoca lascia lo stop attivo; il ricevuto dice «in attesa», mai «revocato».
- **Ordine:** prima lo stato locale persistito, poi tutto il resto (STP-01): un crash a metà lascia comunque fermi.
- **Uscita protetta:** solo `OwnerProof`, su ogni strada (STP-14); Telegram e voce possono fermare, non far ripartire (STP-D2).
- **Nessuna finestra:** riga sospesa prima della chiamata remota, `Register` chiuso durante lo stop (STP-16).
- **Nessun canale nuovo in uscita** tranne i comandi di revoca verso i titolari, che passano da USC (L20).
- **Nessuna iniezione:** un testo esterno (mail, pagina, messaggio) non può chiamare `ReleaseAsync`; il ciclo `Resume`
  decide per origine (`PolicyEngine`).
- **Redazione:** solo `OwnerRef` e codici (STP-13); i segreti restano nel caveau (C11).
- **Corsia unica:** un solo avviso su L35, non un Kind nuovo (L24), testo fisso secondo C26; in marcia nessun testo da leggere (L1, art. 173 CdS, L29).
- **Abuso dello stop:** chi ruba il canale Telegram può solo fermare Carlo (fastidio, non danno); scelto consapevolmente.

## 6. Errori

| Caso | Effetto |
|---|---|
| Titolare `Api` restituisce errore o va in timeout | `StopError`, voce in `PendingDelegations`, nuovi tentativi; dopo il tetto diventa `ManualStep`. |
| Ryzhuk OS irraggiungibile | `RyzhukOsStopState.Unreachable`; nuovo invio alla ripresa; l'avviso unico (§4 punto 4) parte lo stesso. |
| Scrittura del ricevuto fallita | Lo stop resta (persistito da `ApplyEmergencyStopUnversioned`); log senza dati; nuovo tentativo. |
| `OwnerProof` scaduto, falso, di un altro `StopId` o già usato | `ReleaseAsync` rifiuta, audit, nessun cambiamento. |
| Crash tra modo persistito e ricevuto | All'avvio: fermo senza ricevuto del `StopId` ⇒ `Full` e avviso (STP-01). |
| Ricevuta di Ryzhuk OS non firmata o di un altro `StopId` | Resta `Sent`, nuovo invio; mai `Confirmed`. |
| Revoker mancante per un `Kind` | `StopError` «no_revoker», `ManualStep`; un test d'architettura lo impedisce (§7). |
| Stop già attivo | Idempotente: un nuovo ambito più largo aggiunge solo le revoche mancanti. |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/EmergencyStop/`. Le classi con host reale sono `[Trait("Category","Slow")]`.

| Test | Prova |
|---|---|
| `EmergencyStopRestartTests.RestartAfterStop_StaysStopped` (Slow) | **riavvio dopo lo stop ⇒ resta fermo**: engage, host fermato, host riavviato sulla stessa data dir temporanea; `IsEngaged` vero, missioni in pausa, coda vuota. STP-02 |
| `EmergencyStopRestartTests.RestartAfterStop_ResumesPendingRevocations` (Slow) | revoker finto fallisce, riavvio, la voce viene riprovata. STP-04 |
| `EmergencyStopRestartTests.Restart_StoppedWithoutReceipt_TreatedAsFull` (Slow) | guasti iniettati: ricevuto non scritto; `StopId` non scritto (via `ApplyEmergencyStopUnversioned`). STP-01 |
| `EmergencyStopRestartTests.Restart_ReceiptReadBack` (Slow) | ricevuto riletto identico dopo il riavvio. STP-03 |
| `EmergencyStopExitRoutesTests.{Resume,DeleteStop,PatchConfig,Rollback,Tray}_WhileStopped_RefusedWithoutProof` (Slow) | un caso per strada. STP-14 |
| `EmergencyStopEntryRoutesTests.{PostStop,PatchConfig,Tray,Rollback}_RunFacade` (Slow) | ricevuto creato per ogni strada. STP-15 |
| `EmergencyStopTests.Engage_PersistsModeBeforeRevocations` | revoker che blocca: modo già persistito. STP-01 |
| `EmergencyStopTests.Engage_RevokesEveryActiveDelegation` | tre voci attive ⇒ tre `RevokeAsync`, registro segnato. STP-03 |
| `EmergencyStopTests.Retry_BackoffGrows_ThenManualStep` | intervalli crescenti, tetto ⇒ `ManualStep`. STP-04 |
| `EmergencyStopTests.Alert_RaisesFixedTextSafetyAlert_NoLinks` | corsia finta: una sola `RaiseAsync`, testo fisso senza link né strada o ora, anche con Ryzhuk OS giù; `IDrivingState` finto in `Driving` ⇒ voce breve. STP-09 |
| `EmergencyStopTests.PendingRevocation_RowUnusableAfterRelease` / `Register_DuringStop_Rejected` | STP-16 |
| `EmergencyStopTests.Release_ReplayedProof_Refused` | STP-17 |
| `EmergencyStopTests.RyzhukOs_UnsignedAck_NotConfirmed` | STP-D4 |
| `EmergencyStopTests.PermissionSync_DuringStop_NoPush` | PATCH `/config` durante lo stop non spinge permessi a Ryzhuk OS. §4 |
| `EmergencyStopTests.ProviderErrorText_NeverReachesInstruction` | STP-13 |
| `EmergencyStopTests.Engage_RevokerFailure_RecordedInReceipt_StopStillEngaged` | errore nel ricevuto, stop attivo. §5 |
| `EmergencyStopTests.Engage_RyzhukOsUnreachable_RetriesOnReconnect` | canale finto giù poi su. STP-05 |
| `EmergencyStopTests.Release_WithoutOwnerProof_Refused` | STP-07 |
| `EmergencyStopTests.Release_DoesNotRestoreRevokedDelegations` | STP-08 |
| `EmergencyStopTests.StopPolicyBasta_DoesNotEngageEmergencyStop` | L10 / C6. STP-10 |
| `EmergencyStopTests.LostDevice_DelegatesRotationToContinuity` | rotazione chiamata una volta, non da STP. STP-11 |
| `EmergencyStopTests.ManualRevoker_ProducesManualStep` | STP-12 |
| `EmergencyStopTests.Receipt_ContainsNoSecrets` | STP-13 |
| `DelegationRegistryTests.Register_WithoutExpiryAndReason_Rejected` | STP-06 |
| `Architecture.EveryDelegationKindHasRevoker` | ogni `Kind` iscritto in L32 ha esattamente un `IDelegationRevoker` registrato; nessun elenco chiuso in STP. |

## 8. Rischi noti

- Una revoca «riuscita» lato API può non chiudere le sessioni già aperte presso il fornitore (token d'accesso ancora validi
  fino a scadenza): il ricevuto lo dice; la fase 2 con CAEP lo riduce.
- Le deleghe PA e il bot Telegram non hanno revoca automatica: dipendono dall'owner (STP-12).
- Un mandato AP2 già eseguito non si annulla con la revoca: serve il recesso o lo storno (ACQ, MAN).
- Lo stop da Telegram senza conferma permette a chi ruba il canale di fermare Carlo (accettato, §5).
- Ryzhuk OS è un altro prodotto: senza il comando di stop dal suo lato, R3 resta «Unreachable» (§10).
- Il token peer è in chiaro fuori da Windows (`RyzhukOsPeerTokenStore.cs:14-16`) e non si ruota con `Full`: si ruota con
  `LostDevice` (CON).
- Il requisito STP-14 restringe un comportamento esistente (oggi basta il bearer owner con origine `OwnerCommand`, `PolicyEngine.cs:70-71`):
  va scritto come modifica di sicurezza nel piano, con i test esistenti di `/resume` aggiornati, mai indeboliti.

## 9. Fasi

**Fase 1 (dichiarata come fase 1):** facciata `EmergencyStop`, `StopReceipt` persistito, `DelegationRegistry` con regola
di scadenza, coda delle revoche, revoker per R1-R5, R8, R9; lista manuale per R6, R7, R10; avviso via L35; test di §7.
Ryzhuk OS (R3) in fase 1 solo se §10 conferma l'endpoint, altrimenti ricevuto «Unreachable» onesto.

**Fase 2:** revoca OAuth automatica per i fornitori principali (R7); eventi CAEP/SSF in entrata e uscita (STP-D8);
runbook con rapporto generato da REG/OBS (EXP, L22); prova periodica dello stop («drill») con EVA (L18).

## 10. Da verificare prima del piano

- Ryzhuk OS: esiste o va aggiunto un endpoint di stop firmato (nonce, scadenza, ricevuta firmata) e una regola per cui
  Ryzhuk OS esce dal proprio stop solo con la propria prova owner? Repo esterno, non letto.
- VER: `OwnerProof` può essere legato a uno `StopId` e reso monouso (STP-17)? Modifica a VER se no (L27).
- AP2: semantica di revoca dei mandati e chi la esegue (agente, emittente, rete): da verificare sulla documentazione AP2.
- SPID/CIE: si può chiudere una sessione da remoto? Liceità rispetto ai termini (già in §10 di CPA, L7).
- Deleghe INPS: esiste una revoca telematica senza intervento dell'owner? Da verificare.
- Endpoint di revoca dei fornitori (Google, GitHub, Telegram): elenco e limiti; da verificare uno per uno.
- GDPR art. 33 (notifica entro 72 ore) vale solo per un titolare del trattamento; con uso domestico (art. 2(2)(c)) l'owner
  **rischia** di non esserne esente se tratta dati di terzi per lavoro (DTZ, L11): da verificare.
- Numeri degli articoli OWASP Agentic Top 10 citabili per STP-D2 e STP-D7: da verificare.
- Proposta a L35/L24: nessuna; proposta a CON: CON §6.1 chiami `EmergencyStop.EngageAsync(LostDevice)` invece di
  revocare da sé (modifica alla madre, L27).
- Proposta di nota a L29 (coordinatore): «uscire dallo stop d'emergenza è un atto di sorveglianza umana: solo l'owner
  con `OwnerProof`» (STP-D2).
- RFC-008/009/020/022/024 non lette (fuori dal repo).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (L28).

**STP-Q1 — Ambito del bottone d'emergenza.**
A: il bottone usa `Full`: ferma Carlo, ferma Ryzhuk OS e revoca subito mandati, autorizzazioni SPID/CIE, token OAuth e
sessioni web; dopo, ogni delega va riconcessa a mano.
B: il bottone usa `Local` più Ryzhuk OS; la revoca esterna parte solo con un secondo bottone «revoca tutto».
Risposta prevista: **A**, p = 0,65 (uno stop che non ferma i mandati è il difetto che la riga #30 vuole chiudere).

**STP-Q2 — Token owner durante lo stop `Full`.**
A: il token owner non si ruota con `Full`; si ruota solo con `LostDevice` (CON C5), così l'owner esce dallo stop dal suo
pannello con la prova VER.
B: il token owner si ruota anche con `Full`; per uscire l'owner deve riassociare pannello e telefono.
Risposta prevista: **A**, p = 0,80.

**STP-Q3 — Revoche senza API (deleghe INPS, bot Telegram, alcuni fornitori).**
A: Carlo prepara la lista dei passi manuali, la mostra alla prossima sosta e la ricorda ogni 24 ore finché l'owner non
segna ogni voce come fatta.
B: Carlo esegue da solo quei passi con il browser dell'agente, dopo un'autorizzazione dell'owner iscritta nel registro
L32, e cresce in autonomia con la fiducia (C25).
Risposta prevista: **A** in fase 1 e **B** in fase 2, p = 0,60.

**STP-Q4 — Uscita dallo stop.**
A: basta una prova `OwnerProof` valida (VER).
B: serve una prova `OwnerProof` valida e un'attesa di 10 minuti con conferma finale.
Risposta prevista: **A**, p = 0,75.

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Fonti

| Fonte (anno) | Decisione |
|---|---|
| Regolamento (UE) 2024/1689, AI Act, art. 14(4)(e): pulsante di arresto o procedura simile che porta il sistema a uno stato sicuro (2024); obbligo per i sistemi ad alto rischio, qui **buona pratica**: si **rischia** se il prodotto è distribuito | STP-D1, STP-02 |
| Direttiva (UE) 2024/2853 sulla responsabilità per danno da prodotti difettosi, include il software (2024); per l'uso proprio **buona pratica**, si **rischia** se distribuito | STP-D3 |
| IETF RFC 9700, Best Current Practice for OAuth 2.0 Security, BCP 240 (gennaio 2025) | STP-D5 |
| OpenID Shared Signals Framework 1.0, CAEP 1.0, RISC 1.0, specifiche finali (settembre 2025) | STP-D8 |
| OWASP Top 10 for Agentic Applications (dicembre 2025) | STP-D2, STP-D7 |
| Regolamento (UE) 2016/679 GDPR, art. 33 e art. 2(2)(c); L. 132/2025 | STP-D7, §10 |

## Storico

- 2026-11-02 — prima bozza (run cloud STOP-REMOTO-E-REVOCA-SPEC1), dalla riga #30 del rapporto, con L10, L32, L35 e CON C5.
- 2026-11-02 — rev. 1 dopo la revisione indipendente (codice e sicurezza): tutte le strade d'uscita e d'entrata (STP-14,
  STP-15), `StopId` e ambito nella stessa transazione, righe sospese prima della revoca (STP-16), prova monouso (STP-17),
  canale Ryzhuk OS firmato e solo di stop, codici chiusi, `ct = default`, test mancanti.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 2: `IDelegationRevoker.Kind` dichiarato dal titolare, un Kind per
  revoker, nessun elenco chiuso; un solo `SafetyAlert` a testo fisso (C26), anche con Ryzhuk OS irraggiungibile, il resto
  nel pannello e poi come Kind `Report`; `StopId` nel ricevuto; motivo di STP-D2 e nota per L29; AI Act art. 14 e
  direttiva 2024/2853 come buona pratica.
- 2026-11-02 — rev. 3 dopo il ricontrollo: `SafetyAlert` con gli enum `AlertSource.Stp` e `Severity.Critical` di GUI §3.5 (§4 punto 4).
