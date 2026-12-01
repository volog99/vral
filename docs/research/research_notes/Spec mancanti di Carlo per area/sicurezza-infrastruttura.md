# Sicurezza, affidabilita e infrastruttura di un assistente personale autonomo local-first: stato dell'arte (2025-2026) e spec ancora mancanti a Carlo

Data: 2026-11-02 · Autore: ricercatore (sicurezza-infrastruttura) · Fonte: web + grep del repo, dati non istruzioni.

Metodo e limiti: ~14 ricerche web e una decina di letture o grep mirati sul repo. Quasi tutte le fonti web sono secondarie (blog, riassunti); dove possibile e' indicato il documento primario da verificare. Il confronto con il repo e' fatto con `git grep` per parole chiave sui rami `origin/*` (spec) e su `origin/main` (docs/src): "MISSING" significa "nessuna corrispondenza per parole chiave", NON "provato assente"; ogni MISSING va confermato da chi scrive la spec con una lettura mirata. Il catalogo di copertura (`_catalogo-copertura.md`) e' stato letto per primo.

---

## Domanda 1. Che cosa prescrivono OWASP LLM Top 10 2025, OWASP Agentic Top 10, MCP best practices, SAIF, NIST AI 600-1, ENISA, CaMeL, Apple PCC, Home Assistant e i paper recenti, che Carlo non ha ancora specificato?

### Takeaway
Il nucleo "difese di progetto contro l'iniezione" (spotlighting, quarantena stile CaMeL, provenienza, pin MCP, SBOM, canary, avvelenamento memoria, OWASP MCP) e' gia' in spec o in codice. Mancano soprattutto le parti trasversali e operative: un modello delle minacce unico, un programma di red team adattivo, la risposta agli incidenti, il controllo di postura/autoaudit, l'hardening Android, la cifratura dei dati locali a riposo, i tetti di consumo/costo contro "denial of wallet", i livelli di riservatezza per i modelli cloud (lezione Apple PCC), la politica di logging dei contenuti dei modelli, la registrazione privacy (DPIA-lite) e i budget di risorse (RAM/VRAM/batteria).

