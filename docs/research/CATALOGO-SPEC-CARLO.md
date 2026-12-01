# Catalogo delle spec di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | vivo, rigenerato a ogni spec scritta o approvata | Carlo (coordinatore), `catalogo_spec.py` |

Tutte le spec di Carlo in un solo posto, per categoria. Le voci numerate vengono da tre rapporti: le lacune #1-#74, le spec mancanti per area #75-#118, affari e software #119-#145; le #147-#152 le ha proposte Carlo. Lo stato si ricava dai rami `task/*-SPEC1` e dalle approvazioni del capo.

**Voci numerate: 145.** Approvate 24 · scritte da approvare 8 · da scrivere 113. Spec scritte fuori numerazione: 30 (in fondo).

## Strada e vita quotidiana (13)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #1 | TACHIGRAFO-56 | Il controllo su strada chiede le registrazioni di 56 giorni. | estensione di CUR (D2-D3) | alta | approvata |
| #2 | MODALITA-GUIDA | Cosa Carlo può dire o chiedere col mezzo in marcia: niente schermo e niente conferme lunghe. | estensione di CAN (D12/FR-15) e VOC | alta | approvata |
| #3 | MULTE-ESTERE | Riconosce le notifiche di multa che arrivano da altri Stati UE, ne controlla scadenze e lingua e prepara la risposta. | spec nuova | alta | approvata |
| #4 | DOCUMENTI-TRASPORTO | Legge e archivia i dati di eCMR ed eFTI, e li mostra all'agente di controllo. | spec nuova | media | approvata |
| #5 | PEDAGGI-CARBURANTE | Gestisce pedaggi (EETS), carte carburante e la riconciliazione degli scontrini. | spec nuova | media | approvata |
| #6 | VIAGGIO-FRONTIERE | UK ETA anche per chi guida mezzi pesanti, EES alle frontiere Schengen, documenti al passaggio. | spec nuova | media | approvata |
| #7 | PAGA-CCNL-DISTACCO | Controlla la busta paga sul CCNL merci e logistica (trasferte, distacco IMI) e calcola i crediti di lavoro. | spec nuova | media | approvata |
| #74 | DIVIETI-CIRCOLAZIONE | Calendari dei divieti per i mezzi pesanti in Italia, Austria, Germania e Francia. | spec nuova | alta | approvata |
| #111 | CONDIZIONI-STRADA | Meteo, neve, vento e chiusure sul percorso del mezzo pesante | spec nuova | alta | da scrivere |
| #112 | SOSTA-SICURA-PRENOTABILE | SPZ propone già il parcheggio; | estensione di SPZ (D5) | alta | da scrivere |
| #115 | AGENDA-E-SLOT | Trovare uno spazio libero tra guida e riposi e proporlo a terzi | estensione di RIC (R5) e STR (S6) | media | da scrivere |
| #116 | CASA-A-DISTANZA | Controllare la casa da lontano (Home Assistant), se il capo ha un hub | spec nuova | media | da scrivere |
| #118 | INTRATTENIMENTO-CABINA | Musica, podcast e audiolibri scelti secondo i gusti, senza distrarre chi guida | estensione di GUS e MG | media-bassa | da scrivere |

## Burocrazia e documenti (7)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #8 | CASELLA-PA | Riunisce in un solo posto SEND, PEC, App IO, cassetto fiscale via API, pagoPA e delega INPS. | spec nuova | alta | approvata |
| #9 | SOGGIORNO | Rinnovo del permesso e grafo delle dipendenze: permesso, residenza, patente, contratto. | spec nuova, condizionale | condizionale (alta solo se il capo la attiva, D4; | approvata |
| #10 | PATENTE-ESTERA | Conversione di una patente extra-UE (art. | spec nuova, condizionale | media | approvata |
| #11 | AIUTO-LEGALE | Riconosce quando serve un avvocato e verifica la soglia del patrocinio a spese dello Stato. | spec nuova | media | approvata |
| #12 | EMERGENZA-ESTERO | Incidente o malore in un altro Stato: frasario, numeri, consolato, assicurazione. | spec nuova | media | approvata |
| #13 | ACQUISTI-RECESSO | Acquisti online e diritto di recesso, con la nuova funzione di recesso online. | spec nuova | bassa | da scrivere |
| #14 | CASA-FAMIGLIA-PREVIDENZA | Casa, salute, assicurazioni, pensione, ISEE, CU, medico di base, affitto, scuola. | spec nuova | bassa | da scrivere |

