# Quarantaquattro spec chiudono i buchi di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | bozza per l'owner | Carlo (ricerca, sintesi delle sei note per area) |

Dopo le lacune #1-#74 e le spec già scritte, a Carlo mancano ancora **44 voci**, numerate da **#75 a #118**. Le sei note per area ne proponevano più di 80; tolti i doppioni e i temi che le spec coprono già, restano queste 44. Solo **13 sono davvero MANCANTI**, cioè nessuna spec ne parla. Lo dice un `git grep` su main e sui rami `task/*-SPEC1`. Le altre **31 sono PARZIALI**: il principio c'è già in una spec, ma manca il meccanismo. Per queste conviene estendere la spec più vicina, non scriverne una nuova. Il buco più serio sta tra azione e controllo. Carlo sa classificare, approvare, registrare e fermare un'azione. Non sa ancora **verificare che l'effetto sia avvenuto** (#88), **lavorare in un account Windows tutto suo** (#89) né **accorgersi da solo che sta deragliando** (#97). Sulla strada mancano tre cose che usa ogni giorno chi guida un mezzo pesante: **meteo e condizioni della strada** (#111), **WhatsApp** (#110, zero occorrenze in tutte le spec) e il contatto con le persone care (#113). Nella sicurezza ci sono molti pezzi buoni, ma manca il disegno d'insieme: **nessun modello delle minacce unico** (#101) e **nessun autocontrollo della postura** (#103). Dieci voci richiedono una scelta del capo prima di scrivere la spec. Quattro si sovrappongono alla spec AUTO-ESTENSIONE, che è in ricerca in parallelo.

## Tredici voci mancano davvero, trentuno chiedono un'estensione

Ogni voce candidata è stata confrontata con il catalogo #1-#74 e con i brief in coda. Prima di segnarla MANCANTE è stata cercata con `git grep -i` sulle spec più vicine (`docs/superpowers/specs/` su `origin/main` e sui rami `origin/task/*-SPEC1`). Quattro voci sono state declassate dalla prova. **RISPOSTA-INCIDENTI** è già in STP-D7, il runbook come macchina a stati (isola → revoca → avvisa → rapporto), quindi è GIÀ COPERTO. **CATENA-DELEGA** e **PERMESSI-A-TEMPO** trovano già `DelegationRegistry` (L32), che rifiuta le deleghe senza `ExpiresAt` (STP-06), quindi sono PARZIALI. **REGISTRO-PRIVACY-E-DPIA** trova una «scheda tipo DPIA per sensore» nella fase 2 di DATI-TERZI, quindi è PARZIALE. Altre ricerche hanno confermato voci MANCANTI: zero occorrenze per `whatsapp`, `meteo` (fuori dalle battute di UMORISMO), `incognito` o modalità privata, `account` agente separato, `knowledge_cutoff`, `Home Assistant` e per un hash che leghi l'approvazione all'anteprima.

Le fusioni richieste e quelle trovate qui:

