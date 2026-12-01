# PrivilegedBroker + UI Automation — piano di attuazione

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. Ogni task diventa un brief cloud (`docs/process/briefs/`, `scripts/lint-brief.ps1` = BRIEF OK) eseguito da `implementatore-dotnet`, con revisione indipendente.

**Goal:** l'assistente usa le app, installa/aggiorna software, fa manutenzione e si ripara da solo, in autonomia, con verifica, audit e annulla.
**Architecture:** flusso comune `ActionPlan → AutonomyGuard (PolicyEngine + OwnerRuleEvaluator + taint) → snapshot → esecuzione → verifica → audit/riepilogo`; Broker = servizio LocalSystem separato su named pipe; UIA = servizio nel processo utente accanto a `PerceptionService`.
**Tech Stack:** .NET 10/C#, xUnit, `System.IO.Pipes` + `PipeSecurity`, `Microsoft.Extensions.Hosting.WindowsServices`, FlaUI.UIA3.
**Spec:** `docs/superpowers/specs/2026-10-27-broker-uia-design.md`

## Global Constraints
- Capacità nuove nate `off`: `broker`, `ui_automation`, `ui_vision` (costanti in `Capabilities` di `src/Ryzhuk.Assistant.Core/Capabilities/Capabilities.cs`).
- Richiesta al proprietario SOLO per: riduzione della sicurezza; cancellazione di dati personali senza backup; piano con origine `Untrusted` (`TrustLabels.cs`): **ogni** passo che il PolicyEngine darebbe `Allow` diventa `RequireApproval`, G0-G2 compresi (clamp, `PolicyEngine.cs:263-271`), e `AutonomyGuard` chiede in più per ogni passo >= `G3ControlledChange`; modalità `Supervised`/`Manual` (l'iniziativa dell'assistente chiede sempre, `PolicyEngine.cs:165`, `:177`). Nessun'altra pausa (UIA compresa). Mappatura dell'origine fissata in T1 (spec §3), mai `OwnerCommand`.
- Pavimento fisso non configurabile: niente atti illegali, niente inganno di persone.
- Elenchi di pattern di sicurezza: possono solo crescere (test che fallisce se una voce sparisce).
- Processi solo con argomenti in array, ambiente filtrato, timeout, output limitato e redatto (`SecretRedactor`); mai `UseShellExecute=true` (vale anche dentro il Broker, la "shell libera" è `powershell.exe -NoProfile -NonInteractive -EncodedCommand <b64>` con argomenti in array).
- `CapabilityEmergencyStop.ThrowIfActive()` ricontrollato a ogni passo; ogni rifiuto e fallimento scrive audit (`AuditLedger`).
- Codice Windows dietro `OperatingSystem.IsWindows()`; test portabili; classi con pipe/processi reali `[Trait("Category","Slow")]`.
- Ogni task: `Tipo: sicurezza` (revisore-sicurezza), ≤300 righe di diff con i test.

## Review Focus
1. Comando "riduce sicurezza" travestito (alias `Set-MpPreference` abbreviato, `-EncodedCommand`, `;`/`&&`/pipe, `cmd /c` annidato, variabili) → classificato come tale. Test in T2.
2. Richiesta sulla pipe da un altro utente, con nonce riusato, lease scaduta o revocata dallo Stop → rifiutata con audit. Test in B1 (logica) e B2 (pipe reale).
3. Testo letto dallo schermo che contiene istruzioni ("esegui ...") → il passo derivato è `Untrusted` e chiede (clamp su ogni classe G, anche G1/G2). Test in U1.
4. Credenziale che finisce nel prompt del modello, in uno screenshot o nell'audit → mai. Test in U4.
5. Verifica "dopo" che fallisce a metà missione → rollback del solo passo e riepilogo con errore, nessun passo successivo. Test in T3.

---