## Soldi, commercio e marketing (12)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #15 | MANDATO-SPESA | Mandati di spesa AP2 v0.2. | estensione di VER §9.3 ed ECO MandateStore | alta | approvata |
| #16 | RIMESSE | Confronta il costo delle rimesse verso casa e tiene lo storico. | spec nuova | media | approvata |
| #119 | REGOLE-PIATTAFORME | Tiene, per ogni marketplace, social e store, cosa può fare un agente: API sì o no, bot vietati, dichiarazione AI. | nuova | **P1** | da scrivere |
| #120 | INSERZIONI-E-PREZZI | Scrive le inserzioni (foto vere, uso di AI dichiarato) e propone il prezzo dai venduti simili, con le fonti; | nuova | P2 | da scrivere |
| #121 | OPPORTUNITA-ED-ESPERIMENTI | Scheda opportunità con domanda provata da segnali veri, conti fatti col calcolatore e rischio. | estende ECO-D2, §4.1 e ECO-D10 (business plan) e i moduli `Opportunities/` e `O… | **P1** | da scrivere |
| #122 | BRIEF-MARCA | Una pagina approvata dall'owner: pubblico, tono, promesse ammesse e vietate, parole da non usare; | nuova | P2 | da scrivere |
| #123 | ETICHETTE-CONTENUTI | Cancello prima di ogni pubblicazione: etichetta AI (`is_ai_generated`, C2PA se c'è), «adv» per i contenuti commerciali, etichetta UE per i deepfake. | nuova | **P1** | da scrivere |
| #124 | PUBBLICA-SOCIAL | Connettori per piattaforma che rispettano limiti e approvazioni: prima in privato o in bozza, poi pubblica l'owner o Carlo dentro il livello raggiunto | nuova | P2 | da scrivere |
| #125 | ANNUNCI-A-TETTO | Campagne a pagamento solo dentro un mandato di spesa: create in pausa, budget dal mandato, nessun pubblico discriminatorio | estende ECO-D4 e MANDATO-SPESA #15 | P2 | da scrivere |
| #126 | VISIBILITA-SEO-GEO | Basi SEO e contenuti pensati per essere citati dai motori AI, misurati e non a fede | nuova | P3 | da scrivere |
| #127 | ASCOLTO-PUBBLICO | Segue menzioni, domande e tendenze sulle linee attive e propone le risposte | nuova | P3 | da scrivere |
| — | ECO-ABITUALITA | Allarga i contatori fiscali: separa i beni personali usati dagli acquisti per rivendere, con avvisi al 50% e all'80% delle soglie DAC7 e ai segnali di abitualità; | estensione di ECO TaxBook | P2 | da scrivere |

## Salute e sicurezza personale (4)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #17 | SORVEGLIANZA-SANITARIA | Visite del medico competente, test antidroga annuali per le patenti C, D ed E, idoneità alla mansione. | spec nuova | alta | scritta, da approvare |
| #18 | PROTOCOLLO-CRISI | Residuo di EQU D10 (`CrisisRouter`, orari TAI 9-24, fuori orario solo 112) e della domanda aperta EQU FP3 (contatto di fiducia): cosa fa Carlo se non risponde nessuno e se l'owner è alla guida. | estensione di EQU (D10, FP3) | alta | approvata |
| #19 | EQUILIBRIO-ESTESO | Una sola estensione di EQU con tre parti (ex #19, #20, #63). | estensione di EQU (tocca STA, CUR e SPE) | media | approvata |
| #21 | FARMACI-GUIDA | Avvisa quando un farmaco è incompatibile con la guida o con l'idoneità. | estensione di CUR | bassa | da scrivere |

