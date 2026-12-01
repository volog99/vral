# SESSIONE-AGENTE-ISOLATA — l'account Windows e il desktop di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud SESSIONE-AGENTE-ISOLATA-SPEC1) |

Riga #89 del rapporto «Spec mancanti di Carlo per area» (priorità alta, fusa con ISOLAMENTO-ACCOUNT-AGENTE-WINDOWS): «Account
Windows standard e desktop di Carlo, separati da quelli del capo». Oggi la UI Automation gira nella sessione dell'owner (UIA §5)
e ogni processo di Carlo ha il SID dell'owner. Prefisso **SAI**. Possiede L52 (`IAgentWorkspace`); legge L9, L10, L20, L25.

## Rapporti con codice e spec esistenti

Codice localizzato con `scripts/ref.ps1`, base 30400024:

| Simbolo | File:righe | Uso qui |
|---|---|---|
| `UiAutomationService` | `src/Ryzhuk.Assistant.Core/UiAutomation/UiAutomationService.cs:31-120` | Riusato nel processo di Carlo; ricontrolla lo stop prima di ogni chiamata. |
| `IUiDriver` | `src/Ryzhuk.Assistant.Core/UiAutomation/IUiDriver.cs:17-32` | Driver FlaUI sul desktop di Carlo. |
| `PerceptionService` | `src/Ryzhuk.Assistant.Core/Perception/PerceptionService.cs:10-186` | Resta nella sessione dell'owner. |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | Specchio dello stop; `Changed` avvia SAI-08. |
| `ProcessSpawner`, `IOwnerTokenSource` | `src/Ryzhuk.PrivilegedBroker/ProcessSpawner.cs:65-311`, `:24-28` | Oggi solo token dell'owner; SAI aggiunge quello di Carlo. |
| `WindowsProcessCreator` | `src/Ryzhuk.PrivilegedBroker/WindowsProcessCreator.cs:7-109` | Fisso `winsta0\default` (riga 24), nessun desktop nella richiesta: da aggiungere (§10.10). |
| `WindowsProcessJob` | `src/Ryzhuk.Assistant.Core/Runtime/WindowsProcessJob.cs:18-339` | Job object riusato per Carlo. |
| `IExecutionSandbox` | `src/Ryzhuk.Assistant.Core/Broker/IExecutionSandbox.cs:89-104` | Non sostituita: messa nell'account di Carlo. |
| `PathScope` | `src/Ryzhuk.Assistant.Core/Broker/PathScope.cs:3-173` | Controllo lato host; l'ACL è il secondo muro. |
| `EgressSanitizer` | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` | Base di USC (L20) per l'uscita. |
| `LocalSecretBox` | `src/Ryzhuk.Assistant.Core/Security/LocalSecretBox.cs:6-60` | DPAPI dell'owner: Carlo non può decifrarlo (SAI-S2). |
| `ITrayTokenSource` | `src/Ryzhuk.Assistant.Tray.Core/ITrayTokenSource.cs:6-11` | Legge `owner.token`: il percorso «stesso utente» di UIA §4 che SAI chiude per Carlo. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Tentativi negati (SAI-06), concessioni (SAI-05). |

Nessun codice crea oggi account locali, desktop separati o filtri di rete per SID (solo `CreateProcessAsUser` nel Broker). Spec usate, senza ridefinirle:
- **UIA** (`2026-10-27-broker-uia-design.md`): §4 minaccia «stesso utente», §4.1 rischio accettato, §5 «nel processo della
  sessione utente», UIA D3 (shell SYSTEM), UIA D5 (nessuna pausa). SAI sposta *dove* gira l'automazione, non *cosa* può fare.
- **STR** (ramo STRUMENTI-SPEC1): S5 (Chromium di Carlo e Chrome dell'owner), S8 (Laboratorio WSL2), S15 («pieno controllo» di
  browser, email, calendario), S17 (il PC diventerà di Carlo), ST-S1 un solo varco, ST-S2 segreti fuori dal modello, ST-S3,
  ST-S9 freno sotto 1 s, ST-S10 registro a catena, §8.1-§8.2.
- **L9** credenziali: ECO-D4 e STR ST-S2 (SSB aggiunge rotazione): SAI non ha un deposito proprio.
- **L10** stop: STP `EmergencyStop` (`IsEngaged`, `EngageAsync(StopScope, reason)`, `ReleaseAsync(OwnerProof)`), facciata su
  `AutonomyMode.EmergencyStop` (STP-D1); SAI lo legge, non lo duplica.
- **L20** uscita: USC (estende ST-S13 e `EgressSanitizer`): ogni byte in uscita dal desktop di Carlo passa da lì.
- **L25** dispositivi e pannello: FAB (identità Ed25519) e CLK (codice monouso e cookie HttpOnly). Il desktop di Carlo non è un
  dispositivo FAB e non ha mai il cookie del pannello.
- **L24** messaggi all'owner (PRE) e **L1** stato di guida (GUI `IDrivingState`): avvisi di SAI-06, domande di SAI-11.
- **C11** caveau, **C19** classi d'accesso, **C25** nessuna zona «chiede sempre».

## 1. Decisioni

| ID | Decisione | Fonte | p |
|---|---|---|---|
| SAI-D1 | Carlo agisce sul PC con un **account locale standard** proprio (niente gruppo Administrators), distinto da quello dell'owner. Ogni processo d'azione di Carlo (worker UIA, Chromium, strumenti) gira con quel SID. Il Core resta nell'account dell'owner e comanda il worker da fuori. | Microsoft Learn, «Windows 11 security book – Agentic security» (2025): account agente standard separato | 0,85 |
| SAI-D2 | Fase 1: **desktop proprio** (`WinSta0\CarloDesk`) creato dal Broker nella sessione interattiva, con DACL solo per il SID di Carlo e SYSTEM. Fase 2: sessione Windows separata («agent workspace» quando Microsoft la apre agli sviluppatori). | Microsoft Learn 2025 (agent workspace con desktop proprio); heise 2025 (non è una macchina virtuale) | 0,70 |
| SAI-D3 | La spec dice **cosa isola e cosa no** (§3.3): isola file, registro utente, DPAPI e token dell'owner; non isola SYSTEM, il kernel, gli appunti della window station in fase 1, le cartelle concesse. | heise 2025; UIA §4 | 0,85 |
| SAI-D4 | Accesso ai file dell'owner solo con **concessioni** esplicite per cartella (ACE sul SID di Carlo, lettura o lettura-scrittura, con scadenza). Ogni concessione è una voce di `AuditLedger` (SAI-S5); nessun deposito nuovo. | Microsoft Learn 2025 (cartelle note concesse, revoca in ogni momento) | 0,75 |
| SAI-D5 | Credenziali solo da L9 (iniettore, ST-S2); uscite solo da L20 (filtri WFP per SID + proxy USC); stop L10 valido sul desktop di Carlo con uccisione del Job object in meno di 1 s (ST-S9). | L9, L10, L20; OWASP Agentic Top 10 (2025): least agency + osservabilità | 0,85 |
| SAI-D6 | Il «pieno controllo» di STR S15 resta, ma passa dai canali tipizzati (ChromeBridge, Gmail e calendario delegati, Broker). Agire con la UIA sul **desktop dell'owner** è un tipo d'azione separato che cresce con la fiducia (C25). Dipende da SAI-Q1 = A: con B cadono SAI-11 e la chiusura di SAI-S2 per l'automazione nella sessione dell'owner. | STR S15, S11(4); C25 | 0,70 |
| SAI-D7 | Ogni tentativo negato di oltrepassare il confine (file, processo, rete, desktop) è **tracciato**: evento di sicurezza Windows + voce in `AuditLedger` + avviso all'owner con un Kind di L24. | AI Act art. 14 (sorveglianza umana, buona pratica); CRA allegato I (registrazione degli accessi, buona pratica) | 0,80 |

Norme e applicabilità (uso personale dell'owner, non alto rischio, non sul mercato):
- **GDPR** artt. 25 e 32: per i dati dell'owner trattati dall'owner vale l'esenzione domestica art. 2(2)(c) ⇒ buona pratica; i
  file possono contenere dati di terzi o del lavoro (OD3): un prodotto distribuito «rischia» senza misure tecniche (§10.6).
- **AI Act** (Reg. UE 2024/1689) art. 14: obbligatorio solo per l'alto rischio, che Carlo non è ⇒ buona pratica (SAI-10).
- **CRA** (Reg. UE 2024/2847) allegato I, «secure by default» e minimo privilegio: vale per prodotti sul mercato ⇒ per Carlo
  buona pratica; se distribuito «rischia» (§10.6).
- **Licenza di Windows client**: un secondo account locale è ammesso; una seconda sessione interattiva contemporanea rischia di
  non esserlo (§10.3): la fase 1 usa un desktop.

## 2. Requisiti

- **SAI-01** L'account `carlo-agent` (nome in SAI-Q4) è locale, standard, senza diritti di accesso remoto né di servizio, membro
  solo di `Users`. Il Broker (SYSTEM) lo crea, abilita e disabilita; nessun altro.
- **SAI-02** Token preferito da S4U, senza password salvata (§10.2); se serve una password, è casuale (32 byte almeno), generata dal Broker, conservata solo in L9 (compartimento
  Credenziali, C11), mai vista dal modello né in log; ruotata secondo SSB.
- **SAI-03** Ogni processo d'azione di Carlo parte con `CreateProcessAsUser` col token di `carlo-agent`, su `WinSta0\CarloDesk`,
  dentro un Job object del Broker con `KILL_ON_JOB_CLOSE`, senza ereditare handle né variabili dell'owner. Token ristretto (tolti
  `SeShutdownPrivilege` e simili); limiti UI del Job: niente lettura né scrittura degli appunti, atom globali, cambio di desktop,
  handle di altri processi, uscita da Windows; limite di tempo per processo.
- **SAI-04** All'avvio del desktop il Broker esegue un `AccessCheck` reale col token di Carlo (gruppi `Authenticated Users`,
  `INTERACTIVE`, `Users` compresi), non una ricerca di ACE col suo SID, su: profilo e `HKCU` dell'owner, `owner.token`, radice dei
  dati, cartella delle missioni, cartella d'installazione, configurazione fissata, repository. Se una è leggibile (profilo,
  token) o scrivibile (tutte), niente avvio e `EarlyWarning` col percorso (fuori dai canali locali senza percorso, §4): una DLL o un hook git scritti da Carlo girerebbero come owner (UIA §4.1).
- **SAI-05** Concessioni di cartella: `FolderGrant(Path, Access, Until, Reason)`; nascono solo da `OwnerCommand` + `OwnerProof` (VER),
  mai da una richiesta del worker; vietate sui percorsi di SAI-04 (rifiuto + `BoundaryEvent`); scritte dal Broker come ACE esplicite e
  registrate in `AuditLedger`; scadute ⇒ tolte; elenco leggibile dal pannello. Default in SAI-Q3. Ogni operazione del Broker su un percorso che Carlo può scrivere
  (ACE, pulizia del profilo) si fa impersonando `carlo-agent` o senza seguire i reparse point (`FILE_FLAG_OPEN_REPARSE_POINT`):
  una giunzione piantata da Carlo non deve portare una cancellazione o un DACL di SYSTEM nel profilo dell'owner o in System32.
- **SAI-06** Ogni accesso negato del SID di Carlo a un oggetto dell'owner sotto SACL (evento di sicurezza 4656 con esito
  fallito; numero dell'evento da verificare nel piano) diventa un `BoundaryEvent` nel `AuditLedger` e un candidato `EarlyWarning` (L24) per l'owner. Fuori dai canali locali l'avviso ha testo fisso, senza `Target` né `ProcessImage` (§4).
- **SAI-07** Rete: filtri WFP del Broker al livello ALE con condizione sull'utente (SID di Carlo), loopback compreso: permesso
  solo verso il proxy locale di USC (L20), con peso più alto del blocco generale; niente accesso alla porta del Core né al
  pannello (L25). Le regole di Windows Defender Firewall non bastano (niente loopback, il blocco vince sul permesso, §10.7). Senza filtri attivi il desktop non parte (fail-closed).
- **SAI-08** Stop (L10): a `EmergencyStop.IsEngaged` vero o a `CapabilityEmergencyStop.Changed(true)` il Broker chiude il Job
  object, **uccide ogni processo il cui token ha il SID di Carlo in ogni sessione** (anche quelli nati fuori dal Job via WMI, COM
  fuori processo o attività pianificate), cancella le attività pianificate dell'account, chiude `CarloDesk` e disabilita
  l'accesso, entro 1 s (ST-S9). Il Broker legge da solo lo stato persistito dello stop. Nessun avvio
  finché lo stop è attivo.
- **SAI-09** Dopo `ReleaseAsync(OwnerProof)` il desktop riparte **pulito**: profilo temporaneo svuotato, concessioni scadute tolte; le
  missioni riprendono come prevede STP.
- **SAI-10** L'owner vede il desktop di Carlo in diretta nel pannello e ne prende il controllo con un clic (STR §8.1), attraverso
  l'accesso CLK (L25); la vista è un flusso di immagini, mai un canale d'ingresso dal desktop di Carlo verso il pannello. Le immagini vanno solo sui canali locali; ai modelli solo via CERVELLO2 `IsAllowedFor`.
- **SAI-11** Agire sul desktop dell'owner (UIA nella sua sessione) è il tipo d'azione `OwnerDesktop.Act`, con livello di fiducia
  proprio (STR §6, C25). La proposta di salirlo è un `Question` (L24), rimandata alla sosta confermata (GUI-D7) in marcia.
- **SAI-12** Le credenziali entrano nel desktop di Carlo solo per azione, dall'iniettore di L9; il gestore password del Chromium di
  Carlo è spento e nessun segreto L9 resta su disco nel profilo di `carlo-agent` (cookie di sessione: §10.4).
- **SAI-13** Il canale Core → worker è una named pipe dal nome casuale, un'istanza sola (`FILE_FLAG_FIRST_PIPE_INSTANCE`), DACL per
  il SID di Carlo, e il Core accetta solo il client il cui PID è quello lanciato da `LaunchAsync` (il SID da solo non è identità:
  ogni processo di Carlo lo ha). Le risposte del worker sono `WorkerReply` «non fidate» (ST-S3), di classe `Unknown` (= Caveau, C19) finché il Core non le classifica.
- **SAI-14** Uomo morto nel Broker: se il Core non risponde per più di `HeartbeatSeconds` (configurabile, al massimo 2) il Broker
  applica SAI-08 da solo; un Core bloccato non impedisce lo stop. Mai ripiego sulla sessione dell'owner (UIA §6).

## 3. Pezzi

### 3.1 Tipi (nomi C#, propri di SAI, non condivisi)
```csharp
public enum WorkspaceState { Off, Starting, Ready, Stopped, Faulted }
public enum GrantAccess { Read, ReadWrite }
public sealed record FolderGrant(string Path, GrantAccess Access, DateTimeOffset Until, string Reason);
public sealed record AgentLaunch(string ImagePath, IReadOnlyList<string> Args, string Purpose);
public sealed record BoundaryEvent(DateTimeOffset At, string Kind /* file|process|network|desktop */,
    string Target, string ProcessImage, bool Denied,
    AccessClass Access);                    // calcolato dal Broker

