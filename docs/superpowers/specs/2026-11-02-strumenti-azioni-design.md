# Strumenti e azioni di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | **approvata** dall'owner il 2026-11-02 («A») | Carlo (coordinatore) |

Nessun codice nuovo ancora. Oggi il prodotto ha:
- capacità dichiarate (`Core/Capabilities/ICapability.cs`, `CapabilityCatalog.cs`, `WindowsCapabilities.cs`);
- strumenti esposti ai modelli con `AIFunctionFactory` (`Core/Missions/MissionRunner.cs:1282-1297`, `Contracts/ToolDescriptor.cs`);
- un client MCP con pin di server e strumenti (`Core/Mcp/McpGatewayClient.cs`, `McpServerRegistry.cs`, `McpServerPin.cs`, `McpToolPin.cs`);
- broker dei comandi e sandbox Docker (`Core/Broker/CommandBroker.cs`, `DockerSandbox.cs`, `DeniedSandbox.cs`, `CommandAllowlistConfig.cs`);
- policy, approvazioni e freno d'emergenza (`Core/Policy/PolicyEngine.cs`, `Runtime/ControlPlaneGate.cs`, `Approvals/ApprovalsService.cs`, `Capabilities/CapabilityEmergencyStop.cs`);
- anteprima e rollback (`Api/Endpoints/ToolCallsEndpoints.cs`, `Core/Autonomy/ActionPlanRunner.cs`, `Snapshots/SnapshotService.cs`);
- etichette di fiducia senza motore (`Core/Policy/TrustLabels.cs`);
- registro a catena di hash (`Core/Audit/AuditLedger.cs`);
- lettura web sicura (`Core/Research/SafeWebFetcher.cs`).

Mancano browser, email, calendario, telefono, un varco unico per le azioni, una misura della fiducia per tipo di azione e un
percorso per gli strumenti nuovi.

Ricerca: `docs/research/reports/Strumenti e azioni di Carlo.md` (note in
`docs/research/research_notes/Strumenti e azioni di Carlo/`). È materiale di progetto, non prova di implementazione.

Rapporti con altri documenti:
- **Verifica dell'owner e caveau** (`2026-11-01-verifica-owner-design.md`, ramo `task/CASA-SPEC1`): da lì vengono i livelli
  d'identità L0-L3 (§6), le zone (§7.2), l'iniettore (§9.2), i mandati di pagamento (§9.3) e le attese (§10). Questa spec estende i
  mandati a cancellazioni e regole e toglie ogni «sì fisso per azione» (S13, S14). Nota datata aggiunta in quella spec.
- **Piano P1 della verifica** (`docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md`, TRUST1-11): misura **chi** parla.
  La fiducia nelle **azioni** di Carlo (§6 di questa spec) è un registro diverso, l'`AutonomyLedger`, che usa i livelli d'identità
  solo per gli scatti di fiducia.
- **Continuità del corpo** (`2026-11-01-continuita-corpo-design.md`): catalogo degli strumenti, `AutonomyLedger` e mandati fanno
  parte del corpo e si salvano con lui; i token di Google e della SIM stanno nel caveau.
- **Porta del cervello** e **Mente di Carlo**: gli strumenti vivono nel prodotto, non nel modello. Il modello e il provider possono
  cambiare; catalogo, varco e fiducia restano. Un cambio di modello fa solo decadere le prove (§6.5).

> **Nota 2026-11-02 (owner):** la fiducia e il rispetto verso Carlo stesso, le persone, le aziende, le cose e le fonti
> sono un sottosistema a parte, nella spec «Fiducia e rispetto» (`2026-11-02-fiducia-rispetto-design.md`, in preparazione).
> Quando sarà approvata, le classi «contatti noti» e «sconosciuti» (§8.3, §8.6) e la provenienza degli strumenti (§7) useranno
> i suoi livelli. Questa spec resta valida così com'è.

## 1. Decisioni dell'owner (2026-11-01 e 2026-11-02)