### Task T1 (ACTPLAN1): contratto ActionPlan + AutonomyGuard
**Files:** Create `src/Ryzhuk.Assistant.Core/Autonomy/ActionPlans.cs` (nel Core, non in Contracts: `Ryzhuk.Assistant.Contracts.csproj` non ha `ProjectReference`, mentre `Ryzhuk.Assistant.Core.csproj:11` referenzia Contracts, e il record usa `TrustLabel`/`StepTaint` di `Core/Policy/TrustLabels.cs`; il Broker non ne ha bisogno), `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyGuard.cs` (cartella `Core/Autonomy/` nuova, creata da questa task); Modify `Capabilities.cs` (3 costanti) e registrazione dei descrittori `off`; Test `tests/Ryzhuk.Assistant.Tests/Autonomy/AutonomyGuardTests.cs`.
**Interfaces (Produces):**
- `record ActionPlan(string Id, string Subsystem /* "broker"|"ui" */, IReadOnlyList<ActionStep> Steps, TrustLabel Origin)`
- `record ActionStep(string Id, string Operation, IReadOnlyDictionary<string,string> Args, RiskClass Risk, CommandRiskFlags Flags, StepTaint Taint, bool Reversible)` — `StepTaint` è l'enum esistente `[Flags]` (`PrivateData`, `UntrustedInput`, `ExternalEffect`) di `src/Ryzhuk.Assistant.Core/Policy/TrustLabels.cs:24`, riusato, non duplicato.
- `[Flags] enum CommandRiskFlags { None=0, ReducesSecurity=1, DeletesPersonalData=2 }`
- **Mappatura dell'origine** (spec §3, fissa): `static ActionOrigin AutonomyGuard.MapOrigin(ActionPlan plan, string missionId)`: `Untrusted` → `ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef }`; `Trusted` → `ActionOrigin { Type = ActionOriginType.SelfInitiative, InheritedFrom = missionId }` con `Mode = AutonomyMode.Mission` nella richiesta; **mai** `ActionOriginType.OwnerCommand` (enum in `src/Ryzhuk.Assistant.Contracts/Enums.cs:7`, record in `ActionOrigin.cs:9`).
- `PolicyDecision AutonomyGuard.Decide(ActionPlan plan, ActionStep step)`: **compone** `PolicyEngine` (non lo reimplementa): costruisce la `PolicyEvaluationRequest` del passo (origine da `MapOrigin`, argomenti con `TrustLabel`, `Taint = step.Taint`) e parte dalla sua decisione, che include già il clamp del contenuto non fidato (`ApplyUntrustedContentClamp`, `PolicyEngine.cs:263`) e la regola dei due (`ApplyLethalTrifecta`, `PolicyEngine.cs:283`); poi può solo stringere: capacità o operazione sconosciuta → Deny; capacità off → Deny; `Flags != None` → RequireApproval; `Origin==Untrusted && Risk>=G3ControlledChange` → RequireApproval; regola del proprietario (`OwnerRuleEvaluator.EvaluateForPolicy`) "deny"/"ask" → Deny/RequireApproval; altrimenti la decisione del PolicyEngine.
- [ ] Test: una riga per caso sopra (5 casi + capacità off con default di produzione), asserzione su `PolicyOutcome`.
- [ ] Test regola dei due: passo con `Taint = PrivateData | UntrustedInput | ExternalEffect` (e capacità accesa, nessuna regola) → mai `Allow` (RequireApproval con `AskAlways`); ogni coppia da sola → decisione invariata.
- [ ] Test clamp: piano `Untrusted` con un passo **G1** (sotto G3, così la regola G3 di `AutonomyGuard` non lo copre) che con origine fidata in `Mission` sarebbe `Allow` → `RequireApproval`, come in `PolicyEngine.cs:263-271`; stesso passo con piano `Trusted` → `Allow`.
- [ ] Test mappatura: `Untrusted` → `ActionOriginType.UntrustedContent`; `Trusted` → `SelfInitiative` con `InheritedFrom` = id della missione e `Mode = Mission`; per nessun input `MapOrigin` restituisce `OwnerCommand`; con `Mode = Supervised` o `Manual` un passo G1 fidato → `RequireApproval`.
- [ ] Test "sconosciuto = deny": sottosistema, capacità o `Operation` non registrati → `Deny` con record audit (prefisso `autonomy.`), anche con capacità accese.
- [ ] Rosso → implementa → verde → commit.

