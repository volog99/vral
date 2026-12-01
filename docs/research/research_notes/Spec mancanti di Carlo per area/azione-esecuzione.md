# Azione ed esecuzione: stato dell'arte 2025-2026 e spec che mancano a Carlo

Data: 2026-11-02 · Autore: ricercatore (area AZIONE-ESECUZIONE) · Metodo: dedup contro `_catalogo-copertura.md` e contro le spec su `origin/task/*` (STRUMENTI-SPEC1, COORDINATORE, MANDATO-SPESA, SEC-MCP, ABITUDINI, CANALI, RICORRENZE, OBIETTIVI, broker-uia), poi ricerca web (circa 20 chiamate tra ricerche e fetch).

Avvertenze di metodo:
- Le spec APP-TELEFONO, ARGOMENTO-MANCANTE, USCITA-DATI, INTENZIONI-EVENTO e SEC-SEGRETI-BROKER non esistono ancora come testo (solo brief nel catalogo, e i brief non sono leggibili dal worktree). La classificazione si basa sulla riga del catalogo, non sul loro contenuto.
- Molte fonti web sono secondarie (blog, aggregatori). Dove la fonte primaria non e' stata aperta lo dico. I numeri di benchmark non sono riportati perche' le fonti si contraddicono (vedi Gaps).
- Nessun dato personale dell'owner usato.

---

## Key Question 1: che cosa fanno i sistemi migliori (2025-2026) in termini di azione ed esecuzione?

### Takeaway
Il campo e' convergente su cinque idee: (1) strumenti scoperti a richiesta e orchestrati dal codice, non descritti tutti nel prompt; (2) agenti che lavorano in un'area isolata (account, sessione, VM) mentre l'utente continua a usare il dispositivo, con "prendi il controllo" e conferme per le azioni sensibili; (3) esecuzione durevole con task asincroni, stati `input_required`, journal e replay; (4) integrazione nativa nelle app (AppFunctions, App Intents) con la guida dell'interfaccia solo come ripiego; (5) affidabilita' misurata su ripetizioni (pass^k) e sullo stato finale del mondo, non su una prova sola.

### Cited Findings

