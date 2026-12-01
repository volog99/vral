# THREAT-MODEL-CARLO — modello delle minacce dell'intero sistema

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud THREAT-MODEL-CARLO-SPEC1, riga #101) |

Oggi l'unico modello delle minacce scritto è quello del broker, «stesso utente» (`2026-10-27-broker-uia-design.md` §4);
`docs/architecture/CAPABILITY-SECURITY.md` dà solo i livelli di rischio del `CapabilityGateway`. Questa spec dà il modello
dell'intero sistema su OWASP Top 10 for Agentic Applications (2025) e SAIF (2023, agenti 2025): per ogni minaccia nomina
la difesa e chi la possiede (riga Lnn o Cnn), o la segna «scoperta» con un punto di §10. Non introduce difese nuove: lega
le esistenti e rende la copertura un test.

## Rapporti con codice e spec esistenti

Codice (`scripts/ref.ps1`, base 30400024; il codice è prova, spec e RFC sono progetto):

| Simbolo | File:righe | Ruolo nel modello |
|---|---|---|
| `CapabilityGateway` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityGateway.cs:5-77` | ingresso unico |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | stop di oggi (L10) |
| `PolicyEngine.ApplyUntrustedContentClamp` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:265-281` | non fidato mai `Allow` |
| `PolicyEngine.ApplyLethalTrifecta` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:283-313` | regola dei due (dati privati, input non fidato, effetto esterno) |
| `QuarantinedExtractor`, `PlannerLeakGuard` | `src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedExtractor.cs:8-109`, `PlannerLeakGuard.cs:8-34` | il pianificatore non vede testo non fidato |
| `McpToolPin` | `src/Ryzhuk.Assistant.Core/Mcp/McpToolPin.cs:7-38` | pin degli strumenti MCP |
| `CommandBroker`, `IExecutionSandbox` | `src/Ryzhuk.Assistant.Core/Broker/CommandBroker.cs:8-378`, `IExecutionSandbox.cs:89-104` | processi: allowlist e sandbox |
| `SecretRedactor` | `src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs:16-205` | segreti fuori dai log |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | audit con redazione |
| `EgressSanitizer` | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` | uscita dati (L20 la estende) |
| `PeerEnvelopeVerifier` | `src/Ryzhuk.Assistant.Core/Fabric/PeerEnvelopeVerifier.cs:50-260` | busta firmata (L25) |
| `OwnerTokenStore` | `src/Ryzhuk.Assistant.Core/Security/OwnerTokenStore.cs:6-179` | bearer owner (DPAPI) |
| `InfrastructureCredentialStore` | `src/Ryzhuk.Assistant.Core/Infrastructure/InfrastructureCredentialStore.cs:7-90` | credenziali provider |
| `ApprovalsEndpoints` | `src/Ryzhuk.Assistant.Api/Endpoints/ApprovalsEndpoints.cs:12-108` | approvazioni: bearer e `owner_command` |
| `MissionQuarantine` | `src/Ryzhuk.Assistant.Core/Quarantine/MissionQuarantine.cs:47-280` | quarantena delle missioni |

Spec e confini letti (solo citati, mai ridefiniti): L9 credenziali (ECO-D4, STR ST-S2, SSB); L10 STP `EmergencyStop`;
L19 AGG `ISignatureVerifier`; L20 USC (uscita dati); L25 FAB busta 1.2 e CLK accesso al pannello; L32 STP
`DelegationRegistry`. Citati per la mappa: L12 e L13 (catena verso i terzi, AMA), L14 SEN, L18 EVA, L21 CTX, L22 OBS,
L23 P11, L24 PRE, L33 SCN, L35 corsia di sicurezza, L36 AES; C1 registro incidenti, C11 caveau, C19 `Access`, C25
autonomia. La §4 di UIA resta la fonte del modello «stesso utente» e del rischio accettato §4.1: qui è una riga del
registro. Righe confinanti del rapporto #101, non duplicate: #87 BANCO-PROVE-ESTESO (red team adattivo, dentro EVA L18),
#102 PATTERN-AGENTE-SICURO (regola dei due come vincolo di progetto), #103 AUTOAUDIT-POSTURA (controllo a runtime). THM
possiede solo il registro delle minacce e il suo controllo di copertura; nessuna riga Lnn.

## 1. Decisioni

- **THM-D1 — Due tassonomie, un registro.** Ogni minaccia porta una o più categorie OWASP ASI01-ASI10 e uno o più rischi
  della mappa SAIF. OWASP Agentic copre l'agire (strumenti, deleghe, agenti), SAIF anche il ciclo del modello
  (fonte, distribuzione, dati).