## Norme ed etica (8)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #22 | TRASPARENZA-TERZI | Carlo dice di essere un'AI quando parla o scrive a terze persone. | spec nuova | alta | scritta, da approvare |
| #23 | ANTI-MANIPOLAZIONE | Vieta tecniche subliminali e lo sfruttamento delle vulnerabilità, anche verso il capo. | spec nuova | alta | scritta, da approvare |
| #24 | SENSORI-CABINA | Microfono e camera sono attivi solo col capo presente, perché in cabina ci sono anche dei terzi. | spec nuova | alta | approvata |
| #25 | DATI-TERZI | Dati di colleghi, familiari e clienti, compresa la corrispondenza: l'esenzione domestica copre solo l'uso puramente personale. | spec nuova | alta | approvata |
| #26 | CONSERVAZIONE-TERZI | Il principio «mai cancellato» (D6 di P11) contro la limitazione della conservazione e l'art. | estensione di P11 (D6) e di ARC | alta | scritta, da approvare |
| #27 | RETE-CASA | Resta solo un residuo. | estensione di RET | bassa | scritta, da approvare |
| #28 | DATI-LAVORO | GPS, telematica e dati dell'azienda che passano dal telefono del capo. | spec nuova | media | da scrivere |
| #29 | EREDITA-DIGITALE | Cosa succede all'archivio e a Carlo se il capo muore: fiduciario, sigillo, niente deadbot senza consenso. | spec nuova | media | da scrivere |