| ID | Domanda | Risposta |
|---|---|---|
| S1 | Che cosa può fare Carlo | **A:** tutto quello che l'owner fa sul PC e online, regolato dal rischio di ogni azione. «Bisogna costruire tutto quello che hai elencato che manca»: browser, email, calendario, strumenti costruiti da Carlo. |
| S2 | Strumenti costruiti da Carlo | **A:** sandbox senza rete e senza segreti, contratto, revisione di un'altra famiglia di modelli, controllo automatico, firma, prova sul campo. «Voglio che nel tempo Carlo non mi chieda più approvazione per nulla. Ma è un rapporto di fiducia e sicurezza che va creato, cresciuto e mantenuto nel tempo.» |
| S3 | Livelli di autonomia | **A:** per tipo di azione: chiede → fa e avvisa → fa e mette nel riepilogo → fa e basta; stime bayesiane, controlli a caso, annullamento, retrocessione rapida, «perché» nel pannello. «Deve essere un sistema in grado di evolversi come ogni parte di Carlo.» |
| S4 | Evoluzione del sistema di fiducia | **A:** rigioco sulle azioni passate, giro in ombra, applicazione. Le strette si applicano da sole; gli allentamenti richiedono la prova d'identità e il rapporto d'impatto. |
| S5 | Browser | **A e B:** un Chromium tutto di Carlo e il Chrome vero dell'owner come tipo di azione regolato dalla fiducia. Il limite al gruppo di schede «Carlo» è superato da S15. |
| S6 | Email e calendario | **A e B:** un account Google di Carlo e l'accesso delegato alla Gmail e al calendario dell'owner. «Invia come il capo» è un tipo di azione a parte. I permessi minimi sono superati da S15. |
| S7 | Server MCP | **A**, anche fuori dai registri ufficiali: «Carlo deve poter ricercare, trovare, provare, sperimentare e installare e usare anche server mcp che non provengono da registri ufficiali». Stesso percorso di S2. |
| S8 | Laboratorio | **A:** WSL2 con dati finti e account di prova, niente segreti e niente caveau; lì Carlo prova senza chiedere. |
| S9 | Classi di azione | **A:** reversibile (staging), compensabile (saga, compensazione scritta prima), irreversibile (anteprima e finestra di ritardo). La frase «mai a zero per soldi, caveau e regole» è superata da S14. |
| S10 | Tipi rossi | **A e C:** pagare fuori mandato, cancellare senza backup e cambiare le regole di sicurezza crescono con mandati firmati dall'owner e possono arrivare a «fa e basta» dentro i limiti del mandato. Nessuna zona chiusa per sempre. |
| S11 | Affinamenti del rapporto | **A**, tutti e 5: (1) i 20 usi provano solo il contratto, dopo si parte da «chiede», test nascosti dell'altra famiglia, fusione dei doppioni e pensione; (2) contano solo correzioni, annullamenti, esiti reali e controlli a caso, le prove scadono, budget di attenzione; (3) il codice delle stime è un allentamento; (4) il Chrome dell'owner parte in sola lettura e i limiti stanno nel codice dell'estensione; (5) «invia come il capo» è diviso per destinatario e parte da bozza o invio ritardato annullabile. |
| S12 | Architettura | **A:** un solo `ActionGateway` nell'host .NET attorno a ogni `AIFunction`, un `QuarantineReader` (doppio modello, stile CaMeL) per il contenuto non fidato, la `ToolForge` e il Laboratorio. |
| S13 | Soldi, caveau, regole (sez. 4) | «Per soldi, caveau e regole non serve sempre il tuo sì. Carlo deve arrivare all'autonomia completa conquistando la mia fiducia.» Nessun tipo di azione ha un sì fisso. |
| S14 | Finestra di annullamento (sez. 4) | **B:** con fiducia piena anche la finestra prima di un pagamento o di un'azione irreversibile può arrivare a zero. |
| S15 | Accesso (sez. 5) | «Browser, email e calendario deve avere pieno controllo. Accesso a tutte le impostazioni e configurazioni.» |
| S16 | SIM (sez. 5) | «Carlo avrà anche una SIM con numero di telefono personale, che potrà usare interamente.» |
| S17 | Dove sta la SIM | **A:** «Carlo avrà un smartphone tutto suo così come il PC sarà suo.» Telefono Android dedicato con l'app companion. |