public enum WorkerReplyKind { Text, Image }
public sealed record WorkerReply(WorkerReplyKind Kind, ReadOnlyMemory<byte> Payload,
    AccessClass Access = AccessClass.Unknown);          // Unknown vale Caveau (C19)

public interface IAgentWorkspace                        // nel Core (account dell'owner)
{
    WorkspaceState State { get; }
    Task<WorkspaceState> StartAsync(CancellationToken ct);
    Task<int> LaunchAsync(AgentLaunch launch, CancellationToken ct);   // PID nel Job object
    Task StopAllAsync(string reason, CancellationToken ct);
    IReadOnlyList<FolderGrant> Grants { get; }
}

public interface IAgentAccountProvisioner               // nel Broker (SYSTEM)
{
    Task EnsureAccountAsync(CancellationToken ct);      // SAI-01, SAI-02
    Task DisableLogonAsync(string reason, CancellationToken ct);
    Task EnableLogonAsync(CancellationToken ct);        // solo con stop non attivo
    Task<bool> VerifyOwnerProfileClosedAsync(CancellationToken ct);  // SAI-04
}

public interface IBoundaryWatcher                       // nel Broker, legge il registro Sicurezza
{
    IAsyncEnumerable<BoundaryEvent> WatchAsync(CancellationToken ct);
}
```

### 3.2 Componenti
| Pezzo | Dove | Nuovo o riuso |
|---|---|---|
| `AgentWorkspaceHost : IAgentWorkspace` | Core | nuovo; legge `EmergencyStop` (L10) prima di ogni `LaunchAsync` |
| `AgentAccountProvisioner` | Broker | nuovo; password da e per L9 |
| `WorkspaceDesktop` | Broker + aiutante nella sessione dell'owner | nuovo; il Broker (sessione 0) avvia un aiutante nella sessione interattiva: chiama `CreateDesktop` su `WinSta0` con DACL, aggiunge al DACL di `WinSta0` un'ACE minima per il SID di Carlo (senza, user32 non si inizializza) e tiene aperto l'handle finché il desktop vive (§10.1). DACL di `CarloDesk` per Carlo: lettura, scrittura, creazione di finestre e hook, **mai** `DESKTOP_SWITCHDESKTOP`; DACL del desktop `Default` mai toccato. Token dell'aiutante: owner, senza privilegi in più |
| `AgentTokenSource` | Broker | nuovo, accanto a `IOwnerTokenSource`; `LogonUser` con la password L9 (S4U: §10.2) |
| `AgentProcessLauncher` | Broker | riuso di `WindowsProcessCreator` (con il desktop come argomento, §10.10) + `WindowsProcessJob` |
| `Ryzhuk.AgentWorker.exe` | account di Carlo | nuovo; ospita `UiAutomationService` e guida il Chromium di Carlo (STR §8.1) |
| `WorkspaceNetworkFilter` | Broker | nuovo; filtri WFP per SID verso il solo proxy USC (SAI-07) |
| `BoundaryWatcher : IBoundaryWatcher` | Broker | nuovo; SACL sugli oggetti dell'owner, eventi d'accesso falliti (SAI-06) |
| `WorkspaceLiveView` | pannello | nuovo; immagini dal worker, presa di controllo (SAI-10) |

### 3.3 Cosa isola e cosa no (SAI-D3)
| Isolato dal SID diverso | Non isolato |
|---|---|
| file dell'owner che l'`AccessCheck` di SAI-04 trova chiusi al token di Carlo | il Broker SYSTEM e la sua shell libera (UIA D3, UIA §4.1): SYSTEM legge tutto |
| `HKCU` e profilo dell'owner | il kernel e i driver: una falla locale di elevazione rompe il confine |
| DPAPI `CurrentUser` dell'owner (`LocalSecretBox`, `owner.token`) | appunti e atom di `WinSta0` sono condivisi fra desktop: li chiudono solo i limiti UI del Job (SAI-03) |
| finestre e hook del desktop dell'owner (desktop diverso, `Default` intatto) | le cartelle concesse e i file aperti a `Users`, `Authenticated Users`, `Everyone` (es. sotto `C:\`) |
| processi di Carlo fuori dal Job (WMI, COM, attività): li chiude lo stop per SID (SAI-08) | durante la presa di controllo, un hook di tastiera su `CarloDesk` vede ciò che l'owner digita lì |
| la porta del Core e il pannello (filtri WFP per SID) | ciò che l'owner incolla o mostra nel desktop di Carlo durante la presa di controllo |

## 4. Flusso

1. Missione con passo UIA o browser di Carlo → `ActionGateway` (ST-S1) decide; nessun passo nuovo di approvazione introdotto da SAI.
2. `AgentWorkspaceHost.StartAsync`: controlla `EmergencyStop.IsEngaged` (falso, altrimenti rifiuto) → Broker: `EnsureAccountAsync`,
   `VerifyOwnerProfileClosedAsync`, filtri WFP attivi, `CarloDesk` creato → `Ready`.
3. `LaunchAsync`: `AgentTokenSource` → `CreateProcessAsUser` su `CarloDesk` nel Job object → worker si collega alla pipe (SAI-13).
4. Il worker esegue i passi; ogni uscita torna al Core come `WorkerReply` non fidata, `Access` Unknown = Caveau finché non
   classificata (testo dello schermo e immagini della vista comprese); le immagini solo ai canali locali, ai modelli solo via
   CERVELLO2 `IsAllowedFor`; credenziali iniettate per passo (L9); traffico via proxy USC (L20).
5. `BoundaryWatcher` gira sempre: un accesso negato → `BoundaryEvent` → `AuditLedger` → candidato `EarlyWarning` (L24).
6. Stop (L10) → SAI-08; uscita dallo stop con `OwnerProof` → SAI-09.
7. Fine missione: Job object chiuso; l'aiutante tiene `CarloDesk` e lo chiude dopo `IdleMinutes`.

Messaggi all'owner: `EarlyWarning` per il confine (SAI-06), `Access` = il più alto degli input (C19, L24). `Target` lo sceglie
chi attacca: un percorso sconosciuto vale Caveau (decisione 23), `Confidential` solo se riconosciuto in una cartella di lavoro.
Fuori dai canali locali (Telegram, relay) l'avviso ha un testo fisso («tentativo negato al confine», per il Caveau «hai una cosa
nel caveau»), senza `Target` né `ProcessImage`; il dettaglio nel pannello; se `Access` è Caveau, solo nel caveau con `OwnerProof` (VER). `Question` per la presa di controllo proposta e per `OwnerDesktop.Act` (SAI-11). In marcia vale
`IDrivingState.AllowsChannel` (L1): l'avviso breve attende finché `AllowsChannel` è falso; le proposte attendono la sosta
confermata (GUI-D7). SAI non scrive sulla corsia L35.

## 5. Difese

- **SAI-S1** Fail-closed: senza account verificato, filtri WFP attivi, DACL del desktop e stop disattivo, niente avvio e mai
  ripiego sul desktop dell'owner.
- **SAI-S2** Il worker non può leggere `owner.token` (ACL + DPAPI di un altro utente): chiude per i processi di Carlo il percorso
  residuo di UIA §4 («processo dello stesso utente legge il bearer»). Resta aperto per gli altri processi dell'owner.
- **SAI-S3** Il worker non raggiunge la porta del Core né il pannello (SAI-07): un worker dirottato da un prompt nascosto nello schermo
  non può approvare lease (`ApprovalsEndpoints`, UIA §4.1).
- **SAI-S4** Il Job object limita processi figli, memoria e tempo; `KILL_ON_JOB_CLOSE` e uomo morto (SAI-14).
- **SAI-S5** Le concessioni sono ACE esplicite con scadenza, mai l'aggiunta di `carlo-agent` a gruppi; la concessione si registra
  come voce di `AuditLedger`, e quella voce è il riferimento per «ACE senza concessione registrata», che viene tolta e tracciata.
- **SAI-S6** Le richieste del worker al Broker (es. installare un programma) partono con origine «non fidata» (UIA §3, guardia
  taint); il Broker non avvia mai processi col token dell'owner su richiesta del worker. La pipe del Broker resta con ACL owner e
  SYSTEM: Carlo non vi si collega mai; lo stop per SID (SAI-08) impedisce che un suo processo ne occupi il nome.
- **SAI-S7** I campi `Target` e `ProcessImage` di `BoundaryEvent` li sceglie chi tenta l'accesso: sono testo non fidato (ST-S3),
  mostrati come testo, mai usati per decidere; fuori dai canali locali non compaiono (SAI-06).

## 6. Errori

| Errore | Effetto |
|---|---|
| Account mancante o corrotto | `Faulted`; il Broker lo ricrea al prossimo `StartAsync`; voce di audit |
| ACL del profilo dell'owner aperta a `carlo-agent` | `Faulted`, niente avvio, `EarlyWarning` con il percorso |
| Filtro WFP assente, o tolto da terzi durante il lavoro | Job object chiuso, `Faulted` |
| Pipe Core → worker caduta | uomo morto (SAI-14), missione in pausa come UIA §6 |
| Elemento UIA fuori da `CarloDesk` | il worker non lo vede: passo fallito, mai salto al desktop dell'owner senza `OwnerDesktop.Act` |
| Lettura del registro Sicurezza negata | `BoundaryWatcher` degradato segnalato nel pannello; le negazioni NTFS restano attive |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/AgentWorkspace/`: fake di Windows per la logica. Le classi su Windows reale (account, desktop,
ACL, filtri WFP) stanno nella categoria opt-in `WindowsIsolation`, fuori da `verify`: account con suffisso casuale, pulizia in
`finally`, profilo «owner» finto in una cartella temporanea (nessun progetto di test nuovo).