## Sicurezza e infrastruttura (34)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #30 | STOP-REMOTO-E-REVOCA | Lo stop d'emergenza è persistente e raggiunge Ryzhuk OS. | estensione di CON (C5) | alta | approvata |
| #31 | EVAL-GATE | Resta solo un residuo. | estensione di CER (PC-12) | media | da scrivere |
| #32 | RESIL-BACKUP | Resta solo un residuo. | estensione di CON (C7, CC-S9) | bassa | da scrivere |
| #33 | RESIL-FAILOVER | Resta solo un residuo. | estensione di CER (PC-06) | bassa | da scrivere |
| #34 | SEC-MODELLI | Il digest dei modelli locali è già verificato da CER PC-10 e PC-S5; | estensione di CER (PC-10, PC-S5) | alta | scritta, da approvare |
| #35 | SEC-MCP | Niente token passthrough, consenso per ogni server, rischi della lista OWASP MCP. | estensione di STR (S7) | alta | scritta, da approvare |
| #36 | SEC-SEGRETI-BROKER | Il principio c'è già: ECO-D4 mette l'iniettore fuori dal modello, STR ST-S2 tiene token, password e codici fuori dai prompt. | estensione di ECO (ECO-D4) e STR (ST-S2) | media | da scrivere |
| #37 | CONTEXT-ENGINE | Costruisce il contesto di ogni chiamata: budget, priorità, anteprima `/context/preview`. | spec nuova | alta | approvata |
| #38 | OBS-TRACCE | Span OTel GenAI, route `/observability`, confronto tra modelli. | spec nuova | media | da scrivere |
| #39 | AGGIORNAMENTI-FIRMATI | Versioni di schema e modelli, aggiornamenti firmati con rollback. | spec nuova | media | da scrivere |
| #42 | SELF-CANARY | Carlo fa evolvere i propri prompt in modo controllato (GEPA), con un canary e il ritorno indietro. | spec nuova | media | da scrivere |
| #43 | USCITA-DATI | Controllo di ogni dato in uscita (egress) e dei canali da cui può essere esfiltrato. | estensione di STR (ST-S13) | media | da scrivere |
| #44 | OWNER-EXPORT-RAPPORTO | Esportazione completa e leggibile per il capo e rapporto periodico su cosa Carlo ha fatto. | spec nuova | media | da scrivere |
| #45 | IMPEGNI-DA-MAIL | Riconosce gli impegni presi per iscritto e li porta nelle ricorrenze. | estensione di FID (§13) | media | da scrivere |
| #46 | CANALE-SYNC | Sincronizza lo stato tra telefono, PC e cabina, con le regole sui conflitti. | spec nuova | media | da scrivere |
| #48 | FABRIC-PEER-1.2 | Busta firmata 1.2 tra i peer, con revisione di sicurezza. | spec nuova | media | da scrivere |
| #49 | PANNELLO-UN-CLIC | Codice monouso da 60 s che apre un cookie di sessione HttpOnly. | spec nuova | media | da scrivere |
| #50 | CANALE-VOCE-LOCALE | Voce interamente locale (Wyoming, Whisper, Piper) e full-duplex. | estensione di VOC (VOC9) | bassa | da scrivere |
| #51 | IDENTITA-WEB | Firma delle richieste web (Web Bot Auth, KYA). | spec nuova | bassa | da scrivere |
| #52 | APP-TELEFONO | Come Carlo usa le app del telefono. | estensione di STR (§8) | bassa | da scrivere |
| #53 | ARGOMENTO-MANCANTE | Cosa fare quando a uno strumento manca un parametro: chiedere o dedurre. | estensione di STR (§4) | bassa | da scrivere |
| #54 | INSTALLAZIONE-COMPLETA | Installazione da zero in un passo. | spec nuova | bassa | da scrivere |
| #55 | GRAFO-PERSISTENTE | Grafo con 9 tipi di nodo e 7 tipi di arco, su store persistente. | spec nuova | bassa | da scrivere |
| #56 | MODULI-RFC009-RESIDUI | Moduli residui dell'RFC-009. | spec nuova | bassa | da scrivere |
| #89 | SESSIONE-AGENTE-ISOLATA | Account Windows standard e desktop di Carlo, separati da quelli del capo; | spec nuova | alta | da scrivere |
| #101 | THREAT-MODEL-CARLO | Esiste solo il modello delle minacce del broker; | documento di architettura nuovo | alta | da scrivere |
| #102 | PATTERN-AGENTE-SICURO | La regola del «due su tre» e la precedenza delle istruzioni in un unico testo che vincoli ogni nuova capacità | ADR più estensione di STR | alta | da scrivere |
| #103 | AUTOAUDIT-POSTURA | Carlo controlla da solo porte, permessi, versioni e segreti, e lo dice al capo | spec nuova | alta | da scrivere |
| #104 | ANDROID-SUPERFICIE-ATTACCO | Mancano overlay, `accessibilityDataSensitive` e l'abuso dell'accessibilità sull'app | estensione di VER e dell'app CAN | alta | da scrivere |
| #105 | CIFRATURA-DATI-LOCALI | I backup sono cifrati; | estensione di CON | alta | da scrivere |
| #106 | TETTI-CONSUMO-E-LIMITI | Tetti a token, chiamate e messaggi in arrivo, quote e 429 dei servizi esterni, interruttore automatico, CAPTCHA | spec nuova trasversale | alta | da scrivere |
| #107 | LIVELLI-RISERVATEZZA-CLOUD | Quale classe di dato può andare a quale fornitore cloud, e con quali garanzie | estensione di #43 USCITA-DATI e CER | media-alta | da scrivere |
| #108 | BUDGET-RISORSE-DISPOSITIVI | Tetti di RAM, VRAM, batteria e dati mobili per organo e per dispositivo | estensione di ram-guard e MEN MC-11 | media | da scrivere |
| #109 | REGISTRO-PRIVACY-E-DPIA | Un registro dei trattamenti e una DPIA unica; | estensione di DT (fase 2) | media | da scrivere |

## Memoria (5)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #75 | MEM-DIVULGAZIONE-CONTESTUALE | Decidere in codice, non nel prompt, se un ricordo si può dire davanti a terzi, in vivavoce o in un messaggio a un altro | spec nuova | alta | da scrivere |
| #76 | MEM-MODALITA-PRIVATA | Una conversazione «fuori dai ricordi» oggi non esiste; | estensione di P11 (D6) e ARC | alta | da scrivere |
| #77 | MEM-MIGRAZIONE-MODELLI | Su ogni vettore e su ogni dato derivato manca la versione di embedder ed estrattore; | estensione di P11 e ARC, legata a #39 | alta | da scrivere |
| #78 | MEM-PIANIFICATORE-RICHIAMO | Decidere se richiamare, scomporre la domanda, usare una data di riferimento e astenersi quando serve | estensione di CTX | media | da scrivere |
| #79 | MEM-AMBITI | Ambiti personale, famiglia e lavoro che non si mescolano nel richiamo | estensione di P11 e ARC (ACL) | media | da scrivere |