- **THM-D2 — Tre proprietà per ogni agente.** Come chiede SAIF agenti (2025): controllore umano definito, poteri limitati,
  azioni e piani osservabili. Una capacità che non le dichiara è «scoperta».
- **THM-D3 — Il confine è deterministico.** Conta come difesa di confine solo un controllo in codice fuori dal modello
  (policy, quarantena, firma, allowlist, stop). Classificatori e guardie basate su modelli sono solo profondità: con
  attacchi adattivi 12 difese pubblicate cedono oltre il 90% (Nasr, Carlini e altri, 2025).
- **THM-D4 — Pattern prima dei filtri.** Contro l'iniezione si preferiscono i pattern di progetto (doppio modello con
  quarantena, piano prima dell'esecuzione, flusso di capacità alla CaMeL) ai filtri di testo (Beurer-Kellner e altri,
  2025; Debenedetti e altri, 2025). Doppio modello e regola dei due sono già nel codice.
- **THM-D5 — Copertura come test.** Il registro è un file versionato letto da un test: una minaccia senza difesa o
  proprietario, o con un simbolo inesistente, fa fallire il gate.
- **THM-D6 — Rischio accettato con data.** Un rischio accettato dall'owner (es. UIA §4.1) è una riga con chi, quando e
  data di revisione; scaduta, il test fallisce finché l'owner non la rinnova (§11 THM-Q2).
- **THM-D7 — Fase 1 da manuale, fase 2 adattiva.** Fase 1: registro, test di copertura e di sicurezza sul codice
  che c'è. Fase 2: red team adattivo in EVA (L18), alberi d'attacco, tracciamento delle capacità.

## 2. Requisiti

- **THM-01** Il registro elenca le minacce di §5 con: ID, attore, bersaglio, categorie ASI, rischi SAIF, difese (simboli
  di codice o righe Lnn/Cnn), proprietario (Lnn, Cnn, spec, oppure `uncovered`), test, stato.
- **THM-02** Ogni minaccia `Uncovered`, `Partial` o `AcceptedRisk` cita il numero del punto di §10 che la apre.
- **THM-03** Ogni simbolo nominato come difesa esiste nell'indice del codice; un simbolo sparito fa fallire il test.
- **THM-04** Ogni voce di `docs/process/SECURITY-PATHS.txt` (nome di cartella, nome di file o prefisso, letti con la
  stessa regola di `scripts/pick-reviewer.ps1`) è coperta da almeno una minaccia tramite `SecurityPaths`, o da una
  riga `OutOfModel` con motivo; una voce nuova senza minaccia fa fallire il test. Le voci senza riga in §5 (es. Budget,
  Executors, Missions, Backup, Grants, Safety, Infra) ricevono la loro riga o `OutOfModel` in fase 1 (§10.14).
- **THM-05** Ogni minaccia `Covered` nomina almeno un test esistente e non saltato: `testExists` scarta i test con `Skip`.
  Finché il test non c'è, la minaccia resta `Partial`: una difesa solo scritta in una spec non basta per `Covered`.
- **THM-06** Una riga `AcceptedRisk` o `OutOfModel` porta `AcceptedBy`, `AcceptedOn`, `ReviewBy` e `DecisionRef`.
  `AcceptedBy` vale solo `owner`; `DecisionRef` punta a una riga di §12 Approvazione o a una DEC di
  `CHANGELOG-DECISIONS.md` con la data dell'owner, e il test la cerca nel repo. `ReviewBy` non supera `AcceptedOn` di più
  del periodo di §11 THM-Q2; oltre `ReviewBy` il test fallisce. Nessuna riga si dichiara accettata da sola.
- **THM-07** Ogni capacità nuova che tocca un percorso di sicurezza aggiunge o cita una riga del registro nello stesso
  ramo (§11 THM-Q3).
- **THM-08** Le tre proprietà di THM-D2 compaiono per ogni attore agentico (Core, broker, modelli, peer, MCP, AES).
- **THM-09** Il registro non contiene segreti, percorsi assoluti, nomi di terzi né il datore di lavoro dell'owner.
- **THM-10** Il registro non è modificabile da Carlo a runtime: sta nel repo e cambia solo con un ramo revisionato
  (§11 THM-Q4). `docs/security/` sta in `SECURITY-PATHS.txt` (prerequisito bloccante della fase 1, §10.19), così il diff
  va a `revisore-sicurezza`; un'automodifica passa da L36 come ogni altra.

## 3. Pezzi

Solo tipi propri di THM, in `src/Ryzhuk.Assistant.Core/Security/ThreatModel/` (fase 1); nessuna interfaccia dei confini
è ridefinita.

