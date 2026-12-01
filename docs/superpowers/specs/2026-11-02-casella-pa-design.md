# CASELLA-PA — casella ufficiale unica (SEND, PEC, App IO, cassetto fiscale, pagoPA, delega INPS)

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud CASELLA-PA-SPEC1) |

Nessun codice nuovo in questo run: è solo progetto, il codice di §3 si scrive dopo l'approvazione. La spec dà a Carlo **un solo posto** dove arriva tutto ciò che la Pubblica Amministrazione manda
all'owner: notifiche SEND, PEC, messaggi App IO, atti e comunicazioni del cassetto fiscale (via API dove esistono), avvisi
pagoPA e il registro delle deleghe INPS. Per ogni arrivo Carlo dice cos'è, da quando corre il termine e cosa serve fare;
la scadenza va nell'unico scadenziario (L5), il pagamento passa dal mandato (L8).

Input: `docs/research/briefs/LACUNE-comune.md` (riga #8, prefisso CPA, OD2) e `LACUNE-confini.md`. Progetto, non prova;
ciò che non ho verificato è scritto «da verificare». RFC-008/009/020/022/024: RFC non letta (fuori dal repo).

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `753e8434`):

| Simbolo | Dove | Cosa dà a questa spec |
|---|---|---|
| `QuarantinedVault` | `src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedVault.cs:5-110` | PEC e atti entrano come dato in quarantena, mai come istruzione (CPA-S2). |
| `EgressSanitizer` | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` | Ogni uscita di CPA passa da USC, che lo estende (L20). |
| `ControlPlaneGate` | `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs:68-175` | Cancello delle azioni: l'uso di SPID/CIE è un'azione di zona (CPA-07). |
| `ApprovalsService` | `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521` | Solo per l'autorizzazione SPID/CIE, mai per ogni lettura (C25). |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Ogni accesso a un portale e ogni arrivo si registra (CPA-11). |
| `OwnerTokenStore` | `src/Ryzhuk.Assistant.Core/Security/OwnerTokenStore.cs:6-179` | Token di trasporto: da solo vale L0 (VER §12), non autorizza SPID/CIE. |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | Sezione «Posta ufficiale» (fase 1). |

Mancano (grep su `src/` per `Imap`, `PEC`, `IOfficialInbox`, `DelegationRegistry`: zero risultati): tutto in §3 è nuovo.

**Spec sorelle** (citate, mai ridefinite; progetto, non prova):

| Pezzo | Proprietario | Uso qui |
|---|---|---|
| Casella ufficiale `IOfficialInbox` | **CPA**, L6 | Proprietaria; la posta generale resta a MU-109/114, MUL solo classifica. |
| Regola SPID e CIE | **CPA**, L7 | OD2: «Carlo li usa da solo **dopo l'autorizzazione dell'owner**, data con prova VER». |
| Posta generale | MU-109, MU-114 (`origin/task/CASA-SPEC1`) | IMAP in sola lettura delle sole caselle accese in MU-114; la PEC esce da MU-109 (§10.6). |
| Scadenze di perdita | MU-140 | «log SPID a 24 mesi»: MU-140 delega a RIC (L5); CPA non lo duplica. |
| Prove e livelli | VER §4, §6.1 | «Durate predefinite: L3 10 minuti, L2 30 minuti, L1 8 ore.» L'autorizzazione CPA dura di più ed è un atto distinto (CPA-D2). |
| Credenziali e iniettore | VER §8.1, §9.2; L9 | «il valore non entra mai in indici, riassunti, Telegram o nel contesto di un modello». |
| Caveau | C11 | Compartimenti Credenziali (SPID/CIE, PEC) e Documenti (atti). |
| Orologio | C13 `IOwnerClock` | «Scadenze legali e di documenti: Europe/Rome.» |
| Messaggi all'owner | PRE, L24, C19 | Kind `Official` (L24): fuori dal tetto C5 solo con termine legale; `Access` `confidential` ⇒ mai Telegram né modello cloud (CPA-10). |
| Valori legali | DOM `IDomainCorpus`, L3 | Giorni di perfezionamento e termini: «Nessun valore nel codice.» |
| Aritmetica | CAL `IExactCalculator`, L4 | Date di decorrenza e di scadenza. |
| Scadenze | RIC `DeadlineRegister`, L5 | Unico archivio. |
| Mandati | MAN, L8 | «Ogni spesa passa da MAN. Le credenziali SCA non arrivano mai all'agente.» |
| Stop e deleghe | STP `EmergencyStop` L10, `DelegationRegistry` L32 | CPA iscrive ogni autorizzazione con scadenza obbligatoria e implementa `IDelegationRevoker`; titolare delle sue voci (CPA-17). |
| Guida | GUI `AllowsChannel`, L1 | OD5: in marcia tutto alla sosta; lo applica PRE, CPA non legge lo stato. |
| Uscite | USC, L20 | Nessun canale d'uscita proprio. |
| Memoria | P11, L23 | Un `kind` `official` in P11, nessun deposito nuovo. |
| Lettori | MUL, IMP (L6) | MUL classifica i verbali; IMP legge la posta generale tramite MU. |
| Autonomia | C25, L29 | Nessuna zona «chiede sempre». |

## 1. Decisioni

| Id | Decisione | Perché (fonte) |
|---|---|---|
| CPA-D1 | **Una casella, molte fonti.** Ogni fonte è un connettore che produce `OfficialMessage` (firma L6); il resto di Carlo legge solo `IOfficialInbox`. | L6; evita cinque integrazioni sparse. |
| CPA-D2 | **SPID e CIE secondo OD2.** Carlo li usa da solo dopo un'autorizzazione dell'owner data con la regola VER §7.2 «Carte: creare o allargare un mandato» (casa L3 A+B; fuori L2 A+C + avviso + attesa; sconosciuto approvazione dal telefono + avviso + attesa 24 h; il rinnovo è un allentamento, VER §10) e firma dell'operazione (VER §6.3), con ambito e scadenza (§11, default CPA-Q1 e CPA-Q2), iscritta in `DelegationRegistry` (L32). Autorizzazione scaduta, revocata o stop attivo ⇒ nessun accesso. | OD2 (L7, L28); NIST SP 800-63-4 (2025) per i livelli, via VER §4. |
| CPA-D3 | **API prima del browser.** Dove c'è un'API ufficiale aperta al contribuente singolo (servizi del cassetto fiscale via API; da verificare, §10.3) Carlo usa quella; la sessione browser con SPID/CIE solo dove l'API non c'è. | Provvedimento AdE n. 200918 del 6 luglio 2026 (servizi di interoperabilità via API sul cassetto, art. 23 D.Lgs. 1/2024); testo ufficiale da verificare (§10.3). |
| CPA-D4 | **Sola lettura in fase 1.** Leggere, scaricare, classificare, calcolare il termine; nessuna istanza, firma, ricorso o pagamento dal portale. Pagare un avviso pagoPA = proposta a MAN (L8). | Errore costoso e irreversibile; C25 si rispetta con la crescita di fiducia (fase 2). |
| CPA-D5 | **Il termine lo calcola il codice.** Decorrenza (`DeadlineStartsOn`) dalla fonte; regole (giorni di perfezionamento SEND, termini di pagamento) da DOM; date da CAL; scadenza in RIC. Voce DOM mancante ⇒ «da verificare», mai una data sicura. | L3, L4, L5. |
| CPA-D6 | **Delega INPS = persona, non Carlo.** La delega dell'identità digitale INPS è data a una persona fisica di fiducia; Carlo la iscrive in L32 con scadenza e ricorda la revoca, ma non è mai il delegato. | Circolare INPS 127/2021 (citata dalle note di ricerca; vigenza da verificare, §10.4). |
| CPA-D7 | **SEND passa anche dagli avvisi.** Gli avvisi di cortesia (PEC, IO, email) aprono la voce; l'atto si scarica dal portale. INPS aderisce a SEND (da verificare quali atti, §10.12). | INPS, Messaggio n. 4121 del 5 dicembre 2024 (adesione a SEND), trovato in ricerca, testo non letto: da verificare. |
| CPA-D8 | **Fase 2 pronta per il portafoglio europeo.** Identità e attestati via EUDI Wallet / IT-Wallet quando disponibili, dietro la stessa porta CPA-07. | Regolamento (UE) 2024/1183 (eIDAS 2), GUUE 30 aprile 2024. |
| CPA-D9 | **Trasparenza e legge.** Nessuna dichiarazione propria verso terzi (L12, TRZ); sui portali Carlo agisce come strumento dell'owner, mai a nome di altri. | Reg. (UE) 2024/1689 (AI Act) art. 50; L. 132/2025; buona pratica (uso personale, art. 2(10)); rischia se il prodotto viene distribuito (§10.15). |

## 2. Requisiti

| Id | Requisito | Prova | Fase |
|---|---|---|---|
| CPA-01 | `IOfficialInbox` implementa la firma minima di L6; i membri aggiunti (`GetAsync`, `ListOpenAsync`) non cambiano quelli minimi. | Test di firma. | 1 |
| CPA-02 | Il connettore PEC legge via IMAP in sola lettura le sole caselle PEC accese dall'owner; ricevute e buste di trasporto si conservano byte identiche. | Seconda lettura senza posta nuova ⇒ 0 duplicati. | 1 |
| CPA-03 | Il connettore IO riceve dal telefono (app Android) le notifiche del solo pacchetto dell'App IO (nome del pacchetto in DOM, §10.5): mittente ente, titolo, data; il corpo solo se l'owner lo apre o lo condivide. | Notifica di prova ⇒ un `OfficialMessage` con `Source = AppIo`; altro pacchetto ⇒ scartata. | 1 |
| CPA-04 | Il connettore SEND crea la voce dall'avviso (PEC, IO, email) con IUN e mittente, stato `Unverified` finché lo IUN non è confermato sull'URL fisso di SEND; un avviso non verificato non avvia mai un login, che parte solo dalla lista di lavoro di CPA-15. | Email con IUN falso ⇒ voce `Unverified`, zero login. | 1 |
| CPA-05 | Il connettore del cassetto usa le API AdE ammesse al contribuente; nessuno scraping se l'API c'è. | Servizio API disponibile ⇒ 0 sessioni browser per quel dato. | 2 |
| CPA-06 | Avvisi pagoPA (codice avviso, ente, importo, scadenza) da allegati e messaggi diventano una proposta a MAN solo se il codice fiscale del debitore è quello dell'owner (dal caveau) e l'avviso viene da una fonte verificata; importo e scadenza passano a CAL identici. | Avviso di prova ⇒ proposta MAN con importo uguale al testo; debitore diverso ⇒ nessuna proposta. | 1 |
| CPA-07 | `IdentityUseGate` ammette un accesso SPID/CIE solo se: autorizzazione attiva in `DelegationRegistry` per quel portale e quello scopo (elenco chiuso), con firma VER §6.3 valida su (id, kind, portali, scopi, sola lettura, scadenza) verificata **a ogni `Check`**; non scaduta secondo `IOwnerClock`; `EmergencyStop.IsEngaged == false`; identità non in blocco (CPA-16). Una voce `spid`/`cie` scritta da chiunque altro non vale. | Autorizzazione scaduta ⇒ `Denied(Expired)`, nessun login; voce senza firma valida ⇒ `Denied(BadProof)`. | 1 |
| CPA-08 | L'autorizzazione nasce solo da una prova VER (livello di CPA-D2) con firma dell'operazione (VER §6.3) che mostra ambito e scadenza; Carlo non può crearla né allungarla. | Chiamata di Carlo a `GrantAsync` ⇒ negata. | 1 |
| CPA-09 | Credenziali SPID/CIE e PEC solo nel compartimento Credenziali del caveau (C11), usate tramite l'iniettore VER §9.2: SPID/CIE in un campo della sessione browser del prodotto; la password PEC in un abbinamento a host, porta e TLS implicito con verifica del certificato del gestore (iniettore esteso all'IMAP, §10.13). | Grep del valore nei log, prompt e P11 ⇒ 0; host diverso o certificato non valido ⇒ nessun invio. | 1 |
| CPA-10 | Ogni messaggio ufficiale con termine legale genera un candidato PRE Kind `Official` fuori dal tetto (L24), `Access` `confidential`, solo canali locali; in marcia rimandato alla sosta (L1, OD5). Senza termine legale resta `confidential` ma consuma il tetto C5. | Mezzo in marcia ⇒ nessuna consegna; sosta ⇒ consegna; senza termine ⇒ contato in C5. | 1 |
| CPA-11 | Ogni login, download e lettura scrive nel registro: portale, scopo, id autorizzazione, esito; mai il valore delle credenziali. | Riga di registro per ogni accesso. | 1 |
| CPA-12 | La decorrenza si calcola con DOM + CAL e va in RIC; voce DOM scaduta o mancante ⇒ scadenza segnata «da verificare». | Voce DOM assente ⇒ stato `Unverified`. | 1 |
| CPA-13 | Il registro delle deleghe INPS e della delega AdE agli intermediari tiene delegato (soggetto DTZ, L11), ambito, scadenza; avviso prima della scadenza tramite RIC. | Delega con scadenza ⇒ voce in RIC. | 1 |
| CPA-14 | Ogni sessione portale dura al massimo 15 minuti (valore di configurazione) e si chiude dopo l'ultimo download con logout dal portale e dal fornitore d'identità e profilo browser usa e getta cancellato (i cookie sono credenziali). | Sessione oltre il limite ⇒ chiusa; dopo la chiusura 0 cookie. | 1 |
| CPA-15 | **Sola lettura imposta dal codice**: per ogni portale un flusso fisso (URL ammessi, invio del solo modulo di login, poi solo GET e download); il modello non guida mai il browser autenticato; il testo delle pagine va in quarantena. | Invio di un modulo fuori elenco ⇒ bloccato e registrato. | 1 |
| CPA-16 | Dopo un login fallito l'identità va **in blocco** (`DenialReason.IdentityHeld`) finché l'owner non lo toglie dal pannello con una prova VER (è un allentamento, VER §7.2); nessun nuovo tentativo né push di secondo fattore. | Secondo avviso dopo un fallimento ⇒ zero login. | 1 |
| CPA-17 | **Titolare in L32**: voci con `OwnerRef` (`cpa:<id>`) ed `ExpiresAt` obbligatori, mai `NoExpiryReason` (§3). `RevokeAsync(ownerRef)` chiude ogni `PortalSession` legata e annulla l'autorizzazione (`spid`, `cie`); `inps-delegation` e `ade-intermediary` si revocano sul portale (INPS, AdE), non da Carlo: la voce resta `RevocationPending` finché l'owner non conferma dal pannello (`Confirmed`); il segno di STP su L32 non la chiude. Intanto CPA non usa la delega e a **ogni sosta** (PRE `DrivingBreakStarted`) propone un promemoria `Official` (nel tetto C5, CPA-10). | Revoca ⇒ sessione chiusa, `Check` = `Denied(Revoked)`; delega INPS o AdE ⇒ `RevocationPending`, promemoria a ogni sosta. | 1 |

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.OfficialInbox`. Le firme di L6, L10, L32 sono dei proprietari: qui solo l'uso.