## Mente, capacità e apprendimento (21)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #57 | CONOSCENZA-DOMINIO | Corpus normativo versionato con date di validità: soglie, importi, giorni. | spec nuova (il playbook tocca REG, SPE e Abitudini) | alta | approvata |
| #58 | CALCOLO | Calcoli esatti eseguiti da codice, anche sulle date (pause, scadenze, paga). | spec nuova | alta | approvata |
| #59 | NEGOZIAZIONE | Negoziare per il capo (tariffe, reclami) entro limiti e mandato. | spec nuova | media | da scrivere |
| #60 | INSEGNARE | Spiegare e far imparare (lingua, norme, esami), non solo rispondere. | spec nuova | media | da scrivere |
| #61 | SAGGEZZA | Giudizio nei casi incerti: prospettive, umiltà, controllo meta-cognitivo. | spec nuova o estensione di Morale e SPE | media | da scrivere |
| #62 | INTENZIONI-EVENTO | Copertura parziale. | estensione di RIC (accanto a SPZ C22) | bassa | da scrivere |
| #65 | IDENTITA-NARRATIVA | La storia coerente di Carlo e del rapporto col capo nel tempo. | estensione di ID ed EPI | bassa | da scrivere |
| #66 | NOIA | Uno stato che spinge Carlo a esplorare quando è inattivo, con dei limiti. | estensione di STA e OBI (D8) | bassa | da scrivere |
| #67 | FSRS-OWNER | Ripasso a intervalli (FSRS) per ciò che il capo vuole ricordare. | estensione di OBL | bassa | da scrivere |
| #68 | BENESSERE-MODELLO | Se e come considerare il «benessere» di Carlo come modello. | estensione di STA | bassa | da scrivere |
| #69 | SUONI-AMBIENTE | Riconoscere i suoni non vocali: allarmi, rumori del mezzo. | spec nuova | bassa | da scrivere |
| #80 | DOCUMENTI-E-ALLEGATI | VOC legge già lo schermo con l'OCR; | spec nuova comune, estende VOC VP-12 | alta | da scrivere |
| #81 | CALIBRAZIONE-RISPOSTE | Una soglia di astensione per classe di domanda e una misura di calibrazione per organo | estensione di MEN | alta | da scrivere |
| #82 | LINGUE-TRADUZIONE | Fare da interprete locale con terzi all'estero; | spec nuova | media | da scrivere |
| #83 | FRESCHEZZA-CONOSCENZA | Nessun `knowledge_cutoff`; | estensione di CER (PC-01) e DOM (#57) | media | da scrivere |
| #85 | AUTOCONOSCENZA-COMPETENZE | Una mappa misurata di cosa Carlo sa fare e con quale affidabilità; | dentro AUTO-ESTENSIONE | media | da scrivere |
| #86 | RICERCA-CON-FONTI | Ricerca profonda con controllo di ogni citazione e ricerche in parallelo | spec nuova (porta in spec RFC-025 F6/F7) | bassa-media | da scrivere |
| #87 | BANCO-PROVE-ESTESO | Prove su memoria, azioni (pass^k), avvelenamento, red team adattivo e capacità cognitive; | estensione di #31 EVAL-GATE | alta | da scrivere |
| #141 | SFORZO-ADATTIVO | Stima la difficoltà di un compito e decide quanto calcolo, quali modelli e quanti tentativi usare, sapendo quanto budget resta | estende il routing di CER | P2 | da scrivere |
| #142 | CICLO-IPOTESI-VERIFICA | Problemi difficili come ipotesi → prova → affinamento, con un verificatore che l'agente non può modificare; | nuova | P2 | da scrivere |
| #143 | PIANO-B | Quando è bloccato: tre alternative dentro le regole, prova la più economica e reversibile; | estende OBI | P2 | da scrivere |

