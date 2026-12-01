# SEC-MCP — Sicurezza degli strumenti MCP: niente token passthrough, consenso per ogni server

| Campo | Valore |
|---|---|
| Data | 2026-11-02 |
| Stato | bozza, da approvare dall'owner |
| Autore | Carlo (run cloud SEC-MCP-SPEC1, riga #35 del rapporto «Lacune di Carlo spec mancanti») |

Prefisso dei requisiti `SMC-nn`, decisioni `SMC-Dn`, sicurezza `SMC-Sn`, punti per l'owner `SMC-Qn`.
Estende STR (`2026-11-02-strumenti-azioni-design.md`, ramo `origin/task/STRUMENTI-SPEC1`) alla sezione **S7** (server MCP «anche
fuori dai registri ufficiali») e ai requisiti ST-S2, ST-S6, ST-S7 e alla §7. È un'estensione (L27): cita la madre per ID o sezione,
non ridefinisce nulla e raccoglie le modifiche alla madre in §10.

## Rapporti con codice e spec esistenti

| Pezzo | Dove sta | Come lo usa SMC |
|---|---|---|
| Client MCP stdio | `McpGatewayClient` (`src/Ryzhuk.Assistant.Core/Mcp/McpGatewayClient.cs:37-318`) | Avvia il server come processo figlio; l'ambiente passa da `ProcessEnvironmentAllowlist` (`Runtime/ProcessEnvironmentAllowlist.cs:5-78`). SMC non lo cambia: aggiunge un confine di credenziali sopra. |
| Registro dei server | `McpServerRegistry` (`Mcp/McpServerRegistry.cs:14-948`), `McpServerStore` (`Storage/McpServerStore.cs:6-188`) | Oggi la scoperta di uno strumento nuovo lo crea **spento** (OFF) e lo fissa con l'hash; SMC lo estende al consenso per server. |
| Pin della definizione | `McpToolPin.Hash(name, description, inputSchemaJson)` (`Mcp/McpToolPin.cs:14`) | Già blocca lo strumento a OFF se cambiano nome, descrizione o schema (`McpServerRegistry.cs:663-700`). SMC aggiunge il **riconsenso esplicito** e il pin sul server intero. |
| Coda di approvazione | `McpServerRegistry.RequestToolApproval` (`McpServerRegistry.cs:837-847`), `ApprovalsService` (`Approvals/ApprovalsService.cs:21-521`) | Il consenso per server e il riconsenso passano da qui (`ApprovalKind.Approval`). |
| Server remoti (HTTP) | `McpGatewayClient.cs:100-104` crea già un `HttpClientTransport` per `McpTransportKind.Http`; il registro accetta `Url` (`McpServerRegistry.cs:271,308`). In `Mcp/*` non c'è alcun uso di `Authorization`/Bearer (grep, 2026-11-02) | Oggi un server HTTP si raggiunge **senza token né intestazioni**. SMC lo mette sotto lo stesso consenso (SMC-13) e fissa le regole dei token prima che esistano (§9). |
| STR S7, ST-S2, ST-S6, ST-S7, §7 | madre STR | Si estendono, non si riscrivono. S7 resta «A» (anche server fuori dai registri ufficiali). |
| **L9** Credenziali e segreti | ECO-D4 e STR ST-S2; SSB aggiunge scadenza, rotazione e limiti di ChromeBridge | SMC **legge** L9: il token di un server MCP vive nel deposito di L9, nessun secondo deposito. Il proprietario è SSB. |
| **L20** Dati in uscita | USC, estende STR ST-S13 e CAN `EgressSanitizer` | SMC **legge** L20: ogni invio a un server MCP remoto è un canale d'uscita e passa da USC. Nessun'altra via. |
| **L27** Estensioni | la spec madre | SMC cita STR per ID/sezione; modifiche alla madre in §10. |
| **L28** OD1-OD13 | la spec citata | Prese, non riaperte (§11). |

Righe dei confini: SMC **non possiede nessuna** riga; legge L9 e L20. Nessuna interfaccia nuova condivisa: i tipi di §3 sono interni a SMC.

## 1. Decisioni

- **SMC-D1 Niente token passthrough.** Carlo non inoltra mai a un server MCP un token che non sia stato emesso *per quel server*. Il token
  di un server ha come destinatario (audience/resource) solo quel server; il token Google dell'owner (STR §8.5) e ogni altro token
  di un servizio a valle non arrivano mai a un server MCP, né il contrario. Fonte: la «Security Best Practices» di MCP vieta il token
  passthrough (specifica 2025-11-25, vedi §10 per il controllo del testo esatto).
- **SMC-D2 Consenso per ogni server.** Un server MCP nuovo non è caricato finché l'owner non ha dato un consenso registrato. Il consenso è
  per server (identità + comando/indirizzo + versione + hash del pacchetto) e per insieme di strumenti, non «una volta per tutte».
- **SMC-D3 Riconsenso.** Se cambia la descrizione, lo schema o il nome di uno strumento, o l'identità/versione del server, lo strumento (o
  il server) torna spento e serve un nuovo consenso. Estende ST-S7 (pin sull'hash) dal blocco al **riconsenso con differenza leggibile**.
- **SMC-D4 Le annotazioni MCP non sono fidate.** Conferma STR §3 (`ActionClassifier` le ignora): `readOnlyHint`, `destructiveHint` ecc. non
  abbassano mai il rischio. La descrizione di uno strumento è testo non fidato (ST-S3), mai istruzione.
- **SMC-D5 Mappa OWASP MCP Top 10.** SMC elenca i rischi della lista OWASP e per ognuno dichiara dove lo copre (§5). Quelli non coperti in fase 1 sono dichiarati.
- **SMC-D6 Fase 1 semplice, avanguardia dopo.** Fase 1: consenso + pin + niente segreti, per stdio e per HTTP senza token (l'HTTP già esiste nel codice). Fase 2: trasporto
  remoto con token per server, audience propria e scambio di token a carico di Carlo.

**Fonti primarie, ognuna legata a una decisione** (titoli e anni da riverificare in §10):

- «Model Context Protocol — Security Best Practices», specifica 2025-11-25 → SMC-D1 (token passthrough), SMC-D2 (consenso per server).
- «Model Context Protocol — Authorization», specifica 2025-06-18 e successive → SMC-D6 (token con audience propria, fase 2).
- «OWASP MCP Top 10», progetto OWASP, 2025 → SMC-D5 (mappa dei rischi di §5).
- «MCP Security Notification: Tool Poisoning Attacks», Invariant Labs, 2025 (titolo **da verificare**) → SMC-D3 (riconsenso su descrizione cambiata).

## 2. Requisiti

- **SMC-01** Un server MCP mai visto non espone strumenti al modello finché non esiste un `ServerConsent` valido (SMC-D2).
- **SMC-02** Il `ServerConsent` lega: identità del server, comando o URL, versione, hash del pacchetto, elenco di `(toolId, definitionHash)`, data, scadenza.
- **SMC-03** Il consenso ha una scadenza (default in §11, SMC-Q1); a scadenza lo strumento va a OFF e serve un nuovo consenso.
- **SMC-04** Una descrizione/schema/nome cambiati ⇒ strumento OFF, richiesta di riconsenso Kind `Question` (come SMC-20) con differenza vecchia/nuova, nuovo consenso (SMC-D3).
- **SMC-05** Ogni server ha il proprio `ServerCredential` (token con audience propria) nel deposito L9; mai condiviso tra server.
- **SMC-06** Il token di un server non è mai visibile al modello, ai log, al registro, a Telegram (ST-S2) né all'ambiente di un altro processo.
- **SMC-07** Un token il cui `aud`/resource non coincide con quello del server di destinazione non viene inviato (`AudienceGuard`).
- **SMC-08** Carlo non accetta da un server MCP un token destinato a un altro servizio e non lo usa a valle (niente confused deputy).
- **SMC-09** Ogni dato inviato a un server remoto passa da USC (L20); un server stdio locale non apre rete propria fuori dalla lista del contratto (ST-S6).
- **SMC-10** Il registro a catena (ST-S10) annota ogni consenso, riconsenso, revoca, rifiuto per audience errata.
- **SMC-11** Revoca: un clic nel pannello spegne il server e cancella il suo token dal deposito L9; ST-S9 (freno d'emergenza) lo spegne comunque.
- **SMC-12** Nomi di strumenti uguali tra server diversi sono rifiutati (prefisso per server, STR §7.5). Oggi i server ID non contengono «.» (`ToolRegistry.cs:77-80`, da verificare), quindi la collisione di nome non può avvenire; lo shadowing via descrizioni (una descrizione che influenza un altro server) non ha ancora difese: fase 2 (§9).
- **SMC-13** Un server HTTP è un server MCP come gli altri: stesso consenso, stesso riconsenso; senza consenso non si apre nessuna connessione e non si invia nulla (L20).
- **SMC-14** Fase 1, HTTP: un server HTTP è rifiutato alla creazione, all'import, al refresh e alla chiamata se manca un consenso valido o se USC (L20) non è attivo; con il consenso e USC attivo i dati verso l'URL passano da USC.
- **SMC-15** Controllo alla chiamata: prima di ogni `tools/call` si controlla il consenso (scadenza, revoca) e si rilegge l'hash della definizione dello strumento; non basta il controllo al refresh. Oggi `CallToolAsync` (`McpServerRegistry.cs:854-896`) controlla lo stato memorizzato e chiama per nome.
- **SMC-16** Il testo mostrato all'owner è quello che legge il modello: una descrizione sopra la soglia di lunghezza (default §11, SMC-Q6) o con caratteri Unicode invisibili è rifiutata; la `ConsentDiff` mostra il testo intero, non il troncato a 500 caratteri di `BuildChangeAlarm` (`McpServerRegistry.cs:464,850-852`).
- **SMC-17** `GrantAsync` applica il consenso solo se identità del server e hash degli strumenti coincidono ancora con quanto l'owner ha visto (come `ApplyToolApprove`, `McpServerRegistry.cs:140-147`). Un `ServerConsent` non si esporta né si importa con snapshot o import (pin e hash approvati non si importano oggi, `McpServerRegistry.cs:909-911`).
- **SMC-18** Dipendenze: per i server lanciati con npx/uvx il pin copre oggi solo il launcher e la specifica di primo livello (`McpServerPin.cs:776-778,948`). Il consenso lega un albero di dipendenze **risolto e bloccato** (lockfile con integrità o hash richiesti), installato una volta e ricontrollato prima di ogni avvio; un server senza albero bloccato non ottiene il consenso come «pinned».
- **SMC-19** Confine dei segreti verso stdio: il processo figlio gira oggi con l'utente dell'owner (`WindowsJobLauncher.cs:99-101,292-294`) e i segreti usano DPAPI CurrentUser (`LocalSecretBox.cs:18,55-59`): un server ostile potrebbe decifrarli. Un server MCP consentito gira quindi in un account o contenitore separato (Laboratorio, AppContainer) **oppure** l'owner accetta per iscritto il rischio residuo (SMC-Q7). `OwnerProof` non è il bearer del pannello: è una prova distinta, che un processo figlio non può produrre (ST-S4).
- **SMC-20** Ogni richiesta all'owner di consenso, riconsenso o accettazione del rischio è Kind `Question` di PRE (L24), con `Access` il più alto degli input (`AccessClass`, sconosciuto ⇒ `Caveau`); in marcia si rimanda alla sosta (OD5). Il server resta non caricato nell'attesa.

## 3. Pezzi

Tutti i tipi sono interni a SMC (nessuna riga Lnn posseduta). Nomi in inglese.

```csharp
public sealed record ServerIdentity(string ServerId, string CommandOrUrl, string Version, string PackageSha256); // mappata sul pin esistente (McpServerPin)
public sealed record ToolBinding(string ToolId, string DefinitionSha256);   // McpToolPin.Hash
public sealed record ServerConsent(ServerIdentity Server, IReadOnlyList<ToolBinding> Tools,
                                   DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt, string OwnerRef);
public interface IServerConsentStore {
    ServerConsent? Find(string serverId);
    Task GrantAsync(ServerConsent consent, OwnerProof proof);
    Task RevokeAsync(string serverId, string reason);
}
public sealed record ServerCredential(string ServerId, string Audience, DateTimeOffset ExpiresAt); // il segreto resta in L9
public interface IServerTokenIssuer {  // fase 2
    Task<TokenLease> LeaseAsync(string serverId, string audience);          // token con aud = server
}
public sealed record TokenLease(string ServerId, string Audience, DateTimeOffset ExpiresAt, string SecretRef); // SecretRef = handle in L9, mai il token
public sealed record ConsentDiff(string ToolId, string OldDescription, string NewDescription, bool SchemaChanged);
public sealed class AudienceGuard { public bool Allows(ServerIdentity target, ServerCredential cred); }
public enum LoadOutcome { Load, NeedsConsent, NeedsReconsent, Blocked }
public sealed record LoadDecision(LoadOutcome Outcome, IReadOnlyList<ConsentDiff> Diffs, string? Reason); // Diffs vuota salvo NeedsReconsent
public sealed class McpLoadGate { public LoadDecision Decide(ServerIdentity s, IReadOnlyList<ToolBinding> found); }
```

- `AudienceGuard` (fase 2): l'audience viene **solo** dall'URL consentito, e i metadati RFC 9728 del server valgono solo se `resource` è uguale all'URL richiesto; `LeaseAsync` non accetta un'audience scelta dal server.
- `McpLoadGate` si aggancia in `McpServerRegistry` (prima di esporre gli strumenti scoperti). Esito: `LoadDecision` con `LoadOutcome` `Load`, `NeedsConsent`, `NeedsReconsent` (con `Diffs`) o `Blocked` (con `Reason`, es. USC non attivo per un server HTTP, SMC-14).
- `IServerConsentStore` riusa `ApprovalsService`; `OwnerProof` è la prova d'identità già prevista da STR ST-S4 (ST-S4 e verifica §7.2).
- `IServerTokenIssuer` legge i segreti dal deposito di L9 e li consegna all'host, mai al modello: `TokenLease` porta solo `SecretRef`, che l'host risolve in L9 al momento dell'invio.

## 4. Flusso

1. **Scoperta.** `McpServerRegistry` elenca gli strumenti del server; `McpLoadGate.Decide` confronta con `IServerConsentStore.Find`.
2. **Server nuovo.** Nessun consenso ⇒ `NeedsConsent`: il server resta non caricato, richiesta all'owner Kind `Question` di PRE (SMC-20, rimandata in marcia, OD5) con provenienza (autore, indirizzo, versione, hash), strumenti e permessi richiesti.
3. **Consenso.** L'owner approva (con `OwnerProof`); si scrive il `ServerConsent` e si pin-nano gli hash; gli strumenti partono comunque a OFF e l'abilitazione resta per strumento, come oggi (default OFF).
4. **Cambio.** A ogni refresh `McpToolPin.Hash` ≠ hash del consenso ⇒ `NeedsReconsent` con `ConsentDiff`; lo strumento resta OFF fino al riconsenso.
5. **Chiamata (fase 2, remoto).** `AudienceGuard.Allows` verifica che il token abbia `aud` = server; USC (L20) sanifica il payload; l'host inietta il token.
6. **Revoca/scadenza.** Il consenso scaduto o revocato spegne il server e rimuove il token da L9; voce nel registro a catena.

## 5. Difese (mappa OWASP MCP Top 10)

La lista OWASP MCP Top 10 è un progetto in evoluzione: **i titoli e la numerazione esatti vanno verificati** (§10). La mappa usa le classi di rischio, non i numeri.

| Rischio (classe) | Difesa in SMC / STR | Stato |
|---|---|---|
| Token passthrough / confused deputy | SMC-D1, SMC-07, SMC-08, `AudienceGuard` | fase 2 (remoto); regola già vincolante |
| Tool poisoning / injection nella descrizione | ST-S3 + SMC-D4 + SMC-D3 (riconsenso su descrizione cambiata) | fase 1 |
| Rug pull (definizione cambiata dopo il consenso) | `McpToolPin` + SMC-04 | fase 1 (parte già nel codice) |
| Shadowing / nomi uguali | SMC-12, prefisso per server | fase 1 |
| Furto di segreti da config/ambiente | ST-S2, `ProcessEnvironmentAllowlist`, SMC-06; **non basta contro un server stdio ostile**: serve SMC-19 (isolamento o rischio accettato, SMC-Q7) | fase 1 parziale |
| Server non fidato / supply chain | S7 + consenso (SMC-D2), firma e pin (STR §7.5), revisione incrociata | fase 1 |
| Eccesso di privilegi / scope troppo ampi | scope minimi nel `ServerCredential`, ActionGateway (ST-S1) | fase 2 |
| Esfiltrazione verso server remoti | USC (L20): un server HTTP si carica in fase 1 solo con USC attivo, altrimenti è rifiutato (SMC-14) | fase 1 |
| Assenza di audit | SMC-10, ST-S10 | fase 1 |
| Shadow MCP (server non registrati) | `McpLoadGate`: tutto ciò che non ha consenso non carica | fase 1 |

## 6. Errori

| Errore | Comportamento |
|---|---|
| Consenso mancante | server non caricato, richiesta Kind `Question` (SMC-20); nessuno strumento al modello |
| Consenso scaduto | server a OFF, riconsenso |
| Hash cambiato a metà sessione | blocco alla chiamata successiva (come ST-S7 e la prova STR §10) |
| Token con audience errata | rifiuto, `audience_mismatch` nel registro, nessun invio |
| Deposito L9 non disponibile | server remoto non avviato; i server stdio senza segreti continuano |
| USC (L20) non attivo | server HTTP rifiutato (`Blocked`), nessuna connessione (SMC-14) |
| Differenza non calcolabile | si tratta come cambiata (fail-closed) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Mcp/` (classi con git/processo/Kestrel: tag Slow).

- `McpLoadGateTests.NewServerWithoutConsent_IsNotLoaded` — **server nuovo senza consenso ⇒ non caricato**.
- `McpLoadGateTests.ToolDescriptionChanged_RequiresReconsent` — **descrizione dello strumento cambiata ⇒ riconsenso** (strumento OFF, `ConsentDiff` presente).
- `McpLoadGateTests.SchemaChanged_RequiresReconsent`; `…ServerVersionChanged_RequiresReconsent`.
- `McpLoadGateTests.ExpiredConsent_TurnsServerOff`.
- `ServerConsentStoreTests.GrantNeedsOwnerProof`; `…RevokeRemovesCredential`.
- `AudienceGuardTests.TokenForOtherServer_IsNeverSent`; `…TokenWithoutAudience_IsRejected`.
- `NoPassthroughTests.GoogleTokenNeverReachesMcpServer` (token canary come ST-S2).
- `HttpServerTests.HttpServerWithoutConsent_RefusedAtCreateImportRefreshAndCall`; `…UscInactive_HttpServerRefused` (SMC-14).
- `ConsentRequestTests.IsQuestionKind_DeferredWhileDriving` (SMC-20, OD5).
- `CallGateTests.ExpiredConsent_CallRefusedWithoutRefresh`; `…DefinitionChangedBeforeCall_Refused` (SMC-15).
- `DescriptionPolicyTests.InvisibleUnicodeOrOversize_IsRefused`; `…DiffShowsFullText` (SMC-16).
- `GrantTests.GrantRefusedIfHashesChangedSinceShown`; `…ConsentNeverExportedOrImported` (SMC-17).
- `DependencyPinTests.UnlockedDependencyTree_NoPinnedConsent`; `…TreeChangedAfterConsent_Blocked` (SMC-18).
- `OwnerProofTests.BearerAloneCannotGrantConsent` (SMC-19).
- `AudienceGuardTests.AudienceFromServerMetadataMismatch_Rejected` (fase 2).
- `ToolNameCollisionTests.SameNameOnTwoServers_IsRejected`.
- `SecretLeakTests.ServerTokenNeverInPromptLogAuditOrTelegram` (canary).

## 8. Rischi noti

- Il consenso è una barriera umana: l'owner può approvare per abitudine (alert fatigue). Mitigazione: differenza breve, budget di attenzione (STR §6.6).
- L'hash blocca i cambi di definizione ma non il comportamento a runtime di un server già approvato: serve contratto di rete (ST-S6) e prova sul campo (STR §7.6).
- La lista OWASP MCP è giovane e può cambiare; la mappa di §5 va riletta a ogni revisione.
- Il trasporto remoto (fase 2) apre superficie nuova: injection nelle risposte, SSRF, redirect OAuth. Tutto da trattare nel piano della fase 2.

## 9. Fasi

**Fase 1 (dichiarata).** Server stdio e server HTTP **senza token** (già nel codice); un server HTTP si carica in fase 1 solo con USC (L20) attivo, altrimenti è rifiutato (SMC-14): `McpLoadGate`, `ServerConsent` + store, consenso e riconsenso con differenza, scadenza, pin sul server, revoca da pannello, voci nel registro a catena, test di §7 (esclusi `AudienceGuard`/token). Nessun token verso server remoti; un server HTTP che richiede autenticazione resta non caricato fino alla fase 2.

**Fase 2.** Trasporto remoto (Streamable HTTP): `IServerTokenIssuer`, token per server con audience propria (resource indicator), `AudienceGuard`, USC (L20) anche sulle intestazioni con token, integrazione con il deposito L9 (scadenza e rotazione di SSB). Prima del piano della fase 2 si rilegge la specifica di autorizzazione MCP corrente.

## 10. Da verificare prima del piano

1. Testo esatto della «Security Best Practices» di MCP (specifica 2025-11-25) su token passthrough e confused deputy, e della specifica di autorizzazione (OAuth 2.1, resource indicators RFC 8707, metadati RFC 9728): **da verificare** come righe e come obblighi (MUST/SHOULD).
2. Numerazione e titoli dell'OWASP MCP Top 10 alla data del piano: **da verificare**; §5 usa classi di rischio.
3. `McpServerStore` conserva già `pin_fingerprint` e `pin_exe_sha256` (`Storage/McpServerStore.cs:38-39,48-53`, impostati in `McpServerRegistry.cs:448,502`) e c'è `McpServerPin` (`Mcp/McpServerPin.cs:19`): `ServerIdentity` va mappata su questo pin, non duplicata. Per i server HTTP non c'è pacchetto da hashare: cosa fissare (URL, certificato, risposta di inizializzazione) è **da verificare** nel piano.
4. **Modifiche alla madre STR** (L27), da fare in STR, non qui: in §3 la riga `McpHost` cita «consenso per server» come estensione SMC; in §7 punto 5 il pin passa da «blocco» a «riconsenso» (SMC-D3).
5. SSB (L9): scadenza e rotazione del token per server; SMC non le definisce. USC (L20): il canale «server MCP remoto» è un caso di USC. RFC non lette: nessuna.
6. Interazione con DPoP/mTLS per token legati al mittente: **da verificare** se la fase 2 li richiede.

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 (L28) viene riaperta.

- **SMC-Q1 — Scadenza del consenso.** A) il consenso di un server non scade finché non cambia qualcosa (hash, versione, descrizione); B) il consenso scade dopo 90 giorni e va rinnovato con un clic. **Risposta prevista: B, p=0.6.**
- **SMC-Q2 — Granularità del consenso.** A) un consenso per server che copre tutti i suoi strumenti presenti; B) un consenso per server più, per ogni strumento, l'abilitazione separata (come oggi, default OFF). **Risposta prevista: B, p=0.8.**
- **SMC-Q3 — Server nuovo trovato da Carlo (S7).** A) Carlo può provarlo solo nel Laboratorio (WSL2, senza segreti) prima di chiederti il consenso; B) niente prova prima del consenso. **Risposta prevista: A, p=0.85** (coerente con STR §7.2).
- **SMC-Q4 — Server HTTP che richiedono un token.** A) restano non caricati fino alla fase 2 (gli HTTP senza token funzionano con il consenso); B) ammessi subito con token per server. **Risposta prevista: A, p=0.8.**
- **SMC-Q5 — Server stdio che chiedono segreti nell'ambiente.** A) mai: nessun segreto nell'ambiente del processo, il server riceve solo ciò che l'host inietta per chiamata; B) ammessi per server col consenso esplicito dell'owner. **Risposta prevista: A, p=0.7.**
- **SMC-Q6 — Lunghezza massima della descrizione di uno strumento.** A) 500 caratteri, oltre il server non è caricato; B) 2000 caratteri. **Risposta prevista: A, p=0.6.**
- **SMC-Q7 — Isolamento dei server stdio.** A) nessun server consentito parte fuori dal Laboratorio/contenitore isolato finché non esiste; B) si accetta per iscritto il rischio residuo (stesso utente) per i server che l'owner approva uno a uno. **Risposta prevista: B, p=0.6** (A in fase 2).

## 12. Approvazione

(vuota)

## Storico

- 2026-11-02 — prima bozza (run SEC-MCP-SPEC1), base `task/LACUNE-BASE` 2e1c14b2.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): server HTTP in fase 1 solo con USC attivo, altrimenti rifiutato (SMC-14, §5, §9); SMC-20 richieste di consenso Kind `Question` con `Access` il più alto degli input, rimandate in marcia (OD5); definiti `TokenLease` e `LoadDecision`; SMC-12 prima di SMC-13, SMC-Q5 prima di SMC-Q6.