| Test | Requisito |
|---|---|
| `EnsureAccount_CreatesStandardUserWithoutAdmin` | SAI-01 |
| `AccountPassword_OnlyInCredentialStore_NeverLogged` | SAI-02 |
| `Launch_UsesAgentTokenDesktopAndJob` | SAI-03 |
| `AgentProcess_ReadsOwnerProfile_DeniedAndAudited` (processo di Carlo prova a leggere il profilo dell'owner ⇒ negato e tracciato: `AuditLedger` + candidato `EarlyWarning`) | SAI-04, SAI-06 |
| `OwnerProfileAclOpen_WorkspaceRefusesToStart` | SAI-04 |
| `ExpiredGrant_AceRemovedAndAudited` | SAI-05 |
| `AgentProcess_DirectOutbound_Blocked_ProxyAllowed`, `AgentProcess_CorePort_Unreachable` | SAI-07 |
| `EmergencyStop_KillsJobAndDisablesLogonWithinOneSecond` | SAI-08 |
| `Launch_WhileStopEngaged_Refused` | SAI-08 |
| `Release_RestartsCleanProfile` | SAI-09 |
| `LiveView_IsOutputOnly_NoInputFromWorker` | SAI-10 |
| `OwnerDesktopAct_ProposalDeferredWhileDriving` | SAI-11 |
| `Credential_InjectedPerStep_NotPersistedInAgentProfile` | SAI-12 |
| `WorkerReply_MarkedUntrusted` | SAI-13 |
| `BrokerLinkLost_DeadManKillsJob` | SAI-14 |
| `AgentProcess_CannotDecryptOwnerToken` | SAI-S2 |
| `MissingNetworkFilter_WorkspaceRefusesToStart` | SAI-S1 |
| `JobLimits_ExceededProcessCount_Killed` | SAI-S4 |
| `UnregisteredAce_RemovedAndAudited` | SAI-S5 |
| `WmiSpawnedAgentProcess_KilledByStop` | SAI-08 |
| `HungCore_BrokerDeadManStops` | SAI-14 |
| `WritableInstallDir_WorkspaceRefusesToStart` | SAI-04 |
| `JunctionInAgentProfile_CleanupDoesNotFollow` | SAI-05 |
| `AgentProcess_SwitchDesktopOpenDefaultClipboard_Denied` | SAI-03 |
| `OtherAgentProcess_ConnectsWorkerPipe_Rejected` | SAI-13 |
| `DeniedNetworkAndProcess_AuditedAsBoundaryEvent` | SAI-06 |
| `BoundaryEventFields_RenderedAsUntrustedText` | SAI-S7 |
| `WorkerRequest_NeverSpawnsWithOwnerToken` | SAI-S6 |
| `BoundaryEvent_TargetNeverInRemoteChannelText` | SAI-06, SAI-S7 |
| `WorkerReply_UnknownClass_NotRoutedToCloud`, `LiveView_NeverOnTelegramOrRelay` | SAI-10, SAI-13 |
| `WorkerRequestedGrant_NotApplied`, `Grant_OnProtectedPath_Refused` | SAI-05 |
| `NetworkFilterRemovedAtRuntime_JobKilled` | SAI-07, SAI-S1 |
Revisione di sicurezza indipendente (`revisore-sicurezza`) su ogni task: percorso di sicurezza (processi, Broker, credenziali).

## 8. Rischi noti

1. Un desktop separato nella stessa window station non è una sandbox: appunti e atom restano chiusi solo se i limiti UI del Job
   (SAI-03) reggono; un processo fuori dal Job li riapre finché lo stop per SID non lo chiude (SAI-D3).
2. La shell SYSTEM del Broker (UIA D3) attraversa ogni confine: SAI la traccia ma non la limita senza modificare UIA (§10.5).
3. Rendering e screenshot su un desktop non attivo possono mancare: i livelli L2 e L3 di UIA §5 (visione) potrebbero non
   funzionare in fase 1 (§10.1).
4. Programmi installati «per utente» dall'owner non esistono per `carlo-agent`: serve un'installazione per macchina via Broker.
5. Registro Sicurezza pieno di eventi SACL: filtri solo sul SID di Carlo e sugli oggetti dell'owner.
6. Un'elevazione locale (falla del kernel) rompe tutto: aggiornamenti tempestivi sono la difesa (UIA uso 3).

## 9. Fasi

- **Fase 1 (dichiarata):** account standard, `CarloDesk` nella sessione dell'owner, Job object, filtri WFP per SID verso il proxy
  USC, SACL e `BoundaryWatcher`, stop L10, concessioni con scadenza, vista e presa di controllo. Prima il worker UIA, poi il
  Chromium di Carlo.
- **Fase 2:** sessione separata con la piattaforma «agent workspace» di Windows quando aperta a terzi (firma dell'agente,
  account gestito dal sistema); appunti propri; attività non fidate pesanti in Windows Sandbox o Hyper-V.
- **Fase 3:** il PC diventa di Carlo (STR S17): l'owner usa i propri dispositivi, `carlo-agent` diventa l'account principale e il
  confine si rovescia (ChromeBridge remoto, STR SP6).

## 10. Da verificare prima del piano

1. UIA (FlaUI/UIA3) e cattura dello schermo su un desktop non attivo (`CarloDesk` mentre l'owner usa `Default`): funziona
   `PrintWindow`? `SendInput` arriva solo al desktop di input: i pattern UIA funzionano, clic e tastiera sintetici forse no. Presa di controllo (SAI-10): o `SwitchDesktop` chiamato dall'aiutante dell'owner, mai da Carlo
   (l'owner vede il desktop di Carlo al posto del suo, ritorno con un tasto dell'aiutante) o input inoltrato da un processo su `CarloDesk`; da scegliere nel piano. Se la cattura non va, L2/L3 di
   UIA §5 restano nella fase 2. Da verificare anche il ciclo di vita del desktop (aiutante, §3.2).
2. `LogonUser` con password contro S4U (`LsaLogonUser`) per il token di `carlo-agent`: profilo caricato, nessuna credenziale di rete.
3. Licenza di Windows client per una seconda sessione interattiva contemporanea: da verificare (rischia di non essere ammessa).
4. Cookie di sessione del Chromium di Carlo: sono segreti di L9 (devono stare nel caveau) o dati del profilo? Da decidere con SSB.
5. Modifica alla madre UIA (L27): in §4 aggiungere la sorgente di token di Carlo accanto a `IOwnerTokenSource`; in §5 «Dove»
   diventa il desktop di Carlo; eventuale regola per la shell SYSTEM su richiesta dal worker (SAI-Q2). Da portare nel piano UIA.
6. Applicabilità di GDPR art. 32 e CRA allegato I se il prodotto fosse distribuito: rischia, da verificare con un professionista.
7. Filtri WFP con condizione sull'utente (`FWPM_CONDITION_ALE_USER_ID`) sul loopback e precedenza per peso fra permesso e blocco,
   anche su Windows 11 Home; le regole del Firewall (`-LocalUser`) non filtrano il loopback: da verificare.
8. Pezzo mancante nei confini: un **luogo d'esecuzione** comune per i processi di Carlo (worker UIA, Chromium STR §8.1,
   `ToolForge` e sandbox STR S2/S8, agenti di codice). Proposta: riga L52 «Luogo
   d'esecuzione delle azioni di Carlo — SAI `IAgentWorkspace`»; THM propone L53 (UIA); finché non c'è, SAI non ne impone l'uso alle altre spec.
9. Spec dei rami non fusi (STR, STP, ECO): progetto, non prova; RFC-020 non letta.
10. Codice del Broker da cambiare nel piano: `WindowsProcessCreator` scrive fisso `winsta0\default` e `ProcessCreateRequest` non
    ha un campo desktop; serve un argomento desktop validato dal Broker (mai scelto dal chiamante). `WindowsProcessJob`
    (righe 186-192) non imposta limiti UI né di tempo: vanno aggiunti per SAI-03.
11. Sandbox dei comandi, `ToolForge` e Chromium condividono il SID del worker e ne leggono la memoria: valutare un SID proprio o
    un AppContainer per ciascuno (fase 2 se costoso).

### Fonti
- Microsoft Learn, «Windows 11 security book – Agentic security» (2025, aggiornato 2025-11-18) → SAI-D1, SAI-D2, SAI-D4.
- Microsoft, Windows Experience Blog, «Securing AI agents on Windows» (2025-10-16) → SAI-D2, SAI-10.
- heise online, critica all'«agent workspace» (2025, `heise.de/-11084862`) → SAI-D3.
- OWASP GenAI Security Project, «Top 10 for Agentic Applications» (dicembre 2025): least agency e osservabilità → SAI-D5, SAI-D7.
- Reg. (UE) 2024/1689 (AI Act) art. 14 → SAI-D7, SAI-10 (buona pratica).
- Reg. (UE) 2024/2847 (Cyber Resilience Act) allegato I → SAI-D7 (buona pratica; rischia se distribuito).

## 11. Punti aperti per l'owner

- **SAI-Q1** Cosa resta visibile a Carlo del tuo PC (attrito con STR S15).
  A: Carlo lavora sul suo desktop; il tuo Chrome, la tua Gmail e il tuo calendario li controlla per intero dai canali di STR
  (ChromeBridge e accesso delegato), e cliccare sulle tue finestre è un tipo d'azione a parte che cresce con la fiducia.
  B: la UI Automation gira anche nella tua sessione come oggi (UIA §5); il desktop di Carlo serve solo per il suo browser e gli
  strumenti nuovi.
  Risposta prevista: A, p=0,70 (tiene S15 e chiude il percorso «stesso utente»).
- **SAI-Q2** La shell SYSTEM del Broker chiesta da un processo del desktop di Carlo.
  A: il Broker rifiuta gli argomenti che toccano il tuo profilo se l'origine è il desktop di Carlo, finché il tipo d'azione
  «profilo dell'owner» non sale con la fiducia (C25); modifica a UIA §4.1 da approvare nel piano UIA.
  B: resta come deciso il 2026-10-27 (shell libera, solo traccia nel registro).
  Risposta prevista: A, p=0,60.
- **SAI-Q3** Cartelle concesse all'inizio.
  A: nessuna tua cartella; una cartella di scambio dove tu metti i file e Carlo deposita i risultati.
  B: come l'anteprima di Microsoft: Documenti, Download, Desktop e Immagini in lettura e scrittura.
  Risposta prevista: A, p=0,65 (poi concessioni per cartella, con scadenza).
- **SAI-Q4** L'account di Carlo nella schermata di accesso di Windows.
  A: nascosto dalla schermata di accesso, visibile in Impostazioni e nel pannello.
  B: visibile come ogni altro utente.
  Risposta prevista: A, p=0,60.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima bozza, dalla riga #89 del rapporto «Spec mancanti di Carlo per
  area»; legge L9, L10, L20, L25; propone in §10 la riga condivisa «luogo d'esecuzione».
- 2026-11-03 — rev. 1 — correzioni del critico fresco G9 (SAI-06, SAI-S7, SAI-10, SAI-05, SAI-D4, SAI-S5, §6, §7, §10.8)
- 2026-11-03 — rev. 2 — ricontrollo del critico G9
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