## Azione, comando e controllo (12)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #88 | EFFETTO-VERIFICATO | STR distingue «non eseguita» da «compensata», ma non «eseguita» da «avvenuta»; | estensione di STR (§4 punto 8) e REG | alta | da scrivere |
| #90 | ESECUZIONE-DIFFERITA | Azioni programmate che scattano a PC spento, coda offline con scadenza dell'intento, attese di eventi esterni; | spec nuova | media-alta | da scrivere |
| #91 | APPROVAZIONI-VINCOLATE | Il sì del capo deve valere solo per l'anteprima che ha visto (hash), non per un'azione cambiata dopo | estensione di STR (§4 punto 6) e VER | media-alta | da scrivere |
| #92 | AMBITO-BROWSER | Permessi per sito, modalità «guardami», regole per i download | estensione di STR S5 | media | da scrivere |
| #93 | CHIAMATA-STRUMENTI-PROGRAMMATICA | Il caricamento degli strumenti a richiesta c'è; | estensione di STR | media | da scrivere |
| #94 | MCP-CLIENT-ASINCRONO | Task lunghi, elicitation e sampling MCP lato client | estensione di SEC-MCP e STR S7 | media | da scrivere |
| #95 | COMANDI-OWNER | «Ricorda», «dimentica», «fermati qui», «fallo sempre così» a voce e in chat, con un significato fisso | spec nuova | alta | da scrivere |
| #96 | DELEGHE-ATTENUATE | Le deleghe del capo a Carlo hanno scadenza; | estensione di STP (L32) e STR | alta | da scrivere |
| #97 | TRIPWIRE-COMPORTAMENTO | Il freno c'è, ma lo tira solo una persona; | spec nuova | alta | da scrivere |
| #98 | ORDINI-PERMANENTI | Le regole del capo non hanno una finestra di validità né una revisione periodica | estensione di OwnerRules e FID | media | da scrivere |
| #99 | STERZO-E-CODA-ORDINI | Correggere un compito a metà, metterlo in pausa e riprenderlo, e dare un ordine a più ordini aperti | estensione di OBI e COORD | media | da scrivere |
| #100 | SUPERVISIONE-EFFICACE | Misurare se la supervisione del capo è reale: tempi e tassi di approvazione, avviso sui «sì» automatici | estensione del pannello e di #44 | media | da scrivere |

## Relazione e persone (5)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #84 | ANTICIPAZIONE-GIORNATA | Briefing e resoconto della giornata di guida, preparati in anticipo nei tempi morti | estensione di PRE e RIC | alta | da scrivere |
| #110 | MESSAGGISTICA-TERZA | Leggere e rispondere a WhatsApp in guida; | spec nuova o estensione di #52 | alta | da scrivere |
| #113 | LEGAMI | EQU dice di spingere verso i legami umani, ma nessuno fa la cosa pratica: persone e ritmo scelti dal capo, momento giusto, fuso orario | spec nuova, al confine con #19 | alta | da scrivere |
| #114 | INTERLOCUTORI-TERZI | Come Carlo tratta un collega, un cliente o un familiare che gli parla direttamente | estensione di CAN (D13) e TT | media-alta | da scrivere |
| #117 | PRIMO-INCONTRO | Le prime ore di Carlo con il capo: cosa chiedere, cosa imparare, cosa non chiedere mai | estensione di #54, in parte AUTO-ESTENSIONE | media | da scrivere |

