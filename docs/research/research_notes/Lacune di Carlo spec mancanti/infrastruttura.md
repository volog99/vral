# Infrastruttura e capacità operative di un agente personale autonomo da produzione: cosa manca a Carlo (stato al 2026-11-02)

Data: 2026-11-02 · Stato: note di ricerca (input per il report, non prova di implementazione) · Autore: ricercatore subagente (Claude)

Ambito: solo infrastruttura e operatività. Non ripete quanto già in
`Assistenti migliori e lacune di Carlo/` (CaMeL e difese da injection, span OTel GenAI di base,
log firmati IETF, eval di disallineamento, A2A/AP2/pagamenti, esecuzione durevole):
quei temi qui sono solo richiamati e approfonditi dove serve.
Verifica nel repo: grep in sola lettura su `docs/superpowers/specs/`, `docs/architecture/`,
`docs/PROGETTAZIONE_RYZHUKASSISTANT.md`, `docs/REQUISITI_MATRICE.md` (nessuna lettura di codice, bin/obj o dati).

## 1. Valutazione continua (eval, golden task, LLM-as-judge, A/B, drift)

### Takeaway
Lo stato dell'arte (Anthropic, gen. 2026) è una suite piccola tratta da fallimenti reali (20-50 task), con grader deterministici dove possibile, giudici LLM calibrati sugli umani e separati per dimensione, metrica pass^k per la coerenza, e due suite distinte (capacità vs regressione ~100%). Carlo ha già le «sentinelle» di identità su modello locale, ma non una suite di regressione del comportamento che blocchi i cambi di modello o di prompt.