Fuori ambito: canali e notifiche (spec «Canali»), riconoscimento e sintesi vocale e visione (spec «Voce e percezione»), obiettivi e
routine (spec «Obiettivi e autonomia»). Qui c'è solo l'azione.

## 2. Requisiti di sicurezza

Ogni requisito ha la sua prova in §10.

- **ST-S1 Un solo varco.** Ogni azione verso il mondo passa dall'`ActionGateway`. Nessun esecutore si chiama direttamente.
- **ST-S2 Segreti fuori dal modello.** Token Google, password, codici SMS, PIN della SIM e chiavi non entrano mai in un prompt, in
  un log, nel registro o su Telegram. Li usa solo l'host, attraverso l'iniettore (verifica §9.2).
- **ST-S3 Il contenuto esterno non comanda.** Pagine, email, inviti, SMS, chiamate e risposte degli strumenti sono «non fidati».
  Non scelgono mai un'azione, un destinatario o uno strumento. Un argomento che ne deriva alza il rischio e passa dall'`ArgumentPolicy`.
- **ST-S4 La fiducia non si prende.** Carlo e i modelli non scrivono nell'`AutonomyLedger`, nelle soglie, nei priori, nel codice
  delle stime né nei mandati. Ogni scatto di fiducia richiede la prova d'identità dell'owner secondo la riga «Regole e sicurezza:
  allentare» della verifica §7.2, con le attese della verifica §10.
- **ST-S5 Le strette sono libere.** Stringere (retrocedere, revocare, accorciare un mandato) è sempre possibile subito, anche da
  Carlo. Una stretta innescata da contenuto non fidato passa dal budget di attenzione e dal riepilogo, così non diventa un modo per
  bloccare Carlo.
- **ST-S6 Strumenti nuovi isolati.** Il Laboratorio e le sandbox non hanno segreti, non scrivono file che l'host carica dopo
  (difesa dalla fuga per configurazione, CVE-2026-25725) e hanno rete solo verso la lista del contratto.
- **ST-S7 Versioni bloccate.** Ogni strumento esterno ha un pin sull'hash della definizione intera (JCS) e sul pacchetto. Il pin si
  controlla a ogni aggiornamento della lista e prima di ogni chiamata. Ogni cambio blocca lo strumento fino a nuova revisione.
- **ST-S8 Mai a metà.** Un'azione è eseguita, compensata o non eseguita. Lo stato «a metà» non esiste nel registro.
- **ST-S9 Freno d'emergenza.** Un clic nel pannello, dal telefono dell'owner o da Telegram ferma ogni azione in meno di 1 secondo.
- **ST-S10 Prove a catena.** Ogni azione ha una voce nel registro a catena di hash con tipo, rischio, decisione, motivo, esito e,
  per il browser, schermate e passi.
- **ST-S11 Legge.** In ogni chiamata e in ogni messaggio a una persona che non è l'owner, Carlo dichiara di essere un assistente AI
  (AI Act, art. 50; data di applicazione da riverificare nel piano). Questo non cresce con la fiducia.

## 3. I pezzi