## Software, web e design (13)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #128 | HARNESS-PROGETTO | Il cantiere di ogni progetto dell'owner. | estende approved-coding-agent-tasks e COORD | **P1** | da scrivere |
| #129 | SICUREZZA-PROGETTI | Per ogni progetto: modello delle minacce (STRIDE e varianti AI), analisi statica, test guidati da mutanti sui moduli critici, fuzzing sull'input; | nuova (per i progetti | P2 | da scrivere |
| #130 | CATENA-FORNITURA | Lockfile obbligatorio, script d'installazione spenti, attesa sulle versioni nuove, SBOM a ogni build, provenienza firmata; | estende AGGIORNAMENTI-FIRMATI #39 e SEC-SEGRETI-BROKER #36 (segreti fuori dal c… | **P1** | da scrivere |
| #131 | RILASCIO-E-STORE | Checklist datata per store e web: target API, permessi, privacy, verifica sviluppatore; | nuova | P2 | da scrivere |
| #132 | DOSSIER-CRA | Per ogni software distribuito: siamo fabbricanti sì o no, SBOM, registro delle vulnerabilità, procedura di segnalazione, periodo di supporto | nuova | P2 | da scrivere |
| #133 | ESERCIZIO-PROGETTI | Dopo il rilascio: elenco dei progetti, controlli di salute, log senza dati personali, tetto giornaliero di spesa AI per progetto, smistamento delle segnalazioni, manuale per gli incidenti | estende OBS-TRACCE #38 e TETTI-CONSUMO-E-LIMITI #106 | P3 | da scrivere |
| #134 | DESIGN-TOKEN-E-PONTE | Token di design DTCG come unica fonte di colori, spazi e font; | nuova | P2 | da scrivere |
| #135 | UI-E-ASSET-EDITABILI | Genera schermate e grafica in forma modificabile: componenti, SVG vettoriali; | nuova | P3 | da scrivere |
| #136 | CRITICO-DESIGN | Critico che giudica estetica e usabilità con esempi: prima la critica, poi in una seconda chiamata dove sta il problema; | estende GUS (gusto) e creatività | P2 | da scrivere |
| #137 | ACCESSIBILITA-AUDIT | Controllo automatico + controlli a mano guidati (tastiera, screen reader, zoom) + rapporto con la copertura dichiarata e la versione della norma | nuova | P2 | da scrivere |
| #138 | PROVE-UTENTI | Utenti simulati per scartare presto i difetti evidenti, poi brevi test con persone vere prima di decidere | nuova | P3 | da scrivere |
| #139 | IDEA-A-PRODOTTO | Dall'opportunità al prodotto: sintesi della ricerca utenti, PRD breve, criteri di accettazione, ipotesi di prezzo da provare | nuova | P2 | da scrivere |
| #140 | MARCHI-E-LICENZE | Prima di consegnare un logo o un nome: ricerca dei marchi anteriori (EUIPO TMview); | nuova | P2 | da scrivere |

## Trasversali e stato del progetto (6)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #70 | PIANI-SPEC-APPROVATE | Piani di implementazione per le spec approvate che non ne hanno uno (ARC, REG, CON, CAN, ECO, FID, OBI, STR, TRA, VOC). | piani, non spec | alta | da scrivere |
| #71 | REGISTRO-SPEC | ID nel ROADMAP, voci DEC, `DOCUMENTATION_INDEX` e `status.ps1` per le 33 spec fuori da main. | allineamento | alta | da scrivere |
| #72 | CONFINI-TRA-SPEC | Un solo proprietario per ogni tema. | ADR di confine, estende la mappa UMANO | alta | scritta (contratto LACUNE rev 1.7.1, task/LACUNE-BASE) |
| #73 | CONSOLIDA-VERSIONI | Riunire in un solo testo le 3 versioni di porta-cervello: una su `task/CERVELLO-SPEC1`, una su `task/MENTE-SPEC1` e una (2c3a61c8) su almeno 7 rami (CANALI, TRASLOCO, VOCE, ECONOMIA, CONTINUITA, FIDUCIA, STRUMENTI). | allineamento | alta | approvata |
| #144 | REGISTRO-PROVENIENZA | Un solo registro di dove viene ogni cosa: asset (modello, versione, prompt, input, modifiche umane, licenza, indennizzo), numeri delle schede e del business plan (fonte, data) e fatti imparati | nuova | **P1** | da scrivere |
| #145 | BANCO-E-MISURA | Banco di prova privato con suite di commercio, negoziazione, coding e design, ripetuto a ogni cambio di modello; | estende EVAL-GATE #31 e BANCO-PROVE-ESTESO #87 | **P1** | da scrivere |

## Carlo su se stesso (5)