```csharp
public enum OfficialSource { Send, Pec, AppIo, TaxDrawer, PagoPa, InpsDelegation }

// L6: firma minima del proprietario CPA; aggiunte solo in coda
public interface IOfficialInbox {
  IAsyncEnumerable<OfficialMessage> FetchNewAsync(CancellationToken ct);
  Task AcknowledgeAsync(string id, CancellationToken ct);
  Task<OfficialMessage?> GetAsync(string id, CancellationToken ct);            // aggiunta CPA
  IAsyncEnumerable<OfficialMessage> ListOpenAsync(CancellationToken ct);       // aggiunta CPA
}
public sealed record OfficialMessage(string Id, OfficialSource Source, string Sender, DateTimeOffset ReceivedAt,
  string Subject, DateOnly? DeadlineStartsOn, string AttachmentRef);           // AttachmentRef = handle caveau Documenti

public interface IOfficialConnector {
  OfficialSource Source { get; }
  Task<ConnectorPoll> PollAsync(CancellationToken ct);
}
public sealed record ConnectorPoll(IReadOnlyList<OfficialMessage> New, string Cursor, string? Error);

public enum IdentityKind { Spid, Cie }
public enum IdentityUseOutcome { Allowed, Denied }
public enum DenialReason { None, NoAuthorization, Expired, OutOfScope, StopEngaged, Revoked, BadProof, IdentityHeld }
public enum PortalPurpose { ReadNotices, DownloadAct, ReadTaxDrawer, ReadInps }   // elenco chiuso, mai testo libero
public sealed record IdentityUseDecision(IdentityUseOutcome Outcome, DenialReason Reason, string? DelegationId);

public interface IIdentityUseGate {                        // CPA-07: legge DelegationRegistry (L32) ed EmergencyStop (L10)
  IdentityUseDecision Check(IdentityKind kind, string portal, PortalPurpose purpose);   // verifica la firma VER a ogni chiamata
}
public interface IIdentityAuthorizationService {           // CPA-08: solo dal pannello con prova VER
  Task<string> GrantAsync(IdentityKind kind, IdentityScope scope, DateTimeOffset expiresAt, OwnerProof proof, CancellationToken ct);
}
public sealed record IdentityScope(IReadOnlyList<string> Portals, IReadOnlyList<PortalPurpose> Purposes, bool ReadOnly);
// La firma VER §6.3 su (id, kind, scope, expiresAt) si conserva con la voce L32 (ProofRef) e la gate la riverifica.

// L32: CPA titolare delle sue voci; STP chiama il revocatore, poi segna la riga (CPA-17)
// Un'istanza per Kind (L32: un revoker, un Kind): spid, cie, inps-delegation, ade-intermediary
public sealed class OfficialDelegationRevoker : IDelegationRevoker {
  public OfficialDelegationRevoker(string kind);   // uno dei quattro Kind, altro ⇒ ArgumentException
  public string Kind { get; }
  public Task RevokeAsync(string ownerRef);   // chiude PortalSession e annulla l'autorizzazione; deleghe: RevocationPending
  public Task ConfirmPortalRevocationAsync(string ownerRef, CancellationToken ct);   // solo dal pannello: Confirmed
}

// Voce L32 scritta da CPA: new Delegation(Id, Kind, Grantee, Scope, OwnerRef: "cpa:<id>", GrantedAt,
//   ExpiresAt, NoExpiryReason: null, ProofRef)   (ExpiresAt sempre presente, CPA-17)
public sealed record OfficialDeadline(string MessageId, DateOnly? DueOn, DeadlineStatus Status, string DomKey);
public enum DeadlineStatus { Computed, Unverified }
public enum RevocationState { RevocationPending, Confirmed }   // solo deleghe INPS e AdE; zero = in sospeso
```