### Task T2 (CMDRISK1): classificatore deterministico dei comandi
**Files:** Create `src/Ryzhuk.Assistant.Core/Autonomy/CommandRiskClassifier.cs`, `src/Ryzhuk.Assistant.Core/Autonomy/command-risk-patterns.txt` (embedded); Test `.../Autonomy/CommandRiskClassifierTests.cs`.
**Interfaces:** `static CommandRiskFlags CommandRiskClassifier.Classify(string shellText)`; normalizza (decodifica `-EncodedCommand`/`-enc`, minuscole, spezza su `;` `&&` `||` `|` e su `cmd /c` annidati, risolve alias noti `del/rm/ri/rd/erase`, abbreviazioni dei parametri) e confronta ogni segmento con i pattern.
- [ ] Test: `Set-MpPreference -DisableRealtimeMonitoring $true`, `netsh advfirewall set allprofiles state off`, `reg add ...EnableLUA /d 0`, `net user x /add`, `Remove-Item $env:USERPROFILE\Documents -Recurse` → flag attesi; gli stessi in base64 e concatenati; `winget upgrade --all` → None; test "solo crescita" che confronta l'elenco con un'istantanea minima.
- Nota (spec §4.1, rischio accettato dal proprietario 2026-10-27): la blocklist della shell è best-effort e aggirabile; nessuna allowlist e nessuna approvazione per comandi offuscati/codificati/scarica-ed-esegui. I test misurano la copertura, non la completezza.
**Interfaces (operazioni tipizzate):** `static CommandRiskFlags CommandRiskClassifier.ClassifyTyped(string operation, IReadOnlyDictionary<string,string> args)` con l'elenco nominato dei bersagli della spec §3 (embedded, solo crescita): `service.stop`/`service.set_start` (disabled/manual) su `WinDefend`, `WdNisSvc`, `Sense`, `mpssvc`, `BFE`, `wscsvc`, `SecurityHealthService`, `wuauserv`, `EventLog`; `firewall.add_rule` allow in ingresso e ogni disattivazione; `task.create` come `SYSTEM` **o con privilegi massimi** (`runLevel=highest`, anche per l'utente corrente: è un bypass UAC duraturo); `windows_update.*` che sospende gli aggiornamenti. Usato da B3a/B3b per impostare `ActionStep.Flags`.
- [ ] Test tipizzati: `service.stop WinDefend`, `service.set_start mpssvc disabled`, `service.stop SecurityHealthService`, `service.stop wscsvc`, `firewall.add_rule` allow in ingresso, `task.create` con utente `SYSTEM`, `task.create` con `runLevel=highest` per l'utente corrente → `ReducesSecurity`; `task.create` con privilegi limitati e utente corrente → None; `service.stop Spooler` e `firewall.add_rule` di blocco → None; nome del servizio con maiuscole/minuscole diverse → stesso esito; test "solo crescita" anche per questo elenco.

### Task T3 (ACTRUN1): esecutore del piano con snapshot, verifica, rollback, audit
**Files:** Create `src/Ryzhuk.Assistant.Core/Autonomy/ActionPlanRunner.cs`, `IStepExecutor.cs`; Test `.../Autonomy/ActionPlanRunnerTests.cs` (fake executor).
**Interfaces:** `interface IStepExecutor { Task<StepSnapshot?> SnapshotAsync(ActionStep, CancellationToken); Task<StepOutcome> ExecuteAsync(ActionStep, CancellationToken); Task<bool> VerifyAsync(ActionStep, StepOutcome, CancellationToken); Task RollbackAsync(ActionStep, StepSnapshot, CancellationToken); }`; `Task<PlanRunReport> ActionPlanRunner.RunAsync(ActionPlan, IStepExecutor, CancellationToken)`; `record PlanRunReport(IReadOnlyList<StepReport> Steps, bool Completed)` con `StepReport(StepId, Status /* done|rolled_back|failed|awaiting_approval|denied */, bool Undoable)`.
- [ ] Test: Decide≠Allow → nessun Execute; verifica falsa → Rollback chiamato e passi successivi non eseguiti (Review Focus 5); Stop attivato durante il passo 2 → passo 3 non eseguito; ogni esito ha un record audit (filtro per prefisso azione `autonomy.`).