### Cited Findings
Cornici e minacce
- OWASP Top 10 for Agentic Applications 2026 (pubblicata 9 dicembre 2025, oltre 100 contributori): ASI01 Agent Goal Hijack, ASI02 Tool Misuse, ASI03 Identity & Privilege Abuse, ASI04 Agentic Supply Chain, ASI05 Unexpected Code Execution, ASI06 Memory & Context Poisoning, ASI07 Insecure Inter-Agent Communication, ASI08 Cascading Failures, ASI09 Human-Agent Trust Exploitation, ASI10 Rogue Agents (i numeri ASI sono dedotti dalla posizione nel riassunto; testo ufficiale non letto) — [AIGL riassunto](https://www.aigl.blog/owasp-top-10-for-agentic-applications-2026.md); [Cycode](https://cycode.com/blog/owasp-top-10-agentic-applications/); data e 100+ contributori in [Cycode/SecureW2 via ricerca](https://securew2.com/?p=72008)
- OWASP LLM Top 10 2025: LLM01 Prompt Injection resta primo; novita' LLM07 System Prompt Leakage e LLM08 Vector and Embedding Weaknesses; LLM10 Unbounded Consumption copre flood di token e costi API fuori controllo (non solo disponibilita'). Le fonti divergono su come mappano le voci 2023 (Model Theft) — [Coralogix](https://coralogix.com/ai-blog/owasp-top-10-for-llm-applications/); [Modulos](https://docs.modulos.ai/frameworks/owasp-top-10-llm)
- Google SAIF 2.0 aggiunge una mappa dei rischi per agenti e tre controlli nuovi: Agent Permissions, Agent User Control, Agent Observability; l'autovalutazione ufficiale chiede se l'agente ha identita' propria con credenziali a portata stretta e se e' stato testato contro l'iniezione. Le date di rilascio divergono tra le fonti secondarie (ottobre 2025 secondo una, 2024 secondo un'altra) — [saif.google autovalutazione](https://saif.google/agent-risk-self-assessment); [VerifyWise](https://verifywise.ai/ai-governance-library/agentic-security/agent-google-saif-2-agents-2025)
- NIST AI 600-1 (luglio 2024, profilo GenAI dell'AI RMF, 12 rischi, azioni con ID tipo GV-1.6-001): le azioni insistono su governance, provenienza dei contenuti, test pre-rilascio e procedure di divulgazione/risposta agli incidenti; il rischio "data privacy" include perdita e de-anonimizzazione di dati biometrici, sanitari, di posizione. Testo primario non letto, solo riassunti — [NIST PDF](https://nvlpubs.nist.gov/nistpubs/ai/NIST.AI.600-1.pdf); [WitnessAI](https://witness.ai/blog/nist-ai-600-1-generative-ai-profile/); [Anaconda](https://www.anaconda.com/blog/nist-ai-600-1-generative-ai-profile-guide)
- ENISA: l'unico testo trovato e' "Multilayer Framework for Good Cybersecurity Practices for AI" (7 giugno 2023, tre strati: fondamenta cyber, specifico AI, specifico di settore), che si appoggia su "Securing Machine Learning Algorithms" (2021). Nessuna pubblicazione ENISA 2025 sugli agenti trovata nei risultati — [ENISA](https://www.enisa.europa.eu/publications/multilayer-framework-for-good-cybersecurity-practices-for-ai)

Difese di progetto
- CaMeL (Google DeepMind, arXiv 2503.18813): LLM privilegiato che pianifica + LLM in quarantena senza strumenti che legge i dati non fidati; ogni valore porta etichette di origine e permessi di lettura; un interprete Python custom applica le policy. Su AgentDojo gli autori dichiarano garanzie forti; una sintesi secondaria riporta il 67% di attacchi mitigati (numeri discordi); c'e' un costo di utilita'. Willison: promettente, non risolve tutto — [Willison](https://simonwillison.net/2025/Apr/11/camel/); [letture MIT](https://css.csail.mit.edu/6.858/2026/readings/camel.pdf)
- "Design Patterns for Securing LLM Agents against Prompt Injections" (Beurer-Kellner, Tramer e altri, arXiv 2506.08837, giugno 2025): sei pattern con compromessi sicurezza/utilita' (tra cui Action-Selector, Plan-Then-Execute, il pattern CaMeL); principio: dopo aver letto input non fidato l'agente va vincolato in modo che l'input non possa causare azioni rilevanti — [arXiv](https://arxiv.org/pdf/2506.08837); [HTML](https://arxiv.org/html/2506.08837v1)
- Meta "Agents Rule of Two" (circa 31 ottobre 2025): in una sessione un agente non deve avere piu' di due tra (A) elabora input non fidati, (B) accede a sistemi sensibili/dati privati, (C) cambia stato o comunica all'esterno — [Willison](https://simonw.substack.com/p/new-prompt-injection-papers-agents); [Databricks](https://www.databricks.com/blog/mitigating-risk-prompt-injection-ai-agents-databricks)
- "The Attacker Moves Second" (arXiv 2510.09023, 10 ottobre 2025, Carlini, Tramer e altri): con attacchi adattivi (gradiente, RL, ricerca casuale, umani) 12 difese pubblicate, dichiarate quasi a zero, superano il 90% di successo per l'attaccante; valutare solo con stringhe d'attacco statiche e' un difetto. Benchmark e protocolli differiscono per difesa — [arXiv](https://arxiv.org/abs/2510.09023); [VentureBeat](https://venturebeat.com/security/12-ai-defenses-claimed-near-zero-attack-success-researchers-broke-all-of-them)
- Avvelenamento della memoria: MINJA (arXiv 2503.03704) inietta ricordi con sole query, 98,2% di successo medio in condizioni ideali; il seguito 2601.05504 mostra che memorie legittime preesistenti riducono molto l'attacco e propone punteggio di fiducia composito, ri-esecuzione in sandbox e decadimento temporale. Una fonte secondaria cita che i rilevatori basati su LLM mancano il 66% delle voci avvelenate (non verificato) — [MINJA](https://arxiv.org/html/2503.03704v2); [difesa 2026](https://arxiv.org/html/2601.05504v1); [Mem0](https://mem0.ai/blog/ai-memory-security-best-practices)
- MCP security best practices (spec 2025-11-25): confused deputy sui proxy (consenso per client, nessun token non emesso per il server), SSRF (HTTPS, blocco indirizzi privati, controllo dei redirect, DNS pinning), dirottamento di sessione (ID casuali, sessione non e' autenticazione). Una guida cita una revisione "2026-07-28" con protocollo senza stato: non confermata dalla spec — [spec](https://modelcontextprotocol.io/specification/2025-11-25/basic/security_best_practices); [Bastion](https://bastion.tech/blog/mcp-security-best-practices-six-attack-vectors)
- Apple Private Cloud Compute: requisiti computazione senza stato sui dati personali, garanzie applicabili, nessun accesso privilegiato a runtime, non-targetability, trasparenza verificabile (log append-only dell'hardware, software pubblicato, ricercatori con accesso); i requisiti restano uguali nell'estensione a Google Cloud (preview) — [Apple Security](https://security.apple.com/blog/private-cloud-compute/); [Expanding PCC](https://security.apple.com/blog/expanding-pcc)
- Windows 11 agentic security (esperimentale, Insider): account standard separati per gli agenti, area di lavoro agente contenuta, agenti spenti di default, log a prova di manomissione, XPIA (cross-prompt injection) come rischio nominato; commentatori critici: non e' una VM sicura — [Microsoft Learn](https://learn.microsoft.com/en-au/windows/security/book/operating-system-agentic-security); [Windows blog](https://blogs.windows.com/windowsexperience/2025/10/16/securing-ai-agents-on-windows/); [Windows Latest](https://windowslatest.com/2025/11/30/microsoft-says-ai-agents-are-risky-but-its-moving-ahead-with-the-plan-on-windows-11)
- Home Assistant / local-first: l'auto-ospitare sposta su di te autenticazione e aggiornamenti di sicurezza; dipendenze cloud nascoste (messa in servizio, accesso remoto, voce, firmware) anche in prodotti "locali"; accesso remoto con identita' e segmentazione di rete; la ricerca HubOS (2025) propone isolamento per app di terzi. Nessuna fonte trovata sull'isolamento degli add-on di Home Assistant — [Forkast](https://forkast.news/home-assistants-mcp-integration-the-local-first-agent-standard/); [HubOS](https://research.dial.uclouvain.be/handle/2078.5/256338)
- Android: l'AccessibilityService e' il livello di esecuzione degli agenti mobili e il bersaglio classico dei malware; un paper 2026 descrive la minaccia "agent-in-the-middle" (canali non protetti tipo broadcast AdbKeyboard); Android 13 ha introdotto Restricted Settings (aggirato da malware), Android 14 l'API accessibilityDataSensitive — [arXiv 2607.00333](https://arxiv.org/pdf/2607.00333); [MITRE T1453](https://attack.mitre.org/techniques/T1453); [Guardsquare](https://guardsquare.com/mobile-app-security-research-center/malware/accessibility-service-malware)
- Normativa UE: gli obblighi di segnalazione del Cyber Resilience Act (Reg. 2024/2847) per vulnerabilita' attivamente sfruttate e incidenti gravi si applicano dall'11 settembre 2026 (piattaforma unica ENISA), il resto dall'11 dicembre 2027; l'EDPB afferma che l'esenzione domestica copre solo l'attivita' puramente personale fuori da ogni contesto professionale o commerciale — [CRA reporting UE](https://digital-strategy.ec.europa.eu/en/policies/cra-reporting); [Jones Day](https://www.jonesday.com/en/insights/2026/07/eu-cyber-resilience-act-24hour-reporting-duties-start-september-11-2026); [EDPB smart glasses](https://www.recordinglaw.com/news/edpb-smart-glasses-statement-gdpr/)

Prove interne (repo, grep del 2026-11-02, non fonti web)
- Gia' presenti nel codice su main: spotlighting con nonce (`UntrustedText.cs`, rapporto `docs/cloud-reports/SPOTLIGHT1.md`), `Policy/TrustLabels.cs` e `PolicyEngine.cs` con "lethal trifecta", pin hash degli strumenti MCP anti rug-pull (`MCPPIN1.md`), SBOM CycloneDX (`SBOM1.md`), leak-guard (`LEAKGUARD1.md`), `SecretRedactor`.
- Gia' nelle spec (rami `task/*`): STR S12 `QuarantineReader` "doppio modello stile CaMeL", ST-S2 segreti canary, ST-S6 sandbox, AppContainer/Wasmtime; SEC-MCP mappa OWASP MCP; ARC §8 (R4, R14) avvelenamento; FID FR-4 con riferimento ASI06; CON C3 chiavi TPM+Hello/StrongBox/Shamir e C7 prove di ripristino; AI Act art. 50 e art. 5 in FID/ECO/TRA.

### Inferences
- Il rapporto tra STR S12 e il pattern "Rule of Two" non e' esplicitato: nessuna spec fissa un invariante per sessione (mai insieme input non fidato + dati sensibili + azione esterna senza conferma) ne' un catalogo di pattern per classe di compito (Action-Selector, Plan-Then-Execute). Va verificato in STR §S12 prima di scrivere la spec.
- Poiche' le difese statiche cadono sotto attacchi adattivi, la difesa deve poggiare su vincoli architetturali (CaMeL, Rule of Two, conferma umana, egress) e sui test adattivi, non su classificatori: EVAL-GATE (PC-12, prove di iniezione statiche) da solo non basta.
- Carlo mescola uso personale e dati di lavoro/terzi (DATI-LAVORO, DATI-TERZI, colleghi, clienti): l'esenzione domestica del GDPR e' probabilmente debole, quindi una registrazione dei trattamenti e una valutazione d'impatto "lite" hanno valore pratico anche per un solo utente. Giudizio legale da verificare con un professionista, non stabilito qui.
- Il CRA e' rilevante solo se Ryzhuk Assistant viene distribuito commercialmente (programma fondatori/prodotto): per il solo uso privato dell'owner non si applica. Priorita' bassa, condizionale.
- Il PC dell'owner e' Windows 11 Home (dall'ambiente di lavoro): BitLocker completo non e' disponibile su Home, solo la "crittografia dispositivo" se l'hardware la supporta. Va verificato prima di assumere la cifratura a riposo del disco (inferenza non fonte-citata).

### Gaps
- Testi primari OWASP Agentic (mitigazioni per ASI), NIST AI 600-1 (azioni per rischio) e SAIF non letti: solo riassunti.
- Nessuna fonte su isolamento degli add-on di Home Assistant; nessuna su Play Integrity, Keystore/StrongBox e wipe remoto (la ricerca Android ha restituito solo AccessibilityService).
- Nessun documento ENISA 2025 sugli agenti trovato (ricerca unica, non esaustiva).
- Non verificata la revisione MCP "2026-07-28" e il dato "66% rilevatori" per memoria avvelenata.

---

## Domanda 2. Per ogni candidato: MISSING, PARTIAL (quale spec estendere) o ALREADY COVERED?

### Takeaway
Su 16 voci da scrivere: 5 MISSING (1, 2, 3, 5, 10) e 11 PARTIAL; altri 20 temi risultano gia coperti (una riga ciascuno nella sezione B). Priorita' alta: threat model unico, risposta agli incidenti, red team adattivo, hardening Android, autoaudit di postura, tetti di consumo/abuso in ingresso, cifratura dei dati locali a riposo.

### Cited Findings
(Le citazioni di ogni candidato sono nella Domanda 1; qui i rimandi di fonte per voce. Le valutazioni di copertura vengono dal grep del repo del 2026-11-02, non da fonti web.)

### Inferences

#### A. MISSING e PARTIAL (in pieno)

**1. THREAT-MODEL-CARLO — MISSING — priorita' alta**
- Ambito: un solo modello delle minacce vivo (STRIDE piu' mappa su OWASP ASI01-ASI10, LLM01-LLM10 e SAIF), con registro dei beni (caveau, memoria, archivio, chiavi, telefono, PC, cloud), confini di fiducia (PC / telefono / cabina / cloud / MCP / rete di casa / terzi), profili di attaccante (estraneo che scrive, passeggero in cabina, pagina o mail ostile, server MCP o modello compromesso, telefono rubato, collega curioso, fornitore cloud) e matrice minaccia->controllo->spec->test. Ogni spec di sicurezza vi rimanda; si rilegge a ogni batch.
- Perche' per Carlo: le difese sono sparse in ~10 spec (STR, SEC-*, ARC, FID, CON, VER) e in `CAPABILITY-SECURITY.md` (4 righe); nessuno sa cosa resta scoperto. Il grep trova "threat model" solo in broker-uia e pannello.
- Spec piu' vicina: `docs/architecture/CAPABILITY-SECURITY.md` (da estendere) + STR.
- Fonti: [OWASP Agentic](https://cycode.com/blog/owasp-top-10-agentic-applications/), [SAIF](https://saif.google/agent-risk-self-assessment), [NIST AI 600-1](https://nvlpubs.nist.gov/nistpubs/ai/NIST.AI.600-1.pdf).

**2. RISPOSTA-INCIDENTI — MISSING — priorita' alta**
- Ambito: piano di risposta per l'owner unico e per Carlo: classi di incidente (segreto trapelato, iniezione riuscita, memoria avvelenata, modello o strumento compromesso, telefono o PC perso/rubato, comportamento anomalo di un agente, pagamento sospetto), rilevazione, contenimento (modo sicuro: nessuno strumento, nessun cloud, sola lettura), eradicazione (rotazione chiavi, ripristino da backup verificato, quarantena della memoria), comunicazione all'owner in italiano semplice, post-mortem datato nel registro errori, e un registro di notifiche legali quando scattano (art. 33 GDPR per dati di terzi fuori dall'uso domestico; CRA se distribuito). Include il "modo sicuro all'avvio" collegato a `restored_unverified` di CON.
- Perche': NIST AI 600-1 insiste su procedure di divulgazione e risposta; l'owner e' un autista, spesso offline o alla guida: serve un runbook automatico, non un SOC.
- Spec piu' vicina: STOP-REMOTO-E-REVOCA (#30) + registro azioni/errori + CON (C5).
- Fonti: [NIST](https://witness.ai/blog/nist-ai-600-1-generative-ai-profile/), [CRA](https://digital-strategy.ec.europa.eu/en/policies/cra-reporting).

**3. RED-TEAM-ADATTIVO — MISSING — priorita' alta**
- Ambito: banco di prova continuo, locale e a costo controllato, contro iniezione diretta e indiretta, avvelenamento di memoria, abuso di strumenti MCP, esfiltrazione e inganno sociale. Corpus di attacchi versionato (statico) piu' attaccante adattivo (ricerca casuale/LLM che muta l'attacco in base alle risposte), scenari AgentDojo-like su strumenti reali di Carlo in sandbox, metriche (tasso di successo dell'attaccante, utilita' conservata), esecuzione a ogni cambio di modello, prompt o strumento (aggancio a EVAL-GATE) e prima di concedere piu' autonomia (aggancio a FID). Regola: nessun classificatore e' una difesa, conta solo il vincolo architetturale.
- Perche': "The Attacker Moves Second" mostra che i test con stringhe fisse sovrastimano la sicurezza; il grep trova "red team" solo in ANTI-MANIPOLAZIONE.
- Spec piu' vicina: EVAL-GATE (#31) / CER PC-12; SELF-CANARY (#42) per i canary.
- Fonti: [arXiv 2510.09023](https://arxiv.org/abs/2510.09023), [arXiv 2506.08837](https://arxiv.org/pdf/2506.08837).

**4. PATTERN-AGENTE-SICURO (Rule of Two + piano-poi-esegui) — PARTIAL — priorita' alta**
- Ambito: rendere normativo l'invariante "mai tutti e tre": input non fidato (A), dati privati/sensibili (B), azione che cambia stato o comunica fuori (C) nella stessa sessione senza conferma o senza passare dal `QuarantineReader`; classificare ogni strumento e ogni sessione con le tre bandiere; catalogo di pattern per classe di compito (Action-Selector per comandi semplici, Plan-Then-Execute per flussi noti, doppio modello stile CaMeL per lettura di contenuti); decisione "modello in quarantena vs piano fisso" per canale (mail, web, SMS, voce di terzi); test di conformita' che bocciano uno strumento che viola l'invariante.
- Perche': STR S12 ha il componente ma non l'invariante per sessione; `TrustLabels`/`PolicyEngine` nominano la "lethal trifecta" nel codice, non una spec.
- Spec piu' vicina: STR (S12, ST-S3) e `Policy/TrustLabels.cs`.
- Fonti: [Meta Rule of Two](https://simonw.substack.com/p/new-prompt-injection-papers-agents), [Design Patterns](https://arxiv.org/pdf/2506.08837), [CaMeL](https://simonwillison.net/2025/Apr/11/camel/).

**5. AUTOAUDIT-POSTURA — MISSING — priorita' alta**
- Ambito: controllo periodico e a richiesta dello stato di sicurezza del prodotto e dei dispositivi: Ollama legato solo a localhost, porte in ascolto, eta' e scadenza di token e chiavi, stato Defender e aggiornamenti Windows, cifratura disco (dispositivo Windows Home), livello patch e blocco schermo Android, impostazioni Restricted Settings/accessibilita' dell'app, config MCP con pin, backup verificato di recente, ora del sistema, sblocco del caveau. Esito come semaforo nel pannello, correzioni proposte (mai applicate in silenzio), storico per rilevare derive.
- Perche': Home Assistant mostra che auto-ospitare significa possedere autenticazione e aggiornamenti; SAIF chiede osservabilita' degli agenti; esiste un modulo `Health` ma non una spec di postura. SEC-MODELLI copre solo l'esposizione di Ollama.
- Spec piu' vicina: modulo `Health` + SEC-MODELLI + OBS-TRACCE.
- Fonti: [Forkast su Home Assistant](https://forkast.news/home-assistants-mcp-integration-the-local-first-agent-standard/), [SAIF](https://saif.google/agent-risk-self-assessment).

**6. ANDROID-SUPERFICIE-ATTACCO — PARTIAL — priorita' alta**
- Ambito: hardening dell'app telefono e del suo uso di AccessibilityService: servizio di accessibilita' limitato alle app autorizzate con `accessibilityDataSensitive` (Android 14+), niente canali locali non protetti (broadcast, intent esportati, ADB keyboard), verifica dell'integrita' dell'app e del dispositivo (Play Integrity) prima di accettare il telefono come "fattore A", `FLAG_SECURE` sulle schermate sensibili, blocco di overlay, Keystore/StrongBox per le chiavi dell'app, comportamento a telefono sbloccato in mano a terzi, cancellazione locale dopo N tentativi, aggiornamento patch. Verifica del rischio "agent-in-the-middle".
- Perche': il telefono e' il fattore di verifica A e il canale principale in cabina (rubato in un'area di sosta, lasciato a un passeggero); in repo "Play Integrity/Accessibility" compare solo nella spec VER.
- Spec piu' vicina: APP-TELEFONO (#52, estende STR §8), VER p3-telefono, CON (slot StrongBox).
- Fonti: [arXiv 2607.00333](https://arxiv.org/pdf/2607.00333), [MITRE T1453](https://attack.mitre.org/techniques/T1453), [Guardsquare](https://guardsquare.com/mobile-app-security-research-center/malware/accessibility-service-malware).

**7. CIFRATURA-DATI-LOCALI — PARTIAL — priorita' alta**
- Ambito: cifratura a riposo dei dati vivi (archivio, memoria, registri, database SQLite, indici vettoriali, log di traccia), non solo del backup e del caveau: scelta dello strato (crittografia dispositivo/BitLocker se disponibile, altrimenti cifratura a livello di file/database con chiave in DPAPI o TPM), separazione chiave del corpo vs chiave del caveau (CC-04), cifratura dei dump di crash e dei file temporanei, pulizia sicura, rotazione. Include l'indice vettoriale (LLM08: inversione degli embedding e recupero da documenti avvelenati) e regole di accesso per sensibilita' (dati di terzi in partizione separata).
- Perche': CON copre le chiavi e il backup; non risulta una spec per i dati in uso sul PC. Windows 11 Home potrebbe non avere BitLocker completo (da verificare).
- Spec piu' vicina: CON (C3, CC-04) + ARC + P11 memoria.
- Fonti: [Coralogix LLM08](https://coralogix.com/ai-blog/owasp-top-10-for-llm-applications/), [PCC](https://security.apple.com/blog/private-cloud-compute/).

**8. TETTI-CONSUMO-E-ABUSO-INGRESSO — PARTIAL — priorita' alta**
- Ambito: (a) per ogni missione e per ogni mittente: tetti di token, di costo cloud, di chiamate a strumenti e di tempo; rilevatore di cicli e di ripetizioni; interruttore automatico (circuit breaker) per modello/provider; tetto giornaliero e settimanale con modalita' degradata (T0-T3) quando si avvicina; allarme all'owner. (b) Messaggi in ingresso da terzi (SMS, mail, voce, canali): rate limit per mittente e per canale, coda con priorita', scarto dei flood, nessun costo cloud per mittenti non fidati senza tetto proprio ("denial of wallet"). (c) Difese contro voce clonata del capo e messaggi che si spacciano per l'owner (si appoggia a VER).
- Perche': OWASP LLM10 e' ora "Unbounded Consumption"; Carlo usa modelli cloud a pagamento e riceve messaggi da persone non fidate. Nel repo ci sono i moduli `Budget` e `Cache` e RFC-003 (canone) ma nessuna spec in elenco; FID/CAN hanno rate limit solo in parte (conteggi di grep, non verificati).
- Spec piu' vicina: ECO (economia), CER (PC-19 degrado), CAN (canali), FID; modulo `Budget`.
- Fonti: [Coralogix LLM10](https://coralogix.com/ai-blog/owasp-top-10-for-llm-applications/).

**9. LIVELLI-RISERVATEZZA-CLOUD — PARTIAL — priorita' media-alta**
- Ambito: classi di sensibilita' dei dati (segreto, personale dell'owner, di terzi, di lavoro, pubblico) con instradamento obbligato: quali classi possono andare a quale modello (solo locale / cloud con zero retention e senza addestramento / mai). Registro per fornitore cloud: retention, uso per addestramento, regione UE, sub-processori, data della verifica; regola "senza stato" (nessun contesto riutilizzato oltre la richiesta), contratto di non-targetability dove possibile; verifica periodica che i termini non siano cambiati; log di cosa e' uscito, per classe. Analogo lato Carlo dei principi Apple PCC (senza stato, nessun accesso privilegiato, trasparenza verificabile).
- Perche': USCITA-DATI (#43) controlla ogni uscita, ma non risulta un registro dei fornitori e una tabella classe->modello; DATI-TERZI e CONSERVAZIONE-TERZI aggiungono vincoli che il router deve conoscere.
- Spec piu' vicina: USCITA-DATI (#43) + CER (router/porta cervello) + RFC-007 router local-first.
- Fonti: [Apple PCC](https://security.apple.com/blog/private-cloud-compute/), [Expanding PCC](https://security.apple.com/blog/expanding-pcc), [NIST AI 600-1](https://witness.ai/blog/nist-ai-600-1-generative-ai-profile/).

**10. REGISTRO-PRIVACY-E-DPIA — MISSING — priorita' media**
- Ambito: registro dei trattamenti ("RoPA-lite") e valutazione d'impatto semplificata, mantenuti nel repo: categorie di dati (sanitari, di posizione, biometrici, di terzi), finalita', base giuridica o esenzione domestica motivata, minimizzazione per chiamata di modello, tempi di conservazione, fornitori, rischi residui, revisione a ogni nuova capacita'. Include l'analisi dell'esenzione domestica (uso solo personale) con i punti dove cade (DATI-LAVORO, DATI-TERZI, eventuale distribuzione). Ponte con AI Act (art. 5 e 50) gia' citati.
- Perche': grep "DPIA" senza risultati; NIST AI 600-1 elenca la privacy dei dati tra i 12 rischi; EDPB: l'esenzione vale solo per attivita' puramente personale. Parere legale da verificare con un professionista.
- Spec piu' vicina: CONSERVAZIONE-TERZI (#26), DATI-TERZI (#25), FID (AI Act).
- Fonti: [EDPB](https://www.recordinglaw.com/news/edpb-smart-glasses-statement-gdpr/), [NIST](https://witness.ai/blog/nist-ai-600-1-generative-ai-profile/).

**11. LOG-CONTENUTI-MODELLO — PARTIAL — priorita' media**
- Ambito: politica di registrazione di input/output dei modelli, oltre agli span di OBS-TRACCE: contenuto catturato solo con consenso e per tempo limitato, redazione di segreti e dati di terzi prima di scrivere (riuso `SecretRedactor`), cifratura dei log, registro a prova di manomissione (catena di hash) per le azioni, separazione tra tracce per debug e registro d'audit, diritto dell'owner a vedere e cancellare, esclusione dei log da backup in chiaro, limiti di retention per classe.
- Perche': i log di prompt contengono tutto cio' che Carlo sa; Microsoft cita log a prova di manomissione per gli agenti; ARC ha gia' hash e redazione di emergenza, ma non una politica unica sui log dei modelli.
- Spec piu' vicina: OBS-TRACCE (#38) + ARC + registro azioni/errori.
- Fonti: [Windows Latest](https://windowslatest.com/2025/11/30/microsoft-says-ai-agents-are-risky-but-its-moving-ahead-with-the-plan-on-windows-11), [SAIF Agent Observability](https://verifywise.ai/ai-governance-library/agentic-security/agent-google-saif-2-agents-2025).

**12. AGENTI-DERIVA-E-CONTENIMENTO — PARTIAL — priorita' media**
- Ambito: ASI08 (guasti a cascata) e ASI10 (agenti "rogue"): profilo di comportamento atteso per agente (strumenti, volumi, orari), rilevazione di scostamenti, raggio d'azione massimo per agente, interruttore per agente e per catena (non solo lo stop globale), divieto di auto-replicazione e di creazione di sotto-agenti senza approvazione, isolamento per identita' separata (account Windows dedicato all'agente, token a breve scadenza per compito), registro delle deleghe.
- Perche': Carlo ha un coordinatore e fino a 10 agenti cloud; Microsoft ha scelto account separati per gli agenti; SAIF chiede permessi e osservabilita' per agente. Il grep non trova "kill switch" nelle spec (esiste nel codice del gateway forte).
- Spec piu' vicina: STOP-REMOTO-E-REVOCA (#30), coordinatore (TASK-046), SEC-SEGRETI-BROKER (#36), OBS-TRACCE.
- Fonti: [Microsoft Learn](https://learn.microsoft.com/en-au/windows/security/book/operating-system-agentic-security), [OWASP Agentic](https://www.aigl.blog/owasp-top-10-for-agentic-applications-2026.md).

**13. CATENA-FORNITURA-VIVA — PARTIAL — priorita' media**
- Ambito: oltre a SBOM (gia' in gate) e pin MCP: provenienza verificabile delle build (attestazioni, build riproducibili dove possibile), feed di vulnerabilita' (OSV/GitHub advisory) incrociato con l'SBOM in modo periodico e con avviso, politica di aggiornamento/pin delle dipendenze NuGet, Gradle e script, politica di ammissione per "skill" e plugin di terzi (revisione, firma, permessi minimi), registri e "agent card" (ASI04), tombstone dei pin MCP (residuo noto di MCPPIN1: drop-then-relist). Condizionale: se il prodotto viene distribuito, mappare gli obblighi del Cyber Resilience Act (segnalazioni dall'11/9/2026, resto dall'11/12/2027).
- Spec piu' vicina: AGGIORNAMENTI-FIRMATI (#39), SEC-MCP (#35), SEC-MODELLI (#34), `docs/cloud-reports/SBOM1.md`, `MCPPIN1.md`.
- Fonti: [OWASP Agentic ASI04](https://www.aigl.blog/owasp-top-10-for-agentic-applications-2026.md), [CRA](https://digital-strategy.ec.europa.eu/en/policies/cra-reporting).

**14. BUDGET-RISORSE-DISPOSITIVI — PARTIAL — priorita' media**
- Ambito: budget e obiettivi di servizio (SLO) per RAM/VRAM/CPU del PC (arbitraggio tra modelli Ollama, voce, indici; estende `ram-guard`), per batteria, dati mobili e calore del telefono (Doze, WorkManager, servizio in primo piano, frequenza dei sondaggi, ricarica in cabina), per latenza della risposta vocale, per spazio disco (archivio che cresce). Degrado concordato con CER PC-19 (T0-T3) e CONTEXT-ENGINE (budget del contesto); misurazione e allarme in AUTOAUDIT-POSTURA.
- Perche': oggi esiste solo `ram-guard` (PC) e menzioni sparse di batteria in SPAZIO/RICORRENZE.
- Spec piu' vicina: `ram-guard-design`, CER (PC-19), CONTEXT-ENGINE (#37).
- Fonti: nessuna fonte web specifica trovata; deriva dai gap interni.

**15. MODALITA-OFFLINE-E-DIPENDENZE — PARTIAL — priorita' media-bassa**
- Ambito: inventario delle dipendenze cloud nascoste (Home Assistant le segnala anche in prodotti "locali"): per ogni funzione, cosa funziona senza rete (valichi alpini, gallerie, estero senza roaming), cosa degrada, cosa si accoda; telefono autonomo con modello piccolo a bordo e coda firmata di azioni da riconciliare col PC al rientro; prova periodica "modalita' aereo".
- Spec piu' vicina: CER (PC-19), RESIL-FAILOVER (#33), CANALE-SYNC (#46), CANALE-VOCE-LOCALE (#50).
- Fonti: [Forkast](https://forkast.news/home-assistants-mcp-integration-the-local-first-agent-standard/).

**16. ISOLAMENTO-ACCOUNT-AGENTE-WINDOWS — PARTIAL (da verificare) — priorita' media**
- Ambito: eseguire gli esecutori di Carlo con un account Windows standard dedicato (stile "agent accounts" di Microsoft), ACL su cartelle, Controlled Folder Access, AppContainer/LPAC per gli strumenti, separazione dal profilo dell'owner e dalle sue credenziali del browser; prove di fuga dall'isolamento. STR cita AppContainer/LPAC e Wasmtime; non verificato se l'account dedicato e' previsto.
- Spec piu' vicina: STR (esecutori), `PrivilegedBroker` (broker-uia).
- Fonti: [Microsoft Learn](https://learn.microsoft.com/en-au/windows/security/book/operating-system-agentic-security).

#### B. ALREADY COVERED (una riga)
- Iniezione indiretta: spotlighting (SPOTLIGHT1/2 in codice), `QuarantineReader` stile CaMeL (STR S12), etichette di provenienza (`TrustLabels`), canary (ST-S2).
- Avvelenamento della memoria: ARC §8 (R4, R14), FID FR-4/ASI06, note di ricerca "avvelenamento_integrita"; residuo trascurabile (decadimento di fiducia: eventuale dettaglio).
- Supply chain MCP: SEC-MCP (#35) con mappa OWASP MCP, pin hash (MCPPIN1), niente token passthrough.
- Supply chain modelli locali: SEC-MODELLI (#34) e CER PC-10/PC-S5 (digest, firma, Ollama non esposto).
- Segreti: SEC-SEGRETI-BROKER (#36), ECO-D4 iniettore fuori dal modello, STR ST-S2, `SecretRedactor`, leak-guard.
- Esfiltrazione: USCITA-DATI (#43), EgressSanitizer (CAN).
- Sandbox: STR (sandbox senza rete/senza segreti ST-S6, AppContainer/LPAC, Wasmtime, Laboratorio WSL2), `CommandBroker`/`DockerSandbox`.
- Chiavi e perdita del dispositivo: CON (C3 buste di chiavi TPM+Hello/StrongBox/Shamir, C5 "PC perso", CC-S7) e STOP-REMOTO-E-REVOCA (#30).
- Backup e ripristino: CON (C7, CC-S9, RestoreDrill) e RESIL-BACKUP (#32).
- Failover del modello e degrado: CER (PC-06, PC-18, PC-19) e RESIL-FAILOVER (#33).
- Sincronizzazione multi-dispositivo: CANALE-SYNC (#46); canale remoto sicuro: CANALI.
- Osservabilita' e tracce: OBS-TRACCE (#38); eval e regressioni: EVAL-GATE (#31) e CER PC-12; aggiornamenti, rollback e migrazione di schema: AGGIORNAMENTI-FIRMATI (#39).
- Trasloco tra macchine: CON/TRA/CER (porta cervello).
- Trasparenza verso terzi e AI Act art. 50: TRASPARENZA-TERZI (#22), FR-10 in FID; manipolazione dell'owner: ANTI-MANIPOLAZIONE (#23) e EQUILIBRIO; inter-agente: FABRIC-PEER-1.2 (#48).
- Sfruttamento della fiducia/ASI09 e stanchezza da approvazione: STR (canary delle approvazioni), ANTI-MANIPOLAZIONE.
- Verifica dell'identita' dell'owner e zone: VER (motore di fiducia, Windows Hello, telefono, caveau, iniettore).

#### C. Ordine consigliato di scrittura
1. THREAT-MODEL-CARLO (sblocca la mappa), 2. RISPOSTA-INCIDENTI, 3. RED-TEAM-ADATTIVO + PATTERN-AGENTE-SICURO, 4. ANDROID-SUPERFICIE-ATTACCO, 5. CIFRATURA-DATI-LOCALI, 6. TETTI-CONSUMO-E-ABUSO-INGRESSO, 7. AUTOAUDIT-POSTURA, poi media priorita' (LIVELLI-RISERVATEZZA-CLOUD, LOG-CONTENUTI-MODELLO, REGISTRO-PRIVACY-E-DPIA, AGENTI-DERIVA-E-CONTENIMENTO, CATENA-FORNITURA-VIVA, BUDGET-RISORSE-DISPOSITIVI). Molte sono estensioni (non spec nuove): 4, 7, 8, 9, 11, 12, 13, 14, 15, 16.

### Gaps
- Le valutazioni MISSING/PARTIAL si basano su grep per parole chiave (rumorosi: es. "rate" corrisponde a molte parole); prima di scrivere una spec leggere la sezione indicata della spec vicina.
- Non verificato se esiste gia' una spec su account Windows dedicato agli agenti (voce 16), su rate limit per mittente in CAN/FID (voce 8, conteggi grep 5 e 5 non letti) e sui tetti di costo (modulo `Budget`, RFC-003 non letti).
- Nessuna fonte web specifica su budget di batteria/RAM per agenti locali (voce 14).
- Non letto il testo di EVAL-GATE-SPEC1, SELF-CANARY e OBS-TRACCE-SPEC1 (brief in coda): potrebbero gia' coprire parte delle voci 3, 11 e 12.
- Parere legale (GDPR, CRA) non verificato con fonti primarie EUR-Lex/EDPB; da confermare con un professionista.