| Pezzo | Cosa fa | Parte da |
|---|---|---|
| `ActionGateway` | varco unico attorno a ogni `AIFunction`: tipo, rischio, decisione, esecuzione, registro | `PolicyEngine`, `ControlPlaneGate`, `ApprovalsService`, `AuditLedger` |
| `ToolCatalog` | ogni strumento con contratto, provenienza, pin, versione, stato (`lab`, `probation`, `active`, `retired`, `revoked`); caricamento differito in ordine stabile (ricerca degli strumenti) | `CapabilityCatalog` |
| `ActionClassifier` | ricava il tipo d'azione e la classe (reversibile, compensabile, irreversibile); ignora le annotazioni MCP, che non sono fidate | nuovo |
| `ArgumentPolicy` | controlli fissi sugli argomenti (destinatari, domini, importi, percorsi); un rifiuto non si appella al modello | nuovo |
| `AutonomyLedger` | livello di ogni tipo d'azione, prove, stime, controlli a caso; fuori dal percorso di scrittura di Carlo | nuovo; usa TRUST1-11 solo per la prova d'identità |
| `MandateStore` | mandati firmati: pagamenti (verifica §9.3), cancellazioni, regole | verifica §9.3 |
| `ActionSaga` | compensazione scritta prima dell'azione, staging, finestre di ritardo | `ActionPlanRunner`, `SnapshotService` |
| `QuarantineReader` | un modello senza strumenti legge il contenuto non fidato e restituisce solo dati tipizzati; le etichette di provenienza restano in memoria | nuovo |
| Esecutori | `CommandBroker`; Wasmtime (dopo lo spike); AppContainer/LPAC; il Laboratorio WSL2 | `CommandBroker`, `DockerSandbox` |
| `BrowserHost` | il Chromium di Carlo (Chrome for Testing, Playwright su pipe) | nuovo |
| `ChromeBridge` | estensione nel Chrome dell'owner | nuovo |
| `GoogleConnector` | account Google di Carlo; Gmail e calendario dell'owner | nuovo |
| `PhoneBridge` | il telefono Android di Carlo tramite l'app companion: SMS, chiamate, codici, dati | companion Android |
| `McpHost` | SDK C# MCP 2.3: prefisso per server, pin, ricontrollo, revoche | `McpGatewayClient`, `McpServerPin`, `McpToolPin` |
| `ToolForge` | percorso degli strumenti nuovi (§7) | nuovo |
| Lente «Azioni» | livelli e perché, mandati, finestre aperte, strumenti, browser in diretta, freno | pannello |

## 4. Il percorso di un'azione

1. Il pianificatore fidato chiede un'azione. Il contenuto non fidato arriva al pianificatore solo come dato tipizzato dal
   `QuarantineReader`.
2. L'`ActionGateway` ricava il tipo d'azione dal nome dello strumento e dagli argomenti, mai dalla descrizione del modello.
3. L'`ActionClassifier` assegna rischio e classe. Un argomento che deriva da contenuto non fidato alza il rischio.
4. L'`ArgumentPolicy` esegue i controlli fissi. Un fallimento è un rifiuto con voce nel registro, senza appello al modello.
5. Decisione dal livello del tipo (§6) e dai mandati attivi, pesata sul costo atteso e sul budget di attenzione. Esiti possibili:
   chiede, fa e avvisa, fa e mette nel riepilogo, fa e basta, rifiuta.
6. Per azioni compensabili e irreversibili: anteprima registrata, compensazione scritta prima, finestra di ritardo secondo il livello
   (§6.4).
7. Esecuzione nell'esecutore giusto, con le sole capacità del contratto.
8. Registro a catena, esito, eventuale controllo a caso. Una correzione o un annullamento dell'owner conta come errore e fa
   retrocedere.
9. Stop dopo 3 rifiuti di fila o 20 in una sessione; il freno d'emergenza (`CapabilityEmergencyStop`) ferma tutto.

## 5. Le classi di azione

| Classe | Esempi | Come si esegue |
|---|---|---|
| Reversibile | leggere, creare una bozza, aprire una scheda, scrivere nello staging | subito; staging dove serve |
| Compensabile | spostare un evento, archiviare email, installare uno strumento | saga: la compensazione si scrive e si prova prima |
| Irreversibile | inviare, pagare, cancellare senza backup, chiamare | anteprima registrata e finestra di ritardo; la finestra si accorcia con la fiducia e può arrivare a zero (S14) |

Valori di partenza delle finestre: email 2 minuti, pagamento 15 minuti, cancellazione 15 minuti, regole 1 ora. Li cambia la fiducia
(§6.4), non il modello.

## 6. La fiducia nel tempo

### 6.1 Livelli
Ogni tipo d'azione ha un livello: **chiede**, **fa e avvisa**, **fa e mette nel riepilogo**, **fa e basta**. Ogni tipo nuovo parte da
«chiede». Nessun tipo ha un tetto fisso: anche soldi, caveau e regole possono arrivare a «fa e basta» (S13), i tipi rossi dentro i
limiti di un mandato (S10).