**Strumenti e cataloghi**
- Anthropic: il Tool Search Tool scopre gli strumenti a richiesta invece di caricarli tutti; accuratezza riportata da 49% a 74% (Opus 4) e da 79,5% a 88,1% (Opus 4.5); ricerca regex e BM25, ricerca personalizzata con embedding. Il Programmatic Tool Calling fa orchestrare gli strumenti da uno script: il modello vede solo l'output finale. "Tool Use Examples" dimostra come usare uno strumento. — [Anthropic, Advanced tool use](https://www.anthropic.com/engineering/advanced-tool-use); [ricerca](https://www.anthropic.com/research/advanced-tool-use)
- MCP 2025-11-25 ha aggiunto: Tasks (sperimentali, per lavoro lungo), elicitation in modalita' URL (il server manda un URL e l'utente completa il flusso fuori dal canale MCP; vietato chiedere password, chiavi API, token o dati di pagamento con il modulo normale), sampling con strumenti. — [sintesi su eseospace](https://eseospace.com/blog/mcp-spec-2025-11-25/) e [developersdigest](https://www.developersdigest.tech/blog/mcp-client-features-explained-2026) (fonti secondarie)
- MCP 2026-07-28 (fonti secondarie, testo ufficiale non aperto): nucleo senza stato (niente handshake ne' sessione, versione e capacita' in `_meta` a ogni richiesta), Tasks spostati in un'estensione ufficiale, `tasks/list` rimosso, Roots/Sampling/Logging deprecati, `server/discover` obbligatorio. — [flaviocopes.com](https://flaviocopes.com/mcp-2026-07-28-stateless/), [dev.to](https://dev.to/rabinarayanpatra/why-mcp-2026-07-28-spec-drops-sessions-and-goes-stateless-1gd)
- Windows chiama "agent connectors" i server MCP che collegano agenti e app di sistema. — [Microsoft Support](https://support.microsoft.com/windows/experimental-agentic-features-a25ede8a-e4c2-4841-85a8-44839191dfb3)

**Task asincroni (primario, MCP 2025-11-25 Tasks)**
- I Task sono macchine a stati durevoli: `working`, `input_required`, `completed`, `failed`, `cancelled`; il ricevente genera l'ID; `ttl` e `pollInterval`; `tasks/result` blocca fino allo stato terminale; un task cancellato resta `cancelled` anche se l'esecuzione prosegue; i task vanno legati al contesto di autorizzazione; i riceventi dovrebbero limitare i task concorrenti per richiedente e applicare rate limit alle operazioni sui task. — [MCP spec, Tasks](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)

**Computer use e browser**
- ChatGPT agent (lancio): conferme per le azioni di alto impatto, "watch mode" (supervisione obbligatoria su certi siti), takeover (il login mette in pausa l'agente e l'utente prende il controllo del browser virtuale; durante il takeover l'agente non cattura le password), monitor che fermano l'agente se sospetto. Una pagina d'aiuto OpenAI ora dice che il prodotto e' ritirato a favore di "ChatGPT Work". — [OpenAI help](https://help.openai.com/en/articles/11752874-agent), [Decrypt](https://decrypt.co/330714/openais-chatgpt-agent-launches-expanded-powers-elevated-risk)
- Claude per Chrome: permessi per sito (prima linea di difesa), conferma prima di pubblicare, comprare, condividere dati personali; prove con 123 attacchi in 29 scenari: successo dell'attacco 23,6% senza difese e 11,2% con difese in modalita' autonoma (0% su 4 tipi di attacco specifici del browser); critica di Willison che 11,2% e' ancora troppo. — [Anthropic](https://www.anthropic.com/news/claude-for-chrome), [Simon Willison](https://simonwillison.net/2025/Aug/26/piloting-claude-for-chrome/)
- Gemini 2.5 Computer Use: strato di sicurezza che controlla ogni azione proposta prima dell'esecuzione; il codice client decide se serve consenso in base a una decisione `require_confirmation`; la versione alimenta anche Project Mariner. — [Google](https://blog.google/innovation-and-ai/models-and-research/google-deepmind/gemini-computer-use-model/) (dettaglio `require_confirmation` da aggregatore)
- Stagehand: con `cacheDir` le azioni riuscite vengono salvate e riprodotte senza LLM (10-100x piu' veloci); la chiave include URL e albero di accessibilita'; nella v4, se il selettore salvato non risolve, torna all'inferenza completa. — [Stagehand docs](https://docs.stagehand.dev/v4/best-practices/caching)

**Isolamento sul PC**
- Windows Copilot Actions: ogni agente ha un proprio account standard, senza diritti di amministratore, e lavora in un "agent workspace" con un proprio desktop, in una sessione Windows separata, in parallelo alla sessione dell'utente; accesso solo a cartelle note (Documenti, Download, Desktop, Immagini) con ACL; agenti firmati e revocabili; consenso esplicito per le azioni sensibili; l'utente puo' guardare e riprendere il controllo; disattivato di default. — [Windows blog](https://blogs.windows.com/windowsexperience/2025/10/16/securing-ai-agents-on-windows/), [Microsoft Support](https://support.microsoft.com/windows/experimental-agentic-features-a25ede8a-e4c2-4841-85a8-44839191dfb3), [heise](https://heise.de/-11084862)

**Telefono**
- Android AppFunctions (feb. 2026): le app espongono funzioni autodescritte che gli agenti scoprono ed eseguono in locale; e' descritto come l'equivalente locale dei server MCP. Affiancato da un "UI automation framework" come ripiego per app senza integrazione: l'utente segue i progressi in notifica o in "live view", puo' prendere il controllo e viene avvisato prima delle azioni sensibili (acquisti). Beta limitata (consegna cibo, spesa, rideshare, USA e Corea); Android 17 deve allargarlo. — [Android Developers Blog](https://android-developers.googleblog.com/2026/02/the-intelligent-os-making-ai-agents.html); permesso `EXECUTE_APP_FUNCTIONS`, Android 16+, anteprima sperimentale: [9to5Google](https://9to5google.com/2026/02/25/android-appfunctions-gemini/), [InfoQ](https://www.infoq.com/news/2026/03/android-appfunctions-agents) (secondarie)
- Apple (iOS 27): App Intents come unica via di Siri verso le app di terze parti, SiriKit deprecato, consapevolezza dello schermo e catene tra piu' app; fonti solo blog, con date e requisiti in conflitto. — [ecorpit](https://ecorpit.com/ios-27-app-store-ai-agents-app-intents-developer-strategy-2026/) (bassa affidabilita'; non rilevante: il telefono di Carlo e' Android)

**Esecuzione durevole e orchestrazione**
- LangGraph: i checkpointer abilitano human-in-the-loop, time travel ed esecuzione tollerante ai guasti; il ripristino e' possibile solo ai confini dei "super-step"; tre modalita' di durabilita'. Temporal sostiene che il checkpoint di LangGraph non e' esecuzione durevole (la corsa vive in un processo) e ha un plugin LangGraph in anteprima (luglio 2026) oltre alle integrazioni per OpenAI Agents SDK, Google ADK e AWS Strands; i workflow devono essere deterministici, il non deterministico va in Activity. — [Temporal](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution), [LangChain docs](https://docs.langchain.com/oss/langgraph/checkpointers)
- Claude Agent SDK: checkpoint dei file (rewind) per le modifiche di Write/Edit/NotebookEdit; non copre le modifiche dell'utente ne' i comandi bash; sub-agent paralleli e task in background. — [docs Agent SDK](https://platform.claude.com/docs/en/agent-sdk/file-checkpointing), [Anthropic news](https://www.anthropic.com/news/enabling-claude-code-to-work-more-autonomously)

**Sub-agenti paralleli e deleghe**
- Manus Wide Research: sub-agenti generici (copie di Manus, non ruoli), ciascuno con la propria macchina virtuale cloud dedicata alla sessione; "protocollo per la collaborazione tra agenti". — [Manus](https://manus.im/en/blog/introducing-wide-research). Che i dati grezzi stiano sul filesystem e nel contesto solo i puntatori e' un'affermazione di terzi: [fast.io](https://fast.io/resources/manus-ai-context-window/)
- A2A passato alla Linux Foundation (giugno 2025); v1.0 con Agent Card firmate (JWS + JCS) per verificare l'emittente; data della v1.0 contraddittoria tra fonti (marzo o aprile 2026). AP2 e' un'estensione separata per i pagamenti. — [letsdatascience](https://letsdatascience.com/news/a2a-solidifies-cross-vendor-agent-interoperability-53400ea4), [AP2](https://ap2-protocol.org) (secondarie)

**Affidabilita' e verifica**
- tau-bench: la metrica pass^k (probabilita' che tutte le k prove indipendenti dello stesso compito riescano); GPT-4o circa 61% pass^1 su retail ma sotto 25% a pass^8: gli agenti sono incoerenti. La valutazione confronta lo stato finale del database con quello atteso. — [tau-bench, arXiv 2406.12045](https://arxiv.org/pdf/2406.12045); [ReliabilityBench, arXiv 2601.06112](https://arxiv.org/pdf/2601.06112) adotta pass^k

### Inferences
- Carlo ha gia' le fondamenta piu' difficili (fiducia graduata per tipo d'azione, classi di azione con saga, journal write-ahead con chiave d'idempotenza, iniettore dei segreti, quarantena dei contenuti non fidati, UIA a tre livelli). Le lacune sono nel "dopo l'azione" (verifica, prova), nel "dove" (sessione isolata) e nel "quando" (esecuzione differita, attese lunghe), e nel lato client di MCP.
- Il Programmatic Tool Calling e' per Carlo piu' utile che per i grandi fornitori: riduce i token con modelli locali e tiene i dati intermedi non fidati fuori dal contesto del pianificatore, in linea con `QuarantineReader`.

### Gaps
- Numeri attuali di OSWorld-Verified, OSWorld 2.0 e AndroidWorld: gli aggregatori trovati si contraddicono (punteggi e nomi di modelli diversi, nessuna classifica ufficiale aperta). Dato solo la linea base umana citata da un aggregatore (72,36% su OSWorld-Verified); non lo riporto come fatto.
- Nessun testo primario aperto per: MCP 2026-07-28, A2A v1.0, App Intents 2.0 di Apple, ChatGPT Work, Copilot Actions oltre al blog di Microsoft, Project Mariner / Chrome auto browse.
- Nessuna fonte trovata sulle attivita' pianificate di Manus ne' sul suo "context engineering" ufficiale.
- Non ho trovato fonti solide su come i sistemi commerciali dimostrano che un'azione e' "davvero avvenuta" (ricevute): la sezione 2 e' ragionamento mio, ancorato a tau-bench (valutazione su stato finale).

---

## Key Question 2: per ogni candidato, e' MISSING, PARTIAL o ALREADY COVERED?

### Takeaway
Su 37 candidati: 24 gia' coperti, 6 PARTIAL (estensioni di spec esistenti), 7 MISSING (spec nuove o estensioni nuove). Le tre piu' importanti: EFFETTO-VERIFICATO (alta), SESSIONE-AGENTE-ISOLATA (alta) e ESECUZIONE-DIFFERITA (media-alta).

### Cited Findings
(I fatti con fonte stanno nella sezione 1; qui sotto la mappa sul repo. Fonti del repo: spec su `origin/task/STRUMENTI-SPEC1` = STR, `task/COORDINATORE-SPEC1` = COORD, `main` broker-uia = UIA.)

**ALREADY COVERED (una riga)**
1. Catalogo strumenti con caricamento differito e pin/versioni: STR `ToolCatalog` ("caricamento differito in ordine stabile").
2. Livelli di fiducia per tipo d'azione, promozione Beta-Binomiale, retrocessione, budget di attenzione, canary: STR §6.
3. Classi reversibile / compensabile / irreversibile, saga con compensazione scritta prima, finestre di ritardo: STR S9, §5, `ActionSaga`.
4. Anteprima registrata prima di azioni compensabili e irreversibili: STR §4 punto 6.
5. Journal write-ahead, chiave d'idempotenza, ripresa dopo crash, `unknown_state` che non ripaga mai: COORD §4.4; per i pagamenti MANDATO-SPESA MAN-17 e `SpendReceipt`.
6. Lease, heartbeat, un'istanza per chiave, checkpoint a onde: COORD §4.4.
7. Stati `awaiting_owner` (INPUT_REQUIRED) e `awaiting_credential` (AUTH_REQUIRED) allineati a A2A `TaskState`: COORD §4.3.
8. Computer use desktop a tre livelli (UIA, visione di riserva, sola visione) con stop: UIA D5, §5.
9. Browser dedicato (Chromium/Playwright su pipe, albero di accessibilita', vista in diretta, takeover con un clic) e Chrome dell'owner in sola lettura che cresce: STR §8.1-8.2.
10. Segreti e codici di verifica mai al modello (login, takeover per credenziali): STR §8.1/8.6, ST-S2, ECO-D4; mandati e SCA: MANDATO-SPESA.
11. Contenuti non fidati (pagine, SMS, inviti calendario) come dato tipizzato: STR `QuarantineReader` (§4, §8.4, §8.6).
12. Sicurezza MCP (consenso per server, hash della definizione riletto a ogni chiamata, audience del token): SEC-MCP SMC-15 e fase 2.
13. Procedure riusabili senza ri-pianificare, ricertificate al cambio di strumento o modello, prima esecuzione in ombra (equivalente di Stagehand cache): ABITUDINI HD9, HR-10.
14. Ricorrenze e scadenze con outbox idempotente: RICORRENZE RI-5; coda in uscita con chiave: CANALI `OutboxQueue`.
15. Stop d'emergenza e tre rifiuti di fila: STR §4 punto 9; stop remoto persistente e revoca: STOP-REMOTO-E-REVOCA (#30).
16. Registro a catena delle azioni e degli errori: REG; verifica della catena all'avvio: COORD.
17. Coordinatore con DAG a onde, sub-agenti paralleli e fusioni: COORD; workspace multiagente: RFC-031.
18. Faccia A2A uscente opzionale con Agent Card firmata: COORD F9 (decisione dell'owner ancora aperta).
19. Budget di costo e conferma su spesa: ECO, MANDATO-SPESA (#15).
20. Firma delle richieste web (Web Bot Auth): IDENTITA-WEB (#51).
21. Controllo dei dati in uscita: USCITA-DATI (#43).
22. Parametro mancante: chiedere o dedurre (equivalente dell'elicitation del modello): ARGOMENTO-MANCANTE (#53).
23. Promemoria legati a luogo ed eventi: SPZ C22 e INTENZIONI-EVENTO (#62).
24. Strumenti nuovi costruiti da Carlo in laboratorio, con contratto, revisione incrociata e prova sul campo: STR §7.

### Inferences

#### MISSING 1: EFFETTO-VERIFICATO (alta)
- Ambito: dopo ogni azione verso il mondo (email inviata, evento creato, ordine, prenotazione, form, pagamento, SMS, chiamata) un controllo indipendente dal modello e dall'esecutore rilegge lo stato del mondo e confronta con la postcondizione attesa, dichiarata nel contratto dello strumento. Esiti tipizzati: `confermato`, `non confermato (in attesa)`, `contraddetto`, `non verificabile`. Ogni tipo d'azione dichiara la fonte di verifica (cartella Inviata, API del calendario, email di conferma dell'ordine, pagina di stato, estratto conto) e la finestra entro cui l'effetto deve comparire. Un esito `non confermato` oltre la finestra apre una voce nel registro errori e nello stato `unknown_state` del COORD, mai un secondo tentativo automatico per azioni non idempotenti. Si distingue "eseguita" (lo strumento ha risposto 200) da "avvenuta" (lo stato del mondo lo conferma).
- Perche' conta per Carlo: oggi STR registra "esito" e fa "controlli a caso", e conta solo le correzioni dell'owner come prova; manca un controllo sistematico e automatico dell'effetto. Con fiducia fino a "fa e basta" (S13/S14) e finestre di ritardo a zero, una azione silenziosamente fallita (email nella bozza, form che non e' partito) e' invisibile finche' non fa danno. L'autista e' spesso lontano dal PC. Alimenta anche la fiducia: gli "esiti reali" di STR §6.3 diventano misura automatica.
- Priorita': alta.
- Spec piu' vicina: STR §4 punto 8 e §6.3; REG; COORD `unknown_state`; codice `CompletionVerifier` (citato in ABITUDINI).
- Fonti: tau-bench valuta confrontando lo stato finale con quello atteso ([arXiv 2406.12045](https://arxiv.org/pdf/2406.12045)); MCP Tasks distingue `failed` anche per `isError` ([MCP Tasks](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)). Il resto e' ragionamento di progetto, senza fonte commerciale trovata.

#### MISSING 2: PROVA-AZIONE (media)
- Ambito: dossier di prova per le azioni che contano (acquisti, disdette, invii a terzi, pratiche PA, recessi): ricevuta tipizzata con ora, mandato, anteprima approvata, hash degli argomenti, schermata o risposta del server, numero di conferma, esito di EFFETTO-VERIFICATO, firma nella catena del registro. Esportabile in PDF/JSON per contestazioni (chargeback, ACQUISTI-RECESSO #13, MULTE-ESTERE #3, AIUTO-LEGALE #11). Regole di ritenzione e cancellazione: le schermate possono contenere dati di terzi (CONSERVAZIONE-TERZI #26, DATI-TERZI #25). Oggi la ricevuta esiste solo per la spesa (`SpendReceipt`) e per il coordinatore (ricevuta di integrazione).
- Perche' conta: senza prova portatile l'owner non puo' dimostrare cosa Carlo ha fatto a suo nome; serve anche per l'informazione ai terzi (TRASPARENZA-TERZI #22).
- Priorita': media (si puo' fondere con EFFETTO-VERIFICATO in un'unica spec a due parti).
- Spec piu' vicina: REG, STR §4 punto 8, MANDATO-SPESA `SpendReceipt`, OWNER-EXPORT-RAPPORTO (#44).
- Fonti: nessuna fonte commerciale trovata sul formato delle ricevute; AP2 usa oggetti firmati e a prova di manomissione per le transazioni ([ap2-protocol.org](https://ap2-protocol.org), secondaria).

#### MISSING 3: SESSIONE-AGENTE-ISOLATA (alta)
- Ambito: Carlo agisce sul PC Windows in un account e in una sessione/desktop propri (utente standard senza amministratore, ACL solo sulle cartelle concesse, profilo browser proprio), in parallelo all'owner, che puo' guardare, riprendere il controllo e fermare. Copre: creazione e rimozione dell'account agente, sessione separata per la UIA (oggi UIA gira "nella sessione utente", UIA §5, quindi o Carlo o l'owner usa il desktop), stato di sblocco/blocco dello schermo, cosa succede se l'owner e' collegato da remoto, mappa dei permessi per cartella, firma e revoca dell'agente, uso di Windows Sandbox o container come livello piu' forte per codice nuovo (STR cita AppContainer/LPAC e il Laboratorio WSL2).
- Perche' conta: l'owner e' un autista, il PC e' spesso incustodito; l'agente deve poter lavorare di notte o mentre l'owner usa il PC senza conflitti di focus, di clic e di appunti, e senza ereditare tutti i suoi token.
- Priorita': alta.
- Spec piu' vicina: UIA (D5, §5), STR §3 "Esecutori" (AppContainer/LPAC), broker (PrivilegedBroker).
- Fonti: [Windows blog](https://blogs.windows.com/windowsexperience/2025/10/16/securing-ai-agents-on-windows/), [Microsoft Support](https://support.microsoft.com/windows/experimental-agentic-features-a25ede8a-e4c2-4841-85a8-44839191dfb3), [heise](https://heise.de/-11084862). Funzione sperimentale e disattivata di default; per Carlo si puo' replicare con un utente Windows dedicato senza dipendere dalla funzione Microsoft.

#### MISSING 4: ESECUZIONE-DIFFERITA (media-alta)
- Ambito: pianificazione e coda per azioni non immediate. (a) Scheduler dei lavori di Carlo con politica di mancata esecuzione (misfire): salta, recupera una volta, recupera tutto; fuso Europe/Rome e cambio ora legale; PC in sospensione o spento (riattivazione programmata, o rinvio al prossimo avvio); telefono con limiti di batteria e Doze. (b) Coda offline con ordine, scadenza dell'intento e rivalidazione delle precondizioni all'esecuzione: un'azione messa in coda senza rete 6 ore fa puo' essere obsoleta (prezzo, orario, evento gia' passato) e va riconfermata o scartata, non eseguita alla cieca. (c) Priorita' e limite di concorrenza, per non lanciare in un colpo solo 40 azioni al ritorno della rete. STR §9 dice solo "coda e nuovo tentativo solo per azioni idempotenti"; RICORRENZE e CANALI hanno outbox, ma per messaggi e scadenze, non per azioni.
- Perche' conta: l'owner guida per ore con copertura mobile intermittente (anche trafori e frontiere); Carlo deve accodare in sicurezza e riprendere bene.
- Priorita': media-alta.
- Spec piu' vicina: STR §9, RICORRENZE, CANALI `OutboxQueue`, RFC-004 (economy scheduler, canone).
- Fonti: MCP Tasks (ttl, pollInterval, limiti di concorrenza) come modello di ciclo di vita ([MCP Tasks](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)); Temporal: workflow deterministici, non determinismo nelle Activity ([Temporal](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution)). Misfire/Doze: non cercati, conoscenza generale senza fonte.

#### MISSING 5: LIMITI-ESTERNI (media)
- Ambito: quote e limiti dei servizi esterni, distinti dal budget in denaro di ECO. Registro per servizio e per dominio (Gmail API, Calendar API, siti visitati dal browser, provider del modello): limiti noti, `Retry-After`, 429, backoff con jitter, interruttore (circuit breaker) per servizio, quota giornaliera residua visibile nel pannello, priorita' tra azioni quando la quota scarseggia. Politica per i siti: frequenza di visita educata, robots e condizioni d'uso per il browser, che cosa fare davanti a CAPTCHA o muri anti-bot (fermarsi e chiedere, mai aggirare), rischio di blocco dell'account di Carlo. Anche i limiti dei server MCP (concorrenza dei task) e dei piani di abbonamento dei modelli.
- Perche' conta: un ciclo di tentativi su un'API puo' bloccare l'account Google di Carlo o esaurire la quota, e perderebbe anche la posta dell'owner; STR ha "3 rifiuti di fila", ma non le quote dei servizi.
- Priorita': media.
- Spec piu' vicina: ECO (denaro e token), STR §9, IDENTITA-WEB (#51).
- Fonti: MCP raccomanda rate limit sulle operazioni dei task e limiti di concorrenza per richiedente ([MCP Tasks, Security](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)). Per CAPTCHA e robots nessuna fonte aperta.

#### MISSING 6: CHIAMATA-STRUMENTI-PROGRAMMATICA (media)
- Ambito: modalita' "codice" per concatenare strumenti: il pianificatore scrive un breve script in un interprete a sandbox (senza rete e senza segreti, come STR S6) che chiama piu' strumenti del catalogo tramite il varco `ActionGateway`; i dati intermedi restano nello script e solo il risultato sintetico torna al modello. Include: esempi d'uso (input examples) nel contratto di ogni strumento, valutazione della qualita' delle descrizioni degli strumenti (le descrizioni sono prompt), ricerca degli strumenti a piu' livelli (regex, BM25, embedding), con modello piccolo locale. Ogni chiamata dentro lo script passa comunque da classificatore, fiducia e registro.
- Perche' conta: modelli locali con finestra piccola, costo dei token (ECO), e sicurezza: gli output non fidati non entrano nel contesto del pianificatore. Rende il cervello sostituibile (porta-cervello) meno dipendente da come un fornitore fa le chiamate.
- Priorita': media.
- Spec piu' vicina: STR `ToolCatalog` (caricamento differito), STR S6, CONTEXT-ENGINE (#37).
- Fonti: [Anthropic, Advanced tool use](https://www.anthropic.com/engineering/advanced-tool-use) (primaria; guadagni di accuratezza e token riportati da Anthropic, non verificati in modo indipendente).

#### MISSING 7: MCP-CLIENT-ASINCRONO (media)
- Ambito: funzioni lato client MCP che SEC-MCP non copre: (a) Tasks (chiamate lunghe, `taskSupport`, polling, cancellazione, `input_required`) mappati sulla macchina a stati del COORD e sul registro; (b) elicitation: il server chiede dati all'utente; in modalita' URL i segreti non devono mai passare dal modello e l'URL va controllato (dominio, schema) prima di mostrarlo; (c) sampling del server verso il modello di Carlo (consenso, budget, strumenti consentiti); (d) migrazione alla revisione 2026-07-28 (senza sessione, `server/discover`, Tasks come estensione, `tasks/list` rimosso, Roots/Sampling/Logging deprecati) e politica di compatibilita' per due revisioni; (e) strumenti locali del telefono esposti come AppFunctions viste come "server MCP locale". SEC-MCP copre consenso, hash e token; non il ciclo di vita dei task ne' l'elicitation.
- Perche' conta: server MCP "trovati ovunque" (S7) sono spesso lenti o chiedono dati; senza questa parte o si bloccano o spingono segreti nel modello.
- Priorita': media (cresce se il SDK C# adotta 2026-07-28).
- Spec piu' vicina: SEC-MCP (estende STR S7), COORD §4.3, STR `McpHost`.
- Fonti: [MCP Tasks (primaria)](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks); elicitation URL e sampling con strumenti: [eseospace](https://eseospace.com/blog/mcp-spec-2025-11-25/), [developersdigest](https://www.developersdigest.tech/blog/mcp-client-features-explained-2026); 2026-07-28: [flaviocopes.com](https://flaviocopes.com/mcp-2026-07-28-stateless/) (secondarie; il testo ufficiale va riletto prima di scrivere la spec).

#### PARTIAL 1: BANCO-AZIONI (estende EVAL-GATE #31 e STR §7) (media)
- Ambito: banco di prova per i flussi d'azione di Carlo. Mondo simulato (siti, API e utenti finti) nel Laboratorio WSL2, valutazione sullo stato finale (non sul testo prodotto), metrica pass^k per ogni tipo d'azione prima di ogni promozione di fiducia e dopo ogni cambio di modello, prompt o strumento. STR ha i priori Beta-Binomiali sugli esiti reali e la ricertificazione al cambio, e EVAL-GATE (#31) ha le ripetizioni per un cambio di modello; manca il banco con scenari di azione, ripetizioni sullo stesso compito e utente simulato (come tau-bench), e il confronto con OSWorld/AndroidWorld per scegliere il modello.
- Perche' conta: una tasso di successo singolo nasconde l'incoerenza; per un "fa e basta" serve pass^k alto.
- Priorita': media.
- Fonti: [tau-bench](https://arxiv.org/pdf/2406.12045), [ReliabilityBench](https://arxiv.org/pdf/2601.06112).

#### PARTIAL 2: AMBITO-BROWSER (estende STR §8.1-8.2) (media)
- Ambito: permessi per origine (sito) oltre al tipo d'azione: elenco consentito, elenco negato, "watch mode" per siti sensibili (banca, PA, sanita') in cui ogni passo e' visibile e confermato, profili di cookie separati per sito, gestione dei download (scansione, quarantena, mai eseguire), file upload, finestre di dialogo e popup, CAPTCHA (si ferma e passa a PANNELLO o telefono), misura del tasso di successo degli attacchi di prompt injection con un set di prove proprio (come i 123 casi di Anthropic) come condizione per alzare la fiducia del browser. STR ha il browser, la quarantena e i tipi d'azione ma nessun permesso per origine ne' gestione dei download (grep senza risultati).
- Priorita': media.
- Fonti: [Anthropic, Claude per Chrome](https://www.anthropic.com/news/claude-for-chrome), [OpenAI help](https://help.openai.com/en/articles/11752874-agent) (watch mode), [Simon Willison](https://simonwillison.net/2025/Aug/26/piloting-claude-for-chrome/).

#### PARTIAL 3: PASSAGGIO-DISPOSITIVO (estende CANALE-SYNC #46 e CAN) (media)
- Ambito: un compito di Carlo che passa da un dispositivo all'altro con un "gettone di ripresa": parte sul PC, si ferma per un 2FA, un CAPTCHA o una conferma, la scheda `awaiting_owner` arriva sul dispositivo giusto (telefono in cabina, vista in diretta con i soli passi necessari, modalita' guida: solo conferme brevi), l'owner risolve e il compito riprende dallo stesso punto con lo stesso contesto, senza duplicare passi. Regole se piu' dispositivi rispondono insieme, scadenza della richiesta, firma del dispositivo sulla conferma. CANALE-SYNC sincronizza lo stato; COORD ha gli stati; CAN ha scale di avviso e conferma dall'app; manca il protocollo di ripresa tra dispositivi per un singolo compito in volo.
- Priorita': media.
- Fonti: ChatGPT agent (takeover e ripresa), Gemini su Android ("live view", presa di controllo e notifiche): [OpenAI help](https://help.openai.com/en/articles/11752874-agent), [Android Developers Blog](https://android-developers.googleblog.com/2026/02/the-intelligent-os-making-ai-agents.html).

#### PARTIAL 4: ATTESA-ESTERNA (estende COORD e INTENZIONI-EVENTO #62) (media)
- Ambito: pratiche lunghe nel mondo reale (disputa di una multa, rimborso, rinnovo, risposta di un'azienda, PEC) come flussi durevoli con timer e segnali: nodo `awaiting_external` con evento atteso, scadenza, regola di sollecito, escalation all'owner, e ripresa quando arriva l'email, la PEC o il cambio di stato. COORD copre DAG di compiti di sviluppo/obiettivi con attese sul proprietario o sulle credenziali; INTENZIONI-EVENTO (#62) copre i promemoria legati a eventi; manca l'attesa su un evento del mondo esterno con scadenza, fatta di segnali e timer durevoli come in Temporal.
- Priorita': media-bassa.
- Fonti: [Temporal](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution); MCP Tasks `input_required` e `ttl` ([MCP Tasks](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)).

#### PARTIAL 5: APP-TELEFONO (#52, estende STR §8): ingressi dalla ricerca (alta)
- Non e' una spec nuova: aggiungere al brief APP-TELEFONO-SPEC1 questi punti, se non ci sono gia'. (a) Ordine di preferenza: funzione nativa dell'app (AppFunctions, Android 16+, permesso `EXECUTE_APP_FUNCTIONS`) > intent o API > guida dell'interfaccia con accessibilita' > visione. (b) La guida dell'interfaccia sul telefono ha le stesse regole del browser: "live view", presa di controllo, avviso prima di azioni sensibili. (c) Le funzioni esposte dalle app sono strumenti locali con contratto e livello di fiducia come ogni altro. (d) Il telefono di Carlo e' un dispositivo suo (S16), quindi l'accessibilita' e' realistica, ma le app con rilevamento anti-automazione e le app bancarie vanno fuori limite. L'integrazione AppFunctions con Gemini e' in anteprima privata (maggio 2026): non contarci per Carlo senza un'app che le esponga davvero.
- Priorita': alta come promemoria per il brief.
- Fonti: [Android Developers Blog](https://android-developers.googleblog.com/2026/02/the-intelligent-os-making-ai-agents.html), [9to5Google](https://9to5google.com/2026/02/25/android-appfunctions-gemini/), [InfoQ](https://www.infoq.com/news/2026/03/android-appfunctions-agents).

#### PARTIAL 6: VENTAGLIO-RICERCA (estende COORD/RFC-031; Manus Wide Research) (bassa)
- Ambito: fan-out di N sub-agenti identici su N elementi (es. confrontare 30 offerte, leggere 20 documenti PA) con contesto separato per elemento, limite di costo e concorrenza (ECO), riduzione dei risultati e revisione di qualita' a campione. COORD e RFC-031 coprono ruoli e DAG di sviluppo; il fan-out generico per la ricerca con budget non e' descritto. Utile soprattutto con modelli locali a contesto breve.
- Priorita': bassa.
- Fonti: [Manus Wide Research](https://manus.im/en/blog/introducing-wide-research) (primaria per il fatto che i sub-agenti sono istanze generiche; i dettagli di contesto vengono da [fast.io](https://fast.io/resources/manus-ai-context-window/), terza parte).

#### Altre osservazioni (non spec nuove)
- A2A: la sola parte che manca e' il lato in entrata e la verifica delle Agent Card di agenti altrui (negozi, servizi) per pagamenti AP2 e prenotazioni. COORD F9 e' solo uscita e attende l'owner. Priorita' bassa finche' nessun fornitore italiano di interesse espone un agente A2A; non trovate fonti su adozione in Italia. Estendere IDENTITA-WEB (#51) e MANDATO-SPESA quando serve.
- Apple App Intents: non rilevante, il telefono e' Android.
- Dry-run/simulazione: coperto da anteprima registrata e giri in ombra (STR §4, §6.7, ABITUDINI). Resta una domanda aperta di progetto: l'azione eseguita deve essere vincolata all'hash dell'anteprima approvata (evitare che gli argomenti cambino tra anteprima ed esecuzione). Grep su STR non ha trovato "hash dell'anteprima": da verificare nel testo prima di aggiungerlo a EFFETTO-VERIFICATO come requisito.

### Gaps
- Contenuto effettivo dei brief APP-TELEFONO, USCITA-DATI, INTENZIONI-EVENTO, ARGOMENTO-MANCANTE, SEC-SEGRETI-BROKER: non letti (non esistono ancora come spec e i brief non sono nel worktree).
- Se `Missions`, `Orchestration` e `Executors` nel codice gia' hanno ripresa dopo crash per i passi di azione (non solo per i compiti di codifica): non verificato, solo le spec lette.
- Le fonti commerciali non descrivono in modo aperto come generano le ricevute di azione.
- Misfire dello scheduler, Doze e riattivazione del PC: nessuna fonte aperta, conoscenza generale.