### Task B1 (BROKERPROTO1): protocollo `rz.api.privileged_broker` 1.0
**Files:** Create `src/Ryzhuk.Assistant.Contracts/PrivilegedBroker.cs`, `src/Ryzhuk.Assistant.Core/PrivilegedBroker/BrokerRequestValidator.cs`, `BrokerLeaseStore.cs`; Test `.../PrivilegedBroker/BrokerRequestValidatorTests.cs`.
**Interfaces:** `record BrokerRequest(string Version, string Operation, IReadOnlyDictionary<string,string> Args, string LeaseId, string Nonce, DateTimeOffset IssuedAt, string Signature)`; firma HMAC-SHA256 con chiave effimera generata dal servizio e consegnata al solo Core verificato (spec §4, "Custodia della chiave HMAC" e "Vincolo all'istanza"; non `LocalSecretBox`; la consegna è implementata in B2, qui solo la validazione); `BrokerValidation BrokerRequestValidator.Validate(BrokerRequest, DateTimeOffset now)` → rifiuti `bad_version|bad_signature|replay|lease_expired|lease_revoked|lease_scope|stale|unknown_operation`; `BrokerLeaseStore.Issue(scope, ttl, maxUses, reason)` dove `scope = (Operation, ArgsHash)` con `ArgsHash` = hash canonico (chiavi ordinate) dei valori degli argomenti, `RevokeAll()` (chiamato su `CapabilityEmergencyStop.Changed`).
- [ ] Test: un test per ogni rifiuto + passata ostile (corpo enorme, NUL, firma troncata).
- [ ] Test confusione di lease: lease emessa per `service.stop` sul bersaglio A (`name=Spooler`) usata per il bersaglio B (`name=WinDefend`) → `lease_scope`; stessa operazione e stessi argomenti in ordine diverso → accettata (hash canonico).
- [ ] Test escalation tramite parametri: lease approvata per `shell.run` (o `winget.install`) con un argomento; stessa operazione con l'argomento cambiato dopo l'approvazione in un valore più pericoloso → `lease_scope`, nessuna esecuzione, serve una nuova approvazione.
- [ ] Test "sconosciuto = deny": `Operation` non presente nel catalogo (o versione di protocollo sconosciuta) → `unknown_operation` / `bad_version`, con audit, anche con firma e lease valide.
- Contratto per B2/B5 (spec §4, "Autenticazione del server della pipe"): `interface IPipePeerIdentity { BrokerPeerCheck CheckServer(SafePipeHandle pipe); }` con rifiuti `server_not_system|server_wrong_image|server_gone`; la logica di decisione (SID `S-1-5-18` + percorso di installazione) è qui, testata con identità finte.
- [ ] Test server della pipe: server con SID dell'utente (non `S-1-5-18`) → `server_not_system`; percorso fuori dalla cartella di installazione → `server_wrong_image`; nessuna richiesta inviata in entrambi i casi.

