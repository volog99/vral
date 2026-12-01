# Agenti AI che progettano e costruiscono software, siti e app end to end: stato dell'arte 2025-2026 e capacità mancanti a Carlo

Data della ricerca: 2026-11-03. Confine: Carlo ha già coding agent headless in clone isolato, coordinatore multi-agente, auto-estensione, sicurezza modelli/plugin MCP, trasparenza AI, dati di terzi (GDPR). Qui solo ciò che manca per essere il migliore, con l'interfaccia verso l'esistente.

Avvertenza generale sulle fonti: molti numeri di benchmark arrivano da aggregatori e blog, non dai siti ufficiali; i nomi dei modelli sono quelli riportati dalle fonti (alcuni non verificati da me). Dove la fonte è secondaria lo scrivo. Le norme (CRA, Play, Apple) vanno ricontrollate sul testo ufficiale prima di diventare requisiti vincolanti nella spec.

---

## 1. Coding agent: punteggi benchmark e pratiche che muovono i risultati

### Takeaway
Sui benchmark agentici (Terminal-Bench 2.0, SWE-bench Pro) i migliori sistemi sono 2026 e il vantaggio viene tanto dall'harness (lo scaffold attorno al modello) quanto dal modello: la stessa famiglia di modelli sposta il punteggio di molti punti cambiando harness. I top 10 di Terminal-Bench stanno in ~7 punti con intervalli di confidenza sovrapposti, quindi l'ordine è poco affidabile. Le pratiche con evidenza sono: harness con stato persistente tra sessioni (feature list + progress file + commit incrementali), spec-driven, test come criterio di accettazione, e misura onesta (l'RCT METR mostra che la percezione di velocità può essere falsa).

### Cited Findings
- Terminal-Bench 2.0 (89 task, 142 voci pubblicate, mediana 44%): in testa NexAU-AHE con GPT-5.5 84,7% (±2,1), LemonHarness 84,5%, Capy con GPT-5.5 83,1%, Codex CLI con GPT-5.5 82,2%, WOZCODE con Claude Opus 4.7 80,2%, TongAgents con Gemini 3.1 Pro 80,2%; data dello snapshot non indicata sulla pagina — [Snorkel leaderboard Terminal-Bench 2.0](https://snorkel.ai/leaderboard/terminal-bench-2-0/)
- Al lancio (novembre 2025) il primo era Codex CLI con GPT-5 al 49,6%; quindi circa +35 punti in meno di un anno — [VentureBeat via ricerca](https://venturebeat.com/ai/terminal-bench-2-0-launches-alongside-harbor-a-new-framework-for-testing) (cifra riportata dal riassunto di ricerca, pagina non aperta direttamente)
- SWE-bench Pro pubblico (Scale): 1.865 task in 41 repository professionali; set pubblico 731, privato 276 (18 codebase di startup), held-out 858; repo copyleft/proprietari per ridurre la contaminazione; metrica resolve rate (fail-to-pass + pass-to-pass). Classifica pubblica vista: Muse Spark 1.1 61,5%, gpt-5.4 xHigh 59,1%, claude-opus-4-6 thinking 51,9%, gemini-3.1-pro 46,1%; data non indicata — [Scale Labs SWE-Bench Pro](https://labs.scale.com/leaderboard/swe_bench_pro_public)
- Aggregatori danno cifre molto più alte e incoerenti (da 69% a 99% su varianti "V2"); uno stima che lo scaffolding sposti i punteggi di 5-10 punti; il set pubblico può essere contaminato. Trattare come non verificato — [MorphLLM/aggregatori, sintesi di ricerca](https://www.morphllm.com/swe-bench-pro)
- Devin: tasso di merge delle PR stimato 34% → 67% in un anno (marzo 2026) da un blog; un tracker più recente dà 60,3% (38.374 su 63.599 PR, 22/06-16/08/2026). Fonti secondarie, definizioni diverse — [AgentMarketCap](https://agentmarketcap.ai/blog/2026/04/07/agent-as-pull-request-paradigm-autonomous-pr-submission)
- Cursor background agent: asincrono, attivabile da Slack/Linear/GitHub, fino a 8 in parallelo; Jules 51,8% su SWE-bench Verified contro 80,8% di Claude Code (blog secondario); nessun dato di merge rate primario per Cursor/Jules/OpenHands — [SSOJet](https://ssojet.com/blog/best-cloud-coding-agents)
- Harness per agenti di lunga durata (Anthropic Engineering): il problema è che ogni sessione parte senza memoria; riassunti secondari descrivono un initializer agent che crea init.sh, un file di progresso e una feature list JSON con tutte le feature inizialmente "incomplete", poi lavoro una feature per volta con commit descrittivi. I dettagli (200+ requisiti, nomi file) vanno verificati sul post originale — [Anthropic Engineering](https://anthropic.com/engineering/effective-harnesses-for-long-running-agents)
- Spec-driven development: GitHub Spec Kit (open source, agent-agnostico, 30 integrazioni, flusso specifica → piano → task → implementazione) e Kiro (IDE AWS, spec → design → task, criteri in notazione EARS, legato all'IDE); altri: BMAD-METHOD, OpenSpec, Tessl; un paper arXiv di febbraio 2026 (citato da Morph) classifica livelli di rigore della spec — [GitHub Spec Kit](https://github.github.com/spec-kit/), [Morph](https://www.morphllm.com/spec-driven-development), [Respan](https://www.respan.ai/market-map/compare/kiro-vs-spec-kit)
- RCT METR (luglio 2025): 16 sviluppatori esperti, 246 task su repo open source maturi; con AI il 19% più lenti, mentre si aspettavano -24% di tempo e dopo credevano +20%; campione piccolo, strumenti poi migliorati. Altro studio (96 ingegneri Google) -21% di tempo su un task enterprise — [The Decoder](https://the-decoder.com/ai-coding-can-make-developers-slower-even-if-they-feel-faster/), [eWeek](https://eweek.com/news/news-ai-tools-slow-developer-productivity-study) (fonti secondarie; post METR non letto)
- Sicurezza del codice generato: Veracode 2025 (80 task, oltre 100 LLM) vulnerabilità nel 45% dei casi; Java >70%; XSS non protetto 86%, log injection 88%; la sicurezza non migliora con modelli migliori. Fonte di un venditore di strumenti di sicurezza — [Veracode GenAI Code Security Report](https://www.veracode.com/genai-code-security-report)

### Inferences
- Carlo non deve inseguire un punteggio di modello (il modello è sostituibile): il valore sta nell'harness proprio e nella misura locale. Servono benchmark interni (un set di task veri dei progetti dell'owner) e non solo leaderboard pubbliche.
- La lezione METR + merge rate implica che Carlo deve misurare l'efficacia reale (PR accettate, tempo, difetti sfuggiti) invece di fidarsi della sensazione.

Tabella capacità (formato richiesto):

| Capacità | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| **Harness a stato persistente** (`HarnessProgetto`) | Feature list JSON + progress file + commit per feature ([Anthropic 2025/26](https://anthropic.com/engineering/effective-harnesses-for-long-running-agents)) | Ogni progetto ha `spec/features.json` (id, criterio di accettazione, stato), `PROGRESS.md`, script di avvio ambiente; il coordinatore passa solo ID feature al coding agent headless; interfaccia: input = clone isolato + feature id, output = commit + esito test | Un file features.json e un progress per progetto, un'unica feature per sessione | Il modello non può marcare "fatto" da solo: lo stato lo conferma il test/giudice indipendente (già nel ciclo auto-estensione) |
| **Spec-driven con criteri verificabili** (`SpecAFeature`) | Spec Kit / Kiro, EARS ([GitHub](https://github.github.com/spec-kit/)) | Ogni richiesta dell'owner diventa spec → piano → task con criteri EARS testabili prima del codice; l'owner approva solo la spec | Template spec in italiano per l'owner, tradotto in task in inglese | Evidenza che la spec migliori i risultati è per ora soprattutto aneddotica: da misurare in locale |
| **Banco di prova interno** (`BancoCarlo`) | Terminal-Bench/SWE-bench Pro con harness a CI; scaffolding ±5-10 punti ([Scale](https://labs.scale.com/leaderboard/swe_bench_pro_public)) | Set di 20-50 task storici dei progetti dell'owner con test nascosti; ogni cambio di modello/harness/prompt passa il banco prima della promozione (si aggancia al giudice indipendente) | 10 task, esecuzione manuale al cambio modello | Contaminazione se i task finiscono nei prompt; costo token: limitare |
| **Metrica di efficacia reale** (`MisuraEfficacia`) | RCT METR: percezione ≠ realtà ([Decoder](https://the-decoder.com/ai-coding-can-make-developers-slower-even-if-they-feel-faster/)) | Registro per task: tempo, token, PR accettate senza modifica, difetti riaperti; rapporto mensile all'owner | Tre colonne in un CSV | Niente dati di terzi nel registro |

### Gaps
- Nessun numero primario su SWE-bench Verified aggiornato (la ricerca ha dato solo cifre di blog; il benchmark è probabilmente saturo/contaminato, ma non verificato).
- Nessun dato primario di Cognition/Cursor/Google (Jules) sul merge rate; per OpenHands e SWE-agent nessun dato verificato.
- Efficacia di multi-agent review e di test-first: non ho trovato studi controllati affidabili in questa ricerca; l'evidenza è aneddotica.
- Il post Anthropic è stato letto solo come snippet; dettagli da verificare.

---

## 2. Architettura e requisiti: elicitazione, design doc, scelta stack, threat model

### Takeaway
Gli strumenti più maturi sono quelli di spec-driven development (specifica e design come artefatti versionati). Per il threat modeling automatico l'unico lavoro trovato è ASTRIDE (diagrammi → STRIDE per sistemi agentici); non ho trovato prove solide di agenti che elicitano requisiti o scelgono lo stack in modo affidabile. Quindi qui Carlo deve costruire un processo, non adottarne uno già dimostrato.

### Cited Findings
- Kiro impone spec → design → task → implementazione con criteri di accettazione EARS; Spec Kit fa lo stesso in modo agent-agnostico — [Morph](https://www.morphllm.com/spec-driven-development), [GitHub Spec Kit](https://github.github.com/spec-kit/)
- ASTRIDE (arXiv 2512.04785, dic. 2025): piattaforma che applica STRIDE (con una categoria aggiuntiva specifica per agenti AI) partendo da diagrammi di architettura, con modelli visione-linguaggio e un LLM di ragionamento — [arXiv ASTRIDE](https://arxiv.org/html/2512.04785v1)
- STRIDE-AI (arXiv 2605.17163, maggio 2026): adattamento STRIDE per sistemi di AI generativa con strumento web — [alphaXiv](https://www.alphaxiv.org/abs/2605.17163.md)
- Gli AI app builder mostrano il costo di non fare il threat model: CVE-2025-48757 (Lovable, fino al 2025-04-15): RLS insufficiente permette lettura/scrittura non autenticata di tabelle dei siti generati, CWE-863, CVSS 9,3 (listing PT Security); cifre di scansione (170 su 1.645 app) non verificate su fonte primaria; i builder hanno poi migliorato i default ma le policy RLS suggerite dall'AI possono essere troppo permissive — [Intruder CVE-48757](https://cvemon.intruder.io/cves/CVE-2025-48757), [Pluto Security](https://blog.pluto.security/p/cve-202548757-what-happened-why-it-b22)

### Inferences
- Il threat model dovrebbe essere un passo obbligatorio della spec per ogni progetto con dati utente o rete, prodotto da un agente e verificato da un secondo (revisore diverso, coerente con la regola "l'autore non approva da solo").
- Le Architecture Decision Record (ADR) con motivazione della scelta stack sono utili per la manutenzione e per la memoria di Carlo; non ho fonti che dimostrino la qualità degli agenti nel sceglierlo, quindi la scelta stack va fatta con criteri dichiarati (manutenzione a lungo termine, costo, competenze dell'owner), non lasciata al modello.

| Capacità | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| **Intervista requisiti** (`IntervistaRequisiti`) | Spec-driven tool partono da una richiesta già chiara; nessun dimostrato elicitatore autonomo (gap) | Carlo fa max 5 domande mirate in italiano all'owner (utenti, dati, budget, vincoli legali, scadenza), poi scrive la spec e la fa approvare; ogni domanda già risposta nel fascicolo owner non si ripete | Checklist fissa di 5 domande | Dati sensibili solo nel caveau; non inventare requisiti non detti: marcare «ipotesi» |
| **ADR e scelta stack** (`SceltaStack`) | Nessuna fonte primaria (gap) | `docs/adr/NNN.md` per progetto: opzioni, criteri, scelta, costo, via d'uscita | Template ADR | Lock-in, licenze delle dipendenze (verificare compatibilità con uso commerciale) |
| **Threat model automatico** (`ModelloMinacce`) | ASTRIDE, STRIDE-AI ([arXiv](https://arxiv.org/html/2512.04785v1)) | Dal diagramma di flusso dati del progetto genera STRIDE + checklist OWASP; output `docs/threat-model.md`, rivisto da un secondo agente; ogni minaccia ha mitigazione o rischio accettato firmato dall'owner | STRIDE su testo (elenco componenti e confini di fiducia) | Falsi senso di sicurezza: il threat model non sostituisce test e SAST |

### Gaps
- Nessuna prova trovata su agenti che elicitano requisiti in autonomia con qualità misurata.
- Nessun paper 2025 trovato che generi STRIDE da design doc testuali (solo da diagrammi).
- Nessuna fonte su agenti che scelgono lo stack con valutazione indipendente.

---

## 3. Consegna web e app: builder, mobile, store, deploy, osservabilità, costi

### Takeaway
I builder (Lovable, v0, Bolt, Replit) producono veloce ma con falle di sicurezza di configurazione (RLS). Le regole degli store non vietano il codice scritto dall'AI, ma vietano pattern precisi: Apple (linea 2.5.2) l'esecuzione/scarico di codice che cambia la funzionalità dopo la revisione; Google Play impone API target aggiornato, registrazione sviluppatori e dichiarazioni sui dati inclusi servizi AI di terzi. Per Carlo, che pubblicherebbe a nome dell'owner, serve una pipeline di rilascio con gate di conformità store.

### Cited Findings
- Apple, marzo 2026: bloccati aggiornamenti di Replit e Vibecode e rimossa l'app Anything; Apple dice che il problema non è il "vibe coding" ma le violazioni delle App Review Guidelines (2.5.2: niente download o esecuzione di codice che modifica le funzioni dell'app); Anything è tornata a inizio aprile; a maggio 2026 si riporta che Apple discute come ammettere app con agenti AI; nessun testo ufficiale nuovo trovato; cita anche la regola 4.2 (funzionalità minime) contro i wrapper di siti — [MediaNama](https://www.medianama.com/2026/04/223-apple-vibe-coding-app-ban-anythng/), [Storyboard18](https://storyboard18.com/digital/apple-removes-anything-from-app-store-says-violations-not-vibe-coding-behind-crackdown-93790.htm), [Adalo](https://www.adalo.com/posts/apple-app-store-vibe-coding-guideline-2-5-2/) (tutte secondarie)
- Google Play, aggiornamento 15 luglio 2026: la policy User Data copre le integrazioni AI di terzi (dichiarare in privacy policy e Data safety, consenso prima del primo trasferimento); nuove app e aggiornamenti con target API 36 dal 31 agosto 2026 (con estensione riportata al 1 novembre 2026); app non classificate vietate; READ_CALL_LOG non più ammesso per verifica telefonica — [eCorpIT](https://ecorpit.com/google-play-july-2026-policy-update-ai-user-data-compliance/) (riassunto di blog su annuncio Google: verificare su Play Console policy center)
- Android developer verification: applicazione dal 30 settembre 2026 in Brasile, Indonesia, Singapore, Thailandia sui dispositivi certificati; estensione globale prevista dal 2027; sideload da sviluppatori non verificati resta possibile con un flusso avanzato; discrepanza fonti Android 7 vs 8 e oltre — [Android Developers Blog 2026](https://android-developers.googleblog.com/2026/03/android-developer-verification-rolling-out-to-all-developers.html), [developer.android.com](https://developer.android.com/developer-verification)
- Google ha bandito circa 80.000 account sviluppatore (2026, titolo della fonte) — [Help Net Security](https://www.helpnetsecurity.com/2026/02/20/google-strengthens-android-safe-app-ecosystem/)
- Regola "app a basso valore" per wrapper di API di modelli: fonte unica, non ufficiale, non confermata — [AppsOps](https://appsops.store/news/google-play-ai-content-policy-low-value-apps-2026)
- Osservabilità e costi di agenti: pattern comune = span con token usage secondo le convenzioni OpenTelemetry GenAI, allarme sul consumo orario, tetto di budget per traccia che interrompe il ciclo; ma la standardizzazione del budget non c'è (11 framework testati, 3 approcci diversi); fonti per lo più di vendor — [agent-budget-semantics (PyPI)](https://pypi.org/project/agent-budget-semantics/0.1.0/), [OneUptime](https://oneuptime.com/blog/post/2026-02-19-observability-for-ai-agents-why-your-llm-apps-are-flying-blind/markdown)

### Inferences
- Per app che l'owner pubblica sugli store Carlo deve fare un controllo di conformità pre-invio (API target, Data safety, privacy policy, assenza di codice scaricato eseguito, account sviluppatore verificato) e non può mai caricare da solo: l'invio allo store è un'azione con denaro/identità, quindi soggetta ad approvazione (account sviluppatore Google Play e Apple Developer sono a pagamento e legati all'identità dell'owner).
- Se un'app incorpora un'AI di terzi, la trasparenza AI e i dati di terzi (già progettati) si agganciano alla dichiarazione Data safety e alla privacy policy.
- Backend preferibile a "client → database diretto": richiesta esplicita da inserire nella spec del builder interno per evitare il rischio tipo CVE-2025-48757.

| Capacità | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| **Pipeline di rilascio web/app** (`RilascioProgetto`) | Deploy via CI; store con requisiti sopra | Percorso unico: build riproducibile → test → SAST/dipendenze → firma → bozza di scheda store → approvazione owner → invio; versione e changelog automatici; rollback documentato | Solo web statico + APK interno (sideload) senza store | Pubblicazione = azione con effetto esterno: richiede approvazione e audit; costi account store (importo da verificare) |
| **Controllo conformità store** (`ConformitaStore`) | [Google](https://ecorpit.com/google-play-july-2026-policy-update-ai-user-data-compliance/), [Apple](https://www.medianama.com/2026/04/223-apple-vibe-coding-app-ban-anythng/) | Checklist versionata con data di verifica; lo script legge manifest/target API/permessi e blocca il rilascio se non conforme; la checklist si aggiorna a mano da fonti ufficiali (non dal modello) | Lista di 10 controlli in un file | Le regole cambiano spesso: marcare data e fonte; GDPR e Data safety coerenti |
| **Stack mobile** (`ScelaMobile`) | Nessuna fonte primaria su Flutter/React Native/Kotlin per agenti AI (gap) | Default: Kotlin nativo per companion Android (esiste già), web/PWA per il resto; iOS solo se l'owner lo vuole (richiede Mac e account Apple) | Nessuno nuovo | Costo hardware/abbonamenti da verificare |
| **Telemetria e costi dei progetti** (`TelemetriaProgetto`) | Convenzioni OTel GenAI, budget per traccia | Ogni progetto pubblicato ha health check, log strutturati senza dati personali, allarme su errori; per le chiamate AI tetto di spesa per giorno/progetto con spegnimento automatico | Health check + tetto token giornaliero | Log con dati personali = GDPR; chiavi API mai nel client |

### Gaps
- Nessun testo ufficiale Apple o Google Play letto direttamente su "AI-generated apps": solo riassunti secondari (alcuni di bassa qualità). Linea guida 2.5.2 e 4.2 vanno lette dal testo Apple.
- Non ho trovato fonti sull'esito dell'applicazione del 30 settembre 2026 né su costi attuali degli account sviluppatore.
- Nessun dato su v0/Bolt/Replit Agent oltre ai casi di cronaca; né confronto Flutter/React Native.
- Costi di deploy/hosting non cercati.

---

## 4. Qualità e sicurezza: test, mutation, fuzzing, SAST, supply chain, segreti, CRA

### Takeaway
Il test generato dall'AI è più utile se guidato da mutanti (Meta ACH: 73% dei test accettati dagli ingegneri) e il fuzzing con AI è maturo (AIxCC: 54 vulnerabilità sintetiche trovate su 63 sfide e 43 corrette). La supply chain è il rischio concreto 2025-2026 (worm Shai-Hulud, anche con provenance valida). Dal 11 settembre 2026 il CRA impone la segnalazione di vulnerabilità sfruttate e incidenti per i prodotti con elementi digitali sul mercato UE; gli obblighi principali dal 11 dicembre 2027.

### Cited Findings
- Meta ACH (Automated Compliance Hardener, FSE Companion 2025, arXiv 2501.12862): un LLM genera mutanti da un problema in testo libero, un secondo agente scarta i mutanti equivalenti, poi si generano test che uccidono i sopravvissuti; applicato a 10.795 classi Kotlin Android: 9.095 mutanti e 571 test; rilevatore di equivalenza precisione 0,79/recall 0,47, 0,95/0,96 con preprocessing; 73% dei test accettati, 36% giudicati rilevanti alla privacy — [arXiv 2501.12862](https://arxiv.org/html/2501.12862v1), [UCL](https://discovery.ucl.ac.uk/id/eprint/10218052) (cifre dall'abstract e riassunti)
- DARPA AIxCC (finale 2025): vince Team Atlanta; 54 vulnerabilità sintetiche trovate su 63 sfide, 43 corrette; sistemi rilasciati open source; lezione del SoK (arXiv 2602.07666, USENIX Security 2026): gli strumenti tradizionali restano efficaci sui bug comuni, l'AI è migliore sui casi complessi, e vince chi resta operativo su progetti grandi. Stampa riporta numeri diversi (77%/61%): vale DARPA — [DARPA](https://darpa.mil/news/2025/aixcc-results), [arXiv SoK](https://arxiv.org/abs/2602.07666)
- Supply chain: npm provenance si basa su Sigstore/SLSA; PyPI ha attestazioni (PEP 740) dal novembre 2024 e Trusted Publishing con identità OIDC a breve vita — [npm provenance](https://github.com/npm/provenance), [Trail of Bits](https://blog.trailofbits.com/2024/11/14/attestations-a-new-generation-of-signatures-on-pypi/) (info 2024-2025; stato SLSA v1.1 non verificato)
- Worm Shai-Hulud (npm): prima ondata settembre 2025, seconda dal 24 novembre 2025, poi altre campagne fino ad aprile 2026; variante Mini Shai-Hulud (maggio 2026): 373 voci malevole in 169 pacchetti npm e 2 PyPI; si diffonde con token rubati ed esegue in postinstall; versioni malevole hanno superato la verifica di provenance; difese consigliate: bloccare gli script di ciclo di vita di default, cooldown sulle nuove release, ruotare tutti i segreti dopo l'infezione, trattare la CI come superficie d'attacco — [Dark Reading](https://www.darkreading.com/application-security/shai-hulud-worm-clones-spread-code-release%250A), [CSA research note](https://labs.cloudsecurityalliance.org/research/csa-research-note-shai-hulud-ai-supply-chain-20260517-csa-st/), [Flashpoint](https://flashpoint.io/blog/shai-hulud-worm-targeting-npm-supply-chains/)
- CRA (Reg. UE 2024/2847): in vigore dal 10 dicembre 2024; obblighi di segnalazione dall'11 settembre 2026 (vulnerabilità attivamente sfruttate); obblighi principali dall'11 dicembre 2027; copre software e app; approccio speciale per il software libero/open source; marcatura CE, vigilanza dei mercati nazionali, valutazione di terza parte per alcuni prodotti — [Commissione UE](https://digital-strategy.ec.europa.eu/en/policies/cyber-resilience-act)
- Dettagli CRA da fonti non ufficiali: segnalazione entro 24 ore (allerta precoce) e 72 ore (notifica) tramite piattaforma unica ENISA, relazione finale (14 giorni o un mese); SBOM leggibile da macchina e supporto minimo 5 anni; gli obblighi di segnalazione si applicano anche a prodotti già sul mercato (art. 69(3), secondo una fonte); articoli 13, 14, 24, Allegato I — [Advisori](https://www.advisori.de/en/blog/cra-september-2026-vulnerability-reporting-manufacturers-check) (pagina non raggiungibile in lettura; dati dal sommario di ricerca), [Bootlin](https://bootlin.com/blog/cyber-resilience-act-cra-obligations-for-manufacturers/). Il testo EUR-Lex non è stato letto direttamente.

### Inferences
- Se l'owner distribuisce software con scopo commerciale nell'UE (app a pagamento, SaaS con client, firmware) potrebbe essere «fabbricante» ai sensi del CRA: Carlo deve produrre per ogni progetto commerciale SBOM, processo di gestione vulnerabilità, contatto di segnalazione e registro supporto. La qualificazione di un singolo sviluppatore o di un progetto non commerciale/hobby è da verificare con un giurista (esenzione per attività non commerciali citata ma non verificata).
- Le difese anti-Shai-Hulud sono direttamente applicabili: Carlo stesso (e il suo coding agent) installa dipendenze; serve politica «niente script di installazione, età minima del pacchetto, lockfile, segreti mai nell'ambiente del clone».
- Il test generato va validato con mutation testing, non solo con la copertura: un test che non uccide mutanti non vale.

| Capacità | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| **Test guidati da mutanti** (`TestMutanti`) | Meta ACH ([arXiv](https://arxiv.org/html/2501.12862v1)) | Dopo ogni feature, mutation testing sui file toccati (Stryker .NET/PIT/mutmut); soglia di mutation score per la promozione; il coding agent deve scrivere test che uccidono i sopravvissuti | Stryker.NET solo sui moduli di sicurezza di Carlo | Tempo CPU/RAM alti: eseguire notturno, limiti RAM già nel processo |
| **Fuzzing e analisi** (`FuzzAnalisi`) | AIxCC ([DARPA](https://darpa.mil/news/2025/aixcc-results)) | Per parser e input esterni: fuzz harness generati dall'agente + SAST (CodeQL/Semgrep) + scansione dipendenze in CI locale; risultati classificati da un agente giudice | Un fuzz target per ogni parser di input non fidato | Non fuzzare mai sistemi di terzi; solo codice proprio |
| **Politica supply chain** (`CatenaFornitura`) | Shai-Hulud, SLSA/Sigstore ([CSA](https://labs.cloudsecurityalliance.org/research/csa-research-note-shai-hulud-ai-supply-chain-20260517-csa-st/)) | Lockfile obbligatorio, script di installazione disabilitati, cooldown (valore da definire: es. 72 ore, opinione non standard), SBOM generato a ogni build (CycloneDX/SPDX), provenance firmata per release proprie, verifica licenze | `npm ci --ignore-scripts` + SBOM per progetto | La provenance valida non basta: serve anche il cooldown e la rotazione segreti |
| **Segreti** (`GuardiaSegreti`) | Rotazione dopo infezione (fonti sopra) | Scansione segreti pre-commit e in CI, segreti solo da caveau mai nel clone, token a vita breve e a permessi minimi per l'agente | Hook pre-commit di scansione | Rotazione automatica = azione sensibile, con approvazione |
| **Dossier CRA** (`DossierCRA`) | [Commissione UE](https://digital-strategy.ec.europa.eu/en/policies/cyber-resilience-act) | Per ogni progetto distribuito: classificazione (sì/no fabbricante), SBOM, registro vulnerabilità, procedura di segnalazione 24h/72h (se applicabile), periodo di supporto dichiarato, storico aggiornamenti di sicurezza | Scheda per progetto con la risposta «è soggetto al CRA? da verificare» | Obbligo legale: verificare con esperto prima di distribuire a pagamento; sanzioni da verificare sul testo |

### Gaps
- Testo ufficiale CRA (EUR-Lex) non letto: articoli, termini esatti, esenzione per non commerciale e trattamento di un singolo sviluppatore sono da verificare.
- Stato di SLSA v1.1 e di npm/PyPI trusted publishing nel 2026: non trovato.
- Nessuna fonte primaria su cooldown ufficiale npm/pnpm e sulla sua diffusione.
- Nessuna cifra verificata su efficacia di SAST con LLM (falsi positivi) né sui multi-agent review.

---

## 5. Manutenzione di molti progetti: triage, aggiornamenti dipendenze, incidenti, documentazione

### Takeaway
Gli agenti che aprono PR in autonomia sono realtà (Devin, Cursor background agents, Jules), con tassi di merge ~60% secondo tracker non primari: quindi la manutenzione automatica è possibile ma richiede revisione. La ricerca non ha prodotto fonti solide su triage issue, incidenti e documentazione automatica; qui la spec è in gran parte da progettare, collegandosi alle capacità già presenti di Carlo (coordinatore, memoria, pannello).

### Cited Findings
- PR autonome: Devin merge rate 60-67% (stime non primarie); stima di una guida: 20-30% delle PR di Devin richiedono revisione umana — [AgentMarketCap](https://agentmarketcap.ai/blog/2026/04/07/agent-as-pull-request-paradigm-autonomous-pr-submission), [SSOJet](https://ssojet.com/blog/best-cloud-coding-agents)
- Agenti cloud/background lavorano su ticket (Jira/Linear/Slack/GitHub) e aprono PR senza supervisione continua — [SSOJet](https://ssojet.com/blog/best-cloud-coding-agents)
- Nella catena di fornitura gli aggiornamenti automatici hanno un rischio: un aggiornamento fresco può contenere malware (Shai-Hulud, versioni malevole con provenance valida), quindi serve cooldown prima di accettare PR di aggiornamento — [Dark Reading](https://www.darkreading.com/application-security/shai-hulud-worm-clones-spread-code-release%250A)
- CRA richiede gestione delle vulnerabilità per tutto il ciclo di vita e segnalazione rapida: la manutenzione è un obbligo, non una scelta, per software distribuito — [Commissione UE](https://digital-strategy.ec.europa.eu/en/policies/cyber-resilience-act)

### Inferences
- Il «portafoglio progetti» di Carlo ha bisogno di un registro unico (stato, versione, dipendenze, scadenze API target dello store, data fine supporto, contatto sicurezza) e di un ciclo di manutenzione periodico: nuova vulnerabilità nota → valutazione → patch → test → rilascio → comunicazione.
- Gli incidenti di produzione richiedono runbook e un limite di azione (Carlo può spegnere/ritirare una versione, non toccare dati utenti senza approvazione).

| Capacità | Stato dell'arte con fonte | Spec proposta | Fase 1 minima | Rischi/norme |
|---|---|---|---|---|
| **Registro portafoglio** (`PortafoglioProgetti`) | Nessuna fonte specifica (gap) | Tabella: progetto, stato, versione, SBOM, scadenze store/CRA, costo mensile, ultimo test; pannello web | CSV + pagina nel pannello | Dati dei clienti degli app: GDPR |
| **Aggiornamenti dipendenze con cooldown** (`AggiornaDipendenze`) | Agenti PR ([Devin](https://agentmarketcap.ai/blog/2026/04/07/agent-as-pull-request-paradigm-autonomous-pr-submission)); cooldown anti-worm | Bot (Dependabot/Renovate in locale o simile) propone PR; Carlo applica cooldown, test, mutation sui moduli toccati, revisore diverso | Aggiornamenti settimanali, solo patch di sicurezza automatiche in staging | Aggiornamento = rischio supply chain; GitHub Actions solo a mano (regola DEC-033) |
| **Triage segnalazioni** (`TriageSegnalazioni`) | Agenti su ticket ([SSOJet](https://ssojet.com/blog/best-cloud-coding-agents)) | Classifica issue (bug/richiesta/sicurezza), riproduce in clone isolato, propone fix; le segnalazioni di sicurezza vanno in canale privato | Triage solo di segnalazioni ricevute via email/GitHub | Segnalazioni contengono dati personali; non rispondere a nome dell'owner senza approvazione |
| **Gestione incidenti** (`IncidenteProduzione`) | Convenzioni OTel e allarmi di costo ([OneUptime](https://oneuptime.com/blog/post/2026-02-19-observability-for-ai-agents-why-your-llm-apps-are-flying-blind/markdown)) | Runbook per progetto: rilevare (health check) → contenere (disattivare funzione/ritirare release) → correggere → post-mortem; scadenze CRA 24h/72h se applicabile | Runbook di 1 pagina per progetto | Violazioni di dati personali: notifica Garante entro 72 ore (norma GDPR da verificare nel testo) |
| **Documentazione viva** (`DocViva`) | Spec Kit/Kiro tengono spec in repo | README, ADR, changelog e note di rilascio aggiornati a ogni PR; guida per l'owner in italiano | Changelog automatico dai commit | Documenti vecchi non cancellati ma sostituiti con nota (regola progetto) |

### Gaps
- Nessuna fonte su triage automatico delle issue, runbook di incidenti con agenti, o aggiornamento automatico della documentazione.
- Nessun dato su Dependabot/Renovate con agenti AI nel 2026.

---

## Punti chiave per il redattore (priorità proposta)

1. Carlo non compete sul modello ma sull'harness: stato persistente per feature, spec con criteri testabili, giudice indipendente, banco di prova interno. (Aggancia coding agent headless e coordinatore già esistenti.)
2. Misurare l'efficacia vera: l'unico RCT noto (METR, 2025) mostra -19% di velocità per esperti, con percezione opposta; i leaderboard sono rumorosi (scaffold ±5-10 punti, intervalli sovrapposti).
3. La sicurezza del software generato non migliora da sola (Veracode 45%); servono mutation test, fuzzing sul codice di input, SAST, threat model, e per i builder la regola «mai database diretto dal client senza policy verificata».
4. Supply chain: priorità alta per Carlo stesso (installa pacchetti): niente script di installazione, cooldown, lockfile, segreti fuori dal clone.
5. Rilascio: gate di conformità store e approvazione dell'owner sempre prima dell'invio; verificare i testi ufficiali Apple/Google (le fonti trovate sono secondarie). Date da ricordare: target API 36 (31/08/2026, estensione riportata 01/11/2026), developer verification Android (30/09/2026 in 4 paesi, globale dal 2027), CRA segnalazioni dall'11/09/2026 e obblighi principali dall'11/12/2027.
6. CRA: se l'owner distribuisce software commerciale nell'UE, serve il dossier (SBOM, gestione vulnerabilità, segnalazione 24h/72h, supporto): qualificazione giuridica da verificare con un esperto.
7. Manutenzione: registro portafoglio + ciclo patch con cooldown + runbook; le PR autonome richiedono comunque revisione (merge rate ~60% stimato).

Interfaccia con l'esistente: il coordinatore passa a ogni coding agent solo un ID feature e un clone isolato; il giudice indipendente (già nell'auto-estensione) valida; le azioni con effetto esterno (pubblicare, pagare account store, ruotare segreti, notificare autorità) passano dalle classi di fiducia, con audit e revoca; gli output di sicurezza sono trasmessi al pannello.
