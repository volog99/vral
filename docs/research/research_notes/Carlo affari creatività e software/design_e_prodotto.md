# Design professionale, prototipazione, design system, valutazione d'uso e prodotto: stato dell'arte 2025-2026 per Carlo

Data ricerca: 2026-11-03. Confine: creatività e gusto dell'owner sono già specificati altrove. Qui conta il mestiere (design, prodotto, diritti). Interfaccia con le spec esistenti: Carlo riceve il gusto dell'owner come vincolo in ingresso (brief estetico) e produce artefatti professionali verificabili; il "giudice indipendente" dell'auto-estensione è riusabile come critico di design. Legenda: i punti marcati «da verificare» hanno una sola fonte secondaria o fonti in conflitto.

## 1. Strumenti e agenti di design: editabile contro pixel, token e design system

### Takeaway
Il mercato si è spostato da "genera un'immagine" a "genera/modifica artefatti editabili ancorati a un design system", e ad agenti che leggono e scrivono i file di design tramite MCP. Il formato aperto dei token (DTCG 2025.10, stabile) è il punto di appoggio giusto per una spec di Carlo indipendente dal fornitore.

### Cited Findings
- Config 2025 (7 maggio 2025): Figma ha lanciato Make (da testo o da design esistenti a prototipi/app funzionanti), Sites, Draw, Buzz (asset di brand su larga scala) e funzioni AI migliorate (generazione/modifica immagini, auto-suggest, AI in FigJam). Il comunicato non nomina i modelli usati. — [Figma, Config 2025 press release](https://www.figma.com/blog/config-2025-press-release/)
- Il server MCP ufficiale di Figma dà agli agenti il contesto di design (variabili, componenti, layout) e permette di scrivere nativamente su canvas in Figma Design, FigJam e Slides. La scrittura richiede il server remoto (`mcp.figma.com/mcp`) e un seggio Full; è gratuita in beta e diventerà "usage-based paid". Esiste anche "code to canvas" (UI dal browser a livelli editabili). — [Figma Developer Docs, MCP server](https://developers.figma.com/docs/figma-mcp-server/)
- Code Connect lega i componenti Figma a quelli del codice: l'agente genera codice con i componenti reali invece di inventarne. Il requisito di piano (Organization/Enterprise) è riportato da una sola fonte terza: da verificare. — [Figma Developer Docs](https://developers.figma.com/docs/figma-mcp-server/); [guida terza](https://fast.io/resources/mcp-server-for-figma/)
- Google Stitch (da Google Labs, lanciato a I/O maggio 2025; Galileo AI è stato assorbito): genera UI da prompt o schizzi, esporta HTML/CSS e incolla in Figma come livelli editabili. Le fonti divergono su modello (Gemini 2.5 Flash/Pro) e su quale modalità permetta l'export Figma; il tetto di 350 generazioni/mese ha una sola fonte. Da verificare sulle pagine ufficiali. — [Design Compass](https://designcompass.org/en/2025/05-1tp-3tea/21/google-ui-design-tool-stitch/); [Digital Citizen](https://www.digitalcitizen.life/what-is-google-stitch-and-how-it-turns-text-into-app-designs/); [Banani su Galileo→Stitch](https://www.banani.co/blog/galileo-ai-features-and-alternatives)
- Nessun confronto indipendente di fedeltà o aderenza al design system tra Figma Make, Stitch, Uizard, Lovable, v0: solo listicle di vendor; gli strumenti sono descritti come complementari (v0 per codice React, Lovable per app full-stack, Figma per mantenere i design system). — [Rework, 13 tools](https://resources.rework.com/tools/ai-tools/best-ai-tools-for-ui-ux-design-2026); [Metavert, Figma vs Lovable](https://metavert.io/compare/figma-vs-lovable)
- Design Tokens Community Group: prima specifica stabile 2025.10 il 28 ottobre 2025 (moduli Format, Color, Resolver). Supporta temi/multi-brand senza duplicare file, colori Display P3 e Oklch, alias/ereditarietà, output multipiattaforma. Implementazioni di riferimento: Style Dictionary, Tokens Studio, Terrazzo; adozione o implementazione da Penpot, Figma, Sketch, Framer, zeroheight e altri (>10 strumenti). — [W3C DTCG](https://www.w3.org/community/design-tokens/2025/10/28/design-tokens-specification-reaches-first-stable-version/); [designtokens.org](https://designtokens.org/)
- Grafica vettoriale editabile: Recraft V4/V4.1 offre modelli SVG con strutture a livelli (pagine vendor su Replicate); Ideogram Vector 1.0 genera SVG da testo e converte raster (le fonti dicono che solo gli SVG da prompt escono a livelli, quelli convertiti sono tracciati piatti; data e dettagli da verificare). In ricerca: LayerTracer (ICCV 2025), NeuralSVG (2025). — [Replicate, Recraft V4.1 SVG](https://replicate.com/recraft-ai/recraft-v4.1-svg); [Ideogram Vector 1.0 (secondaria)](https://www.orcarouter.ai/blog/ideogram-vector-1-0-release-editable-svg); [LayerTracer, ICCV 2025](https://openaccess.thecvf.com/content/ICCV2025/html/Song_LayerTracer_Cognitive-Aligned_Layered_SVG_Synthesis_via_Diffusion_Transformer_ICCV_2025_paper.html)
- Adobe Firefly: il modello nativo è addestrato su Adobe Stock, materiale con licenza aperta e pubblico dominio; l'indennizzo IP è offerto a clienti enterprise e a certi piani. Sui modelli partner (Veo, FLUX, Runway, Kling) le fonti sono in conflitto: una guida dice non coperti; un post della community (non ufficiale) cita la documentazione Adobe e dice coperti Google e OpenAI, non Runway, Kling, Black Forest Labs; le funzioni beta sono escluse. — [Adobe, approccio gen-AI](https://www.adobe.com/ca/ai/overview/firefly/gen-ai-approach.html); [Computerworld, indennizzo](https://www.computerworld.com/article/1628682/adobe-offers-copyright-indemnification-for-firefly-ai-based-image-app-users.html); [Adobe Community](https://community.adobe.com/questions-404/using-firefly-ai-assistant-beta-for-final-production-and-i-indemnification-1640494)

### Inferences
- Il pattern vincente per Carlo è "design come dati": token DTCG + libreria componenti + file di design leggibile/scrivibile via MCP, con il modello di generazione intercambiabile (coerente con la regola «assistente indipendente dal modello»).
- Un output solo pixel è un artefatto di seconda classe: serve un livello di conversione/verifica "editabile?" (livelli, vettori, token) prima di consegnare un lavoro a un cliente.
- Le funzioni MCP di scrittura Figma sono in beta e diventeranno a pagamento: ogni uso va dietro un tetto di spesa (regola soldi dell'owner).

Tabella capacità → spec (proposte di Carlo; nomi provvisori):

| Capacità | Stato dell'arte (fonte) | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| `design-system-token` | DTCG 2025.10 stabile (W3C) | Registro token locale in formato DTCG; validatore di contrasto/scala; export via Style Dictionary/Terrazzo; versionamento in git | Un file token per progetto + validatore + export CSS variables | Licenze dei tool; nessun dato personale |
| `design-bridge-mcp` | MCP Figma lettura/scrittura (Figma docs) | Adattatore dietro interfaccia sostituibile: legge variabili/componenti, scrive frame; capability dichiarate, tetto costi, audit | Sola lettura del file e del design system, nessuna scrittura | Funzione beta poi a pagamento; permessi: scrittura = classe di fiducia più alta |
| `ui-generate-editable` | Stitch, Make, v0 (vendor) | Pipeline "prompt → UI come codice/livelli ancorati ai token", mai solo PNG; confronto con design system | Generare HTML/CSS con token e confrontarlo con il brief | Aderenza al design system non misurata da terzi: misurarla in proprio |
| `asset-vettoriali` | Recraft/Ideogram SVG, LayerTracer | Generazione SVG a livelli + verifica di struttura (numero livelli, tracciato piatto sì/no) | SVG di icone/logo con controllo di struttura | Provenienza e licenza dell'output (sezione 4) |
| `asset-raster-provenienza` | Firefly commercial-safe (Adobe) | Registro per asset: modello, versione, termini d'uso, indennizzo sì/no/da verificare | Scheda provenienza per ogni asset consegnato | Termini cambiano; indennizzo sui partner contraddittorio |

### Gaps
- Nessuna fonte primaria letta su Uizard, Canva AI/Magic Studio, Adobe Express, Galileo (oggi Stitch), v0 design: solo listicle.
- Imagen, Veo, Sora, Flux: nessun dato primario su capacità e termini commerciali ottenuto in questa ricerca (vedi anche sezione 4); movimento (motion design) e 3D non coperti: nessuna fonte raccolta.
- Pagina ufficiale Stitch non letta (una fetch ha dato HTTP 403); dettagli export e limiti da verificare.

## 2. Valutazione: euristiche UX, accessibilità, utenti simulati, qualità visiva, autocritica

### Takeaway
Gli LLM multimodali sanno già produrre critiche di UI utili ma localizzano male gli elementi; gli utenti simulati sono utili per pre-test e piloti, non per inferenza statistica; i controlli automatici di accessibilità coprono solo una parte dei criteri WCAG. Quindi Carlo deve combinare tre livelli (regole deterministiche, critico LLM a più passaggi, test con umani) e dichiarare i limiti.

### Cited Findings
- UICrit (Google Research, 2024): 3.059 critiche di 7 designer esperti su 983 schermate mobile, con riquadri e punteggi (estetica, usabilità, qualità complessiva). Con few-shot e visual prompting il feedback LLM migliora del 55%. Gli LLM localizzano male: separare "critica" e "riquadro" in due chiamate ha preservato la qualità delle critiche. — [Duan et al., UICrit, arXiv 2407.08850](https://arxiv.org/pdf/2407.08850)
- Un lavoro successivo propone un raffinamento iterativo con prompting visivo (zoom sul candidato) valutato con Gemini-1.5-pro e GPT-4o. — [arXiv 2412.16829](https://arxiv.org/pdf/2412.16829)
- Sulle slide la pipeline UICrit si trasferisce solo in parte (macro F1 0,477). — [SlideAudit, arXiv 2508.03630](https://arxiv.org/pdf/2508.03630)
- UXAgent (CHI EA 2025): generatore di persone + agente LLM + connettore browser per simulare migliaia di utenti su un sito, con replay e intervista all'agente. Cinque ricercatori UX l'hanno valutato: apprezzano l'innovazione ma temono bias, mancanza di insight di alto livello automatici e integrazione scarsa con gli strumenti di analisi. Estensione Agent A/B (A/B test su siti live, CHI EA 2026). — [UXAgent, arXiv 2502.12561](https://arxiv.org/pdf/2502.12561); [arXiv 2504.09407](https://arxiv.org/pdf/2504.09407); [Agent A/B, arXiv 2504.09723](https://huggingface.co/papers/2504.09723.md)
- Campioni "di silicio": distribuzioni delle risposte più strette di quelle umane, opinioni sbilanciate verso profili giovani/liberali/WEIRD, medie plausibili ma inaffidabili per l'inferenza; più promettenti a monte (pre-test qualitativi, piloti). — [arXiv 2507.02919](https://arxiv.org/pdf/2507.02919); [NIM, linee guida marketing](https://www.nim.org/en/publications/detail/using-silicon-samples-in-marketing-research)
- Accessibilità automatica: axe-core dichiara di trovare in media circa il 57% dei problemi WCAG (cifra del progetto, riportata da una issue GitHub); molte guide terze citano 30-40%; i risultati "incomplete" richiedono revisione manuale; non copre pagine dietro login o flussi dinamici se non scriptati. — [axe-core issue 4415](https://github.com/dequelabs/axe-core/issues/4415); [CivicActions](https://accessibility.civicactions.com/posts/measuring-the-impact-of-manual-accessibility-testing)
- Standard UE: EN 301 549 v3.2.1 (base WCAG 2.1 AA) è ancora quella armonizzata in vigore; la v4.1.1 (base WCAG 2.2 A/AA) è stata pubblicata il 2 settembre 2026 ma non ha presunzione di conformità finché non è citata nella Gazzetta ufficiale UE; la data di citazione è incerta (fonti: ~30 novembre 2026, 16 dicembre 2026, nessuna data ufficiale). — [DWT, settembre 2026](https://www.dwt.com/insights/2026/09/european-accessibility-act-ict-standards-update); [Deque](https://www.deque.com/?p=62619); [NDA Irlanda](https://nda.ie/news/en301549-published); [ecorpit](https://ecorpit.com/eu-accessibility-act-wcag-2-2-audit-indian-saas-2026/)
- European Accessibility Act: obblighi per i privati dal 28 giugno 2025, transizione fino al 28 giugno 2030 per servizi/prodotti già sul mercato; in Italia recepito dal D.Lgs. 82/2022 (fonti secondarie). Due elementi AgID 2026 (Determinazione 84/2026 sul regime sanzionatorio, linee guida 38/2026, piattaforma di segnalazioni) vengono da un solo vendor: da verificare su agid.gov.it. — [Portolano Cavallo](https://portolano.it/newsletter/portolano-cavallo-inform-digital-ip/italy-transposes-european-accessibility-act-directive-ue-2019882); [Accessiway](https://www.accessiway.com/blog/agid-new-digital-accessibility-enforcement); [Level Access, Italia](https://www.levelaccess.com/wp-content/uploads/2025/02/Italy-Digital-Accessibility-Laws.pdf)

### Inferences
- L'obiettivo di conformità per un cliente UE oggi è WCAG 2.1 AA come minimo contrattuale, con WCAG 2.2 AA come target consigliato (è già la base di EN 301 549 v4.1.1); il report di Carlo deve dire quale versione ha usato.
- "Autocritica del design" = un secondo passaggio indipendente (modello/prompt diverso, il giudice indipendente già progettato) con criteri espliciti, più regole deterministiche; mai lo stesso contesto che ha generato.

| Capacità | Stato dell'arte (fonte) | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| `design-critic` | UICrit, visual prompting (arXiv) | Critico a due chiamate (testo, poi localizzazione), rubrica fissa (gerarchia, contrasto, allineamento, coerenza token), punteggio con motivazione, cross-check su stima di un secondo modello | Rubrica + critica testuale di uno screenshot + elenco difetti verificabili da regole | Localizzazione inaffidabile: ogni difetto deve avere prova (misura/contrasto) |
| `a11y-audit` | axe-core ~57% (issue GitHub), EN 301 549 | Pipeline: axe/Lighthouse + controlli manuali guidati (tastiera, screen reader, zoom, target size WCAG 2.2) + report con livello di copertura dichiarato | axe in headless su pagine statiche + checklist manuale | EAA dal 28/6/2025; mai scrivere «conforme» se coperto solo da automatico |
| `utenti-simulati` | UXAgent, Agent A/B | Persona-agenti per pre-test e ricerca di blocchi nel flusso; etichetta obbligatoria «simulato», mai usato come prova di mercato | 5-10 persone su un flusso, replay e lista attriti | Bias e distribuzione ristretta; trasparenza verso i clienti (AI Act art. 50, vedi sezione 4) |
| `usabilita-umana` | Pre-test simulato poi test reali (vedi UXAgent) | Piano di test con 5 utenti reali, script, consenso e minimizzazione dei dati | Modello di piano + modulo di consenso | GDPR: dati di terzi già coperti dalla spec esistente |
| `qualita-visiva-score` | UICrit (punteggi di 7 esperti) | Punteggio composito (regole + critico) tarato su un set di schermate valutate dall'owner e dai professionisti | Set di taratura di 30-50 schermate | Non esiste benchmark UE; non usare come unica porta di promozione |

### Gaps
- Nessuna fonte su euristiche di Nielsen automatizzate in modo valutato, né su metriche di qualità visiva oltre UICrit.
- WCAG 3.0: non cercato. Testo ufficiale della Determinazione AgID e importi sanzionatori: non verificati.

## 3. Product management: scoperta, sintesi di ricerca, roadmap, prezzi, metriche, PRD

### Takeaway
La base di evidenza seria è sottile: poca ricerca indipendente, molto marketing di vendor. L'unico trend ben documentato è lo spostamento da PRD scritto a prototipo funzionante generato; i rischi (allucinazione, bias, prototipi non industrializzabili) sono dichiarati ma non misurati con benchmark.

### Cited Findings
- Un lavoro arXiv inquadra il PM agentico in un "modello co-evolutivo": nella scoperta il PM passa dalla raccolta manuale all'interpretazione di insight generati da AI e alla convalida con ricerca umana; casi Airbnb e Intuit. — [arXiv 2507.01069](https://arxiv.org/pdf/2507.01069)
- Guide e vendor indicano Claude per PRD, user story e criteri di accettazione, e Lovable, Replit, v0, Cursor per prototipi veloci; sono fonti di parte (Rocket, Builder.io, Bubble, Alloy). — [IIT Kanpur, AI per PM](https://www.eicta.iitk.ac.in/knowledge-hub/product-management/best-ai-tools-for-product-managers); [Builder.io](https://builder.io/blog/ai-prototyping-product-managers)
- Alcuni team dichiarano di aver sostituito i PRD con prototipi AI; altri notano che i prototipi AI falliscono quando entra l'ingegneria. — [LogRocket](https://stories.logrocket.com/p/thought-leadership-how-we-replaced-prds-ai-prototypes); [HackerNoon](https://hackernoon.com/why-most-ai-prototypes-fail-when-engineering-gets-involved)
- Per le sintesi con utenti simulati valgono i limiti della sezione 2 (distribuzioni strette, bias WEIRD).

### Inferences
- Carlo fa bene: sintesi di fonti dichiarate, bozza di PRD con criteri di accettazione, scenari, prototipo di cui si può provare il flusso. Fa male senza umano: scegliere cosa costruire sulla base di dati inventati o simulati, stimare domanda e prezzo, decidere priorità senza dati di prodotto reali (inferenza dalle fonti sui bias, non misurata).
- Per l'owner (sviluppatore/progettista con reddito come obiettivo) il percorso "idea → verifica di mercato → prototipo → MVP" va chiuso con porte decisionali umane e con tetti di spesa, non con pura generazione.

| Capacità | Stato dell'arte (fonte) | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| `idea-to-product` | Prototipo-prima-del-PRD (LogRocket, Builder.io) | Flusso a porte: problema → ipotesi con evidenze citate → prototipo → test → decisione go/no-go dell'owner | Modello di scheda ipotesi (cosa credo, prova, cosa la falsifica) | Nessun numero di mercato senza fonte («da verificare») |
| `ricerca-utenti-sintesi` | UXAgent, silicon sampling (arXiv) | Sintesi di interviste reali con citazioni tracciabili; etichetta «simulato» se persone-agente | Sintesi con ogni affermazione legata a una citazione | GDPR sui dati delle interviste; consenso |
| `prd-e-criteri` | Claude/LLM per PRD (IIT Kanpur) | PRD breve con criteri di accettazione testabili collegati ai test del coding agent esistente | PRD da template + test di accettazione | Prototipo ≠ prodotto: elencare ciò che manca per l'industrializzazione |
| `prezzi-e-metriche` | Nessuna fonte forte trovata | Modelli di prezzo e metriche come ipotesi da testare, mai come raccomandazione | Foglio di calcolo con assunzioni visibili | Soldi reali: tetti e approvazione; no pratiche ingannevoli sui clienti |

### Gaps
- Nessun benchmark indipendente su allucinazioni o qualità di roadmap/prioritizzazione/pricing prodotti da agenti. Cifre di adozione trovate (es. «63% delle grandi imprese») sono senza fonte e non usate.
- Non coperti per mancanza di fonti primarie: discovery con interviste condotte da agenti vocali, strumenti PM specifici (Productboard, Linear, ecc.), metriche (North Star, retention).

## 4. Diritti: copyright, licenze, marchi, trasparenza (UE/Italia)

### Takeaway
In Italia la tutela d'autore richiede apporto umano determinante (L. 132/2025, art. 25): un output ottenuto solo con prompt rischia di non essere proteggibile, quindi Carlo deve registrare l'apporto umano. Dal 2 agosto 2026 pesano gli obblighi di trasparenza AI Act (art. 50). Il permesso d'uso commerciale di un generatore non è un'autorizzazione di marchio.

### Cited Findings
- Legge 23 settembre 2025, n. 132, in vigore dal 10 ottobre 2025: l'art. 25 modifica l'art. 1 L. 633/1941 aggiungendo "umano" alle opere dell'ingegno; le opere create con l'ausilio dell'IA sono tutelate se frutto del lavoro intellettuale dell'autore (apporto umano determinante). Introduce l'art. 70-septies sul text and data mining per addestrare modelli, nel rispetto degli artt. 70-ter e 70-quater (opt-out); fonti secondarie indicano anche una sanzione penale in art. 171-ter lett. a-ter (non confermata dalla pagina letta: da verificare sul testo). Il testo ufficiale in Gazzetta non è stato letto. — [Edotto](https://edotto.com/articolo/intelligenza-artificiale-nuove-regole-su-competenza-e-diritto-dautore); [Il Sole 24 Ore](https://ntplusdiritto.ilsole24ore.com/art/il-ddl-intelligenza-artificiale-approda-gazzetta-AHtFYKqC); [Consulenza.it](https://www.consulenza.it/Contenuti/News/news/9514/legge-sullai-e-diritto-dautore-cosa-cambia-e)
- Una clausola contrattuale può assegnare al cliente l'output, ma non crea un diritto d'autore che non esiste; contratti con fornitori, dati di addestramento e manleve determinano i rischi residui. — [Agenda Digitale](https://www.agendadigitale.eu/mercati-digitali/diritto-dautore-e-ia-perche-loutput-non-e-sempre-del-cliente/)
- US Copyright Office, Parte 2 (29 gennaio 2025): con la tecnologia attuale i soli prompt non danno controllo sufficiente per l'autorialità; contano il materiale umano fornito e percepibile nell'output, la selezione e l'arrangiamento creativi, le modifiche; analisi caso per caso. Riferimento comparativo, non diritto italiano. — [Copyright Alliance, sintesi](https://copyrightalliance.org/ai-report-part-2-copyrightability/); [IPWatchdog](https://ipwatchdog.com/2025/01/29/part-two-copyright-office-ai-report-says-creative-prompting-doesnt-constitute-authorship/)
- AI Act art. 50: il Codice di condotta su marcatura ed etichettatura dei contenuti generati ha avuto bozze a dicembre 2025 e marzo 2026; secondo una fonte la versione finale è del 10 giugno 2026 (non verificata sul sito della Commissione). Le bozze propongono marcatura a più livelli (metadati più watermark), strumenti di rilevazione e un'icona UE comune. — [Commissione UE, bozza del codice](https://digital-strategy.ec.europa.eu/en/news/commission-publishes-first-draft-code-practice-marking-and-labelling-ai-generated-content); [Kennedys](https://kennedyslaw.com/en/thought-leadership/article/2026/the-eu-ai-act-s-draft-code-of-practice-on-marking-and-labelling-of-ai-generated-content-what-providers-and-deployers-need-to-know/)
- Omnibus digitale AI: accordo provvisorio del 7 maggio 2026 che sposta l'obbligo di marcatura leggibile da macchina (art. 50(2)) dal 2 agosto al 2 dicembre 2026, solo per sistemi generativi già sul mercato prima del 2 agosto 2026; l'art. 50(1) (dichiarare di parlare con un'AI) resta dal 2 agosto 2026. Fonti in conflitto sullo stato di adozione formale: da verificare in Gazzetta ufficiale UE. — [William Fry](https://www.williamfry.com/knowledge/eu-ai-act-omnibus-deal-reached-postponed-deadlines-watermarking-compromise-and-the-nudificiation-prohibition/); [Taylor Wessing](https://taylorwessing.com/en/insights-and-events/insights/2026/05/the-eu-digital-omnibus-on-ai-what-the-political-deal-means); [iubenda](https://www.iubenda.com/en/?p=222226)
- Provenienza: C2PA è metadato (si perde con molti flussi di editing), SynthID è watermark nel contenuto (Google: Imagen, Veo, Lyria, Gemini); nessuno dei due è a prova di manomissione. Una segnalazione (singolo autore, test non ufficiale) sostiene che Sora incorpori C2PA solo se il video è scaricato senza watermark visibile. — [Trust Insights](https://www.trustinsights.ai/blog/2026/04/ai-watermarks/); [EA Forum](https://forum.effectivealtruism.org/posts/oMJzXc79CexLqi52F/openai-does-not-appear-to-be-applying-watermarks-honestly)
- Marchi: per la registrazione conta la distintività, non l'autore (fonti di studi legali, non testi EUIPO); il permesso commerciale della piattaforma non equivale a una verifica di anteriorità; la maggior parte dei generatori non avvisa se l'output somiglia a un marchio esistente; la responsabilità ricade di norma sull'utente. EUIPO ha lanciato "Early TM Screening" (novembre 2025, da verificare). — [Mondaq](https://www.mondaq.com/uk/trademark/1656760/from-pixels-to-problems-ai-image-generators-and-trade-mark-risks); [TCI Law](https://www.tcilaw.de/en/ai-generated-content-and-trademark-law/); [Canella Camaiora](https://canellacamaiora.it/?p=36220)

### Inferences
- Il registro di provenienza (strumento, versione, prompt, interventi umani, data) serve due volte: dimostra l'apporto umano per la tutela d'autore e tiene traccia dei termini di licenza di quel momento.
- Il disclosure "contenuto generato da AI" verso terzi è già nella spec «trasparenza AI verso terzi»: qui va solo agganciato ai deliverable di design (immagini, video, voce).
- Un controllo anteriorità per marchi/loghi (EUIPO TMview/eSearch o simili) deve precedere la consegna di qualsiasi logo o nome; non è automatizzabile al 100%: serve revisione umana o di un consulente.

| Capacità | Stato dell'arte (fonte) | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| `registro-provenienza-asset` | L. 132/2025 art. 25; USCO parte 2; C2PA | Per ogni asset: modello+versione, prompt, fonti di input, modifiche umane, licenza/termini al momento, indennizzo sì/no; manifest C2PA quando possibile | File JSON per progetto accanto all'asset | Termini in cambiamento; non dichiarare «tutelato da copyright» |
| `etichetta-AI` | AI Act art. 50, Codice di condotta | Marcatura (metadati, watermark se il generatore lo offre) ed etichetta visibile su deepfake/contenuti pubblicati | Etichetta testuale + metadati sui deliverable | Date: art. 50(1) dal 2/8/2026; 50(2) differito al 2/12/2026 per legacy, da verificare |
| `verifica-marchio` | Studi legali, EUIPO (non primaria) | Ricerca di anteriorità + lista di rischio + passaggio a un umano/consulente | Ricerca manuale guidata su registro UE | Mai affermare «libero da marchi»; responsabilità sull'utente |
| `licenze-font-stock` | Non trovata fonte primaria | Registro licenze (font, stock, icone) con ambito d'uso e scadenza; preferire open (OFL) | Elenco licenze per progetto | Da verificare: clausole sull'uso AI delle licenze font/stock |

### Gaps
- Testo ufficiale L. 132/2025 (art. 25, 171-ter a-ter, eventuale obbligo di informazione al cliente nei contratti professionali) non letto in Gazzetta/Normattiva.
- Termini commerciali primari di Sora, Veo, Imagen, Flux, Firefly partner: non ottenuti. EUIPO Guidelines non lette. Licenze font/stock rispetto all'AI: nessuna fonte. Direttiva UE sul copyright (art. 4 DSM/opt-out) e causa Getty/Stability ecc.: non cercati.

## 5. Altre competenze professionali e interfaccia con le spec esistenti

### Takeaway
Dalle fonti raccolte emergono con prove solo scrittura/PRD e presentazioni (SlideAudit). Video editing, motion, 3D e scrittura professionale non hanno fonti in questa ricerca: restano da ricercare prima di una spec.

### Cited Findings
- Per le presentazioni esiste un dataset e una tassonomia per valutazione automatica (SlideAudit) ma il trasferimento dal critico UI è parziale (F1 0,477). — [arXiv 2508.03630](https://arxiv.org/pdf/2508.03630)
- Figma Buzz porta la produzione di asset di brand su larga scala con template coerenti. — [Figma press release](https://www.figma.com/blog/config-2025-press-release/)

### Inferences
- Interfaccia con spec esistenti: (1) dal gusto/estetica dell'owner Carlo riceve un brief di stile come vincolo (token, riferimenti), non lo ridefinisce; (2) dalla creatività riceve le idee e le trasforma in deliverable verificabili; (3) il ciclo di auto-estensione può ospitare nuove capacità di design come plugin MCP, con giudice indipendente (critico) per la promozione; (4) la sicurezza dei plugin MCP vale anche per il server Figma (scrittura = rischio più alto); (5) dati di terzi e GDPR si applicano a ricerca utenti.
- Fase 1 consigliata per l'insieme: `design-system-token` + `registro-provenienza-asset` + `a11y-audit` + `design-critic` (tutti poco costosi, locali, verificabili) prima di generazione costosa.

### Gaps
- Nessuna fonte su video editing, motion, 3D, brand identity professionale, scrittura professionale; da ricercare con una nuova passata se l'owner li vuole.

## Punti chiave per il redattore
1. Token DTCG 2025.10 + MCP di design = base indipendente dal fornitore.
2. Output sempre editabile e ancorato ai token; il solo PNG è un deliverable inferiore.
3. Valutazione a tre livelli (regole, critico LLM, umani); i limiti vanno dichiarati: automatico a11y ≈ 57% al massimo, utenti simulati non per inferenza.
4. Diritti: apporto umano (L. 132/2025), registro di provenienza, etichetta AI, anteriorità del marchio. Date AI Act e EN 301 549 v4.1.1 sono instabili: «da verificare».
5. Product management: poca evidenza indipendente; porte decisionali umane e tetti di spesa per ogni azione con denaro reale.