Connettori fase 1: `PecImapConnector`, `IoNotificationConnector` (dati dall'app Android), `SendNoticeConnector` (avviso →
voce; atto con `PortalSession`), `PagoPaNoticeExtractor`. Fase 2: `TaxDrawerApiConnector`. `PortalSession` apre il browser
del prodotto solo dopo `IIdentityUseGate.Check` = `Allowed`. `Delegation.Kind` vale `spid`, `cie`, `inps-delegation` o
`ade-intermediary`: lo dichiara CPA (L32), un `OfficialDelegationRevoker` per Kind; `OwnerRef` ed `ExpiresAt` sempre presenti (CPA-17). La memoria è un `kind` `official` in P11 (L23).

## 4. Flusso

1. **Arrivo.** Ogni connettore fa `PollAsync` a intervalli (PEC e IO a evento quando possibile). Il nuovo diventa
   `OfficialMessage`; testo e allegati vanno in quarantena (`QuarantinedVault`) e nel compartimento Documenti.
2. **Classificazione.** Solo un modello locale (C19, CPA-S5) vede mittente e oggetto, marcati come dato non fidato; i modelli
   cloud vedono solo handle e categoria; MUL classifica i verbali (L6).
3. **Termine.** `DeadlineStartsOn` dalla fonte (per SEND: data di perfezionamento secondo la regola DOM, L3); CAL calcola la
   scadenza; RIC la registra (L5).