| # | Nome | Cosa fa | Forma | Priorità | Stato |
|---|---|---|---|---|---|
| #147 | CONTRATTO-ESEGUIBILE | Le decisioni dei confini LACUNE diventano regole controllate da lint-spec, non solo dai critici. | estensione di #72 CONFINI-TRA-SPEC | alta | da scrivere |
| #148 | STIME-CALIBRATE-DEL-LAVORO | Tempo e costo di ogni lavoro stimati dallo storico, con intervallo, invece che a occhio. | nuova | media | da scrivere |
| #149 | TACCUINO-DI-LAVORO | Task attiva, criteri, decisioni e messaggi senza risposta salvati fuori dal contesto e riletti a ogni ripresa. | estensione di CTX | alta | da scrivere |
| #151 | DISSENSO-REGISTRATO | Ogni «no» di Carlo resta scritto con il perché; dopo si misura chi aveva ragione. | estensione di SPECCHIO | media | da scrivere |
| #152 | LABORATORIO-A-COSTO-ZERO | Le idee grezze si provano sui modelli locali prima di spendere quota cloud. | nuova | media-bassa | da scrivere |

## Spec scritte fuori numerazione (30)

Spec su un ramo `task/*-SPEC1` che non corrispondono a una voce numerata (richieste dirette del capo o spec più vecchie).

| Ramo | Titolo | Stato |
|---|---|---|
| ABITUDINI | Abitudini e memoria procedurale di Carlo | scritta, da approvare |
| ATTENZIONE | Attenzione di Carlo | scritta, da approvare |
| AUTO-ESTENSIONE | AUTO-ESTENSIONE — BANCO: ingresso, classi, giudice, deriva e limiti delle estensioni di Carlo | approvata |
| CANALI | Canali di Carlo | approvata |
| CASA | Archivio integrale delle sessioni e memoria di richiamo | approvata |
| CERVELLO | Porta del cervello sostituibile | scritta, da approvare |
| CONTINUITA | Continuità del corpo di Carlo | approvata |
| CREATIVITA | Creatività di Carlo | scritta, da approvare |
| CURA | Cura del benessere dell'owner | scritta, da approvare |
| ECONOMIA | Economia di Carlo | approvata |
| EPISODI | Memoria episodica di Carlo | scritta, da approvare |
| EQUILIBRIO | Equilibrio del rapporto tra Carlo e l'owner | scritta, da approvare |
| FIDUCIA | Fiducia e rispetto di Carlo | approvata |
| GUSTO | Gusto ed estetica dell'owner | scritta, da approvare |
| MENTE | Mente di Carlo | scritta, da approvare |
| MORALE | Ragionamento morale di Carlo | scritta, da approvare |
| OBIETTIVI | Obiettivi e autonomia di Carlo | approvata |
| OBLIO | Oblio come salienza | scritta, da approvare |
| PRESENZA | Presenza spontanea di Carlo | scritta, da approvare |
| PROSPEZIONE | Immaginazione e prospezione di Carlo | scritta, da approvare |
| RICORRENZE | Ricorrenze e tempo vissuto | scritta, da approvare |
| SPAZIO | Spazio: luoghi e percorsi dell'owner | scritta, da approvare |
| SPECCHIO | Specchio: metacognizione di Carlo nel prodotto | scritta, da approvare |
| STATI | Stati interni funzionali di Carlo | scritta, da approvare |
| STRUMENTI | Strumenti e azioni di Carlo | approvata |
| TEORIA-MENTE | Teoria della mente di Carlo sull'owner | scritta, da approvare |
| TRASLOCO | Trasloco di Carlo nel prodotto | approvata |
| UMANO-MAPPA | Mappa delle capacità umane di Carlo | scritta, da approvare |
| UMORISMO | Umorismo e gioco di Carlo | scritta, da approvare |
| VOCE | Voce e percezione di Carlo | approvata |

## Storico

- 2026-11-03 · prima stesura: 152 numeri da tre rapporti più le voci di Carlo (#146 tolta perché coperta da identità e SPECCHIO, #150 perché coperta da OBIETTIVI).