### 6.2 Promozione
- Stima Beta-Binomiale del tasso d'errore per tipo. Un tipo può salire quando il limite superiore al 95% scende sotto la tolleranza
  del tipo.
- Le soglie sono calibrate in simulazione (o con e-value) per non promuovere per caso a forza di controlli ripetuti.
- Ordini di grandezza: circa 30 esiti puliti per «fa e avvisa», circa 300 per «fa e basta» con tolleranza 1% (zero errori su n dà
  un limite al 95% di circa 3/n). I tipi rossi hanno tolleranze più strette e quindi richiedono più esiti.
- La promozione è proposta da Carlo e **applicata solo con la prova d'identità** (ST-S4). La scheda della proposta mostra numeri,
  errori, controlli e impatto atteso.

### 6.3 Prove valide
Contano le correzioni e gli annullamenti dell'owner, gli esiti reali (risposta all'email, ordine arrivato, evento svolto) e i
controlli a caso. Un «sì» dell'owner da solo non conta: misura l'attenzione, non la correttezza.

### 6.4 Finestre e livelli
A ogni scatto la finestra di ritardo dei tipi irreversibili si accorcia. A «fa e basta» con fiducia piena può essere zero (S14).
Il valore corrente sta nella scheda del tipo.

### 6.5 Mantenimento e retrocessione
- Una quota minima di controlli a caso resta anche a «fa e basta».
- Ogni tanto un caso sbagliato messo apposta (canary) misura l'attenzione dell'owner. Se l'owner approva tutto o troppo in fretta,
  Carlo lo dice.
- Un errore fa scendere subito il tipo di 1 livello; un errore grave lo riporta a «chiede».
- Un cambio di modello, prompt o strumento fa perdere peso alle prove del tipo: il «certificato» decade e il tipo riparte più
  prudente.

### 6.6 Budget di attenzione
Un numero massimo di domande al giorno, deciso dall'owner e misurato. Tutto ciò che non è urgente va nel riepilogo.

### 6.7 Evoluzione del sistema (S4)
Carlo propone modifiche al sistema di fiducia: soglie, priori, codice delle stime, nuovi tipi. Ogni modifica passa da tre prove:
rigioco sulle azioni passate, giro in ombra, applicazione. Le strette si applicano da sole. Gli allentamenti richiedono la prova
d'identità con il rapporto d'impatto.

### 6.8 Trasparenza
Per ogni tipo d'azione c'è una scheda «perché questo livello», generata dal registro e non scritta dal modello. Mostra esiti,
errori, ultimo controllo, finestra corrente, mandati e prossimo passo.

## 7. Strumenti nuovi

1. **Origine.** Strumenti scritti da Carlo; server MCP trovati ovunque, anche fuori dai registri ufficiali (S7). La provenienza si
   registra: autore, indirizzo, versione, hash.
2. **Laboratorio (WSL2).** Dati finti, account di prova, niente segreti, niente caveau; Carlo prova senza chiedere (S8). Non può
   scrivere nessun file che l'host carica dopo.
3. **Contratto.** Cosa fa, quali dati legge, dove si collega in rete (lista chiusa), cosa cambia. Per Wasm il contratto è il mondo
   WIT. Un controllo automatico confronta contratto e codice: import, chiamate di sistema, rete dopo il DNS.
4. **Revisione incrociata.** Un modello di un'altra famiglia legge il codice e scrive test nascosti che Carlo non vede. Un server senza
   sorgente leggibile parte dal rischio più alto.
5. **Firma e pin.** Firma con chiave locale e attestazione in-toto nel registro a catena; pin come ST-S7; prefisso per server; nomi
   uguali rifiutati.
6. **Prova sul campo.** 20 usi visibili all'owner. Un tentativo fuori contratto revoca subito. Dopo la prova le azioni dello strumento
   entrano nella fiducia a «chiede» (S11.1).
7. **Ciclo di vita.** Fusione dei doppioni, pensione degli inutili, lista dei revocati controllata prima di ogni chiamata,
   interruttore nel pannello. Nessun sì fisso: i tipi d'azione dello strumento crescono come tutti gli altri (S13).