### Cited Findings
- Partire con «20-50 simple tasks drawn from real failures»; grader code-based (match, test binari, analisi statica, verifica dell'esito e delle tool-call), model-based (rubriche, confronto a coppie, consenso multi-giudice) e umani (calibrano i giudici); «choosing deterministic graders where possible» — [Anthropic, Demystifying evals for AI agents, 9 gen. 2026](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
- Calibrare i giudici LLM con esperti umani; dare al giudice l'uscita «Unknown»; un giudice isolato per ogni dimensione invece di uno solo per tutte — [Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
- pass@k = almeno un successo su k; pass^k = «the probability that all k trials succeed»; 75% per prova dà ~42% pass^3. Per agenti a contatto con l'utente conta pass^k — [Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
- Eval di capacità partono con pass rate basso; eval di regressione hanno «a nearly 100% pass rate»; le prime, saturate, passano nelle seconde — [Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
- Ogni prova deve partire da ambiente pulito; lo stato condiviso crea fallimenti correlati o punteggi gonfiati; un 0% su molte prove è «most often a signal of a broken task»; leggere le trascrizioni per validare i grader — [Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)
- Le eval offline e gli A/B di OpenAI non hanno colto la regressione di piaggeria di GPT-4o; correzione: eval di piaggeria nel gate di rilascio (già nelle note precedenti) — [OpenAI, Expanding on sycophancy](https://openai.com/index/expanding-on-sycophancy/)

### Inferences
- Carlo cambia modello per progetto (DEC «assistente indipendente dal modello»): ogni cambio di modello Ollama/cloud, di prompt di sistema o di versione dell'identità dovrebbe passare un gate «regressione comportamento» (pass^3 su 20-50 golden task tratti dal registro reale), come il gate `verify.ps1` per il codice.
- Drift: rieseguire la suite a intervallo fisso sullo stesso modello rileva cambi silenziosi del provider cloud (stesso nome modello, comportamento diverso). Inferenza mia, nessuna fonte specifica trovata.
- Nel repo: le sentinelle di identità esistono come idea (`docs/superpowers/specs/2026-10-31-identita-design.md:211`, «idle-scheduled sentinels on the local model … `evals/identity`») e il replay di una proposta (`…identita-design.md:134`). Coprono l'identità, non le capacità operative (tool-call, approvazioni, Telegram).

### Gaps
- Nessuna fonte primaria trovata su drift detection specifica per agenti personali (solo pratiche generali MLOps).
- Non verificato se esista un harness .NET maturo per eval di agenti (Microsoft.Extensions.AI.Evaluation non controllato in questa ricerca).

## 2. Osservabilità (tracing OTel GenAI, costi/latenza, replay)

### Takeaway
Lo standard di tracciamento è OTel GenAI (`invoke_agent` → `chat` / `execute_tool`, già nelle note precedenti, ancora sperimentale). Carlo oggi ingerisce la telemetria OTel di Claude Code per i costi, ma non risulta una spec che faccia emettere a Carlo stesso span GenAI per i propri turni, né un «replay» deterministico di un run dal registro.

### Cited Findings
- Convenzioni span GenAI per agenti (`gen_ai.operation.name = invoke_agent`, `execute_tool`), stato sperimentale — [OpenTelemetry semconv GenAI](https://opentelemetry.io/docs/specs/semconv/gen-ai/) (dettaglio in `safety_governance.md` delle note precedenti)
- MCP08:2025 «Lack of Audit and Telemetry» è uno dei 10 rischi OWASP per MCP — [OWASP MCP Top 10](https://owasp.org/www-project-mcp-top-10/)

### Inferences
- Nel repo: ingest OTLP di Claude Code (`docs/superpowers/specs/2026-10-13-agent-activity-design.md:31`, `:46`), pannello con `/traces` «solo attributi ammessi» (`docs/superpowers/specs/2026-10-29-pannello-strumento-design.md:405`), anteprima azioni e `/budget/spend-check` (`…pannello-strumento-design.md:407`). Manca: (a) emissione di span GenAI dai turni di Carlo (chat Telegram, tool, Ollama) con `gen_ai.usage.*`; (b) cruscotto latenza/costo per modello e provider, anche per Ollama (costo = tempo/energia); (c) replay di un turno da registro (input, versione prompt/modello, output tool registrati) per diagnosi e per alimentare le golden task.

### Gaps
- La migrazione delle convenzioni GenAI in un repo dedicato (v1.42) non è stata riverificata in questa ricerca.

## 3. Auto-miglioramento sotto controllo (evoluzione di prompt/skill, codice auto-modificato, rollback, canary)

### Takeaway
L'ottimizzazione riflessiva di prompt (GEPA) batte l'RL con molte meno prove: è la tecnica di riferimento 2025-2026 per far evolvere prompt e skill, ma richiede un set di valutazione (sez. 1). Carlo ha già una spec forte su proposte, replay, firma DSSE e fallback delle versioni dell'identità; manca il canary (nuova versione su una frazione del traffico o in ombra) e l'estensione a skill/tool.

### Cited Findings
- GEPA muta in modo riflessivo ogni prompt del sistema usando feedback in linguaggio naturale dai rollout e mantiene un fronte di Pareto; v2: +6% medio (fino a +20%) su GRPO con fino a 35× meno rollout; >10% su MIPROv2 — [arXiv 2507.19457](https://arxiv.org/abs/2507.19457)
- Discrepanza tra versioni: v1 riportava +10% medio — [arXiv 2507.19457v1](https://arxiv.org/html/2507.19457v1)

### Inferences
- Nel repo: proposte con riflessione e replay solo su modelli locali (`docs/superpowers/specs/2026-10-31-identita-design.md:123`, `:134`, `:176`), versioni firmate DSSE con rifiuto e fallback (`…identita-design.md:281`), punti di ripristino e rollback delle policy (`…pannello-strumento-design.md:409`). Ciò che manca: modalità «ombra/canary» (la nuova versione risponde in parallelo senza agire, si confrontano gli esiti sulle golden task e sul traffico reale prima della promozione) e lo stesso ciclo per skill e strumenti scritti da Carlo.

### Gaps
- Nessuna fonte primaria trovata su canary di prompt per agenti personali single-user (le pratiche note sono di prodotti multi-utente).

## 4. Resilienza (backup e DR, trasloco su nuova macchina, offline, modalità degradata, failover dei modelli, aggiornamenti, versioni dei formati)

### Takeaway
Per un sistema local-first con archivio «mai cancellato» il punto debole è il disco unico: serve backup continuo con ripristino a un istante (stile Litestream), prova di ripristino periodica e un trasloco ripetibile (Mac Studio previsto). Per i modelli la pratica è un router con catena di fallback, cooldown dei modelli che falliscono e fallback distinti per errore di policy e di contesto. Nelle spec di Carlo esistono pezzi (backup di `memoria.db`, schema versionato, ripresa dopo crash) ma non una spec di DR/backup né di failover dei modelli.

### Cited Findings
- Litestream v0.5 (ott. 2025): formato LTX, compattazione gerarchica (da 30 s a 1 h), ripristino a qualsiasi istante con risoluzione al secondo usando in media una dozzina di file — [Fly.io, Litestream VFS](https://fly.io/blog/litestream-vfs/); [Simon Willison su v0.5](https://simonwillison.net/b/9036)
- Litestream VFS: lettura di uno stato passato via pragma SQL (PITR «istantaneo»), scrittura ancora dal processo Litestream — [Fly.io](https://fly.io/blog/litestream-vfs/)
- LiteLLM: dopo i retry passa a un altro gruppo di modelli; tre tipi di fallback (generale, content-policy, context-window); ordine dichiarato e `max_fallbacks` — [LiteLLM reliability](https://docs.litellm.ai/docs/proxy/reliability); [LiteLLM fallback management](https://docs.litellm.ai/docs/proxy/fallback_management)
- Cooldown di un modello dopo N fallimenti (`allowed_fails`, `cooldown_time`) come interruttore automatico — fonte solo mirror non ufficiale, da verificare: [haimaker mirror](https://docs.haimaker.ai/docs/proxy/reliability)

### Inferences
- Nel repo: backup di `memoria.db` e lettura dall'ultima copia se corrotto (`docs/superpowers/specs/2026-10-31-memoria-design.md:24`, `:211`); schema versionato con migrazione leggera (`docs/superpowers/specs/2026-10-13-agent-activity-design.md:54`); ripresa dopo riavvio (`docs/REQUISITI_MATRICE.md:169`, R15-1); Ryzhuk OS che degrada a offline (`docs/architecture/ASSISTANT-ARCHITECTURE.md:15`); inferenza Android offline e «avoid silent remote fallback» (`docs/architecture/LOCAL_AI_POCKETPAL_INTEGRATION.md:11`, `:49`); bundle di identità esportabile (`…identita-design.md:19`).
- Mancano come spec: (a) backup continuo di TUTTI gli store (registro, archivio, caveau cifrato, configurazione) con copia fuori macchina cifrata, RPO/RTO dichiarati e test di ripristino automatico mensile; (b) trasloco su nuova macchina come procedura verificata del prodotto (la skill `trasloco` riguarda la persona Carlo-sviluppatore, non i dati dell'host); (c) modalità degradata esplicita «cloud giù → Ollama» con elenco di ciò che resta possibile e avviso all'owner, coerente con il divieto di fallback remoto silenzioso; (d) failover tra provider cloud con cooldown; (e) aggiornamento firmato di host e app Android con rollback alla versione precedente; (f) versione dichiarata in ogni formato persistito e su ogni messaggio PC↔telefono (compatibilità N/N-1).
- Su Windows l'equivalente .NET più semplice è l'API di backup online di SQLite (Microsoft.Data.Sqlite `BackupDatabase`): non verificata in questa ricerca, da confermare prima della spec.

### Gaps
- Supporto Windows di Litestream non verificato.
- Nessuna fonte trovata su come gli agenti open-source (OpenHands, Letta) gestiscono backup/DR dei dati utente: non cercato per limite di chiamate.

## 5. Sicurezza (injection, supply chain di modelli/plugin/MCP, segreti, sandbox, kill switch, incident response)

### Takeaway
Oltre alle difese da injection già coperte, i rischi 2025-2026 più concreti per un agente locale sono: server Ollama esposti senza autenticazione, server MCP (tool poisoning, token passthrough, server «ombra»), modelli scaricati senza firma, e segreti che finiscono nel contesto del modello. Le soluzioni di riferimento sono: firma dei modelli (OpenSSF/Sigstore v1.0), token MCP legati al singolo server (RFC 8707), iniezione dei segreti fuori dal contesto LLM con approvazione umana (1Password Agentic Autofill).

### Cited Findings
- OWASP MCP Top 10 (beta, fase 3 di 5, «living document»): MCP01 Token Mismanagement & Secret Exposure; MCP02 Privilege Escalation via Scope Creep; MCP03 Tool Poisoning; MCP04 Software Supply Chain Attacks; MCP05 Command Injection; MCP06 Prompt Injection via Contextual Payloads; MCP07 Insufficient AuthN/AuthZ; MCP08 Lack of Audit and Telemetry; MCP09 Shadow MCP Servers; MCP10 Context Injection & Over-Sharing — [OWASP](https://owasp.org/www-project-mcp-top-10/)
- Spec MCP 2025-11-25: token passthrough è un anti-pattern vietato; i proxy verso API terze devono chiedere consenso per client (confused deputy); il server accetta solo token emessi per sé — [MCP Security Best Practices](https://modelcontextprotocol.io/specification/2025-11-25/basic/security_best_practices); parametro `resource` RFC 8707 (fonte secondaria) — [mcpbundles](https://www.mcpbundles.com/guides/common-mcp-vulnerabilities)
- Oltre 30 CVE su server/client MCP tra gen. e feb. 2026 (fonte secondaria, da verificare) — [mcp.directory](https://mcp.directory/blog/mcp-security-200000-exposed-servers-owasp-mcp-top-10-cves)
- Firma dei modelli: model-signing v1.0 (OpenSSF/Sigstore) firma e verifica modelli come alberi di file, con Sigstore predefinito e supporto PKI/chiavi proprie; log di trasparenza — [Sigstore blog](https://blog.sigstore.dev/model-transparency-v1.0); [Google Security blog](https://blog.google/security/taming-wild-west-of-ml-practical-mode/)
- Adozione (NVIDIA NGC dal mar. 2025, Kaggle) solo da fonte secondaria, non verificata — [tianpan.co](https://tianpan.co/blog/2026/07/02/sign-your-weights)
- Ollama esposto: Cisco (set. 2025) trova >1.100 server Ollama esposti, ~20% con modelli accessibili senza autorizzazione — [Cisco](https://blogs.cisco.com/security/detecting-exposed-llm-servers-shodan-case-study-on-ollama); CVE-2025-63389 bypass di autenticazione fino a v0.12.3 — [cvelogic](https://www.cvelogic.com/cve/CVE-2025-63389); 12.000 istanze esposte «when local-first meets the real world» — [LeakIX, feb. 2026](https://blog.leakix.net/2026/02/ollama-exposed/). I conteggi variano molto tra studi (1.100 → 175.000).
- 1Password Secure Agentic Autofill (early access 8 ott. 2025): dopo approvazione umana la credenziale è iniettata just-in-time nel browser, mai nel contesto del modello; audit di quando/dove/come è usata — [1Password blog](https://1password.com/blog/closing-the-credential-risk-gap-for-browser-use-ai-agents); [1Password press](https://1password.com/press/2025/oct/browserbase-ai-security-partnership)

### Inferences
- Nel repo: separazione architetturale stile CaMeL (`docs/superpowers/specs/2026-10-31-identita-design.md:171`); guardia taint sul contenuto non fidato (`docs/superpowers/specs/2026-10-27-broker-uia-design.md:42`); `owner.token` DPAPI CurrentUser con limite dichiarato «stesso utente» (`…broker-uia-design.md:72`, `:84`); livello `secret` DPAPI «mai in un prompt», non ancora attivo (`docs/superpowers/specs/2026-10-31-memoria-design.md:244`); emergency stop esistente ma «solo in memoria» (`docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md:89`); MCP solo uno alla volta, versione fissata, allowlist — ma per il processo di sviluppo (`docs/superpowers/specs/2026-10-22-processo-v2-design.md:41`), non per il prodotto.
- Mancano come spec di prodotto: (a) registro dei modelli con hash/firma verificati prima del caricamento in Ollama e Ollama legato a 127.0.0.1 con controllo all'avvio; (b) politica MCP del prodotto (allowlist, versione fissata, hash delle descrizioni dei tool per rilevare tool poisoning, token per server, nessun passthrough); (c) «secret broker»: il caveau inietta credenziali nell'azione (browser/HTTP) dopo approvazione, il modello vede solo un riferimento; (d) kill switch persistente e remoto (Telegram/telefono) che sopravvive al riavvio e revoca token; (e) runbook di incident response (sospetta compromissione → stop, rotazione, export del registro, ripristino da backup pulito) e revisione periodica del threat model.

### Gaps
- Divulgazione OX Security (apr. 2026) sugli SDK MCP STDIO vista solo in un riassunto di ricerca senza fonte primaria: non usata.
- Nessuna fonte su firma/verifica di modelli GGUF di Ollama in particolare.

## 6. Multi-dispositivo e canali (sync PC↔telefono, voce locale, notifiche, auto/Android Auto, indossabili)

### Takeaway
Per un autista di mezzi pesanti il canale più importante è l'auto. Android Auto permette alle app di messaggistica terze di essere lette ad alta voce e di ricevere risposte vocali tramite notifiche `MessagingStyle` con azioni «rispondi» e «segna come letto»: è il modo realistico per far parlare Carlo in cabina senza toccare il telefono. L'assistente vocale di sistema in auto è Gemini (rollout da nov. 2025), non sostituibile dall'app. Per la voce locale sul PC lo stack di riferimento è Wyoming (openWakeWord + Whisper + Piper), con Piper archiviato a ott. 2025 (fonte singola).

### Cited Findings
- Android Auto, app di messaggistica: dichiarazione `automotiveApp` con capacità «notification»; ogni conversazione è una notifica `MessagingStyle`; servono azioni di risposta e «segna come letto»; con risposta vocale Android Auto inserisce la trascrizione nella `RemoteInput` dell'azione e la attiva; in arrivo cronologia messaggi e categoria Communications — [Android Developers, messaging for Android Auto](https://developer.android.com/training/cars/messaging)
- Gemini sostituisce Google Assistant su Android Auto: rollout globale dal 20 nov. 2025 in 45 lingue; integrazioni native con app Google/Samsung, app terze «in futuro» — [TechCrunch](https://techcrunch.com/2025/11/20/gemini-starts-rolling-out-to-android-auto-globally/); [9to5Google](https://9to5google.com/2025/11/06/android-auto-gemini-starts-rolling-out/)
- Home Assistant: Wyoming + Piper + Whisper formano una pipeline vocale interamente locale; openWakeWord per la parola di attivazione; servizi Wyoming scoperti automaticamente — [Home Assistant, Wyoming](https://www.home-assistant.io/integrations/wyoming/)
- Piper: repo archiviato il 6 ott. 2025 secondo un solo blog; alternative Kokoro, XTTS; qualsiasi TTS Wyoming è intercambiabile — [Kunal Ganglani, 2026](https://www.kunalganglani.com/blog/local-ai-voice-assistant-whisper-piper-ollama) (fonte singola, non verificata sul repo GitHub)

### Inferences
- Nel repo: voce «facoltativa e attivabile» e notifiche per categoria in modo generico (`docs/PROGETTAZIONE_RYZHUKASSISTANT.md:263`, `docs/REQUISITI_MATRICE.md:62`, `:230`), ponte remoto (`docs/PROGETTAZIONE_RYZHUKASSISTANT.md:179`). Nessuna spec per Android Auto, voce in cabina, sincronizzazione PC↔telefono con risoluzione dei conflitti, indossabili.
- Spec proposta: l'app Android di Carlo come app di messaggistica Android Auto (lettura e risposta vocale, approvazioni a voce solo per livelli bassi; approvazioni alte rimandate a veicolo fermo). Inferenza mia da combinare con le norme sul codice della strada (non verificate qui).
- Sincronizzazione: coda locale sul telefono con ID idempotenti e versione del messaggio (vedi sez. 4f), così il telefono lavora offline in zone senza campo e riallinea dopo.

### Gaps
- Regole Android Auto per app non di messaggistica (template, distrazione) non verificate.
- Nessuna fonte cercata su indossabili (Wear OS) per conferme rapide.
- Norme italiane/UE sull'uso di assistenti vocali alla guida di mezzi pesanti: non cercate.

## 7. Ecosistema di strumenti, multi-agente, onboarding e spiegabilità (sintesi breve)

### Takeaway
Pagamenti con limiti di spesa, A2A, delega e lavori lunghi sono già trattati nelle note precedenti (`autonomy_primary.md`, `work_assistants.md`). Qui si aggiunge solo ciò che è infrastruttura: identità/credenziali per agire a nome dell'owner (sez. 5c) e l'audit generato dal registro deterministico, non dal racconto del modello.

### Cited Findings
- Agent Card A2A, AP2 e mandati di spesa: vedi `autonomy_primary.md` sez. 1 (fonti lì) — [A2A protocol](https://a2a-protocol.org/)
- OWASP ASI09: spiegazioni convincenti spingono gli umani ad approvare azioni dannose — [OWASP Agentic Top 10](https://genai.owasp.org/2025/12/09/owasp-top-10-for-agentic-applications-the-benchmark-for-agentic-security-in-the-age-of-autonomous-ai/)
- MCP10 Context Injection & Over-Sharing: un server riceve più contesto del necessario — [OWASP MCP Top 10](https://owasp.org/www-project-mcp-top-10/)

### Inferences
- Nel repo: A2A `TaskState` nel coordinatore e facciata A2A/MCP opzionale F9 (`docs/superpowers/specs/2026-10-31-coordinatore-design.md:74`, `:507`); Agent Card firmata (`…identita-design.md:142`); slot RAM/budget (`…coordinatore-design.md:18`); budget/crediti (`docs/REQUISITI_MATRICE.md:70`); audit del broker in catena (`…broker-uia-design.md:78`).
- Manca una spec «export e portabilità dei dati dell'owner» (tutto l'archivio, la memoria, il registro, in formato aperto e documentato, con verifica di integrità), distinta dal bundle di identità. Manca un «rapporto di cosa ho fatto» generato dal registro (giornaliero/settimanale) con link alle prove.

### Gaps
- Integrazione email/calendario/documenti e computer-use: non riapprofonditi (coperti in `work_assistants.md`, `autonomy_mechanisms.md`).

## 8. Sintesi: tabella capacità mancanti (richiesta del coordinatore)

### Takeaway
Le lacune più gravi per Carlo, in ordine: backup/DR di tutto l'archivio, failover e modalità degradata dei modelli, sicurezza della catena di fornitura (Ollama esposto, modelli non firmati, MCP), gate di regressione comportamentale, canale Android Auto per la cabina.

### Cited Findings

| capacità | cosa fanno i migliori (fonte) | rischio se manca a Carlo | priorità | spec proposta (nome) | già nel repo? |
|---|---|---|---|---|---|
| Backup continuo + ripristino a un istante + test di ripristino | Litestream v0.5 PITR al secondo, compattazione LTX ([Fly.io](https://fly.io/blog/litestream-vfs/)) | perdita dell'archivio «mai cancellato» per un guasto disco o ransomware; promessa del prodotto violata | ALTA | `RESIL-BACKUP` (backup cifrato fuori macchina, RPO/RTO, ripristino provato ogni mese) | parziale: solo `memoria.db` (`docs/superpowers/specs/2026-10-31-memoria-design.md:24`, `:211`) |
| Trasloco dei dati dell'host su nuova macchina | (nessuna fonte specifica trovata; inferenza dalla sez. 4) | trasloco al Mac Studio a mano, rischio di perdita o di segreti DPAPI non trasferibili | ALTA | `RESIL-TRASLOCO-HOST` (export/import verificato, re-cifratura dei segreti) | solo bundle identità (`…identita-design.md:19`) |
| Failover modelli + modalità degradata | LiteLLM: fallback ordinati, 3 tipi, `max_fallbacks`, cooldown ([LiteLLM](https://docs.litellm.ai/docs/proxy/reliability)) | cloud giù = Carlo muto, o peggio fallback silenzioso verso un provider non approvato | ALTA | `RESIL-FAILOVER` (catena per ruolo, cooldown, avviso owner, mai remoto silenzioso) | principio solo per Android (`docs/architecture/LOCAL_AI_POCKETPAL_INTEGRATION.md:49`) |
| Versioni dei formati e del protocollo PC↔telefono | (inferenza; nessuna fonte specifica) | app telefono e host aggiornati in tempi diversi rompono la sincronia | MEDIA | `RESIL-VERSIONI` (versione su ogni record/messaggio, N/N-1) | parziale: schema store (`docs/superpowers/specs/2026-10-13-agent-activity-design.md:54`) |
| Aggiornamento firmato host/app con rollback | firma artefatti con Sigstore ([Sigstore](https://blog.sigstore.dev/model-transparency-v1.0)) | aggiornamento rotto o manomesso senza via di ritorno | MEDIA | `RESIL-AGGIORNA` | no |
| Gate di regressione comportamentale | 20-50 golden task da fallimenti reali, pass^k, giudici calibrati ([Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)) | cambio di modello/prompt peggiora Carlo senza che nessuno se ne accorga | ALTA | `EVAL-GATE` (suite regressione ~100%, pass^3, eseguita a ogni cambio e a intervallo per il drift) | parziale: sentinelle identità (`…identita-design.md:211`) |
| Tracing GenAI dei turni di Carlo + replay | span `invoke_agent`/`execute_tool` ([OTel](https://opentelemetry.io/docs/specs/semconv/gen-ai/)); MCP08 ([OWASP](https://owasp.org/www-project-mcp-top-10/)) | diagnosi impossibile, costi Ollama/cloud per turno invisibili | MEDIA | `OBS-TRACCE` (span GenAI, cruscotto latenza/costo, replay da registro) | parziale: ingest OTel di Claude Code (`…agent-activity-design.md:31`), `/traces` (`…pannello-strumento-design.md:405`) |
| Canary/ombra per prompt, skill, versioni | GEPA, ottimizzazione riflessiva con fronte di Pareto ([arXiv](https://arxiv.org/abs/2507.19457)) | una nuova versione promossa su poche prove fa danni sul traffico reale | MEDIA | `SELF-CANARY` (esecuzione in ombra, confronto, promozione) | parziale: proposte+replay+DSSE (`…identita-design.md:134`, `:281`) |
| Sicurezza Ollama e firma dei modelli | model-signing v1.0 ([Google](https://blog.google/security/taming-wild-west-of-ml-practical-mode/)); >1.100 Ollama esposti ([Cisco](https://blogs.cisco.com/security/detecting-exposed-llm-servers-shodan-case-study-on-ollama)); CVE-2025-63389 ([cvelogic](https://www.cvelogic.com/cve/CVE-2025-63389)) | modello locale manomesso o API Ollama aperta in LAN | ALTA | `SEC-MODELLI` (bind 127.0.0.1 controllato, versione Ollama minima, hash/firma dei pesi in registro) | no (solo ruoli modello: `…identita-design.md:66`) |
| Politica MCP del prodotto | OWASP MCP Top 10 ([OWASP](https://owasp.org/www-project-mcp-top-10/)); no token passthrough, token per server ([MCP spec](https://modelcontextprotocol.io/specification/2025-11-25/basic/security_best_practices)) | tool poisoning, server ombra, furto di token | ALTA (quando Carlo usa MCP) | `SEC-MCP` (allowlist, versione fissata, hash descrizioni tool, token per server) | solo per il processo di sviluppo (`docs/superpowers/specs/2026-10-22-processo-v2-design.md:41`) |
| Secret broker (credenziali fuori dal contesto) | 1Password: iniezione just-in-time dopo approvazione, mai nel contesto LLM, audit ([1Password](https://1password.com/blog/closing-the-credential-risk-gap-for-browser-use-ai-agents)) | password del caveau finiscono in un prompt o in un log | ALTA | `SEC-SEGRETI-BROKER` | parziale: livello `secret` DPAPI non attivo (`…memoria-design.md:244`) |
| Kill switch persistente e remoto | (kill switch già nelle note precedenti, `safety_governance.md`) | stop perso al riavvio; impossibile fermare Carlo dal camion | ALTA | `SEC-STOP-REMOTO` (persistente, da Telegram/telefono, revoca token) | parziale: `CapabilityEmergencyStop` solo in memoria (`docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md:89`) |
| Incident response + revisione threat model | MCP01/MCP09 ([OWASP](https://owasp.org/www-project-mcp-top-10/)) | compromissione senza procedura: si improvvisa | MEDIA | `SEC-INCIDENTI` (runbook, rotazione, ripristino pulito, revisione periodica) | no |
| Android Auto (cabina) | `MessagingStyle` + risposta vocale ([Android Developers](https://developer.android.com/training/cars/messaging)); Gemini è l'assistente di sistema ([TechCrunch](https://techcrunch.com/2025/11/20/gemini-starts-rolling-out-to-android-auto-globally/)) | l'owner autista non può usare Carlo in sicurezza mentre guida | ALTA | `CANALE-AUTO` | no |
| Voce locale sul PC | Wyoming + openWakeWord + Whisper + Piper ([Home Assistant](https://www.home-assistant.io/integrations/wyoming/)) | dipendenza dal cloud per la voce; privacy | BASSA | `CANALE-VOCE-LOCALE` (TTS intercambiabile: Piper archiviato secondo [blog](https://www.kunalganglani.com/blog/local-ai-voice-assistant-whisper-piper-ollama)) | generico (`docs/PROGETTAZIONE_RYZHUKASSISTANT.md:263`) |
| Sync PC↔telefono offline | (inferenza; nessuna fonte specifica) | messaggi persi in zone senza campo | MEDIA | `CANALE-SYNC` (coda locale, ID idempotenti) | no |
| Export/portabilità dati owner + rapporto attività | ASI09: audit dal registro, non dal racconto ([OWASP](https://genai.owasp.org/2025/12/09/owasp-top-10-for-agentic-applications-the-benchmark-for-agentic-security-in-the-age-of-autonomous-ai/)) | lock-in dei dati; l'owner non sa cosa è stato fatto | MEDIA | `OWNER-EXPORT` + `OWNER-RAPPORTO` | parziale: audit broker (`…broker-uia-design.md:78`) |

### Inferences
- Le priorità sono mie: pesano «archivio mai cancellato» (promessa del prodotto), «owner autista» (uso in cabina) e «modello sostituibile» (serve gate di regressione e failover).

### Gaps
- Non ho cercato: integrazioni Wear OS, norme UE/IT sull'uso alla guida, harness .NET per eval, supporto Windows di Litestream, backup/DR negli agenti open-source. Restano da verificare prima di scrivere le spec.