4. **Avviso all'owner.** Candidato PRE Kind `Official` (L24) con: cosa è, chi lo manda, scadenza o «da verificare», azione
   proposta. In marcia: rimandato alla sosta (L1). Canali solo locali (C19).
5. **Atto da scaricare.** Se serve il portale: `IIdentityUseGate.Check`; se `Allowed`, `PortalSession` con l'iniettore
   VER §9.2, download, chiusura; se `Denied`, la voce dice «serve la tua autorizzazione» con il motivo.
6. **Pagamento.** Avviso pagoPA ⇒ proposta MAN (L8); fuori mandato non si paga.
7. **Chiusura.** L'owner o Carlo (dopo l'azione) chiama `AcknowledgeAsync`; la voce esce da `ListOpenAsync`.

## 5. Difese

| Id | Difesa |
|---|---|
| CPA-S1 | Autorizzazione SPID/CIE controllata **a ogni accesso**, non solo all'avvio: scadenza, revoca e stop chiudono anche una sessione aperta. |
| CPA-S2 | Testo di PEC e atti = dato non fidato: mai istruzioni al modello; link e allegati non si aprono fuori dalla quarantena. |
| CPA-S3 | Anti-phishing: un messaggio «ufficiale» via email ordinaria o SMS non apre mai un login; il login parte solo dal flusso programmato `ReadNotices` di CPA-15 (a orario fisso, su URL di portale in un elenco fisso DOM), che conferma gli IUN delle voci `Unverified`. Elenco «da verificare» (§10.5). |
| CPA-S4 | Credenziali mai nel contesto del modello, nei log, su Telegram (VER §8.1); filtro delle risposte (VER §9.2 punto 3). |
| CPA-S5 | `Access` `confidential` per tutto il contenuto ufficiale (C19); nessun modello cloud riceve il testo di un atto. |
| CPA-S6 | Nessuna azione dispositiva in fase 1 (CPA-D4); il pagamento solo via MAN, le credenziali SCA mai all'agente (L8). |
| CPA-S7 | Stop d'emergenza (L10): STP chiama `IDelegationRevoker.RevokeAsync(ownerRef)` di CPA per ogni voce CPA (L32) e poi segna la riga; CPA chiude le `PortalSession` e annulla l'autorizzazione; le deleghe INPS e AdE restano `RevocationPending` (CPA-17). |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Casella PEC irraggiungibile | Ritento con pausa crescente; dopo 24 ore un avviso `Official` «casella PEC muta», senza contenuto. |
| Revoca INPS o AdE non confermata | `RevocationPending`: promemoria a ogni sosta, delega non usata, finché l'owner non conferma (CPA-17). |
| Autorizzazione scaduta | `Denied(Expired)`; la voce resta aperta con «rinnova l'autorizzazione»; nessun tentativo di login. |
| Login fallito (credenziali o secondo fattore) | Identità in blocco (CPA-16) finché l'owner non lo toglie; un avviso; nessun altro tentativo né push. |
| Portale cambiato (pagina diversa) | La sessione si chiude; voce «atto da scaricare a mano». |
| Voce DOM mancante o scaduta | Scadenza `Unverified`, testo «da verificare»; nessuna data inventata. |
| Allegato illeggibile | Il file resta nel caveau; avviso con mittente e data. |
| Messaggio duplicato da due fonti (SEND via PEC e via IO) | Deduplica per IUN o codice avviso; una sola voce con le due fonti. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/OfficialInbox/` (classi con rete, IMAP finto o browser: `[Trait("Category","Slow")]`).

- `IdentityUseGate_AuthorizationExpired_DeniesAccess` — **autorizzazione scaduta ⇒ niente accesso**: orologio di test oltre
  `ExpiresAt` ⇒ `Denied(Expired)` e zero chiamate a `PortalSession`.
- `IdentityUseGate_ExpiresDuringSession_ClosesSession` (CPA-S1).
- `IdentityUseGate_StopEngaged_DeniesAccess`; `IdentityUseGate_PortalOutOfScope_Denied`; `IdentityUseGate_Revoked_Denied`.
- `IdentityAuthorization_GrantWithoutVerProof_Rejected`; `IdentityAuthorization_AgentCannotExtend` (CPA-08).
- `IdentityAuthorization_Grant_RegistersDelegationWithExpiry` (L32); `Delegation_WithoutOwnerRefOrExpiry_Rejected` (CPA-17).
- `DelegationRevoker_Revoke_ClosesSessionAndCancelsAuthorization`; `DelegationRevoker_InpsDelegation_SetsRevocationPending`; `DelegationRevokers_OnePerKind_FourKinds`;
  `RevocationPending_AdeIntermediary_ReminderAtEveryBreak`; `RevocationPending_NotClosedByStpRowMark`;
  `RevocationPending_DelegationNotUsed` (CPA-17, CPA-S7, L32).
- `OfficialCheckIn_NoLegalDeadline_CountsInC5Cap` (CPA-10, L24).
- `IdentityUseGate_EntryWithoutValidVerSignature_Denied`; `IdentityUseGate_PurposeOutOfScope_Denied` (CPA-07).
- `Grant_ProofForOtherScopeOrExpiry_Rejected`; `Grant_ProofReplayed_Rejected` (CPA-08).
- `PortalSession_ReadOnly_NonAllowlistedSubmit_Blocked` (CPA-15); `IdentityUseGate_AfterFailedLogin_Held` (CPA-16).
- `PortalSession_RevokedDuringSession_Closed`; `PortalSession_StopDuringSession_Closed`; `PortalSession_Close_NoCookiesLeft` (CPA-S1, S7, 14).
- `SendNoticeConnector_SpoofedEmail_NoLogin`; `IoNotificationConnector_OtherPackage_Ignored` (CPA-S3, CPA-03).
- `PagoPaNoticeExtractor_OtherDebtor_NoMandateProposal` (CPA-06); `PecImapConnector_WrongHostOrCert_NoPassword` (CPA-09).
- `OfficialText_InjectionInSubject_NotSentToCloudModel` (CPA-S2, S5).
- `OfficialInbox_Signature_MatchesL6Minimum` (CPA-01).
- `PecImapConnector_SecondPoll_NoDuplicates`; `PecImapConnector_ReceiptBytesIdentical` (CPA-02).
- `SendNoticeConnector_NoticeWithoutAuthorization_OpensItemOnly` (CPA-04).
- `PagoPaNoticeExtractor_AmountPassesToMandateUnchanged` (CPA-06).
- `OfficialDeadline_DomMissing_Unverified` (CPA-12).
- `OfficialCheckIn_WhileDriving_DeferredToStop`; `OfficialCheckIn_NeverOnTelegram` (CPA-10, C19).
- `OfficialInbox_CredentialsNeverInLogsOrPrompts` (CPA-09, CPA-S4).
- `OfficialText_InjectionInPec_TreatedAsData` (CPA-S2).
- `OfficialInbox_SameIunTwoSources_OneItem` (§6).
- `IoNotificationConnector_Notification_CreatesAppIoMessage` (CPA-03); `DelegationRegister_InpsWithExpiry_AddsRicDeadline`
  (CPA-13); `PortalSession_OverTimeLimit_Closed` (CPA-14).

## 8. Rischi noti

| Id | Rischio | Mitigazione |
|---|---|---|
| CPA-R1 | Uso dell'identità digitale da parte di un agente: le condizioni SPID/CIE possono vietare la cessione o l'uso da parte di altri; l'owner **rischia** contestazioni o la sospensione dell'identità. | §10.1 prima del piano; ambito e scadenza brevi di default; registro completo. |
| CPA-R2 | Un termine mancato costa caro (sanzioni, decadenze). | Scadenza sempre in RIC; «da verificare» al posto di una data incerta; avviso fuori tetto. |
| CPA-R3 | Le API per il cittadino mancano per IO e SEND (secondo le note di ricerca, da riverificare): si dipende da notifiche e browser, fragili. | Errore «portale cambiato» esplicito; nessun silenzio. |
| CPA-R4 | Phishing a tema PA. | CPA-S3. |
| CPA-R5 | Prompt injection negli atti. | CPA-S2, quarantena. |
| CPA-R6 | Secondo fattore SPID sul telefono dell'owner: l'uso «da solo» può richiedere comunque un gesto dell'owner. | §10.2; la spec non aggira il secondo fattore. |

## 9. Fasi

- **Fase 1** (dichiarata semplice): PEC via IMAP, notifiche IO dal telefono, avvisi SEND, estrazione pagoPA → MAN, termini
  con DOM/CAL/RIC, registro deleghe INPS e AdE, `IIdentityUseGate` e autorizzazione OD2 con sessione browser in sola lettura;
  l'uso di SPID/CIE si accende solo dopo la chiusura di §10.1.
- **Fase 2**: API del cassetto fiscale (CPA-05); azioni dispositive (istanze, pagamenti dal portale) dentro MAN e con la
  crescita di fiducia (C25, FID); EUDI Wallet / IT-Wallet (CPA-D8); lettura degli atti SEND senza browser se nasce un'API.

## 10. Da verificare prima del piano

1. **Liceità SPID/CIE (L7)**: regolamento AgID SPID, condizioni del gestore dell'owner e termini CIE (Ministero
   dell'Interno) sull'uso delle credenziali da parte di un software dell'owner; se vietato, la regola OD2 resta ma l'uso si
   ferma e si torna all'owner (decide l'owner). Non letto in questo run.
2. Come il secondo fattore SPID (app del gestore, OTP) e CIE (CieID, PIN) si possono usare da un browser del prodotto senza
   aggirarli; quali livelli SPID chiedono SEND, cassetto, MyINPS.
3. Testo ufficiale del provvedimento AdE n. 200918 del 6 luglio 2026: servizi attivi, credenziali richieste, e **da
   verificare che il contribuente singolo possa usare le API**: il comunicato stampa le descrive per intermediari e
   software gestionali (segnalato dal critico; il run ha letto solo la stampa di settore, es. Fisco7 2026). Se no, il cassetto resta sulla sessione browser (CPA-D3).
4. Vigenza della circolare INPS 127/2021 e della delega unica AdE agli intermediari dall'8/12/2025 (citate dalle note).
5. Regole di perfezionamento SEND (giorni dopo la consegna su PEC, casella satura, apertura su IO) come voci DOM (L3);
   elenco fisso degli URL dei portali per CPA-S3.
6. **Modifica alla madre MU** (L27): MU-109 deve escludere le caselle PEC, che leggono solo CPA (L6). Il run non tocca MU.
7. **STP** (L32): chiusura delle sessioni CPA da `EngageAsync` (i Kind li dichiara CPA, §3).
8. **VER**: nuova zona «Identità digitale» (§7.2) con livello di CPA-D2; oggi la zona nuova parte dalla regola più forte.
9. **PRE**: attributi del Kind `Official` già in L24; nessun Kind nuovo chiesto.
10. Esistenza di un'API dell'App IO per il cittadino (le note la danno assente, non riverificata).
11. **Conflitto col rapporto**: la riga #8 dice «Carlo non usa mai SPID o CIE da solo»; vale OD2 (L7), come chiede
    `LACUNE-comune.md`.
12. Testo del Messaggio INPS n. 4121/2024: quali atti INPS passano da SEND e da quando (CPA-D7).
13. **VER** (L27): l'iniettore §9.2 copre richieste HTTP e campi del browser; serve l'abbinamento IMAP (host, porta, TLS) per
    la PEC (CPA-09), e la conservazione della firma §6.3 con la voce L32 (CPA-07). Modifiche alla madre, non fatte qui.
14. **VER** §8.1 da estendere con il compartimento Documenti (C11), dove stanno atti e allegati (§3, §4 punto 1).
15. **AI Act** (Reg. (UE) 2024/1689): esclusione dell'uso personale (art. 2(10)) per CPA-D9; se il prodotto viene distribuito, obblighi dell'art. 50.

## 11. Punti aperti per l'owner

Applicano OD2 senza riaprirlo: ambito e scadenza dell'autorizzazione con un default (L7). Nessuna decisione OD1-OD13 riaperta.

| Id | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| CPA-Q1 | Ambito di default dell'autorizzazione SPID/CIE | A: solo lettura e download sui portali elencati (SEND, cassetto fiscale, MyINPS, IO web), nessun invio di istanze né pagamenti | B: lettura più invio di istanze semplici e pagamenti dentro un mandato MAN attivo | **A** (default), p = 0,8; B in fase 2 con la fiducia (C25) |
| CPA-Q2 | Scadenza di default dell'autorizzazione | A: 30 giorni, rinnovo con una nuova prova VER e avviso 3 giorni prima tramite RIC | B: 90 giorni, rinnovo con una nuova prova VER e avviso 7 giorni prima tramite RIC | **A** (default), p = 0,7 |
| CPA-Q3 | Atto SEND non ancora perfezionato | A: Carlo legge solo l'avviso e lascia correre il perfezionamento automatico, salvo tua richiesta di aprirlo prima | B: Carlo scarica subito l'atto, anche se l'apertura anticipa la decorrenza del termine | **A**, p = 0,75 |
| CPA-Q4 | Domicilio digitale | A: eleggere come domicilio digitale (INAD) la PEC che Carlo legge, così gli atti arrivano lì e non per raccomandata | B: non eleggerlo, gli atti continuano ad arrivare per raccomandata con l'avviso su IO e SEND | **A**, p = 0,55 (dipende da §10.5) |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| | | |

## Fonti

- Regolamento (UE) 2024/1183 (eIDAS 2), GUUE 30 aprile 2024 → CPA-D8.
- Regolamento (UE) 2024/1689 (AI Act), art. 50 e art. 5; L. 132/2025 → CPA-D9.
- INPS, Messaggio n. 4121 del 5 dicembre 2024 (adesione a SEND) → CPA-D7; testo non letto, da verificare (§10.12).
- Agenzia delle Entrate, Provvedimento n. 200918 del 6 luglio 2026 (servizi del cassetto fiscale via API; art. 23
  D.Lgs. 1/2024) → CPA-D3; testo ufficiale da verificare (§10.3).
- NIST SP 800-63-4 (2025), livelli di garanzia, tramite VER §4 → CPA-D2.
- PagoPA S.p.A., documentazione SEND «Perfezionamento della notifica» (docs.pagopa.it) → CPA-D5 e §10.5.

## Storico

- 2026-11-02 — prima stesura (run cloud CASELLA-PA-SPEC1, base `task/LACUNE-BASE` `753e8434`): decisioni CPA-D1…D9,
  requisiti CPA-01…14, difese CPA-S1…S7, punti CPA-Q1…Q4; OD2 applicato (L7); sorelle MU e VER lette con `git show` + grep.
- 2026-11-02 — dopo le revisioni (codice e sicurezza): firma VER riverificata a ogni accesso, sola lettura imposta dal
  codice (CPA-15), blocco dopo login fallito (CPA-16), regola di autorizzazione allineata a VER §7.2, avvisi non verificati
  senza login, debitore pagoPA controllato, PEC con abbinamento IMAP, chiusura sessione con logout; fonte INPS «da verificare».
- 2026-11-02 — rev. 2 dopo il critico del gruppo 1: CPA titolare in L32 con `IDelegationRevoker` (CPA-17, CPA-S7), `Official` senza termine nel tetto C5, API AdE per il contribuente singolo da verificare, VER §8.1 Documenti in §10, «nessun codice nuovo» chiarito.
- 2026-11-02 — rev. 3: stato `RevocationPending` per `inps-delegation` e `ade-intermediary` finché l'owner non conferma la revoca sul portale, promemoria a ogni sosta, test (CPA-17, CPA-S7, §6, §7).
- 2026-11-02 — rev. 4: un `OfficialDelegationRevoker` per Kind e `Delegation` completa in §3 (L32 rev. 1.5), Kind dichiarati da CPA; AI Act in CPA-D9 e §10.15; test `DelegationRevokers_OnePerKind_FourKinds`; contratto rev. 1.5.
