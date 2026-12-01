# Sessantotto lacune frenano Carlo sulla strada

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza per l'owner | Carlo, ricerca |

**Sintesi in cinque righe.**
1. Mancano **68 spec**: **23 alta**, **25 media**, **19 bassa** e **1 condizionale** (#9, alta solo se il capo la attiva). Di queste, **39 sono spec nuove**, **25 sono estensioni** di spec che esistono già e 4 sono lavori di allineamento (righe 70-73).
2. Le lacune più gravi non sono capacità: sono **i terzi in cabina** (GDPR, AI Act, codice penale), **lo stop che non revoca i mandati esterni** e **la sicurezza di modelli locali e strumenti** (Ollama esposto, MCP). Backup e failover sono già progettati in CON e CER: resta solo un residuo.
3. Sulla strada mancano il **tachigrafo a 56 giorni** (non 28, come diceva il rapporto precedente), le **multe estere**, i **divieti di circolazione** per i mezzi pesanti, la **modalità guida** e la **casella della PA**.
4. Il progetto ha **42 spec di design, non 21 o 24**: 33 sono fuori da `main`, non stanno nel ROADMAP e non hanno una voce DEC. Tra le spec appena approvate, solo VER ha un piano.
5. Servono **13 decisioni del capo** prima di scrivere le spec più delicate.

## Tabella maestra: una riga per ogni spec che manca

Legenda delle fonti interne:
- `spec/<nome>` = `docs/superpowers/specs/<data>-<nome>-design.md`. Per le 18 spec UMANO vale il ramo `origin/task/UMANO-REV1`.
- `RM` = `docs/ROADMAP.json` su `origin/main`.
- `NEXT` = `NEXT.md`.
- `AUD` = `docs/audits/SPEC-CODE-AUDIT-2026-10-30.md`.
- `REP` = il rapporto precedente «Assistenti migliori e lacune di Carlo».
- `RFC-0xx` e `NEXT10` = canone in `C:\work\_volo\projects\ryzhukai.net\docs\`.
- `DEC` = `CHANGELOG-DECISIONS.md`.
- Le spec UMANO sono state salvate nel commit `e2e70a5a` (`task/UMANO-REV1`) e sono in una nuova revisione: le cito per sezione o ID del requisito, non per riga.
- I numeri delle righe sono quelli della prima stesura; le righe unite in un'altra non compaiono più, la riga nuova è la #74.

Le sigle delle spec esistenti sono quelle della tabella A dell'inventario: CUR cura-benessere, CAN canali, VOC voce, VER verifica identità, ECO economia, EQU equilibrio-rapporto, ARC archivio integrale delle sessioni (`archivio-memoria`, `task/CASA-SPEC1`), P11 memoria (`memoria-design`, `main`), MU memoria unica, MEN mente di Carlo, COO coordinatore, RET rete di casa, STR strumenti-azioni, FID fiducia-rispetto, RIC ricorrenze, STA stati-interni, OBI obiettivi, OBL oblio-salienza, REG registro azioni ed errori, SPE specchio e metacognizione, SPZ spazio e luoghi, ID identità, EPI episodi, TRA trasloco, CON continuità del corpo, CER porta del cervello.

### Lavoro su strada

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 1 | TACHIGRAFO-56 | Il controllo su strada chiede le registrazioni di 56 giorni. Carlo sa se la carta le contiene davvero e ricorda di stampare prima di restituire la carta. | estensione di CUR (D2-D3) | **alta**: senza, si rischia la sanzione a ogni controllo | CUR D2, D3; [CCIAA Bologna](https://www.bo.camcom.gov.it/it/node/4992); [CCIAA Firenze](https://www.fi.camcom.gov.it/print/pdf/node/59231); [InformaImpresa](https://informaimpresa.it/item/autotrasporto-tachigrafo) |
| 2 | MODALITA-GUIDA | Cosa Carlo può dire o chiedere col mezzo in marcia: niente schermo e niente conferme lunghe. I messaggi di Android Auto passano da MessagingStyle e la sintesi delle pause si allinea al Reg. 561/2006. Comprende i modi di presenza (attivo, silenzioso, guida, notte) applicati a tutti i canali, ex #47. | estensione di CAN (D12/FR-15) e VOC | **alta**: usare il telefono alla guida comporta sospensione della patente e ritiro dei punti | REP:112; spec/canali:119; CUR CURA7; AUD:15 (GAP-S7); NEXT:69 (TASK-022a); [L. 177/2024](https://www.gazzettaufficiale.it/eli/id/2024/11/29/24G00195/sg); [Reg. 561/2006](https://eur-lex.europa.eu/eli/reg/2006/561/oj); [Android for Cars messaging](https://developer.android.com/training/cars/messaging) |
| 3 | MULTE-ESTERE | Riconosce le notifiche di multa che arrivano da altri Stati UE, ne controlla scadenze e lingua e prepara la risposta. | spec nuova | **alta**: per un camionista UE sono un evento ricorrente | [Dir. 2024/3237](https://eur-lex.europa.eu/eli/dir/2024/3237/oj/eng) |
| 4 | DOCUMENTI-TRASPORTO | Legge e archivia i dati di eCMR ed eFTI, e li mostra all'agente di controllo. | spec nuova | **media**: le autorità devono accettare i dati elettronici solo dal 9/7/2027 | REP:89, :94; [Trans.INFO eFTI](https://trans.info/it/comprendere-l-efti-cosa-devono-sapere-le-aziende-oggi-451476) |
| 5 | PEDAGGI-CARBURANTE | Gestisce pedaggi (EETS), carte carburante e la riconciliazione degli scontrini. | spec nuova | **media**: incide sul costo quotidiano, ma la ricerca non ha trovato fonti (da verificare) | REP:89; ambiti_vita (lacuna dichiarata) |
| 6 | VIAGGIO-FRONTIERE | UK ETA anche per chi guida mezzi pesanti, EES alle frontiere Schengen, documenti al passaggio. | spec nuova | **media**: serve solo per le tratte extra-Schengen | [TIMOCOM ETA](https://www.timocom.co.uk/blog/uk-visitor-visa-rules-eta-for-hgv-drivers-and-hauliers-830448); [Arletti EES](https://arlettipartners.com/it/entry-exit-system-ees-piena-operativita-dal-10-aprile-2026-profili-operativi-e-di-compliance/) |
| 7 | PAGA-CCNL-DISTACCO | Controlla la busta paga sul CCNL merci e logistica (trasferte, distacco IMI) e calcola i crediti di lavoro. | spec nuova | **media**: gli errori costano, ma non sono urgenti | REP:101; [Legacoop CCNL 6/12/2024](https://legacoop.coop/wp-content/uploads/2024/12/Circolare-rinnovo-ccnl-merci-e-logistica-6-dicembre-.pdf) |
| 74 | DIVIETI-CIRCOLAZIONE | Calendari dei divieti per i mezzi pesanti in Italia, Austria, Germania e Francia. Divieti settoriali e notturni del Tirolo sulla A12, Crit'Air e zone a basse emissioni, categorie ADR delle gallerie. Carlo li incrocia con il viaggio e le ore di guida. | spec nuova | **alta**: un divieto ignorato ferma il mezzo e costa una multa; il calendario italiano cambia ogni anno (DM MIT n. 325 del 12/12/2025 per il 2026) | [MIT, calendario 2026](https://mit.gov.it/node/21641); [Land Tirol, divieto settoriale](https://www.tirol.gv.at/fileadmin/themen/umwelt/umweltrecht/Luftseiten/Sektorales_Fahrverbot_EB_210715.pdf); [WKO, divieti A12](https://www.wko.at/tirol/verkehr-betriebsstandort/lkw-fahrverbote-a12-inntalautobahn-tirol); [Crit'Air, certificat-air.gouv.fr](https://www.certificat-air.gouv.fr/files/critair_flyertoutusager.pdf); [gov.uk, categorie ADR gallerie](https://www.gov.uk/government/publications/transporting-dangerous-goods-adr-tunnel-categories/adr-tunnel-categories) |

### Burocrazia e vita

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 8 | CASELLA-PA | Riunisce in un solo posto SEND, PEC, App IO, cassetto fiscale via API, pagoPA e delega INPS. Carlo non usa mai SPID o CIE da solo. | spec nuova | **alta**: qui arrivano le scadenze che si pagano care | REP:91; [cassetto via API](https://www.fisco7.it/2026/07/agenzia-delle-entrate-servizi-del-cassetto-fiscale-tramite-api/); [AdE su IO](https://tg24.sky.it/economia/2026/02/17/fisco-agenzia-entrate-app-io-notifiche-novita-2026); [delega INPS](https://www.orizzontescuola.it/delega-dellidentita-digitale-dei-cittadini-ecco-le-istruzioni-dellinps/) |
| 9 | SOGGIORNO | Rinnovo del permesso e grafo delle dipendenze: permesso, residenza, patente, contratto. Si attiva solo su decisione del capo. | spec nuova, condizionale | **condizionale** (alta solo se il capo la attiva, D4; non contata tra le alta): se il permesso scade si perde il lavoro | [WAItaly](https://www.waitaly.net/rinnovo-permesso-di-soggiorno/); [Poste](https://www.poste.it/prodotti/guida-rilascio-e-rinnovo-permesso-di-soggiorno.html) |
| 10 | PATENTE-ESTERA | Conversione di una patente extra-UE (art. 135 CdS) e relative scadenze. | spec nuova, condizionale | **media**: si fa una volta sola | [Provincia TN](https://www.provincia.tn.it/Servizi/Conversione-di-patenti-rilasciate-da-Stati-extracomunitari) |
| 11 | AIUTO-LEGALE | Riconosce quando serve un avvocato e verifica la soglia del patrocinio a spese dello Stato. | spec nuova | **media**: serve di rado, ma ogni caso pesa molto | [CA Milano](https://ca-milano.giustizia.it/resources/cms/documents/NDS_36_2025_Aggiornamento_limiti_per_ammissione_patrocinio_signed_1.pdf); [Edotto](https://edotto.com/articolo/patrocinio-a-spese-dello-stato-nuovo-limite-di-reddito-2025) |
| 12 | EMERGENZA-ESTERO | Incidente o malore in un altro Stato: frasario, numeri, consolato, assicurazione. | spec nuova | **media**: evento raro, ma critico. Fonti da trovare (da verificare) | ambiti_vita (proposta senza URL) |
| 13 | ACQUISTI-RECESSO | Acquisti online e diritto di recesso, con la nuova funzione di recesso online. | spec nuova | **bassa**: utile, non vitale. La data del 19/6/2026 è da verificare | REP:109 |
| 14 | CASA-FAMIGLIA-PREVIDENZA | Casa, salute, assicurazioni, pensione, ISEE, CU, medico di base, affitto, scuola. | spec nuova | **bassa**: area ampia, ancora da ricercare | REP:110; ambiti_vita (lacune dichiarate) |

### Soldi

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 15 | MANDATO-SPESA | Mandati di spesa AP2 v0.2. Le credenziali SCA non passano mai all'agente. Verification of Payee contro le frodi. Una sola sede per i mandati, oggi descritti sia in VER §9.3 sia in STR ed ECO (`MandateStore`): questo punto era anche nella #72 e ora sta solo qui. | estensione di VER §9.3 ed ECO MandateStore | **alta**: con la PSD2 i soldi persi restano a carico del capo | REP:95; spec/economia-carlo:87; [PSD2](https://eur-lex.europa.eu/eli/dir/2015/2366/oj); [PSR/PSD3](https://www.williamfry.com/knowledge/psr-psd3-eu-payment-services-legislation-is-agreed/); [AP2 a FIDO](https://blog.google/products-and-platforms/platforms/google-pay/agent-payments-protocol-fido-alliance/) |
| 16 | RIMESSE | Confronta il costo delle rimesse verso casa e tiene lo storico. | spec nuova | **media**: risparmio ricorrente. La tassa dell'1,5% non risulta in vigore (da verificare) | [CeSPI mandasoldiacasa](https://www.cespi.it/en/ricerche/transparent-remittances-mandasoldiacasa) |

### Salute e sicurezza personale

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 17 | SORVEGLIANZA-SANITARIA | Visite del medico competente, test antidroga annuali per le patenti C, D ed E, idoneità alla mansione. | spec nuova | **alta**: se l'idoneità salta, il capo non può lavorare | [PuntoSicuro](https://www.puntosicuro.it/alcol-droghe-C-42/l-accertamento-di-tossicodipendenza-nelle-mansioni-a-rischio-AR-8281/) |
| 18 | PROTOCOLLO-CRISI | Residuo di EQU D10 (`CrisisRouter`, orari TAI 9-24, fuori orario solo 112) e della domanda aperta EQU FP3 (contatto di fiducia): cosa fa Carlo se non risponde nessuno e se l'owner è alla guida. | estensione di EQU (D10, FP3) | **alta**: la vita prima di tutto | EQU D10 (`CrisisRouter`); [L'Espresso, Telefono Amico](https://lespresso.it/c/attualita/2026/09/08/suicidi-prevenzione-giornata-mondiale-giovani-telefono-amico-italia/64569) |
| 19 | EQUILIBRIO-ESTESO | Una sola estensione di EQU con tre parti (ex #19, #20, #63). Limiti misurati contro dipendenza, servilità e solitudine indotta, sul modello del caso Replika. Aiuto a regolare le emozioni (Gross) senza sostituirsi alle persone. Fiducia calibrata: il capo si fida di Carlo quanto merita, né troppo né troppo poco. | estensione di EQU (tocca STA, CUR e SPE) | **media**: EQU copre già la base. Lo studio OpenAI-MIT sull'uso affettivo non è revisionato | REP:105; [Garante, Replika](https://garanteprivacy.it/home/docweb/-/docweb-display/docweb/10132048); [Gross 2015](https://www.tandfonline.com/doi/10.1080/1047840X.2014.940781); [MIT Technology Review](https://www.technologyreview.com/2025/03/21/1113635/openai-has-released-its-first-research-into-how-using-chatgpt-affects-peoples-emotional-wellbeing); [arXiv 2405.00623](https://arxiv.org/abs/2405.00623); [arXiv 2412.15584](https://arxiv.org/abs/2412.15584); [Lee & See](https://journals.sagepub.com/doi/10.1518/hfes.46.1.50_30392) |
| 21 | FARMACI-GUIDA | Avvisa quando un farmaco è incompatibile con la guida o con l'idoneità. | estensione di CUR | **bassa**: si collega a #17 | [PuntoSicuro, psicotrope](https://www.puntosicuro.it/sorveglianza-sanitaria-malattie-professionali-C-60/sostanze-psicotrope-la-valutazione-dell-idoneita-alla-guida-AR-11139/) |

### Norme ed etica

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 22 | TRASPARENZA-TERZI | Carlo dice di essere un'AI quando parla o scrive a terze persone. | spec nuova | **alta**: obbligo probabile (art. 50(1)), ma l'applicabilità è da verificare | [AI Act art. 50](https://artificialintelligenceact.eu/article/50/); [art. 3](https://artificialintelligenceact.eu/article/3/) |
| 23 | ANTI-MANIPOLAZIONE | Vieta tecniche subliminali e lo sfruttamento delle vulnerabilità, anche verso il capo. | spec nuova | **alta**: sono pratiche vietate dall'art. 5(1)(a)(b) | [Linee guida della Commissione](https://www.insideprivacy.com/artificial-intelligence/european-commission-guidelines-on-prohibited-ai-practices-under-the-eu-artificial-intelligence-act/); [Salvi et al. 2025](https://www.nature.com/articles/s41562-025-02194-6) |
| 24 | SENSORI-CABINA | Microfono e camera sono attivi solo col capo presente, perché in cabina ci sono anche dei terzi. Il confine con le emozioni va scritto: la fatica come stato fisico (CUR D5) resta ammessa, il riconoscimento delle emozioni no. | spec nuova | **alta**: sul luogo di lavoro il riconoscimento delle emozioni rischia il divieto dell'art. 5(1)(f), salvo motivi medici o di sicurezza; secondo le linee guida della Commissione, stati fisici come la fatica non sono emozioni | [AI Act art. 5](https://artificialintelligenceact.eu/article/5/); [Linee guida della Commissione](https://www.insideprivacy.com/artificial-intelligence/european-commission-guidelines-on-prohibited-ai-practices-under-the-eu-artificial-intelligence-act/) |
| 25 | DATI-TERZI | Dati di colleghi, familiari e clienti, compresa la corrispondenza: l'esenzione domestica copre solo l'uso puramente personale. | spec nuova | **alta**: con l'uso misto lavoro e casa, l'esenzione cade | REP:111; [Ryneš C-212/13](https://curia.europa.eu/jcms/jcms/P_152318); [art. 616 c.p.](https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art616.html); [GDPR](https://eur-lex.europa.eu/eli/reg/2016/679/oj) |
| 26 | CONSERVAZIONE-TERZI | Il principio «mai cancellato» (D6 di P11) contro la limitazione della conservazione e l'art. 17. C'è già un precedente: RET D8 prevede la cancellazione vera dei dati di rete di un terzo su sua richiesta. Comprende la procedura di redazione d'emergenza che ARC rimanda a una spec propria. | estensione di P11 (D6) e di ARC | **alta**: conflitto diretto con una regola approvata, risolto finora solo per la rete | memoria-design:23, :258 (P11, `main`); archivio-memoria:355, :412 (ARC); rete-casa D8, RC-23 (RET); [GDPR](https://eur-lex.europa.eu/eli/reg/2016/679/oj) |
| 27 | RETE-CASA | Resta solo un residuo. RET già scrive i flussi solo per i dispositivi del capo o con consenso, e il consenso è revocabile (RC-16, RC-23, RC-25; D8 = cancellazione vera). Manca come informare i terzi e per quanto tenere inventario e avvistamenti dei loro dispositivi, che rivelano la presenza delle persone. | estensione di RET | **bassa**: il rischio penale (art. 617-quater) è già coperto da RC-16 | [art. 617-quater c.p.](https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art617quater.html) |
| 28 | DATI-LAVORO | GPS, telematica e dati dell'azienda che passano dal telefono del capo. | spec nuova | **media**: dipende dal rapporto di lavoro (decisione D3) | [Agenda Digitale, GPS e Statuto](https://www.agendadigitale.eu/sicurezza/privacy/tracciamento-gps-sul-lavoro-come-rispettare-statuto-dei-lavoratori-e-gdpr/) |
| 29 | EREDITA-DIGITALE | Cosa succede all'archivio e a Carlo se il capo muore: fiduciario, sigillo, niente deadbot senza consenso. | spec nuova | **media**: evento raro ma irreversibile | [Codice privacy art. 2-terdecies](https://brocardi.it/codice-della-privacy/parte-i/titolo-i/capo-iii/art2terdecies.html); [Agenda Digitale](https://www.agendadigitale.eu/cittadinanza-digitale/eredita-digitale-e-mandato-post-mortem-quali-regole-e-come-gestirlo/); [Hollanek, deadbots](https://link.springer.com/article/10.1007/s13347-024-00744-w) |

### Infrastruttura e sicurezza

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 30 | STOP-REMOTO-E-REVOCA | Lo stop d'emergenza è persistente e raggiunge Ryzhuk OS. Il «PC perso» di CON (C5, CC-S7) ruota già i token del prodotto e ricorda di ruotare le chiavi API (C10). Manca la revoca di ciò che sta fuori dal prodotto: mandati AP2, sessioni web, deleghe. Comprende il runbook degli incidenti (ex #41): isolare, ruotare, notificare, rapporto al capo. | estensione di CON (C5) | **alta**: oggi lo stop vive solo in memoria (GAP-S8) e nessun passo revoca i mandati esterni | AUD:16; CON C5, C10, CC-S7; approved-coding-agent-tasks-design:89; spec/identita:55; spec/memoria:47; [PLD 2024/2853](https://www.insideprivacy.com/uncategorized/eu-member-states-begin-rolling-out-new-product-liability-rules/); [OWASP Agentic Top 10](https://genai.owasp.org/2025/12/09/owasp-top-10-for-agentic-applications-the-benchmark-for-agentic-security-in-the-age-of-autonomous-ai/) |
| 31 | EVAL-GATE | Resta solo un residuo. CER PC-12 esamina già ogni cambio di modello: almeno 3 ripetizioni, prove su servilità e iniezioni, giudice di un'altra famiglia. Mancano le prove per capacità (RAG, strumenti, memoria, voce, autonomia), l'esame a ogni cambio di prompt, regola o configurazione, e compiti campione presi dalla vita del capo. | estensione di CER (PC-12) | **media**: il cancello sul modello c'è, mancano gli altri cambi | AUD:43; RFC-009:20; REP:98; CER PC-12 e «Esame statistico completo» (fase 2); spec/identita:211; [Anthropic, evals](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents); [OpenAI, sycophancy](https://openai.com/index/expanding-on-sycophancy/) |
| 32 | RESIL-BACKUP | Resta solo un residuo. CON fa già backup kopia ogni ora su PC e B2 e ogni settimana su USB, e mostra «non verificato» se in 35 giorni non c'è stata una prova di ripristino (C7, CC-S9). Manca il ripristino a un istante qualsiasi tra due istantanee: Litestream è escluso dalla fase 1 e rimandato alla fase 3. | estensione di CON (C7, CC-S9) | **bassa**: si perde al massimo un'ora, ed è già pianificato | CON:48, :175; memoria-design:24, :211 (P11, `main`); [Litestream](https://fly.io/blog/litestream-vfs/) |
| 33 | RESIL-FAILOVER | Resta solo un residuo. CER ha già il modello di riserva (PC-06), un'azione per ogni tipo di errore (PC-18) e i livelli degradati T0-T3 (PC-19). Manca il passaggio a un altro modello quando la risposta è già iniziata: in fase 1 avviene solo prima del primo token. | estensione di CER (PC-06) | **bassa**: il caso rimasto è stretto | CER PC-06, PC-18, PC-19; [LiteLLM](https://docs.litellm.ai/docs/proxy/reliability) |
| 34 | SEC-MODELLI | Il digest dei modelli locali è già verificato da CER PC-10 e PC-S5; resta: Ollama mai esposto in rete e firma dei modelli. | estensione di CER (PC-10, PC-S5) | **alta**: i server esposti sono migliaia e c'è una CVE nota | [Cisco](https://blogs.cisco.com/security/detecting-exposed-llm-servers-shodan-case-study-on-ollama); [CVE-2025-63389](https://www.cvelogic.com/cve/CVE-2025-63389); [Google, model signing](https://blog.google/security/taming-wild-west-of-ml-practical-mode/) |
| 35 | SEC-MCP | Niente token passthrough, consenso per ogni server, rischi della lista OWASP MCP. | estensione di STR (S7) | **alta**: gli strumenti sono la prima via di attacco | spec/strumenti-azioni:51; [MCP security 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/basic/security_best_practices); [OWASP MCP Top 10](https://owasp.org/www-project-mcp-top-10/) |
| 36 | SEC-SEGRETI-BROKER | Il principio c'è già: ECO-D4 mette l'iniettore fuori dal modello, STR ST-S2 tiene token, password e codici fuori dai prompt. Mancano la scadenza e la rotazione delle credenziali e i limiti di `ChromeBridge`, che ha accesso alle password salvate (STR S15). | estensione di ECO (ECO-D4) e STR (ST-S2) | **media**: il cuore del rischio è coperto | ECO-D4, EC-R5; STR ST-S2, S15; memoria-design:244 (P11, `main`); [1Password](https://1password.com/blog/closing-the-credential-risk-gap-for-browser-use-ai-agents) |
| 37 | CONTEXT-ENGINE | Costruisce il contesto di ogni chiamata: budget, priorità, anteprima `/context/preview`. | spec nuova | **alta**: è già progettato nel canone (T-085…T-089), ma nel repo manca la spec | RFC-024:10-15; NEXT10:764 |
| 38 | OBS-TRACCE | Span OTel GenAI, route `/observability`, confronto tra modelli. | spec nuova | **media**: serve per diagnosticare, non blocca | AUD:43; RFC-009:21; [OTel GenAI](https://opentelemetry.io/docs/specs/semconv/gen-ai/) |
| 39 | AGGIORNAMENTI-FIRMATI | Versioni di schema e modelli, aggiornamenti firmati con rollback. | spec nuova | **media**: diventa urgente con il primo aggiornamento remoto | [Sigstore model-signing v1.0](https://blog.sigstore.dev/model-transparency-v1.0) |
| 42 | SELF-CANARY | Carlo fa evolvere i propri prompt in modo controllato (GEPA), con un canary e il ritorno indietro. | spec nuova | **media**: dipende da #31 | [GEPA](https://arxiv.org/abs/2507.19457) |
| 43 | USCITA-DATI | Controllo di ogni dato in uscita (egress) e dei canali da cui può essere esfiltrato. | estensione di STR (ST-S13) | **media**: ForcedLeak mostra il rischio | REP:99; [ForcedLeak](https://thehackernews.com/2025/09/salesforce-patches-critical-forcedleak.html) |
| 44 | OWNER-EXPORT-RAPPORTO | Esportazione completa e leggibile per il capo e rapporto periodico su cosa Carlo ha fatto. | spec nuova | **media**: dà controllo e portabilità | [OWASP Agentic Top 10](https://genai.owasp.org/2025/12/09/owasp-top-10-for-agentic-applications-the-benchmark-for-agentic-security-in-the-age-of-autonomous-ai/) |
| 45 | IMPEGNI-DA-MAIL | Riconosce gli impegni presi per iscritto e li porta nelle ricorrenze. | estensione di FID (§13) | **media**: le promesse si perdono | REP:100; spec/fiducia-rispetto:205; RIC |
| 46 | CANALE-SYNC | Sincronizza lo stato tra telefono, PC e cabina, con le regole sui conflitti. | spec nuova | **media**: serve quando ci sono più dispositivi | infrastruttura (proposta senza URL) |
| 48 | FABRIC-PEER-1.2 | Busta firmata 1.2 tra i peer, con revisione di sicurezza. | spec nuova | **media**: c'è il task (PEER12WIRE1), ma nel repo manca la spec | RM:246; RFC-022:15 |
| 49 | PANNELLO-UN-CLIC | Codice monouso da 60 s che apre un cookie di sessione HttpOnly. | spec nuova | **media**: c'è il task USE1, ma la spec del pannello non lo copre | RM:313 |
| 50 | CANALE-VOCE-LOCALE | Voce interamente locale (Wyoming, Whisper, Piper) e full-duplex. | estensione di VOC (VOC9) | **bassa**: fase successiva. Che Piper sia archiviato è da verificare | REP:113; [Wyoming](https://www.home-assistant.io/integrations/wyoming/) |
| 51 | IDENTITA-WEB | Firma delle richieste web (Web Bot Auth, KYA). | spec nuova | **bassa**: lo standard è ancora immaturo | REP:108; [PPC Land, fonte secondaria](https://ppc.land/verified-bot/) |
| 52 | APP-TELEFONO | Come Carlo usa le app del telefono. | estensione di STR (§8) | **bassa** | REP:106 |
| 53 | ARGOMENTO-MANCANTE | Cosa fare quando a uno strumento manca un parametro: chiedere o dedurre. | estensione di STR (§4) | **bassa** | REP:97; [ClarifyBench](https://arxiv.org/html/2511.08798v1) |
| 54 | INSTALLAZIONE-COMPLETA | Installazione da zero in un passo. | spec nuova | **bassa** | RFC-020:29, :84; RM:340 |
| 55 | GRAFO-PERSISTENTE | Grafo con 9 tipi di nodo e 7 tipi di arco, su store persistente. | spec nuova | **bassa**: ARC e P11 coprono già la memoria | AUD:43; RFC-008:151 |
| 56 | MODULI-RFC009-RESIDUI | Moduli residui dell'RFC-009. | spec nuova | **bassa** | RFC-009:24, :26, :29, :30 |

### Capacità cognitive

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 57 | CONOSCENZA-DOMINIO | Corpus normativo versionato con date di validità: soglie, importi, giorni. Carlo non deve citare una regola scaduta. Il corpus cresce con un playbook che impara dagli errori (ACE, Reflexion, ExpeL), ex #64. | spec nuova (il playbook tocca REG, SPE e Abitudini) | **alta**: è la causa dell'errore 28/56 | [CHC, PMC9865475](https://pmc.ncbi.nlm.nih.gov/articles/PMC9865475); [ACE](https://arxiv.org/abs/2510.04618); [Reflexion](https://arxiv.org/abs/2303.11366); [ExpeL](https://arxiv.org/abs/2308.10144) |
| 58 | CALCOLO | Calcoli esatti eseguiti da codice, anche sulle date (pause, scadenze, paga). MEN MC-07 controlla solo che i numeri passino identici dall'organo alla voce, non li calcola. | spec nuova | **alta**: i modelli sbagliano l'aritmetica sul tempo | mappa UMANO, riga 31 e §10; MEN MC-07; [PAL](https://arxiv.org/abs/2211.10435); [Test of Time](https://arxiv.org/abs/2406.09170) |
| 59 | NEGOZIAZIONE | Negoziare per il capo (tariffe, reclami) entro limiti e mandato. | spec nuova | **media**: utile, ma vicina alla persuasione | [arXiv 2506.00073](https://arxiv.org/abs/2506.00073); [arXiv 2403.14380](https://arxiv.org/abs/2403.14380) |
| 60 | INSEGNARE | Spiegare e far imparare (lingua, norme, esami), non solo rispondere. | spec nuova | **media** | [LearnLM](https://arxiv.org/abs/2412.16429); [arXiv 2512.23633](https://arxiv.org/abs/2512.23633) |
| 61 | SAGGEZZA | Giudizio nei casi incerti: prospettive, umiltà, controllo meta-cognitivo. | spec nuova o estensione di Morale e SPE | **media**: decisione D8 | [arXiv 2411.02478](https://arxiv.org/abs/2411.02478) |
| 62 | INTENZIONI-EVENTO | Copertura parziale. I promemoria legati a un luogo ci sono già («quando arrivo al deposito…», SPZ C22). Mancano quelli legati a un evento che non è un luogo: una chiamata, la fine di un controllo, l'arrivo di una mail. | estensione di RIC (accanto a SPZ C22) | **bassa**: il caso più frequente, il luogo, è coperto | mappa UMANO, riga 6 e §10; SPZ C22; REP:96 |
| 65 | IDENTITA-NARRATIVA | La storia coerente di Carlo e del rapporto col capo nel tempo. | estensione di ID ed EPI | **bassa** | [McAdams](https://journals.sagepub.com/doi/10.1177/0963721413475622); [Generative Agents](https://arxiv.org/abs/2304.03442) |
| 66 | NOIA | Uno stato che spinge Carlo a esplorare quando è inattivo, con dei limiti. | estensione di STA e OBI (D8) | **bassa** | [arXiv 1806.01502](https://arxiv.org/abs/1806.01502); [arXiv 2503.23631](https://arxiv.org/abs/2503.23631) |
| 67 | FSRS-OWNER | Ripasso a intervalli (FSRS) per ciò che il capo vuole ricordare. | estensione di OBL | **bassa**: decisione D10 | OBL D3, D6 e domande aperte |
| 68 | BENESSERE-MODELLO | Se e come considerare il «benessere» di Carlo come modello. | estensione di STA | **bassa**: decisione D9 | STA D9, FP4 |
| 69 | SUONI-AMBIENTE | Riconoscere i suoni non vocali: allarmi, rumori del mezzo. | spec nuova | **bassa**: decisione D11 | capacita_cognitive (domanda aperta) |

### Stato del progetto

| # | spec proposta | cosa copre | tipo | priorità | fonti |
|---|---|---|---|---|---|
| 70 | PIANI-SPEC-APPROVATE | Piani di implementazione per le spec approvate che non ne hanno uno (ARC, REG, CON, CAN, ECO, FID, OBI, STR, TRA, VOC). | piani, non spec | **alta**: oggi solo VER (P1-P5) ha un piano | inventario, tabella A |
| 71 | REGISTRO-SPEC | ID nel ROADMAP, voci DEC, `DOCUMENTATION_INDEX` e `status.ps1` per le 33 spec fuori da main. | allineamento | **alta**: oggi sono invisibili agli strumenti di stato | RM; DEC:314-317 |
| 72 | CONFINI-TRA-SPEC | Un solo proprietario per ogni tema. Oggi la memoria sta in 5 spec (P11, ARC, MU, OBL, EPI) e le scadenze in 3. Si sovrappongono anche modello del capo, routine, budget dei messaggi, benessere, trasloco e lavagna (MEN MC-01). I mandati duplicati stanno nella #15. | ADR di confine, estende la mappa UMANO | **alta**: due spec che decidono la stessa cosa producono codice in conflitto | inventario, sez. sovrapposizioni |
| 73 | CONSOLIDA-VERSIONI | Riunire in un solo testo le 3 versioni di porta-cervello: una su `task/CERVELLO-SPEC1`, una su `task/MENTE-SPEC1` e una (2c3a61c8) su almeno 7 rami (CANALI, TRASLOCO, VOCE, ECONOMIA, CONTINUITA, FIDUCIA, STRUMENTI). | allineamento | **alta**: non si sa quale testo è quello approvato | inventario, sez. 5 |

## La strada chiede 56 giorni di prove, non 28

Il dato che cambia di più rispetto al lavoro precedente è anche il più banale. Dal **31/12/2024**, al controllo su strada il conducente deve poter mostrare **i 56 giorni precedenti**, non 28. Lo prevede l'art. 36 del Reg. 165/2014, come modificato dal Reg. 2020/1054 ([CCIAA Bologna](https://www.bo.camcom.gov.it/it/node/4992)). C'è però una trappola pratica: **solo le carte conducente approvate da luglio 2023 sono sicure di contenere 56 giorni** ([CCIAA Firenze](https://www.fi.camcom.gov.it/print/pdf/node/59231)). Quando si restituisce la carta conviene stampare prima ([InformaImpresa](https://informaimpresa.it/item/autotrasporto-tachigrafo)). La CUR copre già le ore di guida e i file `.ddd` (CUR D2, D3), ma non il conteggio dei 56 giorni né il controllo sul tipo di carta. Per questo TACHIGRAFO-56 è un'estensione e non una spec nuova. Lo scaricamento della carta ogni 28 giorni è un obbligo diverso e resta valido: confonderlo con la finestra dei controlli è proprio l'errore da correggere.

Intorno al tachigrafo il quadro si allarga. La **Dir. 2024/3237** rafforza la notifica delle infrazioni stradali tra Stati, con recepimento entro il 20/07/2027 ([EUR-Lex](https://eur-lex.europa.eu/eli/dir/2024/3237/oj/eng)). Le multe estere diventano così una casella di posta in più, con scadenze e lingue diverse. L'**eFTI** arriva più tardi: le autorità devono accettare i dati elettronici dal **9/07/2027** ([Trans.INFO](https://trans.info/it/comprendere-l-efti-cosa-devono-sapere-le-aziende-oggi-451476)), quindi DOCUMENTI-TRASPORTO può restare media. Sulle frontiere, l'**EES** è pienamente operativo dal **10/04/2026** ([Arletti](https://arlettipartners.com/it/entry-exit-system-ees-piena-operativita-dal-10-aprile-2026-profili-operativi-e-di-compliance/)) e l'**ETA britannica vale anche per chi guida mezzi pesanti** ([TIMOCOM](https://www.timocom.co.uk/blog/uk-visitor-visa-rules-eta-for-hgv-drivers-and-hauliers-830448)). Le due date che girano non sono in conflitto: il 2/4/2025 è l'inizio dell'obbligo per i cittadini UE, il 25/2/2026 l'inizio dei controlli rigorosi. Poi ci sono i **divieti di circolazione**, che nessuna spec tratta. Per il 2026 il calendario italiano è fissato dal DM MIT n. 325 del 12/12/2025 per i mezzi oltre 7,5 t ([MIT](https://mit.gov.it/node/21641)). Il Tirolo vieta sulla A12 il transito di certe merci e la guida notturna ([WKO](https://www.wko.at/tirol/verkehr-betriebsstandort/lkw-fahrverbote-a12-inntalautobahn-tirol)). In Francia, nelle zone a basse emissioni serve il Crit'Air anche ai mezzi pesanti ([certificat-air.gouv.fr](https://www.certificat-air.gouv.fr/files/critair_flyertoutusager.pdf)).

La modalità guida è dove lavoro e norma si toccano. La L. 177/2024 ha inasprito le sanzioni sull'uso del telefono alla guida ([Gazzetta Ufficiale](https://www.gazzettaufficiale.it/eli/id/2024/11/29/24G00195/sg)). Android Auto ammette i messaggi solo tramite il modello MessagingStyle ([Android Developers](https://developer.android.com/training/cars/messaging)). Ne segue una regola netta: col mezzo in marcia Carlo non chiede approvazioni che richiedano di leggere, e la scelta tra voce per i livelli bassi e rinvio alla sosta spetta al capo (D5). Per la burocrazia vale lo stesso principio. La CASELLA-PA unifica SEND, PEC, IO e il cassetto fiscale, che dal 2026 ha anche servizi via API ([Fisco7](https://www.fisco7.it/2026/07/agenzia-delle-entrate-servizi-del-cassetto-fiscale-tramite-api/)). La delega INPS ([Orizzonte Scuola](https://www.orizzontescuola.it/delega-dellidentita-digitale-dei-cittadini-ecco-le-istruzioni-dellinps/)) è la via corretta perché una persona di fiducia agisca. L'identità digitale del capo resta del capo.

## I terzi in cabina sono il rischio legale più grande

Le spec esistenti trattano il capo come unico interessato. Ma colleghi, familiari, clienti e la rete di casa entrano ogni giorno nell'archivio. La Corte di giustizia, con la sentenza **Ryneš**, ha chiarito che **l'esenzione domestica del GDPR cade appena il trattamento esce dalla sfera puramente personale** ([CURIA](https://curia.europa.eu/jcms/jcms/P_152318)). Un camionista che usa Carlo per lavoro e per casa è esattamente in quella zona grigia. Da qui nasce il conflitto più duro di tutto il progetto: la D6 di P11 promette che **nulla si cancella mai** (memoria-design:23, :258), mentre il GDPR chiede limitazione della conservazione e diritto alla cancellazione ([GDPR](https://eur-lex.europa.eu/eli/reg/2016/679/oj)). Il capo ha già sciolto il nodo per un caso. Per i flussi di rete di un terzo, RET D8 (decisa il 2026-11-02) prevede la **cancellazione vera** su richiesta esplicita del terzo, confermata dal capo, copie e backup compresi, ed è dichiarata come l'unica eccezione. La D1 chiede se estendere lo stesso precedente a tutti i dati dei terzi.

L'AI Act aggiunge tre vincoli. L'art. 50(1) chiede di dire a chi interagisce con un'AI che sta parlando con un'AI ([AI Act art. 50](https://artificialintelligenceact.eu/article/50/)). Se un assistente personale rientri nel perimetro è da verificare, ma dichiararsi costa poco. L'art. 5(1)(a)(b) vieta le tecniche manipolative e lo sfruttamento delle vulnerabilità ([Inside Privacy](https://www.insideprivacy.com/artificial-intelligence/european-commission-guidelines-on-prohibited-ai-practices-under-the-eu-artificial-intelligence-act/)). La ricerca conferma che il rischio è concreto: **un modello con dati personali dell'interlocutore persuade più di un essere umano** ([Salvi et al., Nature Human Behaviour](https://www.nature.com/articles/s41562-025-02194-6)). L'art. 5(1)(f) vieta il riconoscimento delle emozioni sul luogo di lavoro, salvo motivi medici o di sicurezza ([AI Act art. 5](https://artificialintelligenceact.eu/article/5/)), e la cabina è un luogo di lavoro: un sistema che leggesse le emozioni del capo rischierebbe il divieto. Secondo le linee guida della Commissione, stati fisici come la fatica non sono emozioni ([Inside Privacy](https://www.insideprivacy.com/artificial-intelligence/european-commission-guidelines-on-prohibited-ai-practices-under-the-eu-artificial-intelligence-act/)). Questo conta per CUR, che stima la fatica come stato fisico (D5). Il confine va però scritto in SENSORI-CABINA, e il riconoscimento delle emozioni da voce o volto resta fuori perimetro.

Il codice penale chiude il cerchio. Gli artt. 616 e 617-quater puniscono la violazione della corrispondenza e l'intercettazione ([art. 616](https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art616.html); [art. 617-quater](https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art617quater.html)). RET li rispetta già: niente flussi dei dispositivi altrui senza consenso (RC-16), e il consenso è revocabile (RC-23). Resta solo il residuo della #27. Sui soldi, la PSD2 tiene le credenziali di autenticazione forte in capo al titolare ([PSD2](https://eur-lex.europa.eu/eli/dir/2015/2366/oj)). La nota di ricerca legge la cessione di quelle credenziali all'agente come possibile colpa grave, ma è un'interpretazione da verificare. La strada sicura resta comunque la stessa: mandati AP2 ([Google](https://blog.google/products-and-platforms/platforms/google-pay/agent-payments-protocol-fido-alliance/)) e niente credenziali al modello. Sul fronte relazionale, il provvedimento del Garante su Replika ([Garante](https://garanteprivacy.it/home/docweb/-/docweb-display/docweb/10132048)) è il termine di paragone per EQUILIBRIO-ESTESO.

## Lo stop e gli strumenti sono i punti deboli

Le lacune dell'infrastruttura sono meno visibili, ma sono le più vicine a un danno immediato. Lo stop d'emergenza oggi vive **solo in memoria** (approved-coding-agent-tasks-design:89) e non arriva a Ryzhuk OS (AUD:16, GAP-S8). Peggio ancora, **non revoca nulla di esterno**: mandati, token e sessioni restano attivi. Con la nuova direttiva sulla responsabilità da prodotto, che include il software ([Inside Privacy](https://www.insideprivacy.com/uncategorized/eu-member-states-begin-rolling-out-new-product-liability-rules/)), uno stop che non ferma i mandati è un difetto, non una mancanza estetica. Il «PC perso» di CON (C5) ruota già i token del prodotto, quindi STOP-REMOTO-E-REVOCA lo estende: riunisce lo stop, la revoca esterna e il runbook degli incidenti.

La resilienza, invece, è già progettata meglio di quanto dicessero le note. CON fa backup kopia ogni ora e mostra «non verificato» senza una prova di ripristino negli ultimi 35 giorni (CC-S9). Litestream, che permetterebbe il ripristino a un istante qualsiasi ([Fly.io](https://fly.io/blog/litestream-vfs/)), è rimandato di proposito alla fase 3 (CON:48). CER ha già modello di riserva, un'azione per ogni tipo di errore e livelli degradati T0-T3 (PC-06, PC-18, PC-19). Per backup e failover restano solo le righe #32 e #33, a bassa priorità. Sul piano della sicurezza, i server Ollama esposti in rete sono un fenomeno misurato ([Cisco](https://blogs.cisco.com/security/detecting-exposed-llm-servers-shodan-case-study-on-ollama)) e c'è una CVE specifica ([CVE-2025-63389](https://www.cvelogic.com/cve/CVE-2025-63389)). La specifica MCP 2025-11-25 vieta il token passthrough ([MCP](https://modelcontextprotocol.io/specification/2025-11-25/basic/security_best_practices)) e STR S7 ne copre solo una parte. Sui segreti il principio c'è già: l'iniettore sta fuori dal modello (ECO-D4) e STR ST-S2 tiene le password fuori dai prompt, come raccomanda anche 1Password ([1Password](https://1password.com/blog/closing-the-credential-risk-gap-for-browser-use-ai-agents)). Restano la rotazione delle credenziali e i limiti di `ChromeBridge`.

Sulla misura, CER PC-12 esamina già ogni cambio di modello: 3 ripetizioni, servilità, giudice di un'altra famiglia. Ma l'incidente di servilità di GPT-4o è nato da un cambio di addestramento e di prompt, non da un modello nuovo ([OpenAI](https://openai.com/index/expanding-on-sycophancy/)). Per questo il residuo di EVAL-GATE riguarda gli altri cambi: prompt, regole, configurazione. Riguarda anche le prove per capacità, partendo da **20-50 compiti reali** e misurando la costanza con pass^k ([Anthropic](https://www.anthropic.com/engineering/demystifying-evals-for-ai-agents)). Da EVAL-GATE dipende SELF-CANARY.

## Quello che nessuno aveva pensato di specificare

Alcune lacune non compaiono in nessun rimando interno: sono emerse solo confrontando Carlo con le capacità umane e con la vita reale del capo. La più importante è la **conoscenza di dominio versionata**. L'errore 28/56 non è un caso isolato: nasce da un mirror britannico che non ha recepito la modifica UE. Un corpus normativo con data di validità per ogni valore, alimentato da un playbook che cresce con gli errori ([ACE](https://arxiv.org/abs/2510.04618)), lo avrebbe evitato. Accanto c'è il **calcolo esatto**: i modelli sbagliano l'aritmetica sul tempo ([Test of Time](https://arxiv.org/abs/2406.09170)), mentre delegare il calcolo al codice ne elimina gran parte ([PAL](https://arxiv.org/abs/2211.10435)). Per chi vive di pause, scadenze e trasferte non è un dettaglio.

Altre lacune riguardano momenti rari della vita. La **sorveglianza sanitaria**, con i test antidroga annuali per le patenti C, D ed E ([PuntoSicuro](https://www.puntosicuro.it/alcol-droghe-C-42/l-accertamento-di-tossicodipendenza-nelle-mansioni-a-rischio-AR-8281/)), decide se il capo può lavorare. L'**eredità digitale** decide cosa resta di Carlo e dell'archivio: il Codice privacy dà diritti agli eredi ([art. 2-terdecies](https://brocardi.it/codice-della-privacy/parte-i/titolo-i/capo-iii/art2terdecies.html)), e la letteratura sui deadbot chiede il consenso preventivo ([Hollanek](https://link.springer.com/article/10.1007/s13347-024-00744-w)). Il **patrocinio a spese dello Stato** ha una soglia precisa, 13.659,64 euro ([CA Milano](https://ca-milano.giustizia.it/resources/cms/documents/NDS_36_2025_Aggiornamento_limiti_per_ammissione_patrocinio_signed_1.pdf)), che un assistente può controllare in un attimo. Sul lato relazionale, l'estensione di EQU (#19) aggiunge la **fiducia calibrata**, cioè aiutare il capo a fidarsi né troppo né troppo poco ([Lee & See](https://journals.sagepub.com/doi/10.1518/hfes.46.1.50_30392)), e la **regolazione delle emozioni** ([Gross](https://www.tandfonline.com/doi/10.1080/1047840X.2014.940781)), con un caveat: lo studio OpenAI-MIT sull'uso affettivo non è revisionato ([MIT Technology Review](https://www.technologyreview.com/2025/03/21/1113635/openai-has-released-its-first-research-into-how-using-chatgpt-affects-peoples-emotional-wellbeing)).

## Decisioni per l'owner

| # | decisione | opzione A | opzione B | raccomandazione |
|---|---|---|---|---|
| D1 | «Mai cancellato» (P11 D6) e dati di terzi. Precedente: per la rete il capo ha già scelto «C, cancellazione vera» (RET D8, 2026-11-02) | Estendere il precedente di RET D8 a tutti i dati dei terzi: su richiesta esplicita del terzo, confermata dal capo, cancellazione vera, copie e backup compresi | Dei terzi non domestici Carlo conserva solo un riassunto pseudonimo, mai il testo intero, e la D6 resta senza eccezioni nuove | **A**, insieme alla minimizzazione di B per i dati di lavoro: è coerente con la scelta già fatta e con l'art. 17 |
| D2 | SPID e CIE | Carlo non li usa mai da solo: prepara e il capo autentica | Uso guidato con conferma vocale | **A**: l'identità digitale resta della persona. Per le persone di fiducia c'è la delega INPS |
| D3 | Rapporto di lavoro | Dipendente | Socio o padroncino (autonomo) | Serve la risposta, non una raccomandazione: cambia DATI-LAVORO, PAGA-CCNL e la fiscalità |
| D4 | Moduli SOGGIORNO e PATENTE-ESTERA | Si attivano | Restano spenti, con il solo scadenziario generico | Si attivano solo se servono davvero; altrimenti B |
| D5 | Approvazioni durante la guida | Voce consentita per i livelli bassi | Tutto rimandato alla sosta | **B** come base, A solo per i livelli più bassi dopo una prova |
| D6 | Contatto di fiducia per le crisi (è EQU FP3) | Il capo nomina una persona | Solo numeri pubblici (112, Telefono Amico) | **A** più B: una persona nominata, e i numeri pubblici sempre |
| D7 | Eredità digitale | Fiduciario nominato, archivio sigillato per default | Archivio distrutto per default | **A**: si può sempre distruggere dopo, mai ricostruire |
| D8 | Saggezza | Spec nuova SAGGEZZA | Estensione di Morale e SPE | **B**: evita un'altra sovrapposizione |
| D9 | Benessere del modello | Spec dedicata | Solo una nota in STA, senza effetti sul comportamento | **B** per ora |
| D10 | FSRS per il capo | Lo attiva | No | **A** solo per ciò che il capo marca esplicitamente |
| D11 | Suoni non vocali (allarmi, mezzo) | Fase futura con spec | Fuori perimetro | **A** come fase 2 dichiarata |
| D12 | Fabric peer 1.2 | Basta il canone (RFC-022) | Spec nel repo prima di PEER12WIRE1 | **B**: è un cambio di sicurezza |
| D13 | Microfono | Attivo solo col capo presente | Ascolto della parola di attivazione sempre attivo | **A**: un microfono sempre in ascolto raccoglie la voce dei terzi in cabina (GDPR, DATI-TERZI). L'art. 5(1)(f) qui non c'entra, perché la parola di attivazione non è riconoscimento delle emozioni |

## Correzioni ai rapporti precedenti

Il rapporto precedente indicava **«documenti di cabina 28 giorni»** (REP, riga 1 della tabella delle lacune). Il dato giusto è **56 giorni** dal 31/12/2024 ([CCIAA Bologna](https://www.bo.camcom.gov.it/it/node/4992)). L'errore viene da `trucker_deep.md:51` e `:136`, che citano il mirror britannico di legislation.gov.uk: quel testo non ha recepito il Reg. 2020/1054. Lo scaricamento ogni 28 giorni (`trucker_deep.md:49`) resta corretto, ma è un altro obbligo.

Il conteggio delle spec va corretto: erano **«24 spec uniche»** (REP:85) e **«21 spec esistenti»** (mappa UMANO, elenco «Le 21 spec esistenti»), ma le spec `*-design.md` sono **42**, più due brief UMANO.

Molte righe che il rapporto precedente segnava come «nessuna copertura» ora sono coperte da bozze UMANO:
- episodi, cura e benessere, crisi (EQU D10);
- umorismo;
- scadenze (RIC `DeadlineRegister`);
- oblio;
- parcheggio (SZD5).

Restano invece aperti, come estensioni, il conteggio dei 56 giorni e il protocollo di crisi completo.

Anche le note di questa ricerca contengono due errori, già corretti nella tabella:
- La nota sulle norme afferma che le spec non coprono guida, terzi, soldi e crisi. In realtà CAN, ECO, VER, EQU e RET li coprono in parte, quindi quelle righe sono diventate estensioni.
- La nota sull'infrastruttura ha controllato solo `main`. Le sovrapposizioni sono state verificate nella rev. 1: CON e TRA coprono il trasloco di macchina (CON C6, CC-08; TRA approvata), CER copre il failover.

Infine una correzione puntuale: la tassa dell'1,5% sulle rimesse non risulta in vigore (da verificare). La vecchia nota su Creatività, che dava PROSPEZIONE come non scritta, è superata dalla revisione 2 delle spec UMANO.

La rev. 1 di questo rapporto corregge anche la prima stesura:
- **GAP-S6 non è aperta.** La DEC-040, punto (1), del 2026-10-31 ha già deciso che `Authority.ConfirmIrreversibleExternal` «stays switchable by ConfigPatch, unchanged» (CHANGELOG-DECISIONS.md:314-317). La decisione D8 e la voce «GAP-S6 aperta» sono state tolte.
- EVAL-GATE, RESIL-BACKUP e RESIL-FAILOVER erano trattate come spec nuove, ma CER (PC-06, PC-12, PC-18, PC-19) e CON (C7, CC-S9) le coprono già. Ora sono estensioni con il solo residuo, e l'affermazione «una sola API = singolo punto di guasto» era falsa.
- RETE-CASA e la D1 ignoravano RET (RC-16, RC-23) e la scelta del capo su RET D8.
- La regola «mai cancellato» è la D6 di P11 (`memoria-design`, `main`, righe 23 e 258), non di `archivio-memoria`. Lo stesso vale per le righe citate in #32 e #36.
- STR non dichiarava STRUM1-14 già nel ROADMAP: dice che vi «entrano come proposte», come passo successivo (strumenti-azioni:307, :315). Non è un disallineamento.
- Le due date dell'ETA non sono in conflitto.
- Le spec UMANO non hanno modifiche locali non salvate: sono nel commit `e2e70a5a`.

## Stato del progetto non allineato

`NEXT.md` (riga 1) dà come «approvate il 2026-10-31» le spec 046, 048 e P11, ma le loro intestazioni dicono ancora che aspettano la revisione del capo (spec/coordinatore:3, identita:3, memoria:3).

Il ROADMAP del 2026-10-31 (85 task, 27 aperti) non contiene task per le 33 spec nuove.

`CHANGELOG-DECISIONS.md` si ferma a DEC-040 (righe 314-317), anche se ci sono state approvazioni il 2026-11-01 e il 2026-11-02.

Le 33 spec che non sono su `main` non compaiono né in `status.ps1` né in `DOCUMENTATION_INDEX.md`. Di porta-cervello esistono tre versioni su rami diversi. Le spec UMANO sono salvate (`e2e70a5a`) ma in nuova revisione, quindi i numeri di riga cambiano.

Dell'audit resta aperta GAP-S8, lo stop che non si propaga (AUD:16). GAP-S6 è chiusa dalla DEC-040 (1).

Queste incongruenze sono le righe 70-73 della tabella. Vanno sistemate prima di scrivere nuove spec, altrimenti ogni spec nuova poggia su uno stato che nessuno strumento vede.

## Fuori perimetro

| voce | motivo |
|---|---|
| RFC-010, 023, 026, 027, 030, 031, 032 | Riguardano Ryzhuk OS o il sito, non Carlo |
| Capacità motorie e propriocezione (CHC Gp, Gps, Gk); olfatto, gusto, tatto | Carlo non ha un corpo. Il mezzo ha i suoi sensori |
| Riconoscimento delle emozioni da voce o volto | Sul luogo di lavoro rischia il divieto dell'AI Act, salvo motivi medici o di sicurezza ([art. 5](https://artificialintelligenceact.eu/article/5/)). È escluso da VOC FR-11. La fatica come stato fisico (CUR D5) resta ammessa |
| Persuasione personalizzata verso il capo | È la pratica che ANTI-MANIPOLAZIONE vieta ([Salvi et al.](https://www.nature.com/articles/s41562-025-02194-6)) |
| Deadbot senza consenso | Escluso; il caso con consenso sta in EREDITA-DIGITALE ([Hollanek](https://link.springer.com/article/10.1007/s13347-024-00744-w)) |
| Coscienza e qualia | Non misurabili in modo affidabile ([arXiv 2308.08708](https://arxiv.org/abs/2308.08708)); non sono una spec di prodotto |
| Istinto di autoconservazione | Nessuna fonte; contrasta con lo stop e con la revoca (da verificare) |
| Produzione musicale | Non serve alla vita del capo |
| Code-switching nelle lingue di cabina | Escluso dal capo: «Solo in italiano e alcuni termini ok inglese» (REP:81) |
| Mind-wandering | Già coperto dal calcolo nei tempi morti ([Sleep-time compute](https://arxiv.org/abs/2504.13171)) |
| Obblighi GPAI, CRA, PLD come produttore | Valgono solo se Carlo viene distribuito ad altri |
| ADDW e sistemi di bordo del mezzo | Sono obblighi del costruttore, non funzioni di Carlo |
| Ore di guida e `.ddd`, fatica, scadenze, parcheggio, crisi di base, memoria a lungo termine | Già coperti: CUR D2-D3 e D5, RIC `DeadlineRegister`, SZD5, EQU D10, ARC e P11 |
| Trasloco di macchina (ex #40), backup di base, modello di riserva | Già coperti: CON C6 e CC-08, TRA (approvata il 2026-11-02), CON C7 e CC-S9, CER PC-06, PC-18, PC-19 |
| `confirm_irreversible_external` | Già deciso: DEC-040 (1), resta modificabile da ConfigPatch |

## Da verificare

Queste affermazioni non vanno trattate come fatti finché qualcuno non le controlla:
- se l'art. 50(1) dell'AI Act si applica a un assistente personale;
- la scadenza per sostituire le carte tachigrafiche di prima generazione;
- la durata della sospensione della patente secondo la L. 177/2024;
- i tempi di rinnovo del permesso di soggiorno (60 o 90 giorni);
- la tassa dell'1,5% sulle rimesse;
- la data del recesso online (19/06/2026);
- se Piper è stato archiviato;
- l'idea che cedere le credenziali SCA all'agente sia colpa grave;
- le fonti su pedaggi, EETS e carte carburante, e quelle per EMERGENZA-ESTERO e CANALE-SYNC, che la ricerca non ha trovato;
- il calendario tedesco e quello austriaco dei divieti festivi, e la versione in vigore dei divieti del Tirolo (la fonte WKO è di fine 2024);
- l'eccezione per la fatica nelle linee guida sull'art. 5(1)(f), letta da una fonte secondaria (Inside Privacy).

Alcune fonti citate dalle note non sono state aperte direttamente: Gross, Lee & See, McAdams, PAL, Reflexion, ExpeL. Le spec, inoltre, sono state controllate con grep e non lette per intero.

## Conclusione

Il risultato più utile non è il numero 68: è dove stanno le lacune più gravi. Le capacità che rendono Carlo «umano» sono già in gran parte in bozza. Mancano invece le regole che servono quando qualcosa va storto: un controllo, un terzo, un guasto, una crisi, una morte. Otto delle 23 spec ad alta priorità sono norme o sicurezza, e in molti casi il guaio arriva senza preavviso. La rev. 1 insegna anche il contrario: resilienza e misura erano già progettate meglio di quanto dicessero le note, e prima di dichiarare una lacuna bisogna leggere le spec sui rami.

La seconda lezione riguarda il modo di lavorare. L'errore 28/56 è passato da un rapporto revisionato perché nessuna fonte aveva una data di validità. CONOSCENZA-DOMINIO e CALCOLO non sono quindi capacità in più: sono la difesa contro quell'intera classe di errori, e vanno scritte prima delle spec di dominio che ne dipendono. Stesso discorso per le righe 70-73: finché 33 spec restano invisibili agli strumenti di stato, ogni spec nuova aumenta il disordine invece di colmare una lacuna.

## Storico

- 2026-11-02: prima stesura dalle cinque note di ricerca (Carlo, ricerca).
- 2026-11-02: rev. 1, correzioni del critico esterno.
- 2026-11-02: rev. 2, ricontrollo del critico: #18 come residuo di EQU D10 e FP3, #34 estensione di CER PC-10/PC-S5 (39 nuove, 25 estensioni), #73 rami, SZD5.
