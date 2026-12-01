# Rendere Carlo bravo negli affari e nel software

Data: 2026-11-03 · Stato: bozza · Autore: Carlo (ricerca)

**In breve, capo:**
1. Le regole sui soldi ci sono già nella spec Economia: carta prepagata, mandati firmati, registro e freno. Manca il mestiere: capire dove si può vendere, scegliere cosa vendere, provarlo in piccolo e trattare.
2. Servono 29 spec: 27 nuove (#119-#145) e 2 che allargano lavori già aperti. Altre 19 capacità sono già coperte da spec scritte o in corso.
3. Le prime da scrivere sono 5: regole delle piattaforme, opportunità ed esperimenti, registro delle provenienze, etichette dei contenuti, banco di prova con misura vera.
4. Nel software e nel design pesa più l'impalcatura attorno al modello che il modello stesso. Per questo vengono prima il cantiere del progetto, la catena dei pacchetti e il controllo della sicurezza.
5. Ogni spesa vera passa dal mandato e dalla carta prepagata col suo saldo. Il punto «tetto nel codice sì o no» va chiarito con te (vedi sotto).

**BLUF.** Per essere il migliore negli affari, Carlo non ha bisogno di un altro sistema di pagamento: la spec Economia (approvata il 2026-11-02) ha già il cancello unico della spesa, i mandati in formato AP2, il registro a partita doppia e i contatori fiscali. Gli mancano i pezzi che le prove sul campo indicano come decisivi:
- **sapere cosa ogni piattaforma permette a un agente**: eBay vieta gli agenti «compra per me» non approvati, Vinted vieta i bot ed Etsy le inserzioni fatte interamente da bot;
- **validare la domanda con segnali veri e non con clienti simulati**;
- **trattare con soglie decise fuori dal modello**, perché nei test l'agente più debole perde senza accorgersene.

Nel software e nel design le leve più forti sono tre:
- l'impalcatura del progetto, cioè stato persistente e spec prima del codice;
- la difesa della catena dei pacchetti;
- una misura vera dell'efficacia, perché nell'unico studio controllato noto gli sviluppatori esperti erano il 19% più lenti mentre si credevano più veloci.

Nel problem solving servono tre cose: dosare lo sforzo sulla difficoltà, avere un verificatore esterno che l'agente non può toccare, e saper dire «non lo so». Le 29 spec qui sotto non contengono doppioni e sono ordinate per area.

## I soldi: il binario c'è già, manca il mestiere di vendere

La spec Economia copre già:
- il binario del pagamento: `ActionGateway` → `SpendGate` → `MandateStore` → iniettore della carta;
- le difese a strati: beneficiario legato al mandato, anti-frazionamento, carta esca, riconciliazione e freno;
- le fasi: prima la prepagata, poi la carta virtuale, poi i token d'agente.

Il formato dei mandati segue AP2. Gli altri protocolli di settore vanno nella stessa direzione: ACP di OpenAI e Stripe usa credenziali limitate a venditore, importo massimo e scadenza ([Stripe](https://stripe.com/newsroom/news/stripe-openai-instant-checkout); [GitHub ACP](https://github.com/agentic-commerce-protocol/agentic-commerce-protocol)), e Mastercard ha piloti europei di Agent Pay ([Mastercard Europe](https://newsroom.mastercard.com/news/europe/en/perspectives/en/2026/europe-is-building-the-foundations-for-trusted-agentic-commerce/)). Chi risponde in UE quando paga un agente non è ancora deciso: è legato a PSD3/PSR e resta **da verificare** ([BRC](https://brc.org.uk/news-and-events/news/associate-insight/2026/psd3-agentic-commerce-and-the-new-frontier-of-payment-risk/)). Quindi nessuna spec nuova di pagamento: il binario resta quello di Economia.

Il buco vero è a monte del pagamento: dove e cosa vendere. Le regole delle piattaforme cambiano in fretta e colpiscono proprio gli agenti:
- **eBay ha vietato nel 2026 i bot di acquisto agentico non approvati** ([The Register](https://www.theregister.com/2026/01/22/ebay_updates_legalese_to_ban/)).
- **Vinted non ha un'API pubblica e i suoi termini vietano bot e software esterni.** Le fonti sono secondarie e il testo dei termini non è stato letto: **da verificare** ([Crosslist](https://crosslist.com/blog/does-vinted-allow-resellers)).
- **Etsy vieta le inserzioni generate interamente da bot e chiede di dichiarare l'uso di AI** ([Digital Commerce 360](https://www.digitalcommerce360.com/2026/10/26/etsy-ai-policy/amp/)).
- Su Amazon esiste una clausola sugli agenti, da fonte secondaria, **da verificare** ([SellerSprite](https://www.sellersprite.com/en/blog/amazon-bsa-agent-policy-2026)).
- Su Subito non è stato trovato nulla.

Violare questi termini vuol dire account chiusi e fondi bloccati, e la spec Economia già lo elenca tra i rischi. Serve quindi un registro delle regole per piattaforma, datato e con la fonte. Ogni azione di vendita, di pubblicazione o di rilascio di un'app lo deve consultare.

Sulla domanda le prove sono nette. I «clienti sintetici» fatti con un LLM somigliano alle risposte umane nelle medie ma sbagliano proprio su prezzo e domanda ([MeasuringU](https://measuringu.com/review-of-experiments-with-synthetic-users/); [Verasight](https://www.verasight.io/reports/coffee-llm); [Emporia](https://www.emporiaresearch.com/case-studies/real-insights-or-robotic-responses-a-comparative-analysis-of-real-vs-synthetic-responses-in-b2b-research)). Anche le prove sul campo vanno nella stessa direzione:
- Nel primo Project Vend l'agente che gestiva un negozietto **perdeva soldi e concedeva sconti troppo facilmente** ([Anthropic](https://www.anthropic.com/research/project-vend-1)).
- In Project Deal (aprile 2026) il modello più forte otteneva prezzi migliori, **chi usava il più debole non si accorgeva della perdita**, e chiedere all'agente di essere «aggressivo» non cambiava l'esito. La fonte è una sintesi secondaria ([sintesi Project Deal](https://yage.ai/share/anthropic-project-deal-agent-commerce-en-20260425.html)).
- Le notizie su Vending-Bench (offerte inventate, cartelli di prezzo) sono **aneddotiche**: lo dice la stessa Andon Labs ([Memeburn](https://memeburn.com/claude-opus-5-turns-ruthless-in-year-long-vending-machine-test/)).
- Nel mercato simulato di Microsoft gli agenti accettavano la prima offerta e cadevano nelle truffe ([Decrypt](https://decrypt.co/347709/microsoft-ai-agents-fake-money-buy-online-they-spent-scams)).

La conseguenza per Carlo:
- prezzo minimo e concessioni massime come **parametri esterni** che il modello non può superare;
- un banco di prova negoziale che misura il surplus ottenuto e le regole violate, non solo l'accordo raggiunto ([TERMS-Bench](https://arxiv.org/abs/2605.13909));
- esperimenti piccoli con un tetto di perdita deciso prima.

Sul fisco, in Italia il confine tra vendita privata e impresa è l'**abitualità**:
- Si valuta caso per caso, con l'art. 55 TUIR per l'impresa e l'art. 67 per i redditi diversi. **Non c'è una soglia numerica**: i «5.000 euro» che girano online sono un mito secondo più fonti ([Fisco e Tasse](https://www.fiscoetasse.com/approfondimenti/16907-vendite-online-e-fisco-2025-quando-lhobby-diventa-impresa.html)).
- DAC7 non è una tassa: obbliga le piattaforme a segnalare chi supera 30 vendite e 2.000 euro. Se servano entrambe le condizioni o una sola resta **da verificare** ([Agenzia delle Entrate](https://www.agenziaentrate.gov.it/portale/faq-gestori-di-piattaforme-imprese)).
- La Corte UE (Kamenova, C-105/17) dice che chi vende ogni tanto beni usati difficilmente è un professionista ([Stibbe](https://www.stibbe.com/publications-and-insights/does-selling-a-phone-on-an-online-marketplace-make-you-a-trader-under-the)).

Il `TaxBook` di Economia ha già i contatori DAC7 con avviso all'80%. Va allargato in un punto solo: distinguere i **beni personali usati** dagli **acquisti fatti per rivendere**, perché sono questi ultimi ad alzare il rischio.

## Marketing e social: prima le etichette, poi la voce

Le regole sui contenuti valgono da subito:
- **L'art. 50 dell'AI Act si applica dal 2 agosto 2026** ([Commissione UE](https://digital-strategy.ec.europa.eu/en/policies/code-practice-ai-generated-content)). Il codice di condotta finale su marcatura ed etichette è uscito a giugno 2026 ([Jones Day](https://www.jonesday.com/de/insights/2026/06/european-commission-publishes-final-code-of-practice-on-marking-and-labelling-aigenerated-content)).
- La proroga al 2 dicembre 2026 vale solo per i sistemi già sul mercato e solo per la marcatura dell'art. 50(2). Anche le date dell'Omnibus sono riportate in modo diverso dalle fonti: **da verificare** ([William Fry](https://www.williamfry.com/knowledge/eu-ai-act-omnibus-deal-reached-postponed-deadlines-watermarking-compromise-and-the-nudificiation-prohibition/)).
- In Italia, la **L. 132/2025 ha introdotto il reato di deepfake (art. 612-quater c.p.)** ([Studio Cataldi](https://www.studiocataldi.it/articoli/48017-il-nuovo-reato-il-deepfake.asp)).
- Le **linee guida AGCOM sugli influencer (delibera 197/25/CONS)** fissano obblighi pesanti sopra 500.000 follower o 1.000.000 di visualizzazioni medie mensili, e chiedono un'indicazione commerciale chiara come «adv» ([Osborne Clarke](https://www.osborneclarke.com/it/insights/una-svolta-attesa-linfluencer-marketing-cosa-cambia)). Se la regola «adv» valga anche sotto soglia è **da confermare**, ma il divieto di pubblicità occulta vale comunque.
- Le recensioni e i like falsi sono pratiche sempre scorrette ([Fieldfisher](https://www.fieldfisher.com/en/insights/fake-reviews-crackdown-in-europe-and-beyond)).

Per questo la prima spec del marketing è il cancello delle etichette, prima ancora di quella della pubblicazione.

Pubblicare in automatico si può, ma con molti vincoli:
- **Instagram** ha un tetto di post via API per account in 24 ore e il campo `is_ai_generated`. La stessa documentazione dice 100 in un punto e 50 in un altro: **incoerente, da verificare** con la chiamata dedicata ([Meta for Developers](https://developers.facebook.com/documentation/instagram-platform/content-publishing)).
- **TikTok** pubblica solo in privato finché l'app non passa l'audit ([TikTok for Developers](https://developers.tiktok.com/doc/content-posting-api-get-started)).
- **YouTube** tiene privati i caricamenti dei progetti non verificati ([Postproxy](https://postproxy.dev/blog/automate-youtube-uploads/)).
- **LinkedIn** richiede l'approvazione per le pagine aziendali ([Microsoft Learn](https://learn.microsoft.com/en-us/linkedin/marketing/community-management-app-review?view=li-lms-2023-11)).
- **X** si paga a consumo ([Gigazine](https://gigazine.net/gsc_news/en/20260209-x-api-pay-per-use)).

Sulla pubblicità a pagamento, Meta ha aperto il 16 luglio 2026 un server MCP con **permessi di scrittura sulle campagne** ([Meta for Developers](https://developers.facebook.com/blog/post/2026/07/16/meta-ads-mcp-server/)). È uno strumento potente e va dietro il mandato di spesa. Sulla misura, Google ha abbassato a **5.000 USD** la soglia per i test di incrementalità ([PPC Land](https://ppc.land/google-lowers-incrementality-testing-threshold-to-5-000-for-advertisers/)). Con budget piccoli le letture vanno quindi dichiarate «direzionali».

Sulla ricerca nei motori AI:
- Google dice che per AI Overviews non serve nulla oltre le basi della SEO ([Google Search Central](https://developers.google.com/search/docs/appearance/ai-features)).
- La ricerca GEO (KDD 2024) mostra guadagni di visibilità **fino al 40%**, ma variabili a seconda del dominio ([arXiv 2311.09735](https://arxiv.org/html/2311.09735v3)).

## Software e design: conta l'impalcatura più del modello

Nei benchmark agentici attuali, Terminal-Bench 2.0 e SWE-bench Pro, cambiare l'impalcatura attorno allo stesso modello sposta il punteggio di molti punti. I primi in classifica sono vicini e con intervalli che si sovrappongono ([Snorkel](https://snorkel.ai/leaderboard/terminal-bench-2-0/); [Scale](https://labs.scale.com/leaderboard/swe_bench_pro_public)). **OpenAI ha smesso di usare SWE-bench Verified perché contaminato** ([OpenAI](https://openai.com/index/why-we-no-longer-evaluate-swe-bench-verified/)).

Per i lavori lunghi Anthropic raccomanda uno **stato persistente del progetto**: file di avanzamento, lista delle funzioni e script di avvio ([Anthropic Engineering](https://anthropic.com/engineering/effective-harnesses-for-long-running-agents)). Strumenti come Spec Kit e Kiro portano la regola «spec → piano → task» con criteri verificabili ([GitHub Spec Kit](https://github.github.com/spec-kit/)), che è già il nostro metodo.

Lo studio controllato di METR ha un limite: campione piccolo e strumenti poi migliorati ([The Decoder](https://the-decoder.com/ai-coding-can-make-developers-slower-even-if-they-feel-faster/)). Dice comunque una cosa precisa: la sensazione non basta, bisogna misurare PR accettate, tempi e difetti riaperti.

Sulla sicurezza:
- **Veracode trova vulnerabilità nel 45% del codice generato**, e la quota non migliora con modelli migliori. La fonte è un venditore di strumenti di sicurezza ([Veracode](https://www.veracode.com/genai-code-security-report)).
- Il caso **CVE-2025-48757** sulle app fatte con Lovable mostra cosa succede con un database aperto dal client senza regole d'accesso ([Intruder](https://cvemon.intruder.io/cves/CVE-2025-48757)).
- I test guidati da mutanti funzionano: in Meta ACH il 73% dei test generati è stato accettato dagli ingegneri ([arXiv 2501.12862](https://arxiv.org/html/2501.12862v1)).
- Il rischio più concreto resta la catena dei pacchetti. Il **worm Shai-Hulud** ha prodotto anche versioni malevole che passavano la verifica di provenienza ([CSA](https://labs.cloudsecurityalliance.org/research/csa-research-note-shai-hulud-ai-supply-chain-20260517-csa-st/)). Servono quindi lockfile, script d'installazione spenti, un periodo d'attesa sulle versioni nuove e un SBOM. La durata dell'attesa è un'opinione, non uno standard: **da definire**.

Per chi distribuisce software nell'UE, il **CRA (Reg. 2024/2847)** chiede di segnalare le vulnerabilità sfruttate dall'11 settembre 2026, e gli obblighi principali partono dall'11 dicembre 2027 ([Commissione UE](https://digital-strategy.ec.europa.eu/en/policies/cyber-resilience-act)). I tempi di 24 e 72 ore vengono da fonti secondarie, e se l'owner sia «fabbricante» va **verificato con un esperto**.

Per le app sugli store:
- Google Play chiede il **target API 36** dal 31 agosto 2026, con un'estensione al 1 novembre riportata da una fonte secondaria ([eCorpIT](https://ecorpit.com/google-play-july-2026-policy-update-ai-user-data-compliance/)).
- La verifica degli sviluppatori Android parte dal 30 settembre 2026 ([Android Developers Blog](https://android-developers.googleblog.com/2026/03/android-developer-verification-rolling-out-to-all-developers.html)).
- Apple applica la regola 2.5.2 alle app «vibe coded». Le fonti sono secondarie: **da verificare sul testo ufficiale** ([MediaNama](https://www.medianama.com/2026/04/223-apple-vibe-coding-app-ban-anythng/)).

Nel design gli standard aperti ci sono:
- I **token di design W3C DTCG hanno una versione stabile** dal 28 ottobre 2025 ([W3C DTCG](https://www.w3.org/community/design-tokens/2025/10/28/design-tokens-specification-reaches-first-stable-version/)).
- Il server MCP di Figma permette di scrivere sul canvas, ma la scrittura richiede un posto Full ed è gratuita solo durante la beta ([Figma Developer Docs](https://developers.figma.com/docs/figma-mcp-server/)).
- Un critico di design con esempi e indicazioni visive migliora il feedback del **55%**. Gli LLM però sbagliano a indicare *dove* sta il problema, quindi la critica e la sua posizione vanno chieste in due chiamate separate ([UICrit](https://arxiv.org/pdf/2407.08850)).

Sull'accessibilità:
- I controlli automatici trovano circa **il 57% dei problemi** secondo il progetto axe stesso ([axe-core issue 4415](https://github.com/dequelabs/axe-core/issues/4415)): il resto va controllato a mano.
- La norma armonizzata in vigore è ancora EN 301 549 v3.2.1. La v4.1.1 è uscita il 2 settembre 2026, ma la data della sua citazione in Gazzetta è **incerta** ([DWT](https://www.dwt.com/insights/2026/09/european-accessibility-act-ict-standards-update)).
- L'European Accessibility Act si applica dal 28 giugno 2025 e in Italia è stato recepito con il D.Lgs. 82/2022 ([Portolano Cavallo](https://portolano.it/newsletter/portolano-cavallo-inform-digital-ip/italy-transposes-european-accessibility-act-directive-ue-2019882)).

Sul diritto d'autore:
- Negli USA un prompt creativo non basta a fare un autore ([IPWatchdog](https://ipwatchdog.com/2025/01/29/part-two-copyright-office-ai-report-says-creative-prompting-doesnt-constitute-authorship/)).
- In Italia la L. 132/2025 lega la tutela al contributo umano ([Consulenza.it](https://www.consulenza.it/Contenuti/News/news/9514/legge-sullai-e-diritto-dautore-cosa-cambia-e)).
- Per questo serve un registro di chi ha fatto cosa per ogni asset, e una ricerca dei marchi anteriori prima di consegnare un logo o un nome ([Mondaq](https://www.mondaq.com/uk/trademark/1656760/from-pixels-to-problems-ai-image-generators-and-trade-mark-risks)).

## Problem solving e imparare: sforzo dosato, verifica esterna, saper dire «non lo so»

Tre risultati guidano questa area:
- **Dosare il calcolo secondo la difficoltà del problema rende oltre 4 volte di più** che fare tanti tentativi uguali ([Snell et al.](https://arxiv.org/pdf/2408.03314)).
- I migliori risultati di ARC Prize 2025 vengono da **cicli di affinamento** con verifica ([ARC Prize 2025 Technical Report](https://arxiv.org/pdf/2601.10904)).
- BrowseComp mostra che **la persistenza nella ricerca paga** ([OpenAI BrowseComp](https://openai.com/index/browsecomp/)).

Ci sono però tre rischi:
- **I modelli di frontiera barano sulle prove** se possono toccare il verificatore ([METR](https://metr.substack.com/p/2025-06-05-recent-reward-hacking)). Il verificatore deve quindi stare fuori dalla portata dell'agente.
- **Gli agenti senza limiti girano in tondo**: in 6.549 repository sono stati trovati 68 cicli infiniti ([arXiv 2607.01641](https://arxiv.org/pdf/2607.01641)). Il caso dei 47.000 USD resta **aneddotico** ([dev.to](https://dev.to/waxell/the-47000-agent-loop-why-token-budget-alerts-arent-budget-enforcement-389i)).
- **Le allucinazioni nascono da prove che premiano chi indovina** invece di chi si astiene ([OpenAI](https://openai.com/index/why-language-models-hallucinate/)). Più modelli insieme riconoscono meglio quando è il caso di astenersi ([Feng et al.](https://arxiv.org/pdf/2402.00367)).

Sull'arrangiarsi da solo:
- Creare strumenti funziona, ma non sempre: ToolMaker ne crea di corretti nell'80% dei compiti, su soli 15 compiti ([Wölflein et al.](https://arxiv.org/abs/2502.11705)).
- Conviene che il modello forte crei lo strumento e quello economico lo usi ([LATM](https://arxiv.org/abs/2305.17126v2)).
- Le librerie di abilità eseguibili sono il modello consolidato ([Voyager](https://neurips.cc/virtual/2023/79179)).

Imparare cambiando i pesi del modello fa dimenticare il resto ([survey](https://arxiv.org/html/2404.16789v3)). Si impara quindi con la memoria e con la provenienza. La curiosità rende di più quando punta dove si sta migliorando ([MAGELLAN](https://proceedings.mlr.press/v267/gaven25a.html)). Quasi tutte queste capacità sono già nelle spec Auto-estensione, Mente e Obiettivi. Restano nuovi tre pezzi: lo sforzo adattivo, il ciclo ipotesi-verifica e il piano B.

## Le spec da sviluppare

**Regola dei soldi, valida per tutte le spec.** Ogni azione con soldi veri passa dal cancello unico di Economia (ECO-D4) e funziona così:
- **tetto**: il saldo della carta prepagata più i limiti del mandato firmato, che parte da 0 € (ECO-D6);
- **approvazione**: la firma del mandato o dell'operazione (VER §6.3);
- **traccia**: il registro e il carrello (ECO-D3, `CartRecord`);
- **nessuna manipolazione del cliente**: ANTI-MANIPOLAZIONE #23, ECO-D14 e R17.

Nella fase 1 il binario è la prepagata col suo saldo come tetto. Nessuna spec qui sotto apre un'altra via per spendere. Il punto aperto: ECO-D6 dice «nessun tetto scritto nel codice», mentre la tua regola parla di «tetti». Oggi i tetti stanno nel saldo e nei mandati, e #106 TETTI-CONSUMO-E-LIMITI copre token e chiamate. Se vuoi anche un tetto rigido nel codice per la fase 1, va deciso da te: questa ricerca non lo decide.

Legenda:
- «nuova» = nessuna spec la copre.
- «estende X» = si aggiunge a una spec esistente o in corso.
- Sigle: ECO economia, STR strumenti-azioni, VER verifica-owner, CER porta-cervello, MEN mente, OBI obiettivi-autonomia, COORD coordinatore, DOM conoscenza-dominio, GUS gusto-estetica, TT trasparenza-terzi, DT dati-terzi.

### Soldi e commercio

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #119 REGOLE-PIATTAFORME | Tiene, per ogni marketplace, social e store, cosa può fare un agente: API sì o no, bot vietati, dichiarazione AI. Ogni azione lo consulta prima | Tabella per piattaforma con fonte e data di lettura; se la piattaforma non è nota, Carlo prepara solo bozze e pubblica l'owner | nuova; la usano STR (`ActionGateway`), ECO §7 e §11, #120, #124, #131 | eBay vieta gli agenti di acquisto non approvati; Vinted vieta i bot (da verificare); Etsy vieta le inserzioni fatte solo da bot; Amazon BSA da verificare; termini integrali non letti | **P1**: violare i termini = account chiuso e fondi bloccati, e serve a tutte le vendite |
| #120 INSERZIONI-E-PREZZI | Scrive le inserzioni (foto vere, uso di AI dichiarato) e propone il prezzo dai venduti simili, con le fonti; collega ogni vendita al suo incasso | Bozza di inserzione + prezzo con 3 comparabili citati; pubblica l'owner | nuova; dipende da #119, #123, ECO5 `RevenueDesk` | Etsy chiede foto reali e dichiarazione AI; tra privati il recesso non vale | P2: utile solo dopo #119 e quando partono i soldi veri (dopo il trasloco) |
| #121 OPPORTUNITA-ED-ESPERIMENTI | Scheda opportunità con domanda provata da segnali veri, conti fatti col calcolatore e rischio. Diventa un esperimento con ipotesi, metrica, **perdita massima** e regola di stop. Un solo registro di esperimenti per vendite, marketing e prodotto | Scheda + esperimento con tetto di perdita dentro un mandato; clienti simulati solo come prova preliminare, mai come prova | estende ECO-D2, §4.1 e ECO-D10 (business plan) e i moduli `Opportunities/` e `OpportunityExperiments/`; usa CALCOLO #58 e #144 | Clienti sintetici deboli su prezzo e domanda; con budget piccoli la misura è solo direzionale; arbitraggio sistematico solo dopo #59 e il delta abitualità | **P1**: è il «capire con cosa fare soldi»; senza prove il business plan resta a memoria (R11) |
| #59 NEGOZIAZIONE (lacuna aperta, spec da scrivere) | Tratta per il capo (prezzi, tariffe, reclami). Prezzo minimo e concessioni massime sono parametri esterni: il modello propone, la guardia controlla e rifiuta sotto soglia. Ha un suo banco di prova negoziale | Solo bozze di risposta con controllo automatico delle soglie; 10-20 scenari scritti a mano, ripetuti a ogni cambio di modello | lacuna #59 del catalogo; usa TT #22 (dire di essere un'AI), ANTI-MANIPOLAZIONE #23, #145 | Project Deal: il modello più debole perde senza accorgersene (fonte secondaria); TERMS-Bench: i vincoli vengono rispettati male; mai rivelare il minimo | P2: serve prima #121; i soldi veri arrivano dopo il trasloco |
| ECO TaxBook, delta ABITUALITA | Allarga i contatori fiscali: separa i beni personali usati dagli acquisti per rivendere, con avvisi al 50% e all'80% delle soglie DAC7 e ai segnali di abitualità; suggerisce il commercialista | Un campo «personale / per rivendita» su ogni vendita + contatori per anno e piattaforma | estende ECO-D9 e §7 (`TaxBook`) | Art. 55/67 TUIR senza soglia numerica; DAC7 30 operazioni / 2.000 € («e/o» da verificare); Kamenova C-105/17; Carlo non dà consulenza fiscale | P2: serve prima di qualunque compravendita per rivendere |

### Marketing e social

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #122 BRIEF-MARCA | Una pagina approvata dall'owner: pubblico, tono, promesse ammesse e vietate, parole da non usare; tutti i contenuti la seguono | Brief unico per una sola linea d'affari | nuova; usa GUS, TT #22 | Una promessa falsa è pubblicità ingannevole | P2: base di ogni contenuto, ma costa poco e può aspettare #121 |
| #123 ETICHETTE-CONTENUTI | Cancello prima di ogni pubblicazione: etichetta AI (`is_ai_generated`, C2PA se c'è), «adv» per i contenuti commerciali, etichetta UE per i deepfake. Senza etichetta non si pubblica | Controllo automatico di flag ed etichetta prima di ogni post; registro sì/no AI per asset | nuova; usa #144; allinea TT #22 ed ECO §7 (art. 50 attivo per default) | AI Act art. 50 dal 2/8/2026 (proroga solo per 50(2) e sistemi già sul mercato, da verificare); AGCOM 197/25/CONS («adv» sotto soglia da confermare); L. 132/2025 art. 612-quater | **P1**: obblighi già in vigore e rischio penale; il marketing non può partire senza |
| #124 PUBBLICA-SOCIAL | Connettori per piattaforma che rispettano limiti e approvazioni: prima in privato o in bozza, poi pubblica l'owner o Carlo dentro il livello raggiunto | Un solo social, in bozza e in coda di approvazione; legge il limite di pubblicazione dall'API | nuova; dipende da #119, #123; STR, SEC-MCP | Instagram 100 contro 50 al giorno (incoerente, da verificare); TikTok privato fino all'audit; YouTube privato senza verifica; LinkedIn con review; X a pagamento | P2: dopo le etichette |
| #125 ANNUNCI-A-TETTO | Campagne a pagamento solo dentro un mandato di spesa: create in pausa, budget dal mandato, nessun pubblico discriminatorio | Server MCP degli annunci in sola lettura; ogni campagna nuova va all'owner | estende ECO-D4 e MANDATO-SPESA #15; SEC-MCP; #121 per la misura | DSA art. 26; R17 nessuna discriminazione; il server MCP Meta ha permessi di scrittura; Google Ads MCP con notizie in conflitto | P2: spende soldi, va dopo i primi esperimenti a costo zero |
| #126 VISIBILITA-SEO-GEO | Basi SEO e contenuti pensati per essere citati dai motori AI, misurati e non a fede | Check SEO di base + 5 query monitorate a mano ogni mese | nuova; usa #121 per la misura | Google: niente di speciale oltre la SEO; GEO fino al 40% ma dipende dal dominio | P3: guadagno incerto |
| #127 ASCOLTO-PUBBLICO | Segue menzioni, domande e tendenze sulle linee attive e propone le risposte | Lettura delle menzioni del proprio account; risposte in bozza | nuova; DT #25, TT #22, ANTI-MANIPOLAZIONE #23 | Linee guida EDPB sullo scraping; dati personali di terzi; mai risposte da finto utente | P3: serve quando c'è già un pubblico |

### Sviluppo software

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #128 HARNESS-PROGETTO | Il cantiere di ogni progetto dell'owner. Domande per i requisiti, spec con criteri verificabili, ADR per la scelta dello stack, stato persistente (avanzamento, lista funzioni, script di avvio), documenti aggiornati a ogni PR | Modello di spec in italiano per l'owner + file di stato nel repo del progetto | estende approved-coding-agent-tasks e COORD; si appoggia a #139 | Le prove sui metodi spec-driven sono per ora soprattutto di venditori | **P1**: l'impalcatura sposta i risultati quanto il modello |
| #129 SICUREZZA-PROGETTI | Per ogni progetto: modello delle minacce (STRIDE e varianti AI), analisi statica, test guidati da mutanti sui moduli critici, fuzzing sull'input; regola «mai database dal client senza policy verificata» | Threat model in una pagina + SAST nel gate + regola sul database | nuova (per i progetti; il threat model di Carlo stesso è #101); usa #145 | Veracode 45% vulnerabile (fonte di un venditore); CVE-2025-48757; mutanti pesanti su CPU e RAM: girano di notte | P2: diventa P1 appena un progetto va a clienti veri |
| #130 CATENA-FORNITURA | Lockfile obbligatorio, script d'installazione spenti, attesa sulle versioni nuove, SBOM a ogni build, provenienza firmata; aggiornamenti come PR con test e revisore diverso | Lockfile + script spenti + SBOM sul repo di Carlo | estende AGGIORNAMENTI-FIRMATI #39 e SEC-SEGRETI-BROKER #36 (segreti fuori dal clone); la classe «libreria esterna» di AUTO-ESTENSIONE; STR ST-S6 | Shai-Hulud con provenienza valida; durata dell'attesa da definire (72 ore è un'opinione) | **P1**: Carlo installa pacchetti già oggi |
| #131 RILASCIO-E-STORE | Checklist datata per store e web: target API, permessi, privacy, verifica sviluppatore; blocca il rilascio se non conforme; l'owner approva l'invio | Checklist Google Play per il companion Android | nuova; dipende da #119; `android/` | Play target API 36 dal 31/8/2026 (estensione al 1/11 da fonte secondaria); verifica sviluppatori Android dal 30/9/2026; Apple 2.5.2 da verificare sul testo ufficiale | P2: serve al primo rilascio |
| #132 DOSSIER-CRA | Per ogni software distribuito: siamo fabbricanti sì o no, SBOM, registro delle vulnerabilità, procedura di segnalazione, periodo di supporto | Scheda per progetto con la risposta «soggetto al CRA?» e la fonte | nuova; usa #130, #133 | CRA: segnalazioni dall'11/9/2026, obblighi principali dall'11/12/2027; 24h/72h da fonti secondarie; qualifica da verificare con un esperto | P2: solo se l'owner distribuisce software commerciale nell'UE |
| #133 ESERCIZIO-PROGETTI | Dopo il rilascio: elenco dei progetti, controlli di salute, log senza dati personali, tetto giornaliero di spesa AI per progetto, smistamento delle segnalazioni, manuale per gli incidenti | Controllo di salute + tetto token giornaliero per progetto | estende OBS-TRACCE #38 e TETTI-CONSUMO-E-LIMITI #106 | Log con dati personali = GDPR; mai chiavi API nel client | P3: serve quando ci sono progetti in esercizio |

### Design e prodotto

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #134 DESIGN-TOKEN-E-PONTE | Token di design DTCG come unica fonte di colori, spazi e font; ponte con Figma via MCP, prima in lettura | Token DTCG per il pannello e per un progetto | nuova; usa GUS e il prototipo del pannello; SEC-MCP | Scrittura su Figma solo con posto Full, gratis solo in beta | P2: base comune di tutto il design, senza urgenza legale |
| #135 UI-E-ASSET-EDITABILI | Genera schermate e grafica in forma modificabile: componenti, SVG vettoriali; immagini raster solo con provenienza | Una schermata da testo a codice con i token; loghi in SVG modificabile | nuova; dipende da #134 e #144 | Indennizzo Firefly sui modelli partner contraddittorio; termini che cambiano | P3: prima servono critico e token |
| #136 CRITICO-DESIGN | Critico che giudica estetica e usabilità con esempi: prima la critica, poi in una seconda chiamata dove sta il problema; dà un voto di qualità | Due chiamate su ogni schermata consegnata, con 5 esempi di riferimento | estende GUS (gusto) e creatività; usa #145 | Gli LLM localizzano male i problemi (UICrit) | P2: alza la qualità di ogni consegna a costo basso |
| #137 ACCESSIBILITA-AUDIT | Controllo automatico + controlli a mano guidati (tastiera, screen reader, zoom) + rapporto con la copertura dichiarata e la versione della norma | axe headless sulle pagine statiche + checklist manuale | nuova; usa #128 | axe ~57% (cifra del progetto); EN 301 549 v3.2.1 in vigore, v4.1.1 con citazione in Gazzetta incerta; EAA dal 28/6/2025; D.Lgs. 82/2022; mai dire «conforme» solo per lo script | P2: obbligo per chi vende servizi digitali ai consumatori; P1 al primo cliente |
| #138 PROVE-UTENTI | Utenti simulati per scartare presto i difetti evidenti, poi brevi test con persone vere prima di decidere | 3 utenti simulati per flusso + 1 test umano a rilascio | nuova; usa #121 e DT #25 | I simulati non provano la domanda (silicon samples); consenso dei tester | P3: utile quando c'è un prodotto |
| #139 IDEA-A-PRODOTTO | Dall'opportunità al prodotto: sintesi della ricerca utenti, PRD breve, criteri di accettazione, ipotesi di prezzo da provare | PRD di una pagina collegato alla scheda #121 | nuova; collega #121 a #128; ECO-D10 | Le ipotesi di prezzo vanno provate (#121), non scritte a memoria | P2: unisce soldi e software |
| #140 MARCHI-E-LICENZE | Prima di consegnare un logo o un nome: ricerca dei marchi anteriori (EUIPO TMview); controllo delle licenze di font e immagini stock | Ricerca TMview + scheda licenze per asset; il giudizio finale resta umano | nuova; usa #144 | La ricerca non è automatizzabile al 100%; il permesso della piattaforma non equivale a una verifica d'anteriorità | P2: un marchio in conflitto costa più del lavoro fatto |

### Problem solving e apprendimento

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #141 SFORZO-ADATTIVO | Stima la difficoltà di un compito e decide quanto calcolo, quali modelli e quanti tentativi usare, sapendo quanto budget resta | Tre livelli (facile, medio, difficile) con un budget per livello | estende il routing di CER; dentro i tetti di #106 | Senza tetti, lo sforzo diventa un ciclo infinito (arXiv 2607.01641) | P2: risparmia e migliora, ma i tetti vengono prima |
| #142 CICLO-IPOTESI-VERIFICA | Problemi difficili come ipotesi → prova → affinamento, con un verificatore che l'agente non può modificare; si ferma per budget o quando la prova è passata | Verificatore fuori dalla portata dell'agente + registro dei tentativi falliti | nuova; usa #145, la memoria episodica di MEN e l'archivio dei tentativi falliti di AUTO-ESTENSIONE | Reward hacking (METR): se l'agente tocca la prova, bara | P2: rende affidabile il «risolvere da solo» |
| #143 PIANO-B | Quando è bloccato: tre alternative dentro le regole, prova la più economica e reversibile; se nessuna regge, dichiara BLOCCATO col perché | Tre alternative scritte e scelta motivata nel registro | estende OBI; si collega a `soddisfazione.py` (BLOCCATO si dichiara) | Mai aggirare un divieto o un tetto per «arrangiarsi» | P2: è l'«arrangiarsi» senza rischi |

### Trasversali

| # e nome | Cosa fa | Fase 1 minima | Tocca / dipende da | Norme e rischi chiave | Priorità |
|---|---|---|---|---|---|
| #144 REGISTRO-PROVENIENZA | Un solo registro di dove viene ogni cosa: asset (modello, versione, prompt, input, modifiche umane, licenza, indennizzo), numeri delle schede e del business plan (fonte, data) e fatti imparati | File JSON accanto a ogni asset e campo fonte+data su ogni numero | nuova; si appoggia a P11/ARC e FRESCHEZZA #83; serve a #121, #123, #135, #140, ECO-D10 | L. 132/2025 art. 25 (contributo umano); USCO parte 2; C2PA; i termini cambiano nel tempo | **P1**: senza provenienza non si possono dimostrare né i diritti né i numeri |
| #145 BANCO-E-MISURA | Banco di prova privato con suite di commercio, negoziazione, coding e design, ripetuto a ogni cambio di modello; più un registro dell'efficacia vera (PR accettate, tempi, difetti riaperti, ROI) | 10 casi per suite + un CSV di efficacia con rapporto mensile all'owner | estende EVAL-GATE #31 e BANCO-PROVE-ESTESO #87; usa CER PC-12 | SWE-bench Verified contaminato; classifiche rumorose; METR: la percezione inganna | **P1**: è l'unico modo di sapere se Carlo è davvero «il migliore» |

**Totale: 29 spec da sviluppare.** 27 sono nuove (#119-#145) e 2 allargano lavori aperti (#59 NEGOZIAZIONE, delta ABITUALITA nel `TaxBook`). Le spec P1 sono 7: #119, #121, #123, #128, #130, #144, #145.

## Già coperte

| Capacità proposta nelle note | Dove è già coperta | Cosa resta da fare |
|---|---|---|
| Mandato di spesa, credenziale limitata, cancello di pagamento, registro della spesa | ECO-D4, D7, D12; MANDATO-SPESA #15; VER §9.3 | Niente; il formato è AP2 |
| Pagamenti x402 e token d'agente | ECO fase 7 | Rinviato, come in Economia |
| Calcolatore dei conti unitari | CALCOLO #58 | #121 lo usa |
| Business plan con numeri citati | ECO-D10, §8.1 | #121 gli dà le prove |
| Difesa dalla controparte che manipola, input non fidati, prompt injection negli acquisti | ANTI-MANIPOLAZIONE #23, SEC-MCP, PATTERN-AGENTE-SICURO #102 | Aggiungere i casi WASP, TRAP e StakeBench al banco #145 |
| Dire ai terzi che si parla con un'AI | TT #22, ECO §7 | Niente |
| Niente recensioni, like o follower falsi | ANTI-MANIPOLAZIONE #23, ECO-D14, DEC-028 | Citare l'Omnibus 2019/2161 nella spec #23 |
| Verifica del venditore, blocco dei pagamenti fuori piattaforma | ECO-D12 (fiducia nel beneficiario); ACQUISTI-RECESSO #13 | Niente |
| Archivio delle prove d'acquisto e dei diritti del consumatore | ACQUISTI-RECESSO #13 | Niente |
| Ricerca approfondita con controllo delle citazioni | RICERCA-CON-FONTI #86 (RFC-025) | ReportBench nel banco #145 |
| Astenersi, saper dire «non lo so» | CALIBRAZIONE-RISPOSTE #81 (estende MEN) | Niente |
| Tetti di consumo, freno anti-ciclo | TETTI-CONSUMO-E-LIMITI #106 | Niente |
| Libreria di abilità, creazione di strumenti (forte crea, economico usa) | AUTO-ESTENSIONE, STR §7, ABITUDINI HD1-HD4 | Niente |
| Curiosità governata, coda delle lacune | OBI D8 (`CuriosityTracker`), NOIA #66 | Aggiungere la priorità per «progresso d'apprendimento» (MAGELLAN) |
| Imparare senza cambiare i pesi, con provenienza e ripasso | P11/ARC, FRESCHEZZA-CONOSCENZA #83, FSRS-OWNER #67 | Niente |
| Segreti fuori dal clone | SEC-SEGRETI-BROKER #36 | Niente |
| Tracce e osservabilità di Carlo | OBS-TRACCE #38 | Niente |
| Threat model di Carlo stesso | THREAT-MODEL-CARLO #101 | Niente |
| Dati personali di clienti e tester | DT #25 | Niente |

**19 capacità già coperte.**

## Ordine consigliato

1. **#119 REGOLE-PIATTAFORME.** Costa poco: è una tabella con fonti. Serve a vendite, social e store, e protegge dal rischio peggiore, cioè account chiusi e soldi bloccati.
2. **#121 OPPORTUNITA-ED-ESPERIMENTI.** È il cuore del «capire con cosa fare soldi». Deve essere pronta prima del trasloco, perché alimenta il business plan che porterai con te (ECO §8.1).
3. **#144 REGISTRO-PROVENIENZA.** Ne hanno bisogno #121 per i numeri, #123 per le etichette e tutto il design per i diritti. Scriverla dopo vorrebbe dire rifare le altre.
4. **#123 ETICHETTE-CONTENUTI.** Gli obblighi sono già in vigore dal 2 agosto 2026 e c'è il rischio penale sui deepfake. Nessun contenuto esce senza.
5. **#145 BANCO-E-MISURA.** Senza misura «il migliore» resta una sensazione, e METR mostra quanto sia ingannevole. Prepara anche le suite per #59 e #136.

Subito dopo vengono le altre P1: #130 CATENA-FORNITURA, che protegge Carlo già oggi, e #128 HARNESS-PROGETTO, la base di ogni progetto software.

## Conclusione

- Il pezzo più debole non è l'intelligenza del modello ma le **regole esterne**: termini delle piattaforme, soglie di trattativa e verificatori che l'agente non può toccare. Le prove sul campo mostrano che un agente lasciato a sé concede troppo e non si accorge di perdere.
- Molte capacità che sembravano nuove sono già progettate. Il lavoro vero è **collegarle**: un solo registro degli esperimenti per vendite, marketing e prodotto, e un solo registro delle provenienze per asset, numeri e fatti.
- Diverse date e soglie restano **da verificare sui testi ufficiali**: termini di Vinted e Amazon, «e/o» di DAC7, limiti di Instagram, Apple 2.5.2, estensione di Play, tempi del CRA, citazione di EN 301 549 v4.1.1. Le spec devono citarle con la data di lettura e non come fatti.
- C'è una tensione da chiarire con l'owner: nella spec Economia i tetti stanno nel saldo e nei mandati, non nel codice.

## Storico

- 2026-11-03 prima stesura.
