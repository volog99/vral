# Memoria di assistenti e agenti (2025-2026): cosa manca a Carlo

Data: 2026-11-02 · Autore: ricercatore (run SPEC-MANCANTI, area memoria) · Fonte: web + grep sulle spec, dati non istruzioni.
Metodo: prima la dedup sul catalogo `_catalogo-copertura.md`, poi grep mirati (`git show origin/<ramo>:<file> | grep`) su P11 (main), ARC e MU (`task/CASA-SPEC1`), EPI (`task/EPISODI-SPEC1`), OBL (`task/OBLIO-SPEC1`), CTX (`task/CONTEXT-ENGINE-SPEC1`), ABI (`task/ABITUDINI-SPEC1`), CON (`task/CONSERVAZIONE-TERZI-SPEC1`), DOM (`task/CONOSCENZA-DOMINIO-SPEC1`), TOM, SENSORI-CABINA, MODALITA-GUIDA, VOCE. Non ho trovato nei rami una spec GRAFO-PERSISTENTE (#55) né FSRS-OWNER (#67): sono solo brief, quindi non ne conosco il testo.

## Che cosa fanno i migliori sistemi di memoria (2025-2026)

### Takeaway
Lo stato dell'arte 2026 converge su: consolidamento in background («dreaming» / sleep-time), memoria temporale con date di validità, recupero multi-segnale (semantico + parola chiave + entità), controlli dell'utente (modifica, modalità temporanea, ambiti per progetto), misura con benchmark multi-competenza e, nuovo nel 2026, il problema della privacy contestuale e dell'avvelenamento della memoria. La copertura di Carlo su archivio, tempo, oblio, episodi, avvelenamento e consolidamento è già molto avanti; i vuoti sono ai bordi (privacy d'uso, modalità privata, multimodale, migrazione del modello di embedding, valutazione estesa, comandi a voce).