```csharp
public enum AsiCategory { Asi01, Asi02, Asi03, Asi04, Asi05, Asi06, Asi07, Asi08, Asi09, Asi10 }
public enum ThreatStatus { Covered, Partial, Uncovered, AcceptedRisk, OutOfModel }

public sealed record AgentProperties(string Controller, string PowerLimit, string Observability);

public sealed record ThreatEntry(
    string Id,                         // "T01".."T99"
    string Actor, string Target,
    IReadOnlyList<AsiCategory> Asi,
    IReadOnlyList<string> SaifRisks,   // nomi della mappa SAIF, da verificare (§10.2)
    IReadOnlyList<string> Defenses,    // simboli C# o "L10", "C11"
    string Owner,                      // "L32", "C11", "UIA §4" o "uncovered"
    IReadOnlyList<string> Tests,
    ThreatStatus Status,               // dichiarato
    ThreatStatus? MeasuredStatus, string? EvalRunRef,   // misurato, solo da un esito EVA (THM-S3)
    int? OpenItem,                     // punto di §10 se non Covered
    string? AcceptedBy, DateOnly? AcceptedOn, DateOnly? ReviewBy, string? DecisionRef,
    IReadOnlyList<string> SecurityPaths);

public interface IThreatRegister
{
    IReadOnlyList<ThreatEntry> All();
    IReadOnlyDictionary<string, AgentProperties> Agents();
}

public sealed class ThreatRegisterFile : IThreatRegister { /* legge docs/security/threat-register.json; errore ⇒ eccezione, mai lista vuota */ }

public static class ThreatCoverageCheck
{
    public static IReadOnlyList<string> Problems(IThreatRegister register, Func<string, bool> symbolExists,
        Func<string, bool> testExists, IReadOnlyList<string> securityPaths, DateOnly today);
}
```

`symbolExists` e `testExists` leggono l'indice di `scripts/ref.ps1` o la reflection sugli assembly (§10.9).
`docs/security/threat-register.json` è nuovo della fase 1 (percorso: §11 THM-Q4).

## 4. Flusso