| voce fusa | include |
|---|---|
| SESSIONE-AGENTE-ISOLATA | ISOLAMENTO-ACCOUNT-AGENTE-WINDOWS |
| TETTI-CONSUMO-E-LIMITI | TETTI-CONSUMO-E-ABUSO-INGRESSO, LIMITI-ESTERNI, BUDGET-UNIFICATI |
| TRIPWIRE-COMPORTAMENTO | AGENTI-DERIVA-E-CONTENIMENTO |
| BANCO-PROVE-ESTESO | RED-TEAM-ADATTIVO, BANCO-AZIONI, MEM-BANCO-ESTESO, MEM-REDTEAM-AVVELENAMENTO, EVAL-COGNITIVO (tutte estensioni di EVAL-GATE #31) |
| DOCUMENTI-E-ALLEGATI | LETTURA-DOCUMENTI, ACQUISIZIONE-DOCUMENTI, MEM-MULTIMODALE |
| LINGUE-TRADUZIONE | TRADUZIONE-INTERLOCUTORE |
| EFFETTO-VERIFICATO | PROVA-AZIONE |
| APPROVAZIONI-VINCOLATE | la domanda aperta sull'«hash dell'anteprima» |
| ESECUZIONE-DIFFERITA | la coda offline di MODALITA-OFFLINE-E-DIPENDENZE, ATTESA-ESTERNA |
| COMANDI-OWNER | MEM-COMANDI-CONVERSAZIONALI |
| DELEGHE-ATTENUATE | CATENA-DELEGA, PERMESSI-A-TEMPO, la parte identità di MEM-MULTI-AGENTE |
| ANTICIPAZIONE-GIORNATA | PIANO-GIORNATA-STRADA, ANTICIPAZIONE-PRECALCOLO |
| STERZO-E-CODA-ORDINI | PAUSA-RIPRESA-STERZO, CODA-ORDINI-OWNER |
| SUPERVISIONE-EFFICACE | TRACCIA-ART14 |
| PATTERN-AGENTE-SICURO | PRECEDENZA-ISTRUZIONI |
| RICERCA-CON-FONTI | RICERCA-AUDIT-CITAZIONI, VENTAGLIO-RICERCA |

Sigle delle spec: P11 memoria, ARC archivio-memoria, MU memoria-unica, CTX context-engine, VER verifica-owner, STR strumenti-azioni, UIA broker-uia, STP stop-remoto-revoca, OBI obiettivi-autonomia, COORD coordinatore, CER porta-cervello, MEN mente-carlo, CON continuità-corpo, ECO economia, CAN canali, VOC voce-percezione, PRE presenza, RIC ricorrenze, EQU equilibrio, SPZ spazio-luoghi, GUS gusto, DOM conoscenza-dominio, SEN sensori-cabina, MG modalità-guida, DT dati-terzi, TT trasparenza-terzi.

| # | nome | area | stato | forma | priorità | spec più vicina | perché |
|---|---|---|---|---|---|---|---|
| 75 | MEM-DIVULGAZIONE-CONTESTUALE | memoria | MANCANTE | spec nuova | alta | P11 §4.4, CTX AccessFilter, SEN, MG, DT, TT | Decidere in codice, non nel prompt, se un ricordo si può dire davanti a terzi, in vivavoce o in un messaggio a un altro |
| 76 | MEM-MODALITA-PRIVATA | memoria | MANCANTE | estensione di P11 (D6) e ARC | alta | P11 D6, ARC | Una conversazione «fuori dai ricordi» oggi non esiste; serve una decisione del capo sulla variante |
| 77 | MEM-MIGRAZIONE-MODELLI | memoria | PARZIALE | estensione di P11 e ARC, legata a #39 | alta | P11, ARC, MU, CTX, #39 AGGIORNAMENTI-FIRMATI | Su ogni vettore e su ogni dato derivato manca la versione di embedder ed estrattore; manca la ricostruzione in parallelo con rollback |
| 78 | MEM-PIANIFICATORE-RICHIAMO | memoria | PARZIALE | estensione di CTX | media | CTX, P11 richiamo ibrido | Decidere se richiamare, scomporre la domanda, usare una data di riferimento e astenersi quando serve |
| 79 | MEM-AMBITI | memoria | PARZIALE | estensione di P11 e ARC (ACL) | media | P11, ARC | Ambiti personale, famiglia e lavoro che non si mescolano nel richiamo |
| 80 | DOCUMENTI-E-ALLEGATI | capacità | PARZIALE | spec nuova comune, estende VOC VP-12 | alta | VOC VP-12/D8, #4, #8 | VOC legge già lo schermo con l'OCR; mancano campi strutturati con confidenza, foto, scansioni, note vocali e PDF come ricordi citabili, e una doppia lettura per soldi e scadenze |
| 81 | CALIBRAZIONE-RISPOSTE | capacità | PARZIALE | estensione di MEN | alta | MEN MC-07/MC-08, #61 SAGGEZZA, DOM, #31 | Una soglia di astensione per classe di domanda e una misura di calibrazione per organo |
| 82 | LINGUE-TRADUZIONE | capacità | MANCANTE | spec nuova | media | #12 EMERGENZA-ESTERO, #60 INSEGNARE | Fare da interprete locale con terzi all'estero; «tradu» compare solo per caso nelle spec |
| 83 | FRESCHEZZA-CONOSCENZA | capacità | PARZIALE | estensione di CER (PC-01) e DOM (#57) | media | CER ModelCard, DOM | Nessun `knowledge_cutoff`; le affermazioni che scadono col tempo non hanno un TTL |
| 84 | ANTICIPAZIONE-GIORNATA | capacità e relazione | PARZIALE | estensione di PRE e RIC | alta | PRE (`MorningSummaryService`, PR-09), RIC, OBI | Briefing e resoconto della giornata di guida, preparati in anticipo nei tempi morti |
| 85 | AUTOCONOSCENZA-COMPETENZE | capacità | PARZIALE | dentro AUTO-ESTENSIONE | media | MEN MC-08, OBI FR-4/FR-15, RFC-033 | Una mappa misurata di cosa Carlo sa fare e con quale affidabilità; **va in AUTO-ESTENSIONE** |
| 86 | RICERCA-CON-FONTI | capacità | MANCANTE | spec nuova (porta in spec RFC-025 F6/F7) | bassa-media | RFC-025 (canone, nessuna spec nel repo), COORD | Ricerca profonda con controllo di ogni citazione e ricerche in parallelo |
| 87 | BANCO-PROVE-ESTESO | capacità e sicurezza | PARZIALE | estensione di #31 EVAL-GATE | alta | CER PC-12, #31 | Prove su memoria, azioni (pass^k), avvelenamento, red team adattivo e capacità cognitive; è anche il cancello di AUTO-ESTENSIONE |
| 88 | EFFETTO-VERIFICATO | azione | MANCANTE | estensione di STR (§4 punto 8) e REG | alta | STR ST-S8/ST-S10, REG, COORD `unknown_state` | STR distingue «non eseguita» da «compensata», ma non «eseguita» da «avvenuta»; mancano postcondizioni ed esiti tipizzati |
| 89 | SESSIONE-AGENTE-ISOLATA | azione e sicurezza | MANCANTE | spec nuova | alta | UIA §5, STR S5/S15 | Account Windows standard e desktop di Carlo, separati da quelli del capo; zero occorrenze nelle spec |
| 90 | ESECUZIONE-DIFFERITA | esecuzione | MANCANTE | spec nuova | media-alta | STR §9, RIC, CAN `OutboxQueue`, RFC-004 | Azioni programmate che scattano a PC spento, coda offline con scadenza dell'intento, attese di eventi esterni; RIC non tratta le scadenze mancate |
| 91 | APPROVAZIONI-VINCOLATE | controllo | PARZIALE | estensione di STR (§4 punto 6) e VER | media-alta | STR «anteprima registrata», VER | Il sì del capo deve valere solo per l'anteprima che ha visto (hash), non per un'azione cambiata dopo |
| 92 | AMBITO-BROWSER | azione | PARZIALE | estensione di STR S5 | media | STR S5, S11.4, S15 | Permessi per sito, modalità «guardami», regole per i download |
| 93 | CHIAMATA-STRUMENTI-PROGRAMMATICA | esecuzione | PARZIALE | estensione di STR | media | STR `ToolCatalog` (caricamento differito) | Il caricamento degli strumenti a richiesta c'è; manca il codice che orchestra più strumenti senza passare dal modello |
| 94 | MCP-CLIENT-ASINCRONO | esecuzione | PARZIALE | estensione di SEC-MCP e STR S7 | media | SEC-MCP, STR S7 | Task lunghi, elicitation e sampling MCP lato client |
| 95 | COMANDI-OWNER | comando | PARZIALE | spec nuova | alta | P11 §4.6 (solo pannello), #53, VER | «Ricorda», «dimentica», «fermati qui», «fallo sempre così» a voce e in chat, con un significato fisso |
| 96 | DELEGHE-ATTENUATE | controllo | PARZIALE | estensione di STP (L32) e STR | alta | STP-D3, STP-06 (`DelegationRegistry`), MAN | Le deleghe del capo a Carlo hanno scadenza; mancano la catena Carlo → agente → strumento con permessi che si restringono a ogni passo e i permessi a tempo |
| 97 | TRIPWIRE-COMPORTAMENTO | controllo | MANCANTE | spec nuova | alta | STR ST-S9 (freno manuale), OBI-S4 | Il freno c'è, ma lo tira solo una persona; manca uno scatto automatico su raffiche, deriva o fuga di dati |
| 98 | ORDINI-PERMANENTI | comando | PARZIALE | estensione di OwnerRules e FID | media | modulo OwnerRules, pannello | Le regole del capo non hanno una finestra di validità né una revisione periodica |
| 99 | STERZO-E-CODA-ORDINI | comando | PARZIALE | estensione di OBI e COORD | media | OBI (interruttore per obiettivo, OBI-S4), STP (ripresa globale) | Correggere un compito a metà, metterlo in pausa e riprenderlo, e dare un ordine a più ordini aperti |
| 100 | SUPERVISIONE-EFFICACE | controllo | PARZIALE | estensione del pannello e di #44 | media | pannello §16, #44 OWNER-EXPORT-RAPPORTO | Misurare se la supervisione del capo è reale: tempi e tassi di approvazione, avviso sui «sì» automatici |
| 101 | THREAT-MODEL-CARLO | sicurezza | MANCANTE | documento di architettura nuovo | alta | UIA (modello «stesso utente»), `CAPABILITY-SECURITY.md` | Esiste solo il modello delle minacce del broker; manca quello dell'intero sistema, mappato su OWASP Agentic e SAIF |
| 102 | PATTERN-AGENTE-SICURO | sicurezza | PARZIALE | ADR più estensione di STR | alta | UIA (guardia taint), `PolicyEngine` (untrusted clamp) | La regola del «due su tre» e la precedenza delle istruzioni in un unico testo che vincoli ogni nuova capacità |
| 103 | AUTOAUDIT-POSTURA | sicurezza | MANCANTE | spec nuova | alta | modulo Health, SEC-MODELLI | Carlo controlla da solo porte, permessi, versioni e segreti, e lo dice al capo |
| 104 | ANDROID-SUPERFICIE-ATTACCO | sicurezza | PARZIALE | estensione di VER e dell'app CAN | alta | VER (Play Integrity) | Mancano overlay, `accessibilityDataSensitive` e l'abuso dell'accessibilità sull'app |
| 105 | CIFRATURA-DATI-LOCALI | sicurezza | PARZIALE | estensione di CON | alta | CON CC-S1 (kopia), DPAPI per le chiavi API | I backup sono cifrati; i dati vivi sul PC e sul telefono no, e CON li tiene fuori dalla fase 1 |
| 106 | TETTI-CONSUMO-E-LIMITI | sicurezza ed esecuzione | PARZIALE | spec nuova trasversale | alta | ECO, modulo Budget, CER | Tetti a token, chiamate e messaggi in arrivo, quote e 429 dei servizi esterni, interruttore automatico, CAPTCHA |
| 107 | LIVELLI-RISERVATEZZA-CLOUD | sicurezza | PARZIALE | estensione di #43 USCITA-DATI e CER | media-alta | #43, CER | Quale classe di dato può andare a quale fornitore cloud, e con quali garanzie |
| 108 | BUDGET-RISORSE-DISPOSITIVI | infrastruttura | PARZIALE | estensione di ram-guard e MEN MC-11 | media | ram-guard, MEN MC-11 | Tetti di RAM, VRAM, batteria e dati mobili per organo e per dispositivo |
| 109 | REGISTRO-PRIVACY-E-DPIA | sicurezza | PARZIALE | estensione di DT (fase 2) | media | DT fase 2 (scheda DPIA per sensore) | Un registro dei trattamenti e una DPIA unica; oggi c'è solo la scheda per i sensori |
| 110 | MESSAGGISTICA-TERZA | relazione | MANCANTE | spec nuova o estensione di #52 | alta | #52 APP-TELEFONO, MG, CAN D13 | Leggere e rispondere a WhatsApp in guida; zero occorrenze in tutte le spec |
| 111 | CONDIZIONI-STRADA | ambiti | MANCANTE | spec nuova | alta | #74 DIVIETI, SPZ, CUR | Meteo, neve, vento e chiusure sul percorso del mezzo pesante |
| 112 | SOSTA-SICURA-PRENOTABILE | ambiti | PARZIALE | estensione di SPZ (D5) | alta | SPZ D5, SP-13 | SPZ propone già il parcheggio; prenotarlo cozza con SP-13 («nessuna posizione ai fornitori di parcheggi») |
| 113 | LEGAMI | relazione | PARZIALE | spec nuova, al confine con #19 | alta | EQU D6/D7, #19 EQUILIBRIO-ESTESO, PRE, RIC | EQU dice di spingere verso i legami umani, ma nessuno fa la cosa pratica: persone e ritmo scelti dal capo, momento giusto, fuso orario |
| 114 | INTERLOCUTORI-TERZI | relazione | PARZIALE | estensione di CAN (D13) e TT | media-alta | CAN D13, STR ST-S11, TT, DT, SEN | Come Carlo tratta un collega, un cliente o un familiare che gli parla direttamente |
| 115 | AGENDA-E-SLOT | ambiti | PARZIALE | estensione di RIC (R5) e STR (S6) | media | RIC R5, STR S6 | Trovare uno spazio libero tra guida e riposi e proporlo a terzi |
| 116 | CASA-A-DISTANZA | ambiti | MANCANTE | spec nuova | media | VER (zona «casa e domotica» solo come nome) | Controllare la casa da lontano (Home Assistant), se il capo ha un hub |
| 117 | PRIMO-INCONTRO | relazione | PARZIALE | estensione di #54, in parte AUTO-ESTENSIONE | media | #54 INSTALLAZIONE-COMPLETA, CON (primo avvio) | Le prime ore di Carlo con il capo: cosa chiedere, cosa imparare, cosa non chiedere mai |
| 118 | INTRATTENIMENTO-CABINA | ambiti | PARZIALE | estensione di GUS e MG | media-bassa | GUS, MG | Musica, podcast e audiolibri scelti secondo i gusti, senza distrarre chi guida |

## Carlo esegue, ma non controlla che l'effetto sia avvenuto

Il blocco azione-controllo pesa di più perché ogni nuovo strumento ci passa sopra. STR ha già classi di rischio, saga, compensazione scritta prima dell'azione, registro a catena di hash e freno da un clic (ST-S9). Il limite è che STR chiude il ciclo quando l'esecutore torna «ok». La letteratura misura proprio questa distanza tra «eseguita» e «avvenuta». Su tau-bench la metrica **pass^k** chiede che tutte le k prove dello stesso compito riescano: GPT-4o arriva a circa il **61% a pass^1** nel retail ma scende **sotto il 25% a pass^8** ([tau-bench](https://arxiv.org/pdf/2406.12045)). Per questo #88 EFFETTO-VERIFICATO e #87 BANCO-PROVE-ESTESO vanno insieme: la prima controlla l'effetto nel mondo con postcondizioni, la seconda misura quanto spesso Carlo ci arriva. MCP dà già il modello per gli esiti tipizzati dei compiti lunghi ([MCP Tasks](https://modelcontextprotocol.io/specification/2025-11-25/basic/utilities/tasks)), e serve anche a #94.

La seconda lacuna è il luogo dove Carlo lavora. Oggi la UI Automation gira nella sessione del capo (UIA §5). Microsoft ha scelto un'altra strada per gli agenti di Windows 11: **un account standard per ogni agente, senza diritti di amministratore, in un «agent workspace» con un desktop proprio**, accesso solo alle cartelle concesse e consenso esplicito per le azioni sensibili ([Windows Experience Blog](https://blogs.windows.com/windowsexperience/2025/10/16/securing-ai-agents-on-windows/); [Microsoft Learn](https://learn.microsoft.com/en-au/windows/security/book/operating-system-agentic-security)). Anche i commentatori critici notano che non è una macchina virtuale sicura ([heise](https://heise.de/-11084862)). #89 deve quindi dire che cosa isola davvero e che cosa no. Deve anche risolvere un attrito con STR S15, dove il capo ha chiesto «pieno controllo» di browser, email e calendario.

La terza lacuna è chi tira il freno. ST-S9 e OBI-S4 fermano tutto, ma solo se un umano se ne accorge. OWASP nomina il dirottamento dell'obiettivo e l'abuso di strumenti come primi rischi degli agenti ([Modulos, OWASP Agentic Top 10](https://docs.modulos.ai/frameworks/owasp-top-10-agentic)). Uno studio giuridico su circa 1.400 incidenti non trova **nessuno stop nell'80% circa dei casi** ([Law of Stop](https://arxiv.org/abs/2609.22882)). #97 TRIPWIRE-COMPORTAMENTO è lo scatto automatico che mancava. #96 DELEGHE-ATTENUATE è la parte dei permessi: `DelegationRegistry` di STP copre già le deleghe dal capo a Carlo con la loro scadenza. Manca la catena verso agenti e strumenti, con token che possono solo restringersi a ogni passo, come propongono le bozze IETF ([IETF, attenuating agent tokens](https://www.ietf.org/archive/id/draft-niyikiza-oauth-attenuating-agent-tokens-00.txt); [IETF, delegation chain](https://www.ietf.org/ietf-ftp/internet-drafts/draft-asor-wimse-agent-delegation-chain-01.html)).

Sul comando la ricerca ribalta un'idea comune. Anthropic misura che i nuovi utenti di Claude Code approvano tutto in automatico in circa il **20% delle sessioni**, e oltre il **40% dopo 750 sessioni**. Intanto le interruzioni crescono con l'esperienza, perché diventano una sorveglianza attiva ([Anthropic, measuring agent autonomy](https://www.anthropic.com/research/measuring-agent-autonomy)). Per questo #100 SUPERVISIONE-EFFICACE misura la supervisione del capo, non solo il comportamento di Carlo. #95 COMANDI-OWNER dà a «fermati», «riprendi» e «non ricordarlo» un significato fisso e verificabile.

## La sicurezza ha i pezzi, non il disegno d'insieme

Le difese contro l'iniezione esistono già, in una spec o nel codice: quarantena dei contenuti esterni, pin degli strumenti, guardia taint del broker, `PolicyEngine` che limita il contenuto non fidato. Mancano le parti trasversali. La lista OWASP per le applicazioni agentiche, pubblicata il 9 dicembre 2025, va da ASI01 (dirottamento dell'obiettivo) ad ASI10 ([Cycode](https://cycode.com/blog/owasp-top-10-agentic-applications/)). SAIF 2.0 chiede che ogni agente abbia permessi, controllo dell'utente e osservabilità propri ([SAIF, autovalutazione](https://saif.google/agent-risk-self-assessment)). Nessuna spec mappa Carlo su queste liste. Solo il broker ha un modello delle minacce, «stesso utente», e per questo #101 è MANCANTE. Il dato più duro riguarda i test: con attacchi adattivi, 12 difese pubblicate e dichiarate quasi a prova di attacco **superano il 90% di successo per l'attaccante** ([Nasr, Carlini e altri](https://arxiv.org/abs/2510.09023)). Il red team di #87 deve quindi adattarsi all'attacco, non usare una lista fissa di stringhe. #102 rende la regola del «due su tre» un vincolo di progetto ([Willison](https://simonw.substack.com/p/new-prompt-injection-papers-agents); [design patterns](https://arxiv.org/pdf/2506.08837)): mai insieme input non fidato, dati privati e capacità di agire verso l'esterno.

L'infrastruttura ha due vuoti concreti. CON cifra con kopia tutto ciò che esce dal PC (CC-S1), ma lascia fuori dalla fase 1 la cifratura dei dati vivi. Su un portatile che viaggia in cabina questa è la scelta più rischiosa, perciò #105 è alta. OWASP LLM10 «Unbounded Consumption» tratta i token e i costi fuori controllo come un rischio di sicurezza, non solo di disponibilità ([Coralogix, OWASP LLM Top 10](https://coralogix.com/ai-blog/owasp-top-10-for-llm-applications/)). Per questo #106 riunisce in una sola spec tre cose: i tetti di consumo, gli abusi dei canali d'ingresso e i limiti dei servizi esterni. Oggi sono sparse tra ECO, il modulo Budget e CER. Sul telefono VER usa già Play Integrity, ma nessuna spec tratta overlay e abuso dell'accessibilità. MITRE ATT&CK li cataloga come tecnica mobile a sé ([MITRE T1453](https://attack.mitre.org/techniques/T1453)), e da qui viene #104.

## La memoria sa ricordare, non sa ancora tacere

P11 e le spec vicine coprono bene il ricordare: memoria bi-temporale, richiamo ibrido, consolidamento, oblio con salienza, episodi, archivio integrale. Il buco è il giudizio su quando un ricordo si può usare. CIMemories misura proprio questo, cioè se un modello usa un dato ricordato solo quando è adatto al compito. Trova **violazioni fino al 69%**, che crescono con l'uso: GPT-5 passa dallo **0,1% su un compito al 9,6% su 40** ([CIMemories](https://arxiv.org/abs/2511.14937)). In cabina ci sono spesso terzi e il vivavoce è normale, quindi #75 decide in codice e non nel prompt. Oggi l'`AccessFilter` di CTX decide chi può leggere, non che cosa conviene dire. Sulla stessa linea c'è #76 MEM-MODALITA-PRIVATA. I grandi assistenti offrono già una memoria limitata al progetto o sospesa ([memx](https://memx.app/blog/chatgpt-project-only-memory-control/)). Per Carlo però la scelta tocca la regola D6 di P11 («mai cancellato»), e la deve fare il capo.

L'avvelenamento della memoria ha numeri che giustificano la fusione in #87. MINJA inietta ricordi falsi con sole interazioni normali, con il **98,2% di successo medio** in condizioni ideali ([MINJA](https://arxiv.org/html/2503.03704v2)). Il lavoro che lo segue mostra che moderazione e sanificazione lo fermano poco ([arXiv 2601.05504](https://arxiv.org/html/2601.05504v1)). Sulle capacità, #80 DOCUMENTI-E-ALLEGATI riunisce tre note che chiedevano la stessa cosa, un solo motore che legge i documenti. VOC ha già la pipeline schermo → OCR → visione (VP-12). Le servono campi strutturati con confidenza e la memoria multimodale con citazione fino alla regione della pagina ([M3-Agent](https://arxiv.org/abs/2508.09736)). Questo motore lo useranno poi #4 DOCUMENTI-TRASPORTO e #8 CASELLA-PA. Anche la ricerca profonda ha bisogno di controlli: tra il **3% e il 13% degli URL citati è inventato** e la quota sale negli agenti di ricerca ([alphaxiv 2604.03173](https://www.alphaxiv.org/abs/2604.03173)). Per questo #86 porta in una spec la verifica delle citazioni di RFC-025, oggi solo nel canone.

## Sulla strada mancano meteo, WhatsApp e le persone

Il gruppo relazione-ambiti è quello più vicino alla vita quotidiana del capo. Gli assistenti grandi si muovono già lì: Gemini su Android Auto gestisce i messaggi a mani libere con traduzione ([TechCrunch](https://techcrunch.com/2025/11/20/gemini-starts-rolling-out-to-android-auto-globally/?sidebar=a); [Let's Data Science](https://letsdatascience.com/news/google-expands-gemini-integration-on-android-auto-09a252f2)). Il grep su tutte le spec non trova **nessuna occorrenza di WhatsApp** e nessuna di meteo, neve, ghiaccio o nebbia fuori dalle battute di UMORISMO. #110 e #111 sono MANCANTI senza dubbi, e #111 è il naturale compagno di #74 DIVIETI. Le app per camionisti competono sui parcheggi. Trucker Path vende prenotazioni su **oltre 50.000 posti negli Stati Uniti** ([TT News](https://www.ttnews.com/articles/trucker-path-paid-parking-50000)). SNAP porta i parcheggi prenotabili per mezzi pesanti in Europa ([Motor Transport](https://motortransport.co.uk/industry-news/snap-to-launch-bookable-hgv-parking-across-european-network/26220.article)). Per Carlo prenotare vuol dire dare una posizione a un fornitore, e SP-13 lo vieta: #112 resta PARZIALE finché il capo non sceglie.

#113 LEGAMI è PARZIALE, non MANCANTE. EQU dice già che le spinte verso i legami umani sono proposte che PRE può programmare. Nessuna spec però fa la cosa pratica: tenere le persone e il ritmo scelti dal capo, accorgersi che una pausa di guida coincide con l'orario in cui l'altra persona è libera, tenere conto del fuso orario. L'isolamento di chi guida mezzi pesanti è un tema documentato di salute mentale ([Certas Energy](https://certasenergy.co.uk/news/certas-energy-news/my-business-news-and-views/isolation-mental-health-in-truck-drivers/)). Il confine va scritto bene: #19 EQUILIBRIO-ESTESO fissa i limiti contro dipendenza e solitudine indotta, LEGAMI fa la parte operativa. #84 ANTICIPAZIONE-GIORNATA segue l'idea di ChatGPT Pulse e del «sleep-time compute» di Letta: preparare nei tempi morti quello che servirà dopo ([OpenAI Pulse](https://openai.com/blog/introducing-chatgpt-pulse); [Letta](https://letta.com/blog/sleep-time-compute)). La base esiste già, è il `MorningSummaryService` di PRE.

## Non spec, ma richieste da aggiungere

Queste voci non meritano una spec propria: vanno dentro spec o brief che esistono già, oppure nell'ADR #72 CONFINI-TRA-SPEC.

| richiesta | dove va |
|---|---|
| MEM-ENTITA (canale entità, alias) | brief #55 GRAFO-PERSISTENTE |
| MEM-SINCRONIZZAZIONE-DISPOSITIVI e PASSAGGIO-DISPOSITIVO (riprendere su un altro dispositivo) | brief #46 CANALE-SYNC |
| MEM-MULTI-AGENTE (agente autore su ogni scrittura, ambiti di lettura per agente) | P11 §4.5, ACL di ARC, #48 FABRIC; la parte identità sta in #96 |
| MEM-PREFETCH | CTX |
| MEM-NO-PARAMETRICA (niente memoria nei pesi del modello) | ADR breve, citato da #72 |
| AppFunctions di Android | brief #52 APP-TELEFONO |
| RISPOSTA-INCIDENTI, il residuo: conservare le prove, post-mortem, avviso CRA solo se Carlo viene distribuito | STP-D7 |
| LOG-CONTENUTI-MODELLO | #38 OBS-TRACCE |
| CATENA-FORNITURA-VIVA | #39 AGGIORNAMENTI-FIRMATI e SEC-MCP |
| il campo `knowledge_cutoff` | CER PC-01, dentro #83 |
| CANALE-INDOSSABILE | CAN |
| ACCESSIBILITA-OWNER | VOC e pannello |
| metrica di tempismo e riscontro delle proposte | PRE |

Confini che l'ADR #72 deve fissare prima di scrivere le spec nuove:

| tema | chi si sovrappone |
|---|---|
| comandi a voce | #95 COMANDI-OWNER, #53 ARGOMENTO-MANCANTE, P11 §4.6 |
| lavoro differito | #90, RIC, OBI, `OutboxQueue` di CAN |
| documenti | #80, VOC VP-12, #4 |
| anticipazione | #84, PRE, RIC |
| legami umani | #113, EQU, #19 |
| tetti di consumo | #106, ECO, Budget |
| divulgazione | #75, `AccessFilter` di CTX, SEN |

## Decisioni dell'owner necessarie

Dieci voci si sbloccano solo con una scelta del capo. Le scelte servono prima della spec, non dopo.

| voce | scelta da fare |
|---|---|
| #76 modalità privata | (a) nessun ricordo nuovo, quelli vecchi restano usabili; (b) né uso né scrittura; (c) tutto registrato ma sigillato. La (c) è l'unica compatibile alla lettera con P11 D6 «mai cancellato» |
| #112 sosta prenotabile | prenotare un parcheggio fa uscire una posizione, contro SP-13: eccezione per singola prenotazione con sì del capo, oppure SP-13 resta assoluta |
| #110 WhatsApp | solo lettura e risposta dalle notifiche Android, che è fragile ma non tocca i termini del servizio, oppure niente; i termini vanno verificati prima della spec |
| #82 traduzione | il capo ha scelto «solo in italiano e alcuni termini ok inglese» per parlare con Carlo; resta da decidere se Carlo fa da interprete con i terzi all'estero |
| #89 sessione separata | più sicurezza contro il «pieno controllo» chiesto in STR S15: cosa resta visibile e cosa no |
| #96 permessi a tempo | quale livello di prova d'identità (VER) serve per ogni durata e ogni importo |
| #113 legami | le persone e il ritmo li sceglie solo il capo; Carlo non propone nomi |
| #116 casa a distanza | serve solo se a casa c'è, o ci sarà, un hub tipo Home Assistant |
| #109 registro e DPIA | verifica di un professionista sul confine dell'esenzione domestica |
| #118 intrattenimento | quali fonti, se a pagamento, e se Carlo può scegliere da solo durante la guida |

## Già coperto

| area | cosa c'è già |
|---|---|
| memoria | memoria bi-temporale e richiamo ibrido (P11); consolidamento «Sonno»; OBL; EPI; ABI; DOM; archivio integrale (ARC); backup (CON); #44 export |
| capacità | esame di ogni cambio di modello (CER PC-12); controllo dei numeri (MEN MC-07); CALCOLO; corpus normativo (DOM); visione e OCR (VOC VP-12) |
| azione ed esecuzione | classi reversibile, compensabile e irreversibile, saga, pin degli strumenti (ST-S7), registro a catena (ST-S10), dichiarazione AI ai terzi (ST-S11), broker UIA, MAN, REG |
| controllo e comando | stop, revoca e runbook degli incidenti (STP, STP-D7); prova d'identità (VER); freno (ST-S9); sospensione degli obiettivi (OBI-S4); pannello §16 |
| sicurezza e infrastruttura | SEC-MCP, SEC-MODELLI, #36 segreti, #43 uscita dati, cifratura dei backup (CON CC-S1), Play Integrity (VER), guardia taint (UIA) |
| relazione e ambiti | CAN D13, TT, DT, SEN, MG, SPZ, CUR, EQU, PRE, GUS, PROTOCOLLO-CRISI, DIVIETI |

## Sovrapposizioni con AUTO-ESTENSIONE

Quattro voci toccano la spec AUTO-ESTENSIONE, in ricerca in parallelo, che lascia a Carlo far crescere da solo librerie, memoria, schemi e comportamenti:

| voce | rapporto con AUTO-ESTENSIONE |
|---|---|
| #85 AUTOCONOSCENZA-COMPETENZE | va dentro AUTO-ESTENSIONE: senza una mappa misurata delle proprie capacità Carlo non sa cosa estendere ([METR](https://en.wikipedia.org/wiki/METR)) |
| #87 BANCO-PROVE-ESTESO | è il cancello che ogni estensione deve passare |
| #77 MEM-MIGRAZIONE-MODELLI | dà le versioni e il rollback che servono quando Carlo cambia i propri schemi di memoria |
| #117 PRIMO-INCONTRO | in parte: è il primo momento in cui Carlo impara il capo |

Anche #42 SELF-CANARY, già nella lista #1-#74, deve confinare con AUTO-ESTENSIONE.

## Conclusione

Il dato più utile è la proporzione. Su 44 voci, 31 sono estensioni. Le spec scritte negli ultimi giorni hanno preso quasi tutti i principi giusti, ma spesso si fermano un passo prima del meccanismo: c'è il freno ma non lo scatto automatico, c'è l'anteprima ma non il vincolo, c'è la delega ma non la catena, c'è il backup cifrato ma non il disco cifrato. Conviene quindi un'ondata di **estensioni mirate** alle spec già approvate, soprattutto STR, STP, CON e P11, prima di aprire spec nuove. Le 13 spec nuove sono poche ma pesanti, e quattro vanno scritte presto: #88, #89, #97 e #101. Ogni capacità che arriverà dopo, compresa AUTO-ESTENSIONE, dipende da queste quattro.

C'è anche un limite da dire apertamente. La prova di copertura è un `git grep` sui rami esistenti. Una parola diversa da quelle cercate può nascondere una copertura che c'è. Prima di lanciare ogni brief conviene ripetere il grep con i sinonimi sulla spec più vicina. Inoltre i brief in coda (#19, #46, #52, #54, #55) non erano leggibili nel repo, quindi le fusioni con loro sono basate sulle righe del catalogo.

## Storico

| Data | Autore | Cambio |
|---|---|---|
| 2026-11-03 | Carlo (ricerca) | Prima stesura: sintesi delle sei note per area, deduplica rispetto a #1-#74 e ai brief in coda, verifica con `git grep` su main e sui rami `task/*-SPEC1`, voci #75-#118. |