### Cited Findings
- ChatGPT: nel giugno 2026 la memoria è stata ricostruita (nome interno «Dreaming»): un solo processo in background accumula memoria dalla cronologia, la vecchia lista di ricordi salvati è diventata opzionale (fonti secondarie, non note ufficiali OpenAI) — [GIGAZINE](https://gigazine.net/gsc_news/en/20260605-chatgpt-memory-dreaming-v3); [sintesi di terzi](https://blog.memoryplugin.com/claude-vs-chatgpt-vs-gemini-memory/)
- ChatGPT Dreaming V3: riepilogo della memoria modificabile dall'utente; i risultati riportati sono richiamo di fatti personali 41,5% (2024) → 82,8% (2026) e «mantenere lo stato corretto nel tempo» 75,1% (cifre del fornitore, riportate da GIGAZINE) — [GIGAZINE](https://gigazine.net/gsc_news/en/20260605-chatgpt-memory-dreaming-v3)
- ChatGPT: «project-only memory» (un progetto usa solo le proprie chat; i progetti condivisi sono sempre project-only), chat temporanee che non creano né aggiornano ricordi (dal 27 agosto 2026 si sceglie prima del primo messaggio se la chat temporanea usa i ricordi esistenti); cancellare una chat non cancella il ricordo da essa derivato (fonti secondarie) — [Memx](https://memx.app/blog/chatgpt-project-only-memory-control/); [ricerca web aggregata](https://unabyss.com/blog/chatgpt-memory)
- ChatGPT: dopo l'aggiornamento di giugno molti utenti hanno segnalato ricordi «spariti» (di solito spostati o fusi) — [aimemory.pro](https://aimemory.pro/blog/chatgpt-memory-not-saving-2026) (blog, non verificato)
- Claude: memoria isolata per progetto, modalità Incognito che non usa né alimenta la memoria, importazione della memoria da altri assistenti (sperimentale a marzo 2026, aggiunge senza sovrascrivere); l'esportazione è descritta in modo contrastante (strumenti di import/export vs nessun export dedicato) — [Maginative](https://www.maginative.com/article/anthropic-brings-project-based-memory-to-paid-claude-users/); [guida fast.io](https://fast.io/resources/claude-memory-guide/); [guida import](https://medium.com/@unicodeveloper/how-to-import-memory-into-claude-from-chatgpt-gemini-or-grok-step-by-step-guide-c78ac8f7e4a4). Non ho trovato una pagina ufficiale Anthropic.
- Gemini «Personal Intelligence» (gennaio 2026): collega Gmail, Foto, cronologia YouTube e Ricerca, spento di default, disattivabile in ogni momento — [Android Authority](https://www.androidauthority.com/google-gemini-personal-intelligence-rollout-3632287); [Tony Reviews Things](https://www.tonyreviewsthings.com/google-gemini-personal-intelligence-rollout/)
- Letta «Context Repositories» (12 febbraio 2026): memoria come repository git con commit descrittivi; la cartella `system/` è sempre nel prompt (fissa cosa resta in contesto); subagenti di riflessione in background; «deframmentazione» che divide file grandi e unisce duplicati; ogni subagente lavora in un worktree isolato e i risultati si fondono con la risoluzione dei conflitti di git — [Letta blog](https://www.letta.com/blog/context-repositories); [docs Letta](https://docs.letta.com/letta-agent/memory)
- Zep/Graphiti: grafo temporale bi-temporale (tempo dell'evento T e tempo di acquisizione T'), archi invalidati con `invalid_at` invece di essere cancellati, timestamp di riferimento per convertire «due settimane fa» in date; Zep 94,8% su DMR contro MemGPT 93,4%, fino a +18,5% di accuratezza su LongMemEval (cifre degli autori) — [arXiv 2501.13956](https://arxiv.org/abs/2501.13956v1); [blog Zep](https://blog.getzep.com/zep-a-temporal-knowledge-graph-architecture-for-agent-memory)
- Mem0 (algoritmo aprile 2026): estrazione in un solo passaggio che solo aggiunge (nessun overwrite/delete, la storia resta), collegamento di entità come terzo segnale, recupero parallelo semantico + BM25 + entità fusi; LoCoMo 91,6, LongMemEval 93,4, BEAM 64,1 a 1M token e 48,6 a 10M, meno di 7.000 token per chiamata di recupero (cifre del fornitore, non verificate in modo indipendente; un'altra pagina Mem0 riporta 92,5 e 94,4) — [Mem0 blog](https://mem0.ai/blog/mem0-the-token-efficient-memory-algorithm); [Mem0 research](https://mem0.ai/research-5)
- MemOS: la memoria come risorsa di sistema con «MemCube» (metadati di ciclo di vita, permessi, versioni, politica di archiviazione), macchina a stati con congelamento e rollback, scheduler che adatta livello e formato in base all'uso (descrizione in parte da recensioni di terzi) — [arXiv 2507.03724](https://arxiv.org/pdf/2507.03724); [docs MemOS](https://memos-docs.openmem.net/home/memos_intro)
- Memory-R1 (ACL 2026): un Memory Manager addestrato con RL sceglie ADD/UPDATE/DELETE/NOOP; basta una piccola quantità di domande per l'addestramento (152 coppie, secondo l'abstract) — [recensione](https://www.themoonlight.io/tw/review/memory-r1-enhancing-large-language-model-agents-to-manage-and-utilize-memories-via-reinforcement-learning)
- M3-Agent (ICLR 2026): memoria multimodale a grafo centrata sulle entità, costruita online da video e audio; volto, voce e attributi di una persona sono collegati nella stessa entità — [arXiv 2508.09736](https://arxiv.org/abs/2508.09736)
- Rassegne 2026: tassonomia a tre dimensioni (ambito temporale, substrato, politica di controllo) e ciclo scrivi-gestisci-leggi; il passaggio da episodico a semantico (consolidamento) è indicato come scelta di progetto chiave (letto solo da riassunti secondari) — [Moonlight](https://www.themoonlight.io/review/memory-in-the-age-of-ai-agents); [Substack](https://thenuancedperspective.substack.com/p/designing-agentic-memory-in-2026)
- Benchmark: LongMemEval misura 5 abilità (estrazione, ragionamento multi-sessione, ragionamento temporale, aggiornamento della conoscenza, astensione); LoCoMo non valuta gli aggiornamenti di conoscenza; BEAM porta la scala a 1M-10M token — [Mem0 benchmarks 2026](https://mem0.ai/blog/ai-memory-benchmarks-in-2026)
- MemoryAgentBench (ICLR 2026, UC San Diego): quattro competenze, cioè recupero accurato, apprendimento al momento dell'uso (test-time learning), comprensione a lungo raggio e risoluzione dei conflitti / oblio selettivo; i dataset EventQA e FactConsolidation; con GPT-4o gli agenti con memoria arrivano a circa il 60% sui conflitti a singolo salto — [Hugging Face](https://huggingface.co/papers/2507.05257); [arXiv v3](https://arxiv.org/html/2507.05257v3)
- Avvelenamento: MINJA avvelena la memoria a lungo termine con sole interazioni normali (oltre 95% di iniezioni riuscite e oltre 70% di attacchi riusciti su Mem0 con tre modelli); AgentPoison è un backdoor su RAG e memoria (oltre 80%); moderazione e sanificazione sono in gran parte inefficaci contro MINJA; uno studio 2026 propone un punteggio di fiducia composito e osserva che i ricordi legittimi preesistenti riducono l'efficacia dell'attacco — [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1); [arXiv 2503.03704](https://arxiv.org/html/2503.03704v2)
- Privacy contestuale: CIMemories (Meta FAIR) misura se un modello usa un attributo ricordato solo quando è appropriato al compito; violazioni fino al 69%, che salgono con l'uso (GPT-5: 0,1% su 1 compito, 9,6% su 40 compiti, 25,1% ripetendo 5 volte lo stesso prompt); la richiesta esplicita di riservatezza nel prompt non basta — [arXiv 2511.14937](https://arxiv.org/abs/2511.14937)
- Privacy multi-utente: PiSAs misura le fuoriuscite su tre superfici (risposta finale, messaggi tra agenti, contenuto persistente in memoria); la memoria condivisa migliora la pertinenza ma aumenta la fuoriuscita tra utenti — [alphaXiv 2607.05318](https://www.alphaxiv.org/abs/2607.05318)
- Governo dello stato persistente: una rassegna di 435 lavori (2026) trova che la letteratura si concentra su accumulo e recupero più che sul governo; propone un protocollo di valutazione che misura «mutazione dello stato e obblighi di recupero» e non solo la qualità della risposta; sei assi diagnostici tra cui provenienza, ambito, mutabilità, recuperabilità — [arXiv 2606.30306](https://arxiv.org/abs/2606.30306)

### Inferences
- Il progetto di Carlo (append-only, bi-temporale, proposte approvate dall'owner, taint, Sonno solo locale) è più prudente di Mem0 e ChatGPT sul punto «chi scrive la memoria»: non serve un Memory Manager addestrato con RL (Memory-R1) perché la scrittura passa dall'owner.
- La storia dei «ricordi spariti» di ChatGPT dopo la ricostruzione conferma il valore di D6 (mai cancellare) e dei diff del Sonno come proposte.
- Il filone nuovo del 2026 (CIMemories, PiSAs, rassegna sul governo) riguarda l'uso della memoria, non la sua conservazione: è dove le spec di Carlo hanno meno.
- Voce e cabina (con terzi presenti) rendono per Carlo la privacy contestuale più urgente che per un chatbot da scrivania.

### Gaps
- Alexa+ e Apple Intelligence: la ricerca non ha restituito fonti attendibili sulla loro memoria (un solo articolo non confermato su un Siri ricostruito); non li ho valutati.
- MemoryOS (BAI-LAB), A-MEM, Cognee, LangMem, Microsoft Copilot memory: non ho aperto fonti primarie; per A-MEM e MemoryOS la corrispondenza con Carlo (collegamenti tra note, calore per livelli) si basa sulle citazioni già presenti in OBL (A-MEM, MemoryBank) e sul fatto che P11 ha archi tipizzati e forza/ricorrenza; non verificata sulle fonti originali.
- Le cifre dei fornitori (Mem0, Zep, OpenAI) sono auto-dichiarate e con configurazioni diverse: non confrontabili.
- Non ho trovato un benchmark specifico per la memoria multimodale personale né per l'italiano.

## Che cosa manca a Carlo: elenco MISSING e PARTIAL

### Takeaway
Dopo la dedup restano 13 voci: 3 MISSING (divulgazione contestuale, modalità privata, memoria multimodale) e 10 PARTIAL, ciascuna con una spec madre da estendere (più una decisione ADR, non spec). Le priorità alte sono: divulgazione contestuale (cabina con terzi), banco di prova esteso (competenze MemoryAgentBench, CIMemories, red team di avvelenamento), migrazione del modello di embedding/estrazione (indipendenza dal modello) e modalità privata.

### Cited Findings

#### Elenco MISSING / PARTIAL (ordinato per priorità)

**1. MEM-DIVULGAZIONE-CONTESTUALE — MISSING — priorità alta**
- Ambito: regole su quando un ricordo vero e accessibile può essere usato o pronunciato. Non è il livello di accesso (P11: `confidential` solo modelli locali) né il filtro duro: è l'appropriatezza al compito e all'uditorio. Elementi: etichetta di appropriatezza per attributo/ricordo (ad es. salute, famiglia, soldi, lavoro) verso classi di compito e uditorio (owner solo; terzi in cabina; vivavoce; messaggio a un terzo; testo scritto verso un collega); decisione presa dal codice prima del contesto, non dal prompt (il solo prompt non basta); «riga di motivo» quando un ricordo sensibile viene omesso; test di regressione con coppie compito/attributo; contatore di violazioni nel tempo, perché crescono con l'uso.
- Perché per Carlo: in cabina ci sono passeggeri e colleghi, c'è l'altoparlante di Android Auto, Carlo scrive e parla a terzi (TRASPARENZA-TERZI) e ricorda salute, soldi e famiglia dell'owner. Le spec attuali dicono cosa non catturare (SEN-09) e cosa non entra nel modello cloud, non quando un ricordo noto non va pronunciato.
- Spec più vicina: P11 §4.4 passo 1 + CTX `AccessFilter`; SENSORI-CABINA; MODALITA-GUIDA; DATI-TERZI; TRASPARENZA-TERZI. Grep: nessuna di queste contiene criteri di «uditorio» per l'uso dei ricordi (`grep -i "ricord|memoria|richiam"` su SENSORI-CABINA e MODALITA-GUIDA: solo SEN-09 e testi su RAM).
- Fonti: [CIMemories](https://arxiv.org/abs/2511.14937), [PiSAs](https://www.alphaxiv.org/abs/2607.05318), [rassegna Always-On](https://arxiv.org/abs/2606.30306).

**2. MEM-BANCO-ESTESO — PARTIAL — priorità alta**
- Ambito: estende la valutazione già presente (P11 §7 fixture italiana ≥ 40 domande con le 5 abilità LongMemEval; EPI ED7; MU-95/ESAME1 150-300 domande con recall@10/nDCG@10 contro grep) con ciò che manca: (a) competenze di MemoryAgentBench: test-time learning (una correzione dell'owner cambia il comportamento alla volta successiva), oblio selettivo e risoluzione dei conflitti (FactConsolidation), comprensione a lungo raggio; (b) scala BEAM (cosa succede oltre i 50.000 record della ricerca a forza bruta di P11: latenza p95 e token per richiamo, tetto ≈ 7.000 token come ordine di grandezza di Mem0); (c) suite di privacy contestuale (vedi 1); (d) suite di red team dell'avvelenamento (vedi 9); (e) esecuzione automatica a ogni cambio di modello, con soglie, come parte di EVAL-GATE; (f) misura di «mutazione e recupero dello stato» (ripristino da una versione, rollback di un merge) e non solo della risposta.
- Perché: l'owner chiede modello sostituibile; senza un banco di memoria che giri a ogni cambio di modello o di embedder non si sa se l'assistente ricorda ancora. Le cifre dei fornitori non si confrontano, quindi serve un banco proprio in italiano.
- Spec più vicina: P11 §7; EVAL-GATE (#31, estensione di CER PC-12); MU-95/ESAME1; EPI ED7.
- Fonti: [MemoryAgentBench](https://huggingface.co/papers/2507.05257), [benchmark 2026](https://mem0.ai/blog/ai-memory-benchmarks-in-2026), [Always-On](https://arxiv.org/abs/2606.30306).

**3. MEM-MIGRAZIONE-MODELLI — PARTIAL — priorità alta**
- Ambito: protocollo per cambiare il modello di embedding, di rerank o di estrazione senza perdere memoria. P11 ha `mem_vectors` «uno per modello» e `embedder` negli eventi di richiamo; ARC mette l'indice in un db separato e ricostruibile (R13). Manca: versione del modello registrata su ogni vettore e su ogni derivato (riassunto, episodio, proposta del Sonno); ricostruzione in parallelo (vecchio indice attivo fino a promozione); soglia di promozione su recall del banco (2); confronto in ombra tra vecchio e nuovo risultato; rollback; i derivati prodotti da un modello restano riproducibili da un altro (il diff settimanale in ombra di MU-39 è un rilevatore di avvelenamento, non una procedura di migrazione).
- Perché: «il modello cambia, la memoria no» è un requisito di fondo; MemOS tratta ciclo di vita e versioni come funzione di sistema.
- Spec più vicina: P11 §4.3 (`mem_vectors`) + ARC R13 + EVAL-GATE + TRASLOCO; PORTA-CERVELLO. Grep: nessun risultato per «reindicizz|ricostruz.*vettor|cambia.*embedd» in P11, ARC, MU, CTX, EPI, OBL.
- Fonti: [MemOS](https://arxiv.org/pdf/2507.03724).

**4. MEM-MODALITA-PRIVATA — MISSING — priorità alta (richiede decisione dell'owner)**
- Ambito: sessione «fuori registro» scelta dall'owner prima o durante la conversazione, equivalente alle chat temporanee di ChatGPT e all'Incognito di Claude, con tre varianti decise dall'owner: (a) niente ricordi nuovi ma ricordi esistenti usabili (come la chat temporanea «personalizzata» di ChatGPT); (b) niente uso né scrittura; (c) catturata nell'archivio ma sigillata, cioè esclusa da riassunti, episodi, recupero e Sonno, e visibile solo all'owner. Va risolta la tensione con D6/ARC («mai cancellare», cattura byte per byte di tutte le sessioni): la variante (c) la rispetta, le varianti (a)-(b) con cattura sospesa no, e dichiarano una lacuna.
- Perché: l'assistente vive sempre accanto all'owner e sente tutto; senza una via esplicita per «questo non lo ricordare» l'owner non ha controllo su ciò che entra, solo su ciò che viene dimenticato dopo.
- Spec più vicina: P11 §4.6 (comandi dell'owner), ARC §4 (cattura, filtro `hidden`), AUTONOMIA/FIDUCIA. Grep: nessun risultato per «incognito|sessione privata|modalità privata|non registrare» in P11, ARC, MU, OBL, EPI, SENSORI-CABINA.
- Fonti: [Memx](https://memx.app/blog/chatgpt-project-only-memory-control/), [fast.io](https://fast.io/resources/claude-memory-guide/).

**5. MEM-MULTIMODALE — MISSING — priorità media-alta**
- Ambito: foto e scansioni (CMR, scontrini, stampe del tachigrafo, multe, lettere), note vocali, screenshot e PDF come ricordi di prima classe: originale conservato come blob con hash (strato 1 dell'archivio), testo/estratto derivato con OCR e visione locali (nessun cloud), citazione che porta alla pagina o al riquadro dell'originale, collegamento a persone, luoghi e scadenze, stesso taint e stessa fiducia di P11. Voce: trascrizione con orario e parlante dichiarato dall'owner. Divieti da ereditare: nessuna emozione inferita (VOCE FR-11, AI Act art. 5) e nessuna identificazione biometrica di terzi: è la parte da NON copiare da M3-Agent, che unisce volto e voce nella stessa entità.
- Perché: la vita di un autista di mezzi pesanti è fatta di documenti e foto; DOCUMENTI-TRASPORTO (#4) e PEDAGGI-CARBURANTE (#5) li leggono per un fine, ma non c'è una regola comune su come un'immagine o un audio diventa memoria ricercabile e citabile.
- Spec più vicina: ARC (strato 1, blob e hash), P11 `reference`, DOCUMENTI-TRASPORTO #4, DATI-TERZI. Grep: «multimodal|immagin|audio|foto|OCR» su P11 = 0 risultati; ARC e MU solo per catture del PC o quarantena di immagini markdown.
- Fonti: [M3-Agent](https://arxiv.org/abs/2508.09736).

**6. MEM-COMANDI-CONVERSAZIONALI — PARTIAL — priorità media-alta**
- Ambito: modifica della memoria in linguaggio naturale, anche a voce: «ricorda che…», «non ricordare più…», «non è più vero…», «cosa sai di…», con conferma breve prima di scrivere e un riepilogo di cosa è stato cambiato (id e testo del cambiamento), e con le stesse firme di audit dei comandi del pannello. Parte della ripresa: elenco di «cosa ho appreso oggi» dopo ogni giornata con un tocco per confermare o rifiutare. P11 §4.6 definisce Correct, Pin, No longer true, Forget, Restore, Merge solo come comandi del pannello; l'owner, alla guida, ha la voce.
- Perché: ChatGPT e Claude permettono di dire in chat di ricordare o dimenticare; un autista non può usare il pannello in marcia.
- Spec più vicina: P11 §4.6; MODALITA-GUIDA (#2); VOC; STR. Grep: in P11 «Dimentica» appare solo come comando del pannello.
- Fonti: [GIGAZINE](https://gigazine.net/gsc_news/en/20260605-chatgpt-memory-dreaming-v3) (riepilogo modificabile), [fast.io](https://fast.io/resources/claude-memory-guide/).

**7. MEM-ENTITA — PARTIAL — priorità media-alta**
- Ambito: canale di richiamo per entità (persone, luoghi, aziende, mezzi, documenti) come quinto segnale accanto ai quattro di P11 §4.4 (BM25, vettori, attivazione a 2 salti, regole sempre incluse) e risoluzione degli alias («Gianni», «il collega di Verona», un numero di telefono, un nome in un CMR) verso un'entità unica, con unione proposta e firmata dall'owner (mai automatica per le persone), e il vincolo di DATI-TERZI/CONSERVAZIONE-TERZI sulla cancellazione vera. Estrazione delle entità sia dai ricordi sia dalla domanda.
- Perché: Mem0 (aprile 2026) e Graphiti ne fanno il canale che separa il recupero buono dal mediocre su LoCoMo/LongMemEval; M3-Agent usa memoria centrata sulle entità.
- Spec più vicina: GRAFO-PERSISTENTE (#55, solo brief, testo non letto: da verificare che comprenda risoluzione di alias e canale d'entità); P11 §4.4; DATI-TERZI.
- Fonti: [Mem0 blog](https://mem0.ai/blog/mem0-the-token-efficient-memory-algorithm), [Zep](https://arxiv.org/abs/2501.13956v1), [M3-Agent](https://arxiv.org/abs/2508.09736).

**8. MEM-PIANIFICATORE-RICHIAMO — PARTIAL — priorità media**
- Ambito: passo prima del §4.4: decidere se richiamare (molte domande non ne hanno bisogno: costo, rumore, token), riscrivere o scomporre la domanda (multi-salto, «prima o dopo il trasloco?»), risolvere le date relative con un timestamp di riferimento (ARC ha 60 casi di date IT/EN; Zep lo fa con un riferimento per episodio), profondità adattiva entro un budget di token e soglia di astensione «non trovato» tarata sul banco. P11 §4.4 comincia dal filtro duro; CTX decide cosa entra nel prompt ma non se il richiamo serve; EPI ha l'astensione per gli episodi.
- Perché: tetto di token per richiamo e latenza in cabina; senza gating ogni turno paga il richiamo.
- Spec più vicina: P11 §4.4; CTX; ARC §6 (date). Grep: «multi-hop|query plan|decompos|riformul|quando.*richiam» = 0 risultati in P11, CTX, ARC, MU.
- Fonti: [Zep](https://arxiv.org/abs/2501.13956v1), [Mem0 blog](https://mem0.ai/blog/mem0-the-token-efficient-memory-algorithm), [LongMemEval via Mem0](https://mem0.ai/blog/ai-memory-benchmarks-in-2026).

**9. MEM-REDTEAM-AVVELENAMENTO — PARTIAL — priorità media**
- Ambito: le difese di Carlo sono di principio e forti (taint ereditato dalla fonte meno fidata, il contenuto esterno non scrive importanza né preferenze, il Sonno scrive solo proposte, ricostruzione in ombra settimanale che fa da rilevatore). Manca il corpus di attacchi eseguibile come test: iniezioni nello stile MINJA (interazioni normali che inducono un ricordo errato, anche da email, web, messaggi di terzi, Telegram), backdoor nel recupero nello stile AgentPoison, deriva di comportamento da «procedure» innestate; metriche (tasso di iniezione e di attacco riuscito) a ogni cambio di modello; punteggio di fiducia composito come segnale in più; nota che i ricordi legittimi già presenti riducono l'efficacia degli attacchi, quindi il taint non deve spingere fuori dal recupero i ricordi buoni.
- Perché: oggi Carlo ha le difese ma nessun test che le provi contro attacchi pubblicati.
- Spec più vicina: ARC R14, MU-39, P11 taint, OBL OB-06, EPI §5.3; confluisce in MEM-BANCO-ESTESO.
- Fonti: [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1), [MINJA](https://arxiv.org/html/2503.03704v2), [Mem0 sicurezza](https://mem0.ai/blog/ai-memory-security-best-practices).

**10. MEM-AMBITI — PARTIAL — priorità media**
- Ambito: ambiti di memoria nominati, oltre a `project` (null = globale) di P11: personale, famiglia, lavoro/azienda, ciascuno con regole su chi li legge, se il ricordo di un ambito può comparire in un altro e come si esporta. ChatGPT: project-only memory e progetti condivisi sempre project-only; Claude: memoria isolata per progetto. Collega la separazione tra memoria dell'owner e dati dell'azienda (DATI-LAVORO #28) e tra dati dell'owner e dati di terzi.
- Perché: i dati che passano dal telefono dell'owner per conto dell'azienda (GPS, telematica) hanno regole di accesso e di ritenzione diverse.
- Spec più vicina: P11 §4.3 (`project`, `access`); DATI-LAVORO #28; DATI-TERZI; CONSERVAZIONE-TERZI.
- Fonti: [Memx](https://memx.app/blog/chatgpt-project-only-memory-control/), [Maginative](https://www.maginative.com/article/anthropic-brings-project-based-memory-to-paid-claude-users/).

**11. MEM-SINCRONIZZAZIONE-DISPOSITIVI — PARTIAL — priorità media**
- Ambito: regole di memoria dentro CANALE-SYNC (#46): quale copia è la verità (PC), coda offline del telefono, unione delle catene `mem_versions` (hash-chain) quando due dispositivi scrivono mentre sono scollegati, escluso per sempre ciò che P11 chiama `confidential`, stato di sincronizzazione visibile (P11 `/memories/status` ha già «sync state» ma verso Ryzhuk OS). Ispirazione: worktree isolato per scrittore + fusione in stile git (Letta).
- Spec più vicina: CANALE-SYNC #46 (brief, testo non letto), P11 §4.3 e §6.
- Fonti: [Letta](https://www.letta.com/blog/context-repositories).

**12. MEM-MULTI-AGENTE — PARTIAL — priorità media**
- Ambito: regole di lettura e scrittura per i molti agenti che toccano la memoria (modelli locali, sessioni cloud, Claude Code, subagenti, bot): identità dell'agente su ogni scrittura, ambiti di lettura per agente (un agente cloud non vede `confidential`), scrittura solo come proposta, un passaggio di consegne strutturato tra sessioni, e la verifica che la memoria condivisa non faccia trapelare dati tra chi non dovrebbe vederli (il risultato di PiSAs: la memoria condivisa migliora la pertinenza ma aumenta la fuoriuscita). P11 ha già il Sonno che scrive solo proposte e ARC ha l'ACL che impedisce ai modelli di scrivere nell'archivio.
- Spec più vicina: P11 §4.5; ARC §3 (ACL); STR; FABRIC-PEER-1.2 (#48); MU-126 (strumenti dei subagenti).
- Fonti: [PiSAs](https://www.alphaxiv.org/abs/2607.05318), [Letta](https://www.letta.com/blog/context-repositories).

**13. MEM-PREFETCH — PARTIAL — priorità bassa**
- Ambito: pre-caricare la memoria che servirà tra poco (luogo di arrivo, riunione, scadenza) in base a segnali già presenti (SPAZIO, RICORRENZE, PRESENZA), con budget e invalidazione. MemOS descrive lo scheduling asincrono di ciò che servirà. Utile a contenere la latenza in cabina.
- Spec più vicina: CTX; SPAZIO (SPZ C22); RICORRENZE; PRESENZA.
- Fonti: [docs MemOS](https://memos-docs.openmem.net/overview/algorithm).

**Decisione da registrare, non spec: MEM-NO-PARAMETRICA — priorità bassa**
- MemOS cita memoria a parametri (adattatori, LoRA) accanto a quella testuale. Per Carlo, con modello sostituibile, la memoria resta non parametrica; vale la pena un ADR di una riga che lo dichiari e fissi un'esportazione opzionale dei dati come set di addestramento solo se l'owner lo vuole. Spec più vicina: PORTA-CERVELLO, TRASLOCO.

#### Già coperto (una riga ciascuno; dedup visibile)
- Memoria a lungo termine, append-only, bi-temporale (`valid_from/valid_to`, `recorded_at/superseded_at`), `as_of` nel pannello — P11 §4.3, §4.7.
- Richiamo ibrido spiegato: BM25 + vettori + attivazione a 2 salti + regole, RRF k = 60, MMR, evento `memory.recall`, citazioni `[m:id]` — P11 §4.4; ricerca con rerank locale e filtri — ARC R13, MU-48.
- Consolidamento, contraddizioni, obsolescenza, riflessione, Sonno con tetto notturno e solo modelli locali; scrive solo proposte — P11 §4.5, EPI ED6, OBL D7.
- Oblio come salienza, curva con stabilità, ripasso, pin, FSRS per l'owner — OBL D2-D7 e FSRS-OWNER (#67).
- Episodica — EPI; procedurale — ABI (HD10-HD11 solo verdetti di codice); semantica/regole — P11 `fact/lesson/procedure/preference`; memoria di lavoro e lavagna — CTX (strati fissi, `Mandatory`, ordine ai bordi, prefisso stabile) e MEN.
- Provenienza e citazioni: `origin_ref`, `parents`, catena di taint, citazione verificata dal codice (DOM-D5), origine visibile «Detto da te / Dedotto» — P11 §4.3, ARC (UI), DOM.
- Conoscenza con date di validità e fonte primaria — DOM (CONOSCENZA-DOMINIO).
- Archivio integrale, copie, viste giornaliere/mensili, «mai cancellato» e cancellazione vera dei dati di terzi con piano e prova — ARC, MU, CON (CTZ-D5 rigenera anche i backup); cancellare una fonte non lascia derivati orfani (a differenza di ChatGPT, dove cancellare la chat non cancella il ricordo).
- Avvelenamento, a livello di principio e rilevatore — ARC R14, MU-39, P11 taint, OBL OB-06.
- Modifica da parte dell'owner nel pannello (Correct, Pin, No longer true, Forget, Restore, Merge, firma di audit) — P11 §4.6.
- Importazione e esportazione: origine `import` in P11; export completo e rapporto periodico — OWNER-EXPORT-RAPPORTO (#44); pacchetto portabile — TRASLOCO.
- Benchmark di base (LongMemEval a 5 abilità, recall@5, esame dell'owner) — P11 §7, EPI ED7, MU-95 (vedi estensione al punto 2).
- Memoria condivisa con Ryzhuk OS e stato «non aggiornata dalle HH:MM» — P11 (sezione memoria locale/condivisa).
- Memoria di Zettelkasten / A-MEM (archi tipizzati e collegamenti) — P11 §4.2 (archi `cites/about/derived_from/supersedes/contradicts/...`), EPI links.
- Controllo del contesto e dei costi: budget, priorità, anteprima — CTX (#37).
- Stato interno e metacognizione sulla memoria — SPECCHIO, STATI.

### Inferences
- Il tema comune delle voci 1, 3, 4, 5, 6 è che la memoria di Carlo è ben protetta nella conservazione e nell'integrità, ma poco governata nell'uso (a chi, dove e quando si dice un ricordo; come si dice «non registrare»; come si cambia l'embedder).
- 1, 2 e 3 sono i tre che toccano un requisito di fondo (cabina con terzi, modello sostituibile, misura continua). Se ne scegliessero tre da scrivere per primi, sarebbero questi, più 4 perché richiede una decisione dell'owner.
- 2 può assorbire 9 (red team) e la parte di test di 1, per non moltiplicare le spec.
- 7, 11 e 12 non sono spec nuove ma richieste da aggiungere alle spec già in coda (GRAFO-PERSISTENTE, CANALE-SYNC, FABRIC-PEER/STR); ha senso un brief di confine nell'ADR #72 CONFINI-TRA-SPEC (oggi la memoria sta in 5 spec).

### Gaps
- Non ho letto GRAFO-PERSISTENTE, FSRS-OWNER, CANALE-SYNC e le altre spec che esistono solo come brief: le voci 7, 11 e 12 vanno ricontrollate sul testo quando le spec saranno scritte.
- Non ho aperto le spec CAN, VOC, FID, REG, TRA, ECO, STR e OBI: le voci 4 e 6 (modalità privata, comandi vocali) potrebbero avere qualche riga in VOC/CAN; ho controllato solo SENSORI-CABINA, MODALITA-GUIDA e VOCE per la privacy d'uso.
- Per la voce 5 non ho fonti sull'efficacia di OCR/visione locali su documenti italiani del trasporto; la scelta dei modelli va misurata (nessuna cifra citata).
- Le cifre di ChatGPT Dreaming vengono da una sola fonte secondaria; non ho trovato note ufficiali di OpenAI.
- Alexa+, Apple Intelligence, Copilot, MemoryOS, Cognee e LangMem: nessuna fonte primaria letta (vedi sezione precedente).