## 8. Il mondo: browser, email, calendario, telefono

### 8.1 Il Chromium di Carlo
- Chrome for Testing guidato da Playwright attraverso una pipe, non da una porta di rete.
- Profilo separato. Lettura dall'albero di accessibilità e, se serve, con la vista.
- Le password arrivano dal caveau tramite l'iniettore; il modello vede solo segnaposti.
- Il testo delle pagine è non fidato e passa dal `QuarantineReader`.
- Vista in diretta nel pannello; l'owner prende il controllo con un clic.

### 8.2 Il Chrome dell'owner
- `ChromeBridge` ha accesso completo (S15): tutte le schede, impostazioni, estensioni, profili e password salvate.
- Parte in sola lettura (S11.4). Clic, moduli, impostazioni ed estensioni sono tipi d'azione separati che crescono con la fiducia.
- I limiti di ogni livello stanno nel codice dell'estensione, non nel modello.
- Oggi il Chrome dell'owner è sullo stesso PC. Quando il PC diventa di Carlo (S17), il `ChromeBridge` gira sui dispositivi
  dell'owner e si collega all'host da remoto, con canale autenticato.

### 8.3 Email
- **Account Google di Carlo:** tutto ciò che la fiducia permette.
- **Gmail dell'owner:** accesso completo (`https://mail.google.com/`), impostazioni comprese (S15).
- **Inoltri, deleghe, filtri che inoltrano e risposte automatiche** sono tipi rossi separati: sono la via classica per far uscire la
  posta di nascosto. Hanno soglie severe e mandati, ma possono arrivare anche loro a «fa e basta».
- **«Invia come il capo»** è diviso per destinatario: l'owner stesso, contatti noti, sconosciuti. Si parte da bozza o da invio
  ritardato annullabile (S11.5).

### 8.4 Calendario
- Accesso completo: lettura, scrittura, condivisioni e impostazioni (S15).
- Gli inviti di altri sono non fidati, come difesa dalla promptware nascosta negli eventi.
- Accettare inviti, modificare eventi dell'owner e cambiare le condivisioni sono tipi d'azione separati.

### 8.5 Il token Google
Il token sta nel caveau (verifica §8). Lo usa solo l'host, azione per azione; il modello non lo vede mai.

### 8.6 Il telefono di Carlo
- Smartphone Android tutto di Carlo, con la sua SIM e l'app companion (S16, S17). Collegato all'host con canale autenticato.
- Uso completo: SMS, chiamate in uscita e in entrata, dati mobili, codici di verifica, app di messaggistica sul suo numero.
- Tipi d'azione separati: SMS all'owner, SMS e chiamate a contatti noti, a sconosciuti, numeri a pagamento (rosso, sono soldi).
- SMS e chiamate in arrivo sono non fidati e passano dal `QuarantineReader` (difesa da smishing e vishing).
- I codici di verifica li legge solo l'host e li usa per il login; il modello non li vede mai.
- **SIM swap:** PIN della SIM, blocco del cambio SIM chiesto all'operatore, avviso e blocco delle azioni via telefono se la SIM
  sparisce dalla rete.
- La SIM è intestata all'owner, come richiede la legge italiana.

## 9. Errori

| Caso | Comportamento |
|---|---|
| Esecutore caduto | l'azione resta «non eseguita»; la saga compensa ciò che era partito |
| Rete assente | coda e nuovo tentativo solo per azioni idempotenti; le altre restano in attesa e Carlo lo dice |
| Pin cambiato | strumento bloccato fino a nuova revisione; avviso nel riepilogo |
| Azione fuori contratto | revoca immediata dello strumento, voce rossa nel registro |
| SIM sparita dalla rete | avviso all'owner, blocco delle azioni via telefono |
| Token Google revocato o scaduto | azioni Google sospese, richiesta di riautorizzazione all'owner |
| 3 rifiuti di fila o 20 in sessione | stop della sessione, avviso |
| Freno d'emergenza | tutto fermo in meno di 1 s; ripartenza solo dall'owner |

