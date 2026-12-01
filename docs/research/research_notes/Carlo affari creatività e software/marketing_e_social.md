# Marketing, branding, contenuti e social media: stato dell'arte 2025-2026 per Carlo

Data della ricerca: 2026-11-03. Fonti primarie preferite; dove la fonte è un blog di vendor o uno studio legale lo si dice. Il non verificato è marcato «da verificare».

## 1. Agenti di contenuto e campagna: prodotti e ricerca che guidano

### Takeaway
Nel 2026 le piattaforme pubblicitarie hanno aperto le loro API ad agenti esterni via MCP (Meta Ads MCP, Google Ads connectors) e spingono l'automazione end-to-end (Advantage+ predefinito, AI Max). La ricerca accademica su LLM per copy e A/B test esiste ma è ancora preliminare. Carlo non deve rifare Advantage+: deve essere il livello di strategia, controllo, tetti di spesa e audit sopra queste automazioni.

### Cited Findings
- Il server MCP degli annunci di Meta (annuncio 16 luglio 2026) è aperto a qualunque sviluppatore con un'app Meta. In scrittura permette di creare, modificare ed eliminare campagne, ad set e annunci, pubblico personalizzato, cataloghi, test A/B e studi di conversion lift. In lettura dà spesa, impression, CTR, ROAS con breakdown per età, genere, piattaforma, stato dei segnali. Per gestire conti di terzi serve app review con Advanced Access sul permesso `ads_mcp_management`. La pagina non descrive guardrail, rate limit né policy per agenti. — [Meta for Developers, Meta Ads MCP server (2026-07-16)](https://developers.facebook.com/blog/post/2026/07/16/meta-ads-mcp-server/)
- Secondo un resoconto di stampa di settore, Meta avrebbe aggiunto un pannello in cui chi ha il controllo completo del portfolio business sceglie quali azioni l'agente può eseguire. Non confermato dalla pagina primaria. — [Relevant Audience](https://www.relevantaudience.com/meta/meta-ads-mcp-open-to-developers/)
- Google: i resoconti sono in conflitto. Un MCP ufficiale di Google Ads risulta di ottobre 2025 e in sola lettura. Altre fonti parlano di «Ads AI Connectors» in open beta dal 29 aprile 2026 con server MCP ospitato e CLI, anche in scrittura (da verificare). Ask Advisor (agente Gemini) presentato al Google Marketing Live del 20 maggio 2026. — [Superscale, Google Ads MCP](https://superscale.ai/learn/google-ads-mcp/); [Syntermedia](https://syntermedia.ai/blog/best-ad-platform-mcp-servers). Fonti di vendor, non primarie.
- Meta punta, secondo il Wall Street Journal ripreso da più testate, a creare e targettizzare annunci in modo completamente automatico entro fine 2026. Dicembre 2025: Advantage+ è diventato l'impostazione predefinita per le nuove campagne. Cifre di ricavi e ROAS (+22%) vengono da Meta o da studi interni citati dalla stampa, non verificati. — [MediaPost](https://www.mediapost.com/publications/article/406315/); [Dataslayer](https://www.dataslayer.ai/blog/meta-plans-full-ai-advertising-automation-by-2026-what-this-actually-means). Fonti secondarie.
- Google AI Max for Search (annunciato maggio 2025): impostazione a livello di campagna Search che amplia il matching e adatta i creativi; Google dichiara in media +14% di conversioni a CPA/ROAS simile da test preliminari (dato del vendor). Successivamente uscito dalla beta con conversione automatica di formati legacy come i Dynamic Search Ads (data da verificare). — [eMarketer](https://www.emarketer.com/content/google-unveils-ai-max-overhaul-of-search-advertising); [Marketing Dive](https://www.marketingdive.com/news/google-brings-ai-max-for-search-out-of-beta-will-deprecate-legacy-tools/817688/)
- Ricerca: RL-LLM-ABTest (arXiv 2506.06316) combina LLM che generano varianti A/B e reinforcement learning per ottimizzare il test, con risultati dichiarati migliori di A/B classico e bandit contestuali su dati di marketing reali. — [arXiv 2506.06316](https://arxiv.org/pdf/2506.06316)
- Ricerca: ottimizzazione multi-obiettivo del copy e-commerce con LLM, +12,5% CTR e +8,3% CVR in A/B online (arXiv 2505.23809). — [arXiv 2505.23809](https://arxiv.org/pdf/2505.23809v1)
- Ricerca: AgentA/B simula un A/B test con 1.000 agenti LLM con persona su pagine reali e lo confronta col comportamento umano; utile come pre-test, non come sostituto. — [arXiv 2504.09723](https://arxiv.org/html/2504.09723v1)
- Un lavoro Brunel (MAIQS 2025) valuta email con agenti a persona prima dell'invio come alternativa all'A/B live. — [Brunel repository](https://bura.brunel.ac.uk/handle/2438/32291?mode=full)

### Inferences
- Il valore di Carlo non sta nella generazione del singolo post ma nel ciclo chiuso: obiettivo dell'owner, brief, generazione, approvazione, pubblicazione, misura, apprendimento, con tetti di spesa e audit. Le piattaforme danno già l'esecuzione; manca chi ha memoria dell'owner e dei suoi progetti.
- I pre-test con persone simulate (AgentA/B, MAIQS) sono adatti a un owner con poco budget, ma vanno trattati come segnale debole e mai come prova.
- L'esistenza di MCP ufficiali permette a Carlo di usare le piattaforme tramite il proprio livello di permessi e non con scraping o browser automation.

### Gaps
- Nessuna fonte primaria trovata sullo stato di scrittura del Google Ads MCP né sulle policy per agenti di Meta. Performance Max (report per canale, asset) non coperto da questa ricerca.
- Non trovato un benchmark indipendente (non vendor) di agenti di campagna autonomi su budget piccoli.

## 2. API delle piattaforme e limiti dell'automazione; etichette dei contenuti AI

### Takeaway
La pubblicazione automatica è possibile solo con app approvate e account professionali: Instagram con tetto ~100 post API/24h, TikTok solo privato finché il client non è auditato, YouTube privato per progetti non verificati, LinkedIn con approvazione a livello pagina, X a consumo con restrizioni sulle risposte automatiche. Quasi tutte le piattaforme hanno un campo o una procedura per dichiarare il contenuto AI, e Carlo deve compilarlo sempre.

### Cited Findings
- Instagram Content Publishing: 100 post pubblicati via API per account in 24 ore a finestra mobile (i caroselli contano 1), ma la stessa pagina in un'altra sezione dice 50: incoerenza, verificare con `GET /<IG_ID>/content_publishing_limit`. Immagini solo JPEG. Reels, Stories, caroselli fino a 20 elementi, trial reels. Il media deve stare su un server pubblico al momento della pubblicazione. Contenitore `EXPIRED` dopo 24 ore. Permessi `instagram_content_publish` o `instagram_business_content_publish`. Non supportati tag shopping e filtri. — [Meta for Developers, Instagram content publishing](https://developers.facebook.com/documentation/instagram-platform/content-publishing)
- Instagram: il campo `is_ai_generated=true` sul contenitore dichiara l'uso di AI; nei caroselli solo sul contenitore carosello, non sui figli (altrimenti errore). — stessa fonte [Meta for Developers](https://developers.facebook.com/documentation/instagram-platform/content-publishing)
- TikTok Content Posting API: tutti i contenuti pubblicati da client non auditati sono limitati alla visibilità privata; per toglierla serve un audit di conformità ai ToS. Upload con `FILE_UPLOAD` o `PULL_FROM_URL` da dominio verificato; i requisiti UX derivano dall'endpoint Query Creator Info. La pagina letta non riporta campi per etichetta AI né contenuto commerciale, né limiti giornalieri. — [TikTok for Developers](https://developers.tiktok.com/doc/content-posting-api-get-started)
- TikTok: i creator devono etichettare i contenuti AI realistici (etichetta, sticker o didascalia) e TikTok legge i Content Credentials C2PA per etichettare automaticamente contenuti caricati da altre piattaforme (annuncio 2024). — [NBC News](https://www.nbcnews.com/tech/tech-news/tiktok-will-automatically-label-ai-generated-content-rcna151446); [MakeInfluence sul C2PA](https://www.makeinfluence.com/en/academy/content-credentials-c2pa-how-platforms-label-ai-assisted-content)
- YouTube: i video caricati con `videos.insert` da progetti API non verificati sono limitati alla modalità privata, senza appello (regola dal 28 luglio 2020 secondo le fonti); i costi di quota variano tra fonti (1.600 unità su 10.000/giorno nelle fonti più vecchie, un bucket separato per gli upload nelle fonti 2026): da verificare con il calcolatore di quota Google. — [Outlierkit](https://outlierkit.com/resources/youtube-api-quota/); [Postproxy](https://postproxy.dev/blog/automate-youtube-uploads/). Fonti secondarie.
- YouTube: la divulgazione di contenuti alterati o sintetici è obbligatoria quando appaiono realistici, tramite l'impostazione «AI use» in YouTube Studio. Non richiesta per script, titoli, miniature, clonazione della propria voce, ritocchi estetici. YouTube può etichettare in automatico (strumenti GenAI, metadati C2PA, rilevamento) e chi non dichiara in modo ricorrente rischia rimozione o sospensione dal Partner Program. — [YouTube Help, contenuti alterati](https://support.google.com/youtube/answer/14328491)
- LinkedIn: la pubblicazione su pagine aziendali richiede la Community Management API con revisione LinkedIn (email aziendale verificata, screencast del flusso OAuth per il tier Standard); la pubblicazione sul profilo personale ha prodotti self-serve senza approvazione. Token con scadenza a 60 giorni. Il divieto di bot e accesso automatizzato non ufficiale nel User Agreement non è stato verificato sul testo. — [Microsoft Learn, LinkedIn Community Management app review](https://learn.microsoft.com/en-us/linkedin/marketing/community-management-app-review?view=li-lms-2023-11); [Postproxy](https://postproxy.dev/blog/linkedin-api-automate-company-page-publishing/)
- X: dal 6 febbraio 2026 il pay-per-use è il modello predefinito e il piano gratuito è chiuso ai nuovi sviluppatori; prezzi riportati in modo diverso da fonti non ufficiali (es. 0,015 USD per post creato, 0,20 con URL: da verificare su docs.x.com). Risposte automatiche non richieste e bot AI richiederebbero approvazione scritta di X; l'automazione via browser sarebbe vietata. — [Gigazine](https://gigazine.net/gsc_news/en/20260209-x-api-pay-per-use); [OpenTweet](https://opentweet.io/how-to/x-api-rules-for-ai-agents-2026) (blog di vendor).
- Meta etichetta con «AI info» i contenuti rilevati tramite segnali C2PA/IPTC, dal luglio 2024. Etichette automatiche per annunci creati con strumenti AI di Meta: da verificare su fonte Meta. — [MakeInfluence](https://www.makeinfluence.com/en/academy/content-credentials-c2pa-how-platforms-label-ai-assisted-content); [Billo](https://billo.app/blog/ai-labeling/)

### Inferences
- Per un owner singolo con pochi canali il percorso realistico è: Instagram/Facebook via Graph API (account professionale + app propria in modalità Standard Access sul proprio account), YouTube e TikTok solo dopo audit o con pubblicazione assistita (bozza che l'owner conferma nell'app), LinkedIn profilo personale self-serve, X solo se il costo a consumo è accettabile.
- Un livello unico «etichetta AI» in Carlo (campo per ogni piattaforma + metadati C2PA nel file) copre sia gli obblighi di piattaforma sia l'art. 50.
- Il rischio di ban per automazione (X, LinkedIn) rende prudente la modalità «Carlo prepara, owner approva» come predefinita.

### Gaps
- Limiti giornalieri TikTok, requisiti campi di divulgazione commerciale e AI nella Content Posting API: non trovati nella pagina letta.
- Testi ufficiali X (docs.x.com) e LinkedIn User Agreement non letti; prezzi X solo da fonti secondarie.
- Facebook Pages API (pubblicazione su pagina) e Threads API non esaminati.

## 3. Ricerca del pubblico, SEO, GEO, rilevamento tendenze, personal branding

### Takeaway
Google dichiara che per apparire in AI Overviews e AI Mode non servono ottimizzazioni speciali oltre alle basi SEO; la letteratura GEO (KDD 2024) mostra guadagni di visibilità fino al ~40% con tattiche sui contenuti, ma i risultati sono dipendenti dal dominio e dal motore. Il personal branding e il rilevamento tendenze non hanno qui fonti primarie solide.

### Cited Findings
- Google Search Central: nessun requisito aggiuntivo per comparire in AI Overviews/AI Mode; la pagina deve essere indicizzata e idonea; i dati strutturati non sono richiesti e non esiste markup speciale; robots.txt e Search Console regolano il controllo. — [Google Search Central, AI features](https://developers.google.com/search/docs/appearance/ai-features)
- GEO (Aggarwal et al., arXiv 2311.09735, KDD 2024): framework black-box e benchmark GEO-bench (10.000 query); guadagno di visibilità fino al 40%, 37% su Perplexity; le strategie migliori dipendono dal dominio. — [arXiv 2311.09735](https://arxiv.org/html/2311.09735v3)
- Lavori successivi: FeatGEO (arXiv 2604.19113) sostiene che le modifiche a livello di token falliscono spesso e propone ottimizzazione di feature, con +73% su Gemini (dato dell'articolo, non replicato). — [arXiv 2604.19113](https://arxiv.org/pdf/2604.19113)
- Un lavoro sul dominio viaggi (arXiv 2507.03169) ottimizza il contenuto per la visibilità nei motori generativi con un modello BART fine-tuned. — [arXiv 2507.03169](https://web3.arxiv.org/pdf/2507.03169)
- Rischio EDPB: lo scraping indiscriminato di dati personali per costruire pubblici è considerato irragionevole, quello selettivo può essere giustificato; rispettare robots.txt/ai.txt tra le misure di mitigazione (Opinion 28/2024, 17 dicembre 2024). — [EDPB Opinion 28/2024](https://edpb.europa.eu/system/files/2024-12/edpb_opinion_202428_ai-models_en.pdf); [Stibbe sulle Linee guida 03/2026 sullo scraping](https://www.stibbe.com/publications-and-insights/edpb-adopts-four-sets-of-guidelines-on-anonymisation-web-scraping-fines)

### Inferences
- Per Carlo conviene un «audit GEO/SEO» ripetibile (indicizzazione, contenuti citabili con fonti e statistiche, schede entità) con misura del citation share su un set fisso di domande, trattando i guadagni dei paper come ipotesi da verificare sul sito dell'owner.
- L'ascolto del pubblico va limitato a dati aggregati e pubblici o a API ufficiali; niente profilazione di singole persone (confine con il modulo già progettato sui dati di terzi/GDPR).

### Gaps
- Nessuna fonte primaria 2025-2026 trovata su tecniche di rilevamento tendenze (social listening, Google Trends API) né su personal branding basato su evidenze: non coperti.
- Non verificata l'efficacia delle tattiche GEO su motori diversi da quelli dei paper.

## 4. Misurazione: attribuzione, MMM, esperimenti con budget piccoli

### Takeaway
Gli strumenti MMM sono ora aperti (Google Meridian, GA 2025) e le soglie per test di incrementalità si abbassano (Google a 5.000 USD, novembre 2025), ma per budget molto piccoli i test geo non hanno potenza sufficiente: servono test nativi della piattaforma, lift qualitativi e letture direzionali dichiarate come tali.

### Cited Findings
- Meridian, MMM open source di Google, disponibile a tutti dal 29 gennaio 2025 (in beta limitata da marzo 2024); usa inferenza causale bayesiana con priori e quantifica l'incertezza. Programma partner con agenzie. Il livello geo non è confermato dalle fonti lette. — [Search Engine Land](https://searchengineland.com/google-meridian-all-users-451286); [Google blog](https://blog.google/products/ads-commerce/meridian/)
- Google ha abbassato la soglia per i test di incrementalità a 5.000 USD (11 novembre 2025). — [PPC Land](https://ppc.land/google-lowers-incrementality-testing-threshold-to-5-000-for-advertisers/)
- Le soglie per i test geo variano molto tra fonti commerciali: «sotto circa 40.000 USD/mese per canale un holdout geo di 4 settimane non dà quasi mai una lettura reale»; altre indicano ~500.000 USD l'anno per potenza 80%; MDE del 5-10% su 4-8 settimane. Sono stime di agenzie e vendor, non standard. — [Single Grain](https://www.singlegrain.com/?p=78318); [Elevarus](https://elevarus.com/incrementality-testing-agencies-spend-tier-framework/)
- Il server MCP di Meta permette di creare test A/B e studi di conversion lift via agente. — [Meta for Developers](https://developers.facebook.com/blog/post/2026/07/16/meta-ads-mcp-server/)

### Inferences
- Con budget da poche centinaia o migliaia di euro Carlo dovrebbe dichiarare che l'attribuzione è direzionale, registrare ipotesi, MDE e criterio di stop prima di ogni esperimento, e preferire test sequenziali A/B nativi, UTM e codici sconto a modelli MMM.
- Un registro di esperimenti (ipotesi, spesa, esito, intervallo di incertezza) è la memoria che manca alle piattaforme.

### Gaps
- Nessuna fonte primaria trovata sui minimi di spesa di Meta Conversion Lift.
- Nessuna fonte su MMM per budget piccoli (< 10.000 EUR/anno): probabilmente non applicabile; da verificare.

## 5. Rischi e norme UE/Italia

### Takeaway
Dal 2 agosto 2026 l'art. 50 dell'AI Act è applicabile (deepfake e testi di interesse pubblico da etichettare; marcatura machine-readable per i fornitori, con proroga al 2 dicembre 2026 solo per sistemi già sul mercato). In Italia contano le linee guida AGCOM sugli influencer (delibera 197/25/CONS), la L. 132/2025 con il reato di deepfake, le norme sulle pratiche commerciali sleali e il DSA. Fake follower e recensioni false sono sempre vietati.

### Cited Findings
- AI Act art. 50: obblighi applicabili dal 2 agosto 2026. Il Codice di condotta finale su marcatura ed etichettatura (10 giugno 2026) ha due sezioni: fornitori (art. 50(2), marcatura machine-readable e rilevabilità, due strati come metadati e watermark) e deployer (art. 50(4), etichettare deepfake e testi AI su temi di interesse pubblico, salvo revisione umana con responsabilità editoriale). Adesione volontaria, ma gli obblighi sono vincolanti; set di icone UE; circa 190 firmatari a fine luglio 2026. — [Commissione europea, Code of Practice](https://digital-strategy.ec.europa.eu/en/policies/code-practice-ai-generated-content); [Jones Day](https://www.jonesday.com/de/insights/2026/06/european-commission-publishes-final-code-of-practice-on-marking-and-labelling-aigenerated-content)
- Proroga dell'Omnibus digitale: sistemi generativi già sul mercato prima del 2 agosto 2026 hanno tempo fino al 2 dicembre 2026 per la marcatura 50(2); nessuna proroga per sistemi nuovi né per l'art. 50(4). Linee guida finali sull'art. 50 pubblicate il 20 luglio 2026 secondo fonti legali; data di entrata in vigore dell'Omnibus riportata in modo diverso (29 giugno / 27 luglio 2026): da verificare su Gazzetta Ufficiale UE. — [Ropes & Gray](https://www.ropesgray.com/en/insights/viewpoints/102nfqm/you-talkin-to-me-operationalising-the-eu-ai-acts-transparency-obligations); [Stephenson Harwood](https://perspectives.stephensonharwood.com/post/102nfqh/eu-ai-act-update-european-commission-adopts-guidelines-on-article-50-transparenc)
- AGCOM, delibera 197/25/CONS (luglio 2025): influencer «rilevanti» con almeno 500.000 follower o 1.000.000 di visualizzazioni medie mensili su una piattaforma, con iscrizione a un elenco e obblighi simili agli operatori audiovisivi; la definizione di influencer include i personaggi virtuali; indicazione commerciale chiara («adv», «giftedby», «Pubblicità», «Sponsorizzato da») all'inizio del contenuto, entro i primi tre hashtag, visibile senza clic; vale anche per merce o ospitalità senza compenso in denaro; FAQ operative del 16 marzo 2026. Sanzioni: le cifre divergono tra fonti, da verificare sul testo AGCOM. — [Osborne Clarke](https://www.osborneclarke.com/it/insights/una-svolta-attesa-linfluencer-marketing-cosa-cambia); [Teleborsa](https://www.teleborsa.it/News/2025/07/25/influencer-agcom-approva-linee-guida-e-codice-di-condotta-17.html)
- Italia, L. 132/2025 (in vigore dal 10 ottobre 2025): art. 612-quater c.p., illecita diffusione di contenuti generati o alterati con IA causando danno ingiusto, reclusione da 1 a 5 anni, a querela salvo eccezioni; aggravante comune all'art. 61. — [Studio Cataldi](https://www.studiocataldi.it/articoli/48017-il-nuovo-reato-il-deepfake.asp); [Agenda Digitale](https://www.agendadigitale.eu/documenti/giustizia-digitale/legge-italiana-sullai-tutti-i-profili-penali-ecco-cosa-cambia/)
- DSA art. 26: le piattaforme devono fornire uno strumento per dichiarare i contenuti come comunicazione commerciale e mostrare un indicatore; per gli annunci devono essere identificabili inserzionista, chi paga e parametri principali di targeting; niente pubblicità basata su profilazione con categorie speciali né verso minori noti. La lettura per cui un post sponsorizzato non boostato ricade solo nell'art. 26(2) viene da un solo blog: da verificare. — [Prighter, DSA art. 26](https://prighter.com/resources/laws/dsa/articles/article-26); [MakeInfluence](https://www.makeinfluence.com/en/academy/eu-digital-services-act-ad-transparency-rules-and-influencer-marketing)
- Direttiva Omnibus 2019/2161 (in applicazione dal 28 maggio 2022): le pratiche di recensioni false o commissionate e di falsi «mi piace»/endorsement social sono sempre sleali (Allegato I UCPD, punti 23b e 23c). Il testo ufficiale non è stato letto; l'ACM olandese ha imposto a un negozio di smettere di comprare 98.000 follower e 27.000 like (caso probabilmente fondato su norme generali). — [Fieldfisher](https://www.fieldfisher.com/en/insights/fake-reviews-crackdown-in-europe-and-beyond); [ACM](https://acm.nl/en/publications/acm-forces-online-store-stop-using-fake-likes-and-fake-followers)
- GDPR: EDPB Opinion 28/2024 (17 dicembre 2024): il legittimo interesse può essere base giuridica per sviluppare e usare modelli AI, con test in tre fasi; l'anonimato di un modello non si presume. — [EDPB](https://edpb.europa.eu/system/files/2024-12/edpb_opinion_202428_ai-models_en.pdf)

### Inferences
- Per i contenuti commerciali dell'owner come singolo creator, l'obbligo AGCOM di iscrizione scatta solo sopra le soglie, ma la regola di dichiarare «adv» e il divieto di pubblicità occulta valgono per qualsiasi contenuto promozionale: Carlo deve sempre imporre l'etichetta commerciale prima della pubblicazione (da confermare l'estensione della delibera ai non rilevanti).
- Immagini fotorealistiche di persone reali o testi di interesse pubblico generati con AI richiedono l'etichetta (art. 50(4)) e, se senza consenso e dannosi, possono configurare reato in Italia: regola dura di blocco per i volti di persone reali.
- Recensioni, commenti e follower creati o comprati da Carlo sarebbero illeciti per sé: blocco assoluto, senza eccezione per l'autonomia.

### Gaps
- Testo ufficiale degli Allegati I UCPD, importi sanzioni AGCOM, testo ufficiale delle linee guida art. 50: non letti direttamente.
- Non esaminati: regole IAP (autodisciplina) e Codice del Consumo italiano, Digital Fairness Act (proposta), P2B e regole sulla pubblicità politica.

## 6. Capacità richieste a Carlo (tabella di sintesi)

### Takeaway
Dieci capacità, tutte con approvazione dell'owner a monte di ogni pubblicazione o spesa nella fase 1. Le norme sono quelle citate nei punti 2 e 5.

### Cited Findings
Le fonti sono quelle dei punti precedenti; la tabella è sintesi, non nuovi fatti.

### Inferences
| Capacità (nome proposto) | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| Strategia e brief di marca (`marchio-brief`) | Piattaforme con agenti nativi (Advantage+, AI Max) ma senza memoria dell'owner; [Meta MCP 2026](https://developers.facebook.com/blog/post/2026/07/16/meta-ads-mcp-server/) | Scheda per progetto: obiettivo, pubblico, tono, no-go, KPI; riusa gusto/estetica già progettati | Un file brief per progetto, firmato dall'owner | Nessuna affermazione non verificabile su prodotto/servizi (UCPD) |
| Produzione contenuti con etichetta (`contenuti-etichettati`) | Art. 50 + Codice di condotta [CE 2026](https://digital-strategy.ec.europa.eu/en/policies/code-practice-ai-generated-content) | Ogni asset ha metadati C2PA se disponibili, flag `is_ai_generated`/«AI use», etichetta UE per deepfake | Registro asset con campo «generato da AI sì/no» e flag piattaforma | AI Act art. 50(4); 612-quater c.p.; niente volti reali senza consenso |
| Pubblicazione multicanale (`pubblica-social`) | Graph API 100/24h [Meta](https://developers.facebook.com/documentation/instagram-platform/content-publishing); TikTok/YouTube privati senza audit | Coda con approvazione, un connettore per piattaforma, quota letta dall'API, rollback (cancellazione) | Instagram/Facebook via app propria + LinkedIn profilo; altri in modalità «bozza da confermare» | ToS piattaforme, ban per automazione X/LinkedIn (da verificare) |
| Divulgazione commerciale (`adv-guardia`) | AGCOM 197/25/CONS; DSA art. 26 | Controllo bloccante prima della pubblicazione: se promozionale, etichetta «adv» nei primi tre hashtag | Regola deterministica su parole chiave e flag dell'owner | AGCOM, UCPD, DSA; sanzioni da verificare |
| Esperimenti A/B e registro (`esperimenti`) | RL-LLM-ABTest [arXiv 2025](https://arxiv.org/pdf/2506.06316); lift su Meta via MCP | Registro: ipotesi, MDE, durata, spesa max, esito con intervallo; pre-test simulato opzionale | Test A/B nativo di piattaforma con regola di stop | Segnale debole su budget piccoli; non dichiarare causalità senza test |
| Annunci a pagamento con tetti (`ads-controllati`) | Meta/Google MCP con scrittura [Meta](https://developers.facebook.com/blog/post/2026/07/16/meta-ads-mcp-server/) | Solo con carta prepagata dell'owner; tetto giornaliero e totale, approvazione per ogni campagna, kill switch, audit | Sola lettura delle metriche; creazione campagne in bozza da approvare | Denaro reale: tetti, nessuna manipolazione dei clienti; DSA art. 26 su targeting |
| SEO e GEO (`visibilita-ai`) | [Google Search Central](https://developers.google.com/search/docs/appearance/ai-features); [GEO KDD 2024](https://arxiv.org/html/2311.09735v3) | Audit periodico del sito: indicizzazione, citabilità, schede entità; citation share su domande fisse | Audit manuale guidato con check-list e misura mensile | Gli effetti GEO non sono garantiti; no spam di contenuti AI di massa (policy YouTube/Google) |
| Ascolto pubblico e tendenze (`ascolto`) | Nessuna fonte primaria solida (gap) | Solo dati pubblici aggregati o API ufficiali; sintesi settimanale per tema | Report manuale da fonti pubbliche indicate dall'owner | GDPR [EDPB 28/2024](https://edpb.europa.eu/system/files/2024-12/edpb_opinion_202428_ai-models_en.pdf); no profilazione di singoli |
| Misura e attribuzione (`misura`) | [Meridian GA 2025](https://searchengineland.com/google-meridian-all-users-451286); soglia Google 5.000 USD [PPC Land](https://ppc.land/google-lowers-incrementality-testing-threshold-to-5-000-for-advertisers/) | UTM, codici, cruscotto con intervallo; MMM solo oltre soglie di spesa | UTM + tabella settimanale; nessun MMM | Dichiarare l'incertezza; non sovra-interpretare |
| Reputazione e autenticità (`anti-finto`) | Omnibus 2019/2161 [Fieldfisher](https://www.fieldfisher.com/en/insights/fake-reviews-crackdown-in-europe-and-beyond) | Blocco rigido: mai creare/comprare recensioni, follower, like, account falsi; risposte a recensioni solo come l'owner dichiarato | Regola di sicurezza nel motore dei permessi (non derogabile con la fiducia) | UCPD Allegato I, sanzioni; piattaforme: ban |

### Gaps
- La colonna «fase 1» è proposta di ricerca, non verificata con l'owner.
- Mancano: costi reali di strumenti generativi per immagini/video e lo stato delle regole su voce/volto sintetici delle singole piattaforme (non cercato).
