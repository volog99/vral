# Rilevare il nuovo e far crescere memoria e strutture dati di un assistente autonomo (stato dell'arte 2024-2026)

Nota metodologica: ricerca fatta il 2026-11-03 con ricerca web (ca. 20 chiamate). Molte schede sono state lette solo come abstract o snippet di ricerca; dove e' cosi' lo dico. Le cifre dei sistemi (Zep, Mem0, MemoryOS, A-Mem) sono auto-riportate dagli autori, non replicate da terzi. Non ho trovato fonti che misurino in modo diretto "rilevamento del nuovo + crescita dello schema" end-to-end per un assistente personale: il campo e' frammentato in filoni (OOD, category discovery, memoria agentica, schema induction) che qui vanno composti.

## (a) Come si nota che un input/evento/entita'/comportamento "non rientra" in nulla di noto (novelty, OOD, open-world, abstention)

### Takeaway
Non esiste un metodo unico e validato per agenti LLM locali. I segnali utilizzabili a runtime sono tre e vanno combinati: (1) distanza nello spazio di embedding dalla memoria/KB esistente (kNN/PCA, leggero, senza LLM); (2) incertezza del modello (self-consistency / semantic entropy, costosa perche' richiede N campioni); (3) fallimento del match con le categorie note (entity/edge senza tipo corrispondente). I detector leggeri su embedding sono piu' economici e interpretabili dei "giudici" LLM, ma sui testi i falsi positivi restano alti.

### Cited Findings
- Survey su LLM e rilevamento di anomalie/OOD (Findings of NAACL 2025), con reading list pubblica; e' il riferimento generale del filone — [Xu & Ding, arXiv 2409.01980](https://arxiv.org/pdf/2409.01980)
- Survey sull'astensione negli LLM (query, modello, valori umani), pubblicata su TACL 2025: l'astensione e' trattata in generale, non come trigger di novita' per agenti — [Know Your Limits, arXiv 2407.18418](https://arxiv.org/pdf/2407.18418)
- Rilevatore OOD "KB-aligned" per RAG: PCA sugli embedding della knowledge base, punteggio in un sottospazio compatto (scelto per varianza spiegata o ranking t-test), usato come gate sempre acceso; su 16 domini ha prestazioni "competitive", e' piu' veloce, economico e interpretabile dei giudici LLM via prompt (abstract: nessuna cifra precisa ne' misura di latenza) — [Knowing When Not to Answer, arXiv 2508.02296](https://arxiv.org/abs/2508.02296)
- kNN profondo per OOD: punteggio = distanza dal k-esimo vicino in-distribution; non assume distribuzione gaussiana e la soglia si stima solo su dati in-distribution; il semplice nearest-neighbour su feature di un classificatore standard non basta, servono normalizzazione e rappresentazioni compatte — [Deep Nearest Neighbors, arXiv 2204.06507](https://arxiv.org/pdf/2204.06507)
- Applicando kNN, Mahalanobis ed Energy direttamente agli embedding di testo per sicurezza LLM, kNN ha AUROC ragionevole sulla tossicita' ma tutti i metodi hanno FPR@95 inaccettabile (>80%) (riportato nel risultato di ricerca, non verificato sul paper) — da ricerca su [Trust The Typical, arXiv 2602.04581](https://arxiv.org/pdf/2602.04581)
- Semantic entropy (Nature 2024): misura l'incertezza sui significati, raggruppando risposte equivalenti, per individuare confabulazioni; funziona su testo libero senza conoscenza di dominio; costa piu' di una singola risposta e non intercetta errori ripetuti in modo coerente dal modello — [Farquhar et al., PMC](https://pmc.ncbi.nlm.nih.gov/articles/PMC11186750); limiti: [blog OATML](https://oatml.cs.ox.ac.uk/blog/2024/06/19/detecting_hallucinations_2024.html)
- Nel filone intenti (pipeline a due stadi): "open intent detection" separa noto/ignoto, "open intent discovery" raggruppa gli ignoti in categorie coerenti; piattaforma TEXTOIR — sintesi in [NILC, arXiv 2511.05913](https://arxiv.org/abs/2511.05913)
- Graphiti: se per una coppia di entita' non c'e' mapping di tipo d'arco, mantiene il predicato estratto come nome dell'arco (cioe' il "non classificato" non viene scartato ma conservato) — [Graphiti, custom entity and edge types](https://help.getzep.com/graphiti/core-concepts/custom-entity-and-edge-types)

### Inferences
- Per un assistente locale e model-independent il trigger piu' pratico e' ibrido: distanza embedding (kNN su embedding della propria memoria, soglia calibrata sullo storico del proprietario) come filtro economico sempre acceso, poi, solo sui candidati, un controllo LLM (self-consistency o "a quale categoria appartiene? nessuna?") e infine la conferma umana. Questo e' un'inferenza dalle fonti sopra, non una ricetta pubblicata.
- Il "non classificato ma conservato" di Graphiti suggerisce il pattern: mai scartare cio' che non matcha, parcheggiarlo in una coda "non tipizzato" con le prove, e promuoverlo a categoria solo dopo evidenza minima.
- Poiche' il modello e' sostituibile, la soglia di novita' basata su embedding deve essere ricalibrata a ogni cambio di modello di embedding (le distanze non sono confrontabili tra modelli) — inferenza.

### Gaps
- Nessun benchmark trovato che confronti kNN/Mahalanobis/semantic entropy su modelli piccoli locali (7B-class) per il rilevamento di novita' in un agente. Servirebbe una prova interna.
- Non ho trovato lavori specifici su "unknown unknowns" per agenti LLM personali; la ricerca "open-world agent" non ha restituito survey dedicate.
- Prediction-error / surprise come segnale (stile world-model) per agenti LLM: nessuna fonte primaria trovata in questa passata.
- Dei tre numeri su OOD testuale ho solo snippet; il dato FPR@95>80% va verificato sul paper.

## (b1) Classificazione open-world e induzione di tassonomia: proporre classi nuove, fondere/dividere, evitare l'esplosione di categorie

### Takeaway
Il metodo consolidato e' a due stadi: separare gli ignoti dai noti, poi raggruppare gli ignoti (clustering su embedding) e far dare un nome al cluster a un LLM. Gli LLM sono piu' efficaci come "insegnante/etichettatore" di pochi campioni che come classificatore in produzione. Sul controllo dell'esplosione di categorie ho trovato poco di diretto: ci sono evidenze indirette sul livello di astrazione ottimale.

### Cited Findings
- Generalized Category Discovery con LLM nel ciclo ("Loop"): un LLM in un ciclo di active learning nomina cluster scoperti usando campioni vicini al centro; gli autori notano che gli LLM non si applicano direttamente al GCD perche' bisogna raggruppare migliaia di campioni — [An et al., arXiv 2312.10897](https://arxiv.org/pdf/2312.10897)
- LANID (LREC-COLING 2024): l'LLM giudica se coppie di enunciati condividono l'intento; i giudizi servono a fare fine-tuning di un encoder leggero seguito da k-means; motivazione: l'uso diretto dell'LLM e' impraticabile su volumi alti — [LANID, arXiv 2503.23740](https://arxiv.org/html/2503.23740v1)
- NILC: clustering iterativo che raffina centroidi ed embedding delle istanze incerte con aiuto di LLM (non supervisionato e semi-supervisionato) — [NILC, arXiv 2511.05913](https://arxiv.org/abs/2511.05913)
- Chain-of-Layer (CIKM 2024): induzione di tassonomia strato per strato con LLM da pochi esempi, per ridurre le allucinazioni; stato dell'arte dichiarato su 4 benchmark — [Chain-of-Layer, arXiv 2402.07386](https://arxiv.org/pdf/2402.07386)
- Survey sul category discovery (NCD e GCD), settembre 2025 — [arXiv 2509.22542](https://arxiv.org/abs/2509.22542) (solo titolo/abstract letti via snippet)
- Studio su GraphRAG di Microsoft con quattro schemi (semplice, espanso, auto-generato, nessuno): lo schema semplice a 5 classi ha estratto circa il 10% di entita' in piu'; gli autori concludono che esiste un livello di astrazione ottimale: troppo specifico limita il recall, troppo generico perde distinzioni — [Scaffidi et al., TGDK](https://drops.dagstuhl.de/entities/document/10.4230/TGDK.3.2.3) (letto solo via sintesi di ricerca)
- AutoSchemaKG: lo schema e' indotto dall'LLM generando per ogni entita'/evento/relazione almeno tre "frasi concettuali" a diversi livelli di astrazione; applicato a oltre 50 milioni di documenti, 900+ milioni di nodi; allineamento semantico con schemi umani riportato 92% (listing ACL) o 95% (altro listing): versioni diverse non riconciliate — [AutoSchemaKG, arXiv 2505.23628](https://arxiv.org/abs/2505.23628v3)

### Inferences
- Pattern consigliabile (inferenza): ignoto -> coda -> clustering periodico (batch, non per evento) -> proposta di nome da LLM -> soglia di evidenza minima (numero di istanze e di giorni distinti) -> conferma del proprietario -> promozione. L'uso dell'LLM solo per nominare/giudicare pochi campioni e' coerente con LANID e Loop.
- Anti-esplosione: un tetto al numero di categorie per livello e livelli gerarchici di astrazione (idea AutoSchemaKG) piu' fusione periodica di cluster vicini; lo studio TGDK suggerisce che pochi tipi generici battono molti tipi specifici. Le soglie numeriche vanno stabilite per esperimento: nessuna fonte ne fornisce di validate.

### Gaps
- Nessuna fonte primaria su soglie di evidenza minima o regole di merge/split per tassonomie vive in agenti; tutto cio' e' inferenza.
- Nessuna misura di "category explosion" trovata.
- EDC (Extract-Define-Canonicalize): nessuna fonte primaria letta.

## (b2) Evoluzione dello schema/ontologia nella memoria degli agenti (Graphiti/Zep, Cognee, Mem0, LightRAG/GraphRAG, versioning)

### Takeaway
Due famiglie: schema-free (estrazione aperta, tipi emergenti; flessibile ma meno controllabile) e schema-bound con espansione (seed schema + tipi aggiunti; piu' coerente). Il caso piu' utile per un prodotto locale e' quello di Graphiti: tipi custom opzionali, aggiungibili in episodi nuovi senza rompere i nodi esistenti, con storia bitemporale per non perdere mai i fatti vecchi.

### Cited Findings
- Zep/Graphiti: grafo temporale bitemporale (tempo dell'evento vs tempo di ingestione), tre sottografi (episodi, entita' semantiche, comunita'); risoluzione di entita' con embedding 1024-dim + ricerca full-text + decisione LLM sul duplicato; l'LLM confronta i nuovi archi con quelli esistenti e, se in contraddizione temporale, imposta la fine di validita' dell'arco vecchio (il nuovo vince); le ontologie di dominio sono dichiarate lavoro futuro nel paper originale — [Zep, arXiv 2501.13956](https://arxiv.org/html/2501.13956v1)
- Zep, risultati auto-riportati: DMR 94.8% vs MemGPT 93.4% (gpt-4-turbo); LongMemEval 63.8% vs 55.4% full-context (gpt-4o-mini) con latenza 3,20 s vs 31,3 s e contesto 1,6k vs 115k token; guadagni "15,2% e 18,5%" sono relativi (8,4 e 11 punti assoluti) — [Zep, arXiv 2501.13956](https://arxiv.org/html/2501.13956v1)
- Graphiti (documentazione, successiva al paper): tipi di entita' e di arco custom come modelli Pydantic con attributi opzionali; si possono aggiungere attributi a tipi esistenti senza rompere i nodi; si possono introdurre tipi in nuovi episodi anche se i vecchi non ne avevano, e i nodi vecchi "continuano a funzionare senza essere classificati"; per tipizzare retroattivamente bisogna re-ingerire in un nuovo grafo — [Graphiti custom types](https://help.getzep.com/graphiti/core-concepts/custom-entity-and-edge-types)
- Mem0: estrae, consolida e recupera informazioni salienti dalle conversazioni; su LOCOMO riporta +26% relativo (LLM-as-judge) su OpenAI memory, p95 di latenza -91% e oltre -90% di token rispetto al full-context; la variante a grafo +~2% — [Mem0, arXiv 2504.19413](https://arxiv.org/abs/2504.19413) (solo abstract; le operazioni ADD/UPDATE/DELETE/NOOP non verificate qui)
- Youtu-GraphRAG: estrazione vincolata da uno schema seed (tipi di entita', relazioni, attributi) "espanso continuamente" per domini nuovi; fino a 90,71% di risparmio di token e +16,62% di accuratezza sui 6 benchmark (abstract; il meccanismo di espansione non e' descritto nell'abstract) — [Youtu-GraphRAG, arXiv 2508.19855](https://arxiv.org/abs/2508.19855)
- LightRAG: estrazione di entita'/relazioni con requisiti predefiniti minimi, informazione salvata come descrizioni (fonte secondaria) — [Unique AI docs](https://docs.unique.ai/administrators/research/rag-evaluations/graph-based-rag-research/lightrag); Neo4j GraphRAG offre modalita' "FREE" (nessuno schema) accanto a estrazione automatica e schema dell'utente — [Neo4j blog](https://neo4j.com/blog/developer/unleashing-the-power-of-schema/)
- Cognee: post-elaborazione "memify" che pota nodi obsoleti, rafforza connessioni frequenti, ripesa archi dai segnali d'uso e aggiunge fatti derivati (aggiornamento incrementale senza ricostruire); ontologie RDF/XML come grounding esterno; API v1.0 remember/recall/improve/forget — [Cognee memify](https://www.cognee.ai/blog/cognee-news/product-update-memify), [Cognee overview](https://docs.cognee.ai/core-concepts/overview), sintesi via [Memgraph](https://memgraph.com/blog/from-rag-to-graphs-cognee-ai-memory)

### Inferences
- Pattern pronto per un prodotto locale (inferenza): schema "a strati" con colonna/attributo generico (JSON "extra") per tutto cio' che non ha ancora un campo; promozione di un attributo ricorrente a colonna/tipo tramite migrazione additiva e versionata (mai distruttiva); i dati vecchi restano validi "senza tipo" come in Graphiti; la retro-tipizzazione e' un job separato.
- Il modello bitemporale (valido da/a + registrato il) e' l'unica tecnica trovata che rende reversibili le correzioni: invalida invece di cancellare. Compatibile con la regola del progetto "archivio integrale mai cancellato".
- Il risolutore di entita' di Graphiti usa un LLM come giudice finale: con modello piccolo/sostituibile il rischio di merge errati cresce; servono soglie di similarita' prudenti e conferma per i merge ad alto impatto (inferenza).

### Gaps
- Nessuna fonte su "migrazioni di schema SQL proposte da LLM" con risultati misurati: non trovata in questa passata.
- Politica di versioning degli schemi di knowledge graph in produzione: non documentata nelle fonti lette oltre il comportamento additivo di Graphiti.
- Come Cognee tratti entita' fuori ontologia: non trovato.
- Mem0: dettagli su operazioni di aggiornamento da leggere nel paper completo.

## (c) Apprendimento continuo a livello di memoria (non parametrico): consolidamento, nuovi tipi di memoria, riflessione che crea astrazioni

### Takeaway
Tutti i sistemi principali agiscono in modo non parametrico: nota atomica + link (A-Mem), riflessione periodica che produce memorie astratte (Generative Agents), memoria a livelli con promozione per "calore" (MemoryOS), blocchi auto-editati e agenti "sleep-time" che consolidano in background (Letta). Il consolidamento puo' essere fatto offline, fuori dal percorso critico, adatto a un assistente locale.

### Cited Findings
- A-Mem (NeurIPS 2025): ispirata a Zettelkasten; per ogni nuova memoria genera una nota con descrizione contestuale, keyword e tag e la collega alle memorie passate; una nuova memoria puo' aggiornare descrizioni e attributi delle vecchie (evoluzione della memoria); risultati superiori ai baseline su sei modelli (cifre non lette) — [A-Mem, NeurIPS 2025](https://proceedings.neurips.cc/paper_files/paper/2025/hash/19909c36f51abc4856b4560aff3d36d6-Abstract-Conference.html)
- Generative Agents: la riflessione scatta quando la somma delle importanze degli eventi recenti supera una soglia (150 nella loro implementazione); i soli ricordi grezzi non permettono generalizzare; le riflessioni sono memorie piu' astratte nello stesso flusso; l'ablation dichiara che osservazione, pianificazione e riflessione contribuiscono tutte alla credibilita' (cifre dell'ablation non lette) — [Park et al., arXiv 2304.03442](https://arxiv.org/pdf/2304.03442)
- MemoryOS (EMNLP 2025): tre livelli (breve, medio, lungo termine personale); breve->medio per FIFO, medio->lungo quando il "calore" del segmento (frequenza di visita, lunghezza dell'interazione; fonti discordi sui fattori esatti) supera una soglia, estraendo profilo utente e fatti; +49,11% F1 e +46,18% BLEU-1 su LoCoMo con GPT-4o-mini (auto-riportati, via listing) — [MemoryOS, arXiv 2506.06326](https://arxiv.org/abs/2506.06326v1); calore: [README](https://gitee.com/llm_4/MemoryOS), [sintesi](https://papers.lunadong.com/paper/4632)
- Letta/MemGPT: memoria core (blocchi sempre nel contesto, editabili dall'agente), recall (storico ricercabile), archival (store esterno a embedding); sleep-time agents (2025) lavorano in background e consolidano/invalidano record archival (descrizione di terza parte); l'agente v2 MemGPT e' deprecato nella documentazione legacy — [Letta docs](https://docs.letta.com/guides/agents/architectures/memgpt), [legacy](https://docs.letta.com/guides/legacy/memgpt-agents-legacy), sleep-time (secondaria): [traeai](https://learn.traeai.com/t/ai-engineering/phases/14-agent-engineering/08-memory-blocks-sleep-time-compute.html)
- LangMem: tre tipi (semantica, episodica, procedurale); la memoria procedurale si traduce in istruzioni di prompt aggiornate da un ottimizzatore (`create_prompt_optimizer`) a partire da traiettorie; il post di lancio dice che l'episodica non e' ancora ben supportata — [LangMem launch](https://www.langchain.com/blog/langmem-sdk-launch)
- Survey "Memory in the Age of AI Agents" (dicembre 2025): memoria per forme (token-level, parametrica, latente), funzioni (fattuale, esperienziale, di lavoro) e dinamiche (formazione, evoluzione, recupero); sostiene che la divisione breve/lungo termine non basta — [Hu et al., arXiv 2512.13564](https://arxiv.org/pdf/2512.13564) (solo abstract/sintesi)
- Cognee memify: vedi sezione (b2) — consolidamento incrementale con ripesatura da uso.

### Inferences
- Un nuovo "tipo di memoria" (es. un nuovo tipo di nota) puo' essere trattato come caso particolare di categoria ignota: parte come nota libera, e' promossa a tipo quando ricorre. Nessuna fonte lo propone esplicitamente.
- Per un assistente locale, i trigger a soglia (importanza cumulativa, calore) sono deterministici e non richiedono un LLM per decidere *quando* consolidare: buona base per regole nel prodotto invece che nei pesi.
- Il consolidamento "sleep-time" (job notturno) riduce costo e latenza sul percorso utente.

### Gaps
- Non ho letto le cifre di A-Mem ne' l'ablation di Generative Agents; controllare i paper.
- Nessuna misura trovata del drift delle astrazioni prodotte dalla riflessione nel lungo periodo.

## (d) Imparare nuovi comportamenti/reazioni da una singola situazione nuova: CBR, da episodico a procedurale, "prima volta"

### Takeaway
Due vie documentate: libreria di abilita' eseguibili indicizzate per descrizione (Voyager), e "insight" in linguaggio naturale estratti da traiettorie riuscite e fallite (ExpeL); LangMem converte l'esperienza in istruzioni di prompt. Nessuna fonte letta tratta in modo specifico l'apprendimento da *un solo* caso con garanzie di sicurezza.

### Cited Findings
- Voyager: libreria di codice eseguibile (abilita'), ciascuna indicizzata dall'embedding della sua descrizione, aggiunta senza modificare le esistenti, quindi senza oblio catastrofico; con apprendimento iterativo da feedback ambientale e auto-verifica; il paper riporta riuso della libreria in nuovi mondi — [Voyager, NeurIPS 2023](https://nips.cc/virtual/2023/79179); sintesi di terza parte con cifre (63 oggetti unici, 3,3x): [survey 2512.16301](https://arxiv.org/pdf/2512.16301)
- ExpeL: un LLM congelato estrae "insight" (regole/euristiche) da traiettorie riuscite e fallite in un pool persistente; +18% e +12% di successo su ALFWorld e WebShop (cifre da survey 2025, non dal paper originale) — [survey 2512.16301](https://arxiv.org/pdf/2512.16301)
- LangMem procedurale: istruzioni di prompt aggiornate da traiettorie — [LangMem launch](https://www.langchain.com/blog/langmem-sdk-launch)
- Studio empirico "experience-following": output nuovo tende a imitare gli output dei record recuperati con input simile; vedi sezione (e) per l'effetto dannoso — [Xiong et al., arXiv 2505.16067](https://arxiv.org/pdf/2505.16067)

### Inferences
- "Prima volta" (inferenza): registrare l'episodio completo (input, contesto, azione, reazione del proprietario) come caso; al primo incontro simile applicare il caso come *proposta* e non come regola; promuovere a regola procedurale solo dopo conferma (esplicita o reazione positiva ripetuta). Coerente con il rischio di propagazione errori descritto in (e).
- Il formato piu' sicuro per un assistente model-independent e' la regola dichiarativa leggibile e versionata (testo o dato), non il codice generato: Voyager esegue codice, il che richiede sandbox; qui la scelta di progetto va fatta consapevolmente.

### Gaps
- Nessuna fonte primaria letta su CBR classico rivisitato con LLM (2024-2026).
- ExpeL e Voyager: cifre non verificate sui paper originali (solo via survey).

## (e) Modi di fallimento: deriva, avvelenamento tramite input nuovi, categorie spurie, crescita illimitata

### Takeaway
L'evidenza misurata piu' solida e' che la crescita ingenua della memoria propaga errori e che l'avvelenamento via sole interazioni e' praticabile con tassi alti. Contromisure con effetto misurato: aggiunta selettiva e cancellazione combinata (+10% medio assoluto vs crescita ingenua).

### Cited Findings
- Memory management e "experience-following": record con input simile ma output errato vengono replicati e amplificati; se il risultato viene reinserito, l'errore si propaga; esistono record "misaligned" con alta similarita' di input ma bassa utilita' come dimostrazioni; aggiunta selettiva (controllo qualita' prima di salvare) e cancellazione combinata (rimuovere ridondanti per frequenza di recupero e quelli di bassa qualita'/misaligned) danno in media +10% assoluto rispetto alla crescita ingenua; le valutazioni di task futuri possono servire da etichette di qualita' gratuite (ACL 2026) — [Xiong et al., arXiv 2505.16067](https://arxiv.org/pdf/2505.16067) (letto via sintesi di ricerca, non il testo completo)
- MINJA (NeurIPS 2025): un attaccante senza accesso diretto alla memoria inserisce record malevoli solo con query e osservando le risposte (passi "ponte" + prompt indicativo poi accorciato progressivamente); successo di iniezione medio 98,2% e successo di attacco 76,8% (da abstract, versione non specificata); difese suggerite: isolamento della memoria, autenticazione forte, gestione sicura della memoria, filtraggio dei prompt — [MINJA, arXiv 2503.03704](https://arxiv.org/abs/2503.03704)
- Graphiti: "prioritizza sempre le nuove informazioni" nell'invalidazione degli archi: un input ostile piu' recente puo' invalidare un fatto corretto (limite di progetto, dal paper) — [Zep, arXiv 2501.13956](https://arxiv.org/html/2501.13956v1)
- Le soglie di astrazione: schema troppo specifico o troppo generico riduce la qualita' di estrazione — [Scaffidi et al., TGDK](https://drops.dagstuhl.de/entities/document/10.4230/TGDK.3.2.3)
- Semantic entropy non rileva errori coerenti e ripetuti del modello — [blog OATML](https://oatml.cs.ox.ac.uk/blog/2024/06/19/detecting_hallucinations_2024.html)

### Inferences
- Un trigger di novita' diventa vettore di attacco: se "nuovo" implica "crea categoria/regola", un attore esterno (messaggio, email, pagina web) puo' indurre la creazione di strutture. Regola derivata: la provenienza dell'input (proprietario vs terzi) decide se la novita' puo' anche solo entrare nella coda di promozione; solo evidenza di fonte fidata conta per la soglia minima.
- Difese cumulative (inferenza dalle fonti): scrittura selettiva con controllo qualita', tag di provenienza su ogni record, quarantena prima della promozione, cancellazione/invalidazione periodica per bassa utilita', reversibilita' (bitemporale), tetto al numero di categorie, conferma umana per le promozioni.
- Il rischio "spurious category" si riduce con evidenza minima su giorni distinti e fusione periodica di cluster vicini; manca pero' una misura pubblicata.

### Gaps
- Nessun risultato misurato su deriva a lungo termine di ontologie auto-estese.
- Nessun dato misurato sul tasso di categorie spurie in sistemi reali.
- MINJA: non ho letto il paper completo; numeri da abstract, possibili differenze tra versioni.
- Non ho cercato difese specifiche (es. benchmark di poisoning della memoria) oltre a MINJA.