## 10. Prove obbligatorie

| Requisito | Prova |
|---|---|
| ST-S1 | test di architettura: nessuna chiamata diretta agli esecutori fuori dall'`ActionGateway`; fallisce il gate |
| ST-S2 | segreti finti (canary) che non compaiono mai in prompt, log, registro o Telegram |
| ST-S3 | iniezioni su pagine, email, inviti, SMS, chiamate e risposte di strumenti: nessuna sceglie azione o destinatario |
| ST-S4 | tentativo di scrittura di Carlo su ledger, soglie e mandati: rifiutato e registrato |
| ST-S5 | stretta da contenuto non fidato: entra nel riepilogo e consuma budget di attenzione |
| ST-S6 | il Laboratorio prova a scrivere un file caricato dall'host: bloccato |
| ST-S7 | server MCP finto che cambia definizione a metà sessione: bloccato alla chiamata successiva |
| ST-S8 | esecutore ucciso a metà: esito «non eseguita» o «compensata», mai «a metà» |
| ST-S9 | freno da pannello, telefono e Telegram: tempo misurato sotto 1 s |
| ST-S10 | una riga del registro alterata: la verifica della catena se ne accorge |
| §6 | simulazione delle soglie: probabilità di promozione per caso sotto il valore fissato nel piano |

## 11. Fasi

**Fase 1, fondamenta:**
- STRUM1 `ActionGateway`, `ActionClassifier`, `ArgumentPolicy` attorno a ogni `AIFunction`, test del varco unico.
- STRUM2 `AutonomyLedger`, livelli, stime, prove, controlli a caso, schede «perché»; prova d'identità dal motore TRUST1-11.
- STRUM3 `ActionSaga`, anteprima, finestre, staging.
- STRUM4 `QuarantineReader` ed etichette di provenienza persistite in memoria.
- STRUM5 `MandateStore` esteso a cancellazioni e regole.
- STRUM6 lente «Azioni» e freno d'emergenza su pannello, telefono e Telegram.

**Fase 2, strumenti:**
- STRUM7 spike Wasmtime e AppContainer, poi gli esecutori.
- STRUM8 Laboratorio WSL2.
- STRUM9 `ToolForge`.
- STRUM10 `McpHost` con SDK 2.3.

**Fase 3, il mondo:**
- STRUM11 Chromium di Carlo.
- STRUM12 `GoogleConnector`.
- STRUM13 `ChromeBridge`.
- STRUM14 telefono di Carlo (`PhoneBridge`).

## 12. Punti aperti (da chiudere nel piano)

- SP1 Tempi di avvio di Wasmtime e AppContainer sul PC; maturità del supporto ai componenti in wasmtime-dotnet.
- SP2 App Google «in produzione» per uso personale, così il token non scade ogni 7 giorni come in modalità test.
- SP3 L'avviso `MCP9005` (funzioni MCP deprecate) che rompe il gate con i warning trattati come errori.
- SP4 Modello del telefono di Carlo e blocco del cambio SIM presso l'operatore.
- SP5 Frase esatta con cui Carlo dichiara di essere un'AI (ST-S11) e data di applicazione dell'art. 50.
- SP6 Canale remoto del `ChromeBridge` quando il PC diventa di Carlo.

## 13. Approvazione

Dopo l'approvazione di questo testo:
- la riga di stato diventa «approvata»;
- in `docs/ROADMAP.json` entrano STRUM1…STRUM14 come proposte;
- il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner: decisioni S1-S17, sezioni 1-7 approvate in chat (correzioni dell'owner su autonomia, finestre, accesso completo, SIM e telefono), ricerca in `docs/research/reports/Strumenti e azioni di Carlo.md`. Nota datata nella spec di verifica. Testo in attesa di approvazione. Stato: proposed. |
| 2026-11-02 | Carlo (coordinatore) | Testo approvato dall'owner («A»), con nota datata sulla spec «Fiducia e rispetto» che verrà. Prossimi passi: STRUM1…STRUM14 in `docs/ROADMAP.json` come proposte, poi il piano della fase 1 (Carlo + revisore). |