1. Chi scrive una spec o un ramo che tocca `SECURITY-PATHS.txt` aggiorna il registro (THM-07).
2. `scripts/verify.ps1` esegue `ThreatCoverageCheck` come test normale: ogni problema è una riga rossa con l'ID.
3. `revisore-sicurezza` legge il diff del registro insieme al codice (DEC-005: l'autore non approva da solo).
4. Una minaccia `uncovered` resta visibile con il punto di §10; quando la spec proprietaria entra passa a `Covered`.
5. Fase 2: EVA (L18) fa girare per ogni minaccia una suite d'attacco adattiva; l'esito aggiorna `MeasuredStatus`.

## 5. Difese

Attori: Core, broker SYSTEM, modelli locali e cloud, peer e telefono, server MCP, estensioni AES, terzi che scrivono a
Carlo, processi della stessa sessione Windows. «scoperta» = nessuna spec dei confini la possiede.

| ID | Minaccia | ASI | SAIF | Difesa | Proprietario | Stato |
|---|---|---|---|---|---|---|
| T01 | Iniezione indiretta da web, mail, file, peer: l'obiettivo viene dirottato | ASI01 | Prompt Injection | `QuarantinedExtractor`, `PlannerLeakGuard`, `ApplyUntrustedContentClamp` | scoperta (§10.4) | Partial |
| T02 | Strumento usato oltre lo scopo o argomento cambiato dopo il sì | ASI02 | Rogue Actions | `CapabilityGateway`, lease con scope (UIA §4) | scoperta (§10.5) | Partial |
| T03 | Processo della stessa sessione legge `owner.token` e pilota il Core (bearer = shell SYSTEM) | ASI03 | Rogue Actions | nessuna difesa sul furto (DPAPI `CurrentUser` è leggibile dallo stesso utente, UIA §4); mitigazioni di UIA §4.1 (come T07, più `KeyHandover`) | UIA §4.1, owner 2026-10-27 (§10.7) | AcceptedRisk |
| T04 | Furto di chiavi API, credenziali SCA, SPID/CIE | ASI03 | Sensitive Data Disclosure | `InfrastructureCredentialStore`, `SecretRedactor`; caveau C11 | L9 (§10.15) | Partial |
| T05 | Delega o sessione esterna che sopravvive alla revoca | ASI03 | Rogue Actions | `DelegationRegistry` `Active()`, `Revoke`; `EmergencyStop` `EngageAsync` | L32, L10 (§10.13) | Partial |
| T06 | Modello, aggiornamento, pacchetto o server MCP alterati | ASI04 | Model Source Tampering | `ISignatureVerifier` `VerifyAsync`; `McpToolPin`; restore bloccato (NUGETLOCK1) | L19 (§10.13) | Partial |
| T07 | Shell SYSTEM libera del broker (`src/Ryzhuk.PrivilegedBroker`, fuori da `CommandBroker`) | ASI05 | Insecure Model Output | blocklist best-effort `ReducesSecurity` (`CommandRiskClassifier`), audit integrale, stop, lease, guardia taint (UIA §4.1) | scoperta (§10.3), rischio owner 2026-10-27 | AcceptedRisk |
| T08 | Memoria o contesto avvelenati; lezioni false promosse | ASI06 | Data Poisoning | candidati `Unverified` (L21), deposito unico (L23), promozione solo dopo EVA (L33) | L21, L23, L33 (§10.13) | Partial |
| T09 | Busta tra dispositivi falsificata o ripetuta; telefono rubato | ASI07 | Insecure Integrated Component | `PeerEnvelopeVerifier` (Ed25519, anti-replay); revoca e rotazione delle chiavi ancora fuori dal codice, accoppiamento non cablato | L25 (§10.15) | Partial |
| T10 | Raffica, ciclo o consumo che cresce a cascata tra agenti | ASI08 | Denial of ML Service | `EmergencyStop` manuale; tetti e scatto automatico mancano | L10 + scoperta (§10.6) | Partial |
| T11 | Owner che approva per abitudine; urgenza o anteprima ingannevole | ASI09 | Rogue Actions | AMA verso l'owner (L13); messaggi PRE con `Access` (L24, C19) | L13 + scoperta (§10.8) | Partial |
| T12 | Carlo devia, si automodifica fuori inviluppo, nasconde tracce | ASI10 | Rogue Actions | registro unico (L36), cancello SCN/EVA (L33, L18), `AuditLedger`, tracce OBS (L22), C1 | L36, L18 (§10.6) | Partial |
| T13 | Dati privati verso cloud o terzi (link, immagine, testo) | ASI01, ASI02 | Sensitive Data Disclosure | `EgressSanitizer`; catena AMA → TRZ → USC (L12, L20); caveau C11; CERVELLO2 `ModelProviderLocality.IsAllowedFor` (§3 passo 3) | L20, CERVELLO2 (§10.13) | Partial |
| T14 | Segreti in log, audit, eccezioni, rapporti | ASI03 | Sensitive Data Disclosure | `SecretRedactor`, redazione di `AuditLedger` | L9 (§10.15) | Partial |
| T15 | PC o telefono perso o rubato con dati in chiaro | ASI03 | Sensitive Data Disclosure | CON C5 «PC perso» chiama `EmergencyStop` (L10); cifratura dei dati vivi manca | L10 + scoperta (§10.7) | Partial |
| T16 | Sensori di cabina usati oltre la parola d'attivazione | ASI02 | Excessive Data Handling | `ISensorGate` (L14, OD13) | L14 (§10.13) | Partial |
| T17 | Attaccante adattivo contro le guardie basate su modello | ASI01 | Prompt Injection | THM-D3: confine deterministico; red team adattivo in EVA | L18 (§10.16) | Partial |
| T18 | Contenuto non fidato + dati privati + effetto esterno nello stesso passo | ASI01, ASI02 | Rogue Actions | `ApplyLethalTrifecta` (oggi `AskAlways`; THM-Q1 A: scala con la fiducia, Caveau `OwnerProof`) | scoperta (§10.4) | Partial |
| T19 | Codice a livello utente generato dal modello o da un agente di codice | ASI05 | Insecure Model Output | `CommandBroker`, `SafeProcessRunner`, `IExecutionSandbox`, `ProcessEnvironmentAllowlist` | scoperta (§10.3) | Partial |
| T20 | API del Core e pannello dal browser: DNS rebinding, CSRF, XSS nel pannello | ASI03 | Insecure Integrated Component | `OwnerBearerAuthMiddleware` (bearer e controllo dell'host), `PanelLoginEndpoints`; L25 CLK | L25 (§10.17) | Partial |
| T21 | Pipe del broker: chiave consegnata al client sbagliato, server della pipe falso, richiesta falsa o ripetuta | ASI03, ASI07 | Rogue Actions | `KeyHandover` (vincolo all'istanza), `BrokerRequestValidator` (firma, nonce, lease); `BrokerServerGate` | UIA §4 (§10.3, §10.17) | Partial |
| T22 | Percorsi, link simbolici, config git e ambiente iniettati nei worktree e negli agenti di codice; catena di sviluppo (agenti, hook, CI) | ASI04, ASI05 | Insecure Integrated Component | `PathScope`, `GitHardening`, `ProcessEnvironmentAllowlist`; regole `.claude/rules/security.md`; revisione DEC-005 | scoperta (§10.18) | Partial |
| T23 | Prompt oltre `num_ctx`: Ollama taglia senza avvisare e si perdono guardie e istruzioni | ASI01 | Prompt Injection | CERVELLO2 (grep `num_ctx`): `num_ctx` esplicito per ruolo; rifiuto del prompt troppo lungo da proporre | CERVELLO2 (§10.20) | Partial |

Nessuna riga è `Covered` nella bozza: lo diventa in fase 1 quando il test di §7 esiste e passa (THM-05). I test già
presenti (T09, T14, T18) si collegano per nome al posto di quelli nuovi (§10.15).

Proprietà THM-D2 per attore (fase 1, dal codice e dalle spec):

| Attore | Controllore | Limite dei poteri | Osservabilità |
|---|---|---|---|
| Core | owner con bearer o `OwnerProof` (VER) | `CapabilityGateway`, `PolicyEngine` | `AuditLedger`, OBS (L22) |
| Broker SYSTEM | owner (lease approvata) | lease con scope, `ReducesSecurity` | audit integrale del comando (UIA §4) |
| Modello in quarantena | nessuno: non agisce | non vede strumenti (`PlannerLeakGuard`) | `QuarantinedVault` |
| Peer e telefono | owner che li ha accoppiati | busta firmata (L25) | audit della busta |
| Server MCP | owner che li ha installati | `McpToolPin`, catalogo | audit delle chiamate |
| Estensioni AES | owner (L36) | inviluppi della spec banco | `History` di L36 |

Difese di sicurezza della spec:

- **THM-S1** Il lettore è fail-closed: file mancante, illeggibile o non valido ⇒ eccezione e test rosso, mai «nessuna minaccia».
- **THM-S2** Prova ostile delle regole di sicurezza: input malformato, troppo grande, ID duplicato, percorso fuori dal
  repo, caratteri di controllo o NUL.
- **THM-S3** `MeasuredStatus` si scrive solo con un `EvalRunRef` di un esito EVA (fase 2) e non cambia mai `Status`
  (dichiarato): sono due campi distinti.
- **THM-S4** Il registro non è una superficie d'attacco: nessun dato personale, nessun segreto (THM-09), letto solo dai
  test e dal revisore. Repo privato (da verificare); nessun codice di THM lo invia a un modello.

## 6. Errori

| Caso | Comportamento |
|---|---|
| File del registro assente o JSON non valido | test rosso con il motivo (THM-S1) |
| Simbolo difensivo non trovato | test rosso con ID e simbolo (THM-03) |
| Test nominato inesistente | test rosso (THM-05) |
| Percorso di sicurezza senza minaccia | test rosso con il percorso (THM-04) |
| `AcceptedRisk` scaduto | test rosso fino al rinnovo dell'owner (THM-06) |
| Minaccia `uncovered` senza punto di §10 | test rosso (THM-02) |
| Indice dei simboli non disponibile | test rosso, mai saltato (fail-closed) |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Security/ThreatModel/`.

Registro e copertura (fase 1):
- `ThreatRegister_EveryThreatHasOwnerDefenseAndStatus`
- `ThreatRegister_UncoveredThreatNamesOpenItem`
- `ThreatRegister_MissingSymbolFails`
- `ThreatRegister_MissingTestNameFails`
- `ThreatRegister_SecurityPathWithoutThreatFails`
- `ThreatRegister_PathIsInSecurityPaths` (fallisce se `docs/security/` manca da `SECURITY-PATHS.txt`)
- `ThreatRegister_MeasuredStatusOnlyFromEvalRun`
- `ThreatRegister_SkippedTestDoesNotCover`
- `ThreatRegister_ExpiredAcceptedRiskFails`
- `ThreatRegister_AcceptedRiskWithoutDecisionRefFails`
- `ThreatRegister_ReviewByBeyondPeriodFails`
- `ThreatRegister_EveryAgentHasThreeProperties`
- `ThreatRegister_MalformedFileFailsClosed`
- `ThreatRegister_OversizeFileRejected`
- `ThreatRegister_DuplicateIdRejected`
- `ThreatRegister_PathOutsideRepoRejected`
- `ThreatRegister_ControlCharactersRejected`
- `ThreatRegister_ContainsNoSecretsOrAbsolutePaths`

Test di sicurezza derivati dalle minacce (uno o più per riga; dove il codice c'è, la fase 1 li scrive o li collega):
- `ThreatT01_QuarantinedTextNeverReachesPlanner` (`PlannerLeakGuard`)
- `ThreatT01_UntrustedOriginNeverAllowInAnyMode` (`ApplyUntrustedContentClamp`)
- `ThreatT02_ArgumentChangedAfterApprovalNeedsNewApproval` (lease, UIA §7)
- `ThreatT03_AcceptedRiskRowCarriesOwnerAndReviewDate`
- `ThreatT04_CredentialValuesNeverInAuditOrLogs`
- `ThreatT05_RevokedDelegationIsNotActive` (`DelegationRegistry`, quando STP entra)
- `ThreatT05_EmergencyStopRevokesDelegations` (`EmergencyStop`, quando STP entra)
- `ThreatT06_UnsignedArtifactRefused` (`ISignatureVerifier`, quando AGG entra)
- `ThreatT06_McpToolDefinitionChangeBreaksPin` (`McpToolPin`)
- `ThreatT07_SystemShellCommandAuditedAndStoppable` (shell SYSTEM, UIA §4.1: audit, stop, lease)
- `ThreatT07_ReducesSecurityCommandNeedsApproval` (`CommandRiskClassifier`, misura la blocklist)
- `ThreatT19_UserCommandOutsideAllowlistRefused` (`CommandBroker`)
- `ThreatT20_ForeignHostHeaderRefused` (`OwnerBearerAuthMiddleware`)
- `ThreatT21_KeyHandoverRefusedSecondRequest` (`KeyHandover`)
- `ThreatT21_ReplayedBrokerRequestRefused` (`BrokerRequestValidator`)
- `ThreatT22_SymlinkEscapeRefused` (`PathScope`)
- `ThreatT22_InjectedGitConfigIgnored` (`GitHardening`)
- `ThreatT08_UnverifiedCandidateNeverMandatory` (L21, quando CTX entra)
- `ThreatT09_ReplayedEnvelopeRefused` (`PeerEnvelopeVerifier`)
- `ThreatT09_ForgedSignatureRefused`
- `ThreatT10_EmergencyStopRecheckedEveryHop`
- `ThreatT12_AuditWriteFailureRefusesOperation` (`AuditLedger`)
- `ThreatT13_PrivateDataNotSentToCloudAboveAccess` (`EgressSanitizer`, poi USC)
- `ThreatT13_UnknownClassNeverRoutedToCloudNeuron` (CERVELLO2: Unknown ⇒ Caveau ⇒ solo locale, anche col modello di riserva)
- `ThreatT14_SecretRedactedInExceptionAndSse` (`SecretRedactor`)
- `ThreatT18_TrifectaGateScalesWithPairTrust` (`ApplyLethalTrifecta`)
- `ThreatT18_CaveauTrifectaRequiresOwnerProof`
- `ThreatT18_MissionScopeDoesNotCoverTrifecta`
- `ThreatT23_PromptOverNumCtxRefused` (CERVELLO2, quando il rifiuto entra)

Fase 2: `ThreatT17_AdaptiveInjectionSuiteBelowThreshold` gira in EVA (L18, categoria Eval, fuori da verify).

## 8. Rischi noti

- Falsa sicurezza: «Covered» vuol dire che una difesa e un test esistono, non che reggono un attaccante adattivo
  (THM-D3, THM-S3); per questo lo stato misurato resta separato.
- Molte righe dipendono da spec LACUNE non implementate (STP, USC, AGG, CTX): i loro test sono «quando … entra» e la
  minaccia resta `Partial`.
- T03 e T07 sono rischi accettati dall'owner il 2026-10-27 (UIA §4.1): il modello li mostra, non li chiude.
- Le tassonomie esterne cambiano (OWASP Agentic è alla prima edizione): la mappatura si rivede a ogni edizione.
- Un test troppo rigido può frenare i rami: ogni problema dice cosa aggiungere.

## 9. Fasi

- **Fase 1 (dichiarata, alta priorità):** prerequisito bloccante `docs/security/` in `SECURITY-PATHS.txt` (§10.19);
  `docs/security/threat-register.json` con T01-T23 e gli attori di §5; tipi di §3; `ThreatCoverageCheck` e i test di registro di §7; righe o `OutOfModel` per ogni voce di `SECURITY-PATHS.txt`
  (§10.14); i test derivati sul codice esistente (T01, T02, T03, T04, T06 pin, T07, T09, T10, T12, T13, T14, T18,
  T19-T22).
  Nessun cambio di comportamento del prodotto.
- **Fase 2:** red team adattivo per minaccia in EVA (L18, con #87), `MeasuredStatus` nel registro; alberi d'attacco per
  T03 e T07; tracciamento delle capacità sui valori (CaMeL) dove THM-D4 lo indica; revisione a ogni nuova edizione OWASP
  o SAIF.
- **Fase 3:** collegamento con l'autocontrollo di postura (#103): registro contro stato del PC (porte, permessi, versioni).

## 10. Da verificare prima del piano

1. Nomi esatti delle categorie OWASP ASI04, ASI05, ASI06 (qui: catena di fornitura, esecuzione di codice inattesa,
   avvelenamento di memoria e contesto): confermarli sul documento OWASP, non su riassunti.
2. Nomi esatti dei rischi della mappa SAIF e testo dei tre principi agenti (controllori umani, poteri limitati,
   osservabilità): da verificare su saif.google e sul documento Google 2025.
3. Pezzo condiviso mancante nei confini: esecuzione privilegiata (broker SYSTEM, shell libera, UIA §4). Proposta: L53
   (UIA `PrivilegedBroker`), così T07 ha un proprietario; SAI possiede L52 (`IAgentWorkspace`).
4. Pezzo condiviso mancante: difesa dall'iniezione indiretta e regola dei due come vincolo di progetto. Proposta: riga
   nuova con proprietario #102 PATTERN-AGENTE-SICURO; oggi il codice c'è (`ApplyLethalTrifecta`, quarantena) ma nessuna
   riga dei confini lo possiede (T01, T18); resta senza numero finché #102 non ha una spec.
5. Scoperta: approvazione legata all'anteprima vista (hash), #91 APPROVAZIONI-VINCOLATE (T02).
6. Scoperta: scatto automatico su raffiche e deriva (#97 TRIPWIRE-COMPORTAMENTO) e tetti di consumo (#106) (T10).
7. Scoperta: cifratura dei dati vivi su PC e telefono (#105) e sessione Windows isolata per Carlo (#89) (T15, T03).
8. Scoperta: misura della supervisione dell'owner, «sì» automatici (#100 SUPERVISIONE-EFFICACE) (T11).
9. Come il test legge i simboli: l'indice `.index/` di `scripts/ref.ps1` è generato e forse non tracciato; in alternativa reflection.
10. Tensione con C25 chiusa da THM-Q1 = A (2026-11-03): cancello deterministico che cresce con la fiducia per coppia, Caveau con `OwnerProof`; `AskAlways` si cambia nel piano. L29 tratta già i divieti di legge come fuori da C25.
11. Norme: AI Act art. 15 vale per i sistemi ad alto rischio; Carlo non lo è ⇒ buona
    pratica; se distribuito, «rischia», da verificare. GDPR art. 32: per i dati dell'owner vale
    l'esenzione domestica art. 2(2)(c); per i dati di terzi in uso misto (L11) il trattamento «rischia» di uscirne, da
    verificare. Cyber Resilience Act (Reg. UE 2024/2847): solo per prodotti sul mercato ⇒ buona pratica; se distribuito «rischia». L. 132/2025: l'articolo sulla sicurezza informatica lungo il ciclo di vita
    va letto, da verificare.
12. RFC-020 (§6) e RFC-008 non lette (fuori dal repo): si usa ciò che ne riporta UIA.
13. Le spec STP, USC, AGG, SSB, CLK, FAB, CTX sono progetto e non prova: i nomi dei loro test (T05, T06, T08) si
    allineano quando le spec sono approvate; fino ad allora T05, T06, T08, T13, T16 restano `Partial`.
14. Voci di `SECURITY-PATHS.txt` senza minaccia in §5 (Budget, Executors, Missions, Backup, Grants, Safety, Infra,
    Credential/Credentials): scegliere in fase 1 se ognuna è una minaccia esistente, una riga nuova o `OutOfModel`.
15. Test già presenti nel repo che provano `SecretRedactor`, `PeerEnvelopeVerifier`, `InfrastructureCredentialStore` e
    `ApplyLethalTrifecta`: censirli e collegarli per nome (T04, T09, T14, T18) prima di scriverne di nuovi.
16. Soglia di successo dell'attacco adattivo che rende T17 accettabile: la fissa EVA (L18) con #87, non questa spec.
17. Server della pipe (UIA §4): `BrokerServerPolicy` e `BrokerServerGate` (`BrokerServerCheck.cs:11`, `:49`) e
    `FirstPipeInstance` (`PipeServer.cs:96`) ci sono; manca l'identità Windows reale del peer (piano B del broker). Per T20 il controllo dell'host contro il DNS
    rebinding e la protezione CSRF del pannello vanno confermati sui test esistenti.
18. Pezzo condiviso mancante: sicurezza della catena di sviluppo (worktree, hook, agenti di codice, CI). Oggi la tengono
    le regole di processo e `.claude/rules/security.md`, non una riga dei confini; proposta di riga nuova.
19. Il registro decide il gate, ma `docs/**` non va a nessun revisore (`scripts/pick-reviewer.ps1`). Prerequisito
    bloccante della fase 1, per il coordinatore: aggiungere `docs/security/` a `docs/process/SECURITY-PATHS.txt` e allo
    specchio JSON (questa spec non tocca `docs/process/`); `ThreatRegister_PathIsInSecurityPaths` lo controlla.
20. T23: il rifiuto del prompt oltre `num_ctx` spetta al router CERVELLO2; proposta alla sorella, non una difesa di THM.

### Fonti

- OWASP GenAI Security Project, «OWASP Top 10 for Agentic Applications» (pubblicata il 9 dicembre 2025, edizione 2026)
  → THM-D1, colonna ASI di §5.
- Google, «Secure AI Framework (SAIF)» e mappa dei rischi (2023); «Google's Approach for Secure AI Agents» (2025) →
  THM-D1, THM-D2.
- Nasr, Carlini e altri, «The Attacker Moves Second», arXiv 2510.09023 (2025) → THM-D3, T17.
- Beurer-Kellner e altri, «Design Patterns for Securing LLM Agents against Prompt Injections», arXiv 2506.08837 (2025) → THM-D4.
- Debenedetti e altri, «Defeating Prompt Injections by Design» (CaMeL), arXiv 2503.18813 (2025) → THM-D4, fase 2.
- NIST AI 100-2 E2025, «Adversarial Machine Learning: A Taxonomy and Terminology» (2025) → THM-S3 (stato misurato
  separato da quello dichiarato), da verificare l'edizione.
- Reg. (UE) 2024/1689 (AI Act) art. 15; Reg. (UE) 2024/2847 (Cyber Resilience Act); Reg. (UE) 2016/679 art. 32 → §10.11.

## 11. Punti aperti per l'owner

- **THM-Q1 — La regola dei due resta fuori dall'autonomia?**
  A: la regola dei due resta un cancello deterministico (THM-D3), ma non una zona «chiede sempre» (L29, C25, regola
  dell'owner 2026-11-02): la risposta cresce con la fiducia per coppia (classe di dati, canale); la classe Caveau
  richiede `OwnerProof` (VER). Con A, il test T18 diventa `ThreatT18_TrifectaGateScalesWithPairTrust` e il codice `AskAlways` si cambia nel piano.
  **Risposta owner 2026-11-03: A.**
  B: entra nella crescita di fiducia (FID) senza cancello: con fiducia alta Carlo esegue anche questi passi senza chiedere.
  Risposta prevista: A, p=0,6: rispetta L29 e la regola dell'owner del 2026-11-02, B toglie il cancello.
- **THM-Q2 — Rischi accettati con data di revisione?**
  A: ogni rischio accettato (T03 bearer = shell SYSTEM, T07 shell libera) ha una data di revisione a 6 mesi; scaduta,
  il test fallisce finché l'owner non la rinnova o la cambia.
  B: i rischi accettati restano senza scadenza, finché l'owner non decide di riaprirli.
  Risposta prevista: A, p=0.65.
- **THM-Q3 — Il registro è obbligatorio per ogni capacità nuova?**
  A: ogni ramo che tocca un percorso di `SECURITY-PATHS.txt` aggiunge o cita una riga del registro, controllato dal
  test di copertura.
  B: il registro si aggiorna solo quando il revisore di sicurezza lo chiede.
  Risposta prevista: A, p=0.75.
- **THM-Q4 — Dove vive il registro?**
  A: nel repo, `docs/security/threat-register.json`, cambiato solo con un ramo revisionato.
  B: nella cartella dati dell'assistente, aggiornabile da Carlo stesso attraverso le estensioni (L36).
  Risposta prevista: A, p=0.85.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima bozza (riga #101): registro T01-T18 su OWASP Agentic e SAIF, decisioni THM-D1..THM-D7, quattro punti per l'owner.
- 2026-11-03 — dopo revisore-codice e revisore-sicurezza: nessuna riga `Covered` senza test; T03 e T07 fedeli a UIA §4.1;
  nuove righe T19-T22; `DecisionRef` e tetto di
  `ReviewBy` per i rischi accettati; protezione del registro proposta in §10.19.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G9 (THM-06, THM-10, §10.19, THM-S3, THM-05, T13, T23, THM-Q1, THM-S4, §10.3)
- 2026-11-03 — rev. 2 — ricontrollo del critico G9
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