### Task B2 (BROKERSVC1): servizio Windows + named pipe con ACL
**Files:** Create progetto `src/Ryzhuk.PrivilegedBroker/` (worker, `UseWindowsService`), `PipeServer.cs` (`PipeSecurity` con il solo SID del proprietario + SYSTEM; pipe creata con `PipeOptions.FirstPipeInstance` = `FILE_FLAG_FIRST_PIPE_INSTANCE`), `KeyHandover.cs` (custodia e consegna della chiave HMAC, spec §4 "Custodia della chiave HMAC" e "Vincolo all'istanza"), `PinnedClientConfig.cs` (lettura del file di configurazione fissato dall'amministratore: radice dei dati, porta, firmatario atteso; cartella con ACL solo Administrators + SYSTEM, file mancante/illeggibile/ACL più larga → nessuna consegna), dispatch a `BrokerRequestValidator` e a un registro operazioni vuoto; aggiorna `Directory.Packages.props` e la solution; Test `tests/Ryzhuk.Assistant.Tests/PrivilegedBroker/PipeServerTests.cs` (Slow) e `KeyHandoverTests.cs` (logica con `IClientProcessInspector` finto, portabile).
**Interfaces:** `interface IClientProcessInspector { ClientProcess? OpenFromPipe(SafePipeHandle pipe); }` → `GetNamedPipeClientProcessId` sul handle della connessione + `OpenProcess` **tenuto aperto** (`ClientProcess : IDisposable`) da cui si leggono percorso dell'immagine, firmatario Authenticode, `HasExited` e blocco d'ambiente (`RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `DOTNET_STARTUP_HOOKS`); `KeyHandoverResult KeyHandover.TryHandOver(SafePipeHandle pipe)` con rifiuti `client_gone|wrong_image_path|bad_signature|wrong_signer|data_root_mismatch|port_mismatch|startup_hooks_set|config_missing|already_handed_over`, ognuno con audit (prefisso `broker.key.`). Il Core (`runtimeconfig.json`) imposta `System.StartupHookProvider.IsSupported = false`.
- [ ] Test: client con richiesta valida → `unknown_operation` (registro vuoto); ACL letta dalla pipe contiene solo i SID attesi; richiesta da un'altra identità simulata rifiutata; audit per ogni rifiuto.
- [ ] Test consegna della chiave (negativi, nessuna chiave restituita, audit): client con immagine da un altro percorso → `wrong_image_path`; binario non firmato → `bad_signature`; firmatario diverso → `wrong_signer`; seconda consegna nello stesso avvio (anche a un client valido) → `already_handed_over`; processo client terminato prima del controllo → `client_gone`; client con `RYZHUK_ASSISTANT_DATA` che punta altrove → `data_root_mismatch`; client con `RYZHUK_ASSISTANT_PORT` diversa → `port_mismatch`; client con `DOTNET_STARTUP_HOOKS` impostata (non vuota) → `startup_hooks_set`; file di configurazione fissato mancante o in cartella scrivibile dall'utente → `config_missing`. Positivo: client valido con ambiente uguale alla configurazione → una consegna.
- [ ] Test PID: l'identità viene letta solo dal `ClientProcess` aperto dal handle della pipe (il finto registra le chiamate: nessuna lettura per PID dopo l'apertura); il handle resta aperto fino alla fine della consegna.
- [ ] Test server della pipe (Slow): un server falso dello stesso utente che crea per primo il nome della pipe → il servizio non parte in silenzio (`FirstPipeInstance` fallisce, audit) e il client Core (`IPipePeerIdentity`, B1) lo rifiuta con `server_not_system` senza inviare richieste né accettare chiavi.

### Task B3a (BROKEROPS1): operazioni tipizzate — software e ripristino
> Nota 2026-11-27 (AUDITANCHOR2, spec `docs/superpowers/specs/2026-11-27-testimone-registro-design.md` §5.6, decisione D8): prima di registrare il primo verbo con effetto SYSTEM (B3a, B3b, B4) il proprietario decide se le loro lease richiedono un secondo fattore; senza, il testimone del registro nel Broker smette di coprire lo stesso utente e Salute lo segnala.
**Files:** `src/Ryzhuk.PrivilegedBroker/Operations/{Winget,RestorePoint,Services}Operation.cs`; Test con runner di processi finto.
**Interfaces:** `interface IBrokerOperation { string Name; RiskClass Risk; BrokerValidation ValidateArgs(args); Task<BrokerResult> RunAsync(args, ct); }`; nomi `winget.install|upgrade|uninstall`, `restore_point.create`, `service.start|stop|set_start`.
`ValidateArgs` accetta solo nomi esatti: il confronto di `ClassifyTyped` è letterale, quindi caratteri jolly (`*`, `?`, `[`) e nomi visualizzati (`DisplayName`, es. "Microsoft Defender Antivirus Service") sono rifiutati con `bad_args`; il nome del servizio deve essere un nome di servizio esistente (`ServiceName`), confrontato senza distinzione di maiuscole.
- [ ] Test: argomenti come array esatti (es. `winget install --id <id> --exact --silent --accept-package-agreements --accept-source-agreements`); id non valido rifiutato; timeout; `service.stop WinDefend` senza approvazione nella lease → `needs_approval` (flag da `ClassifyTyped`, T2).
- [ ] Test `ValidateArgs`: `service.stop name=mpss*`, `name=Win?efend`, `name=[W]inDefend` → `bad_args`; `service.stop` con il nome visualizzato di Defender o del firewall → `bad_args`; nessuna esecuzione in tutti i casi.

### Task B3b (BROKEROPS2): operazioni tipizzate — manutenzione
Come B3a per `windows_update.scan|install`, `task.create|delete`, `cleanup.temp`, `firewall.add_rule` (solo aggiunta), `repair.sfc`, `repair.dism`, `network.reset`. Test aggiuntivo: `firewall.add_rule` allow in ingresso e `task.create` come `SYSTEM` o con `runLevel=highest` senza approvazione nella lease → `needs_approval` (`ClassifyTyped`, T2).

### Task B4 (BROKERSHELL1): shell libera SYSTEM con guardia
**Files:** `src/Ryzhuk.PrivilegedBroker/Operations/ShellOperation.cs`; Test.
**Interfaces:** operazione `shell.run` con `script`, `timeoutSec` (max 600); prima dell'esecuzione `CommandRiskClassifier.Classify` (T2): flag ≠ None senza approvazione nella lease → rifiuto `needs_approval`; output redatto e troncato; comando intero nell'audit (redatto).
- [ ] Test: comando innocuo eseguito (runner finto); i casi di T2 rifiutati senza approvazione; con lease approvata eseguiti; segreto nell'output assente dall'audit.

### Task B5 (BROKERCLIENT1): client Core + esecutore del Broker
**Files:** `src/Ryzhuk.Assistant.Core/PrivilegedBroker/PrivilegedBrokerClient.cs`, `BrokerStepExecutor.cs` (implementa `IStepExecutor` di T3; snapshot = `restore_point.create` per passi G3+); Test con server finto.
Prima di ogni connessione il client verifica il server con `IPipePeerIdentity.CheckServer` (B1, `GetNamedPipeServerProcessId` → LocalSystem + percorso di installazione).
- [ ] Test: broker irraggiungibile → missione in pausa + notifica, mai esecuzione non privilegiata; Stop → lease revocate e richiesta successiva rifiutata; server falso dello stesso utente (identità finta non `S-1-5-18`) → disconnessione, nessuna richiesta inviata, missione in pausa con audit.

### Task B6 (BROKERRECOV1): recovery controller
**Files:** `src/Ryzhuk.PrivilegedBroker/Recovery/RecoveryController.cs`; Test.
- [ ] Test: configurazione non valida o crash ripetuti → avvio in `safe_mode` con l'ultima configurazione buona; in `safe_mode` solo `restore_point.*` e `repair.*` accettate.

### Task B7 (BROKERINSTALL1): installazione con un clic
**Files:** `scripts/broker/install-broker.ps1` (`sc.exe create ... start= delayed-auto obj= LocalSystem`, argomenti in array, richiesta di elevazione una volta; scrive la configurazione fissata di B2 — radice dei dati, porta, firmatario — in una cartella con ACL solo Administrators + SYSTEM), `docs/operations/PRIVILEGED-BROKER.md`; self-test in cartella usa e getta con `sc.exe` finto (verifica anche l'ACL della cartella di configurazione).

### Task U1 (UIA1): UiAutomationService L1
**Files:** `src/Ryzhuk.Assistant.Core/UiAutomation/{IUiDriver,UiAutomationService,UiStepExecutor}.cs`, `src/Ryzhuk.Assistant.Tray.Core/UiAutomation/FlaUiDriver.cs` (FlaUI.UIA3, processo utente); Test con `IUiDriver` finto.
**Interfaces:** `interface IUiDriver { Task<UiElementRef?> FindAsync(UiSelector, ct); Task InvokeAsync(UiElementRef, ct); Task SetValueAsync(UiElementRef, SecretOrText, ct); Task<string> ReadTextAsync(UiElementRef, ct); }`; `record UiSelector(string? WindowTitle, string? AutomationId, string? Name, string? ControlType)`; testo letto restituito come `Untrusted`.
- [ ] Test: Review Focus 3; Stop a metà sequenza; capacità `ui_automation` off → Deny.

### Task U2 (UIAVIS1): visione di riserva L2 e sola visione L3
**Files:** `src/Ryzhuk.Assistant.Core/UiAutomation/VisionFallback.cs`, `IScreenCapture` (solo finestra, byte in memoria, mai su disco); Test.
- [ ] Test: L1 non trova → L2 solo se `ui_vision` on, altrimenti stop con riepilogo; screenshot mai scritto (filesystem finto); provider cloud usato → dichiarato nel `StepReport`; redazione prima dell'uscita dal processo.

### Task U3 (UIAELEV1): nessun UAC — elevazione via Broker
**Files:** `src/Ryzhuk.Assistant.Core/UiAutomation/ElevationRouter.cs`; Test.
- [ ] Test: passo marcato `RequiresElevation` → eseguito come operazione Broker, mai lanciato dal processo utente; prompt UAC inatteso rilevato (`consent.exe` attivo) → annullato e passo ripetuto via Broker.

### Task U4 (UIACRED1): credenziali compilate dal codice
**Files:** `src/Ryzhuk.Assistant.Core/UiAutomation/CredentialFill.cs` (legge da `InfrastructureCredentialStore`/`LocalSecretBox`); Test.
- [ ] Test: Review Focus 4 (valore assente da prompt, screenshot, audit, eccezioni); credenziale mancante → alternative, poi una richiesta con istruzioni senza fermare gli altri passi.

### Task S1 (AUTOSUM1): riepilogo a posteriori con annulla e proposta di regola
**Files:** `src/Ryzhuk.Assistant.Core/Autonomy/PlanSummary.cs`, rotta `POST /autonomy/plans/{id}/steps/{step}/undo` (dietro bearer, gate), pannello in task separata se serve; Test.
- [ ] Test: annulla chiama `RollbackAsync` solo per passi `Undoable`; dopo un annulla viene proposta una regola (`OwnerRuleService`, effetto "ask" sullo scope del passo) che resta in attesa di accettazione; passata ostile sulla rotta.

## Ordine e parallelismo
- Base: T1 → T2 ∥ T3 (T2 e T3 dipendono solo da T1).
- Broker: B1 → B2 → (B3a ∥ B3b ∥ B4 ∥ B6) → B5 → B7.
- Dipendenze esplicite verso la base: B4 → T2 (B4 usa `CommandRiskClassifier.Classify`); B3a e B3b → T2 (usano `ClassifyTyped`); B5 → T3 (implementa `IStepExecutor`).
- UIA: (dopo T3) U1 → (U2 ∥ U4); U3 dopo U1 e B5 (usa `PrivilegedBrokerClient`).
- S1 dopo T3.
- Prova finale (proprietario, PC reale): una missione per ciascuno dei 4 usi, con capacità accese dal pannello.
