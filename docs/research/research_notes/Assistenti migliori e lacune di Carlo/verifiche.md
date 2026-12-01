# Verifiche puntuali su fonti primarie

Data: 2026-11-02 / Stato: verificato / Autore: verificatore

Metodo: solo fonti primarie (siti istituzionali, GU, documentazione dei fornitori). I PDF ufficiali sono stati scaricati ed estratti in testo (pdftotext) per citarli parola per parola. Se una fonte primaria non era raggiungibile, la voce lo dice esplicitamente. EUR-Lex oggi restituisce pagine vuote sia a WebFetch sia a curl: per il diritto UE ho usato le pagine ufficiali della Commissione.

---

## 1. Agenzia delle Entrate: API del cassetto fiscale (provv. 6 luglio 2026)

**VERDETTO: parzialmente confermato.** Il provvedimento esiste, il protocollo è giusto e la norma comprende anche il contribuente. Però il primo e unico servizio attivo oggi è riservato agli intermediari.

- **Provvedimento** — Prot. n. 200918/2026 del 6 luglio 2026, emanato in attuazione dell'art. 23 del D.Lgs. 1/2024. PDF: https://www.agenziaentrate.gov.it/portale/documents/20143/10213054/Provv_Cassetto+fiscale_06.07.26_def+%281%29.pdf/598ced6c-1e7c-c505-208b-efdb29ae4034?t=1783422798527
  - Punto 1 (testo esatto): «individua le modalità con le quali **i contribuenti e gli intermediari da loro delegati**, registrati ai servizi telematici Entratel e Fisconline […] possono utilizzare i propri sistemi informatici per comunicare con i sistemi dell'Agenzia […] e acquisire, anche in modalità massiva e in forma strutturata, dati, atti e comunicazioni».
  - Punto 3.1: ogni utente consulta il catalogo «in funzione del proprio profilo autorizzativo (tipologia di utenza)».
  - Punto 4.1: la data di avvio del servizio CU 2024-2025 è «comunicata» con un avviso successivo. Punto 4.2: i nuovi servizi sono annunciati con avvisi successivi.
  - Punto 6.1: è richiesto un «sistema di identificazione, autenticazione, autorizzazione e abilitazione». Le servizi girano sulla Piattaforma API management istituita con il provv. n. 118366 del 4/4/2023.
- **Guida operativa 2026** — https://www.agenziaentrate.gov.it/portale/documents/d/guest/guidaoperativa_interoperabilita_2026-1
  - Utenti ammessi: «i soggetti registrati ai servizi telematici dell'Agenzia delle entrate, Entratel e Fisconline».
  - Attivazione: si attiva dal «Catalogo dei servizi di interoperabilità» nell'area riservata. Si scarica un file di credenziali «tra queste il client-secret», che ha una data di scadenza e si può rigenerare.
  - Chi entra con credenziali Fisconline/Entratel deve inserire anche il PIN per attivare, disattivare o rigenerare. La guida non dice quale metodo vale per chi entra con SPID, CIE o CNS. La frase sul PIN fa pensare che l'accesso all'area riservata segua le regole ordinarie.
  - Il modello tecnico è ModI di AgID. Esiste un ambiente di test con dati fittizi.
- **Comunicato stampa del 7/7/2026** — https://www.agenziaentrate.gov.it/portale/-/cassetto-fiscale-sempre-pi%C3%B9-evoluto-e-integrato-al-via-una-nuova-generazione-di-servizi-digitali
  - Il servizio è «rivolta ai contribuenti e ai professionisti da loro autorizzati». Il primo servizio parte «una volta chiusa la fase di test».
- **Scheda del servizio CU (fonte primaria)** — https://www.agenziaentrate.gov.it/portale/catalogo-dei-servizi-di-interoperabilita/servizio-acquisizione-massiva-dati-certificazioni-uniche (pagina senza data)
  - Il servizio «consente **agli intermediari** di richiedere e acquisire i dati» delle CU dei contribuenti che li hanno delegati alla consultazione del cassetto.
- **Risposte alle domande**
  - Un privato può usarlo per i propri dati? Il provvedimento lo prevede in astratto: Fisconline è il canale delle persone fisiche. Oggi però nessun servizio del catalogo risulta aperto al singolo contribuente. L'unico servizio è CU per intermediari.
  - Da quando è operativo? Dal 22/7/2026 secondo la stampa di settore (Ipsoa 23/7/2026, Edotto, FiscoeTasse: «API e CU massiva dal 22 luglio»). Non ho letto direttamente il testo dell'avviso sul sito dell'Agenzia, quindi la data è confermata solo da fonti secondarie concordi.
  - Autenticazione: registrazione Entratel o Fisconline, accesso all'area riservata, attivazione nel Catalogo con PIN se si entra con credenziali Fisconline/Entratel, poi client-secret con scadenza. Per l'intermediario serve la delega alla consultazione del cassetto. Nessun certificato separato è citato nella guida.

## 2. Visa Intelligent Commerce / Trusted Agent Protocol e Mastercard Agent Pay

**VERDETTO, iscrizione di un privato: smentito nei fatti / ancora incerto sul piano formale.** Nessuna fonte vieta espressamente l'iscrizione a un privato, ma i requisiti presuppongono un'impresa approvata da Visa o Mastercard.

- **Visa Intelligent Commerce** — https://developer.visa.com/capabilities/visa-intelligent-commerce (pagina senza data, © 2026)
  - Pubblico principale: «AI Agent Providers, Wallet Providers, Agent Enablers, and commerce platforms connecting directly to VIC».
  - Accesso in produzione: «Production access requires onboarding to Visa Intelligent Commerce and completion of applicable Visa onboarding processes». Servono lo status di partecipante approvato all'ecosistema, la registrazione nel Visa Agent Registry Service (VARS) e un Business Identifier (BID) «obtained from your regional product team alongside your TRID».
  - Anche il sandbox richiede l'approvazione di Visa per ogni ambiente, con circa 10 giorni lavorativi per la connettività.
  - Gli «Independent developers» compaiono come pubblico della documentazione, non come soggetti che possono andare in produzione.
- **Trusted Agent Protocol** — https://developer.visa.com/capabilities/trusted-agent-protocol/product-terms
  - Parla di «Visa-approved AI agents» senza indicare criteri di ammissione. Specifica e codice sono aperti su https://github.com/visa/trusted-agent-protocol.
- **Mastercard Agent Pay, iscrizione**
  - La pagina primaria della documentazione (developer.mastercard.com, use-case agent-pay) risponde 404. Non ho quindi una citazione primaria sull'iscrizione.
  - Il playbook per sviluppatori (https://developer.mastercard.com/merchant-cloud/documentation/tutorials-and-guides/agentic-commerce-guide/) colloca gli agenti «Mastercard Agent Pay, Visa TAP, Amex ACE registered agents» nel livello «Certified». Non descrive l'iscrizione per persone fisiche.
- **Mastercard Agent Pay in Europa: VERDETTO parzialmente confermato.**
  - Fonte: newsroom Mastercard Europe, 2 giugno 2026, https://newsroom.mastercard.com/news/europe/en/perspectives/en/2026/europe-is-building-the-foundations-for-trusted-agentic-commerce/
  - Testo: «Today, all Mastercard issuers in Europe are enabled at a network level for Agent Pay».
  - Questo significa abilitazione a livello di rete. Non significa che il servizio sia attivo per tutti i titolari di carta. La stessa fonte parla di transazioni live «controlled» presso le banche (per esempio Worldline+ING).

## 3. CQC: quanto prima della scadenza si può fare il corso periodico da 35 ore

**VERDETTO: parzialmente confermato.** La fonte primaria più recente dice 18 mesi. I 3 anni e 6 mesi non sono un'alternativa equivalente. Il testo vigente del D.Lgs. 286/2005 e del DM 30/7/2021 non è stato verificato su Normattiva.

- **Motorizzazione Civile, UMC Padova** — scheda «Abilitazioni professionali», «Versione del 17/02/2026», sul Portale dell'Automobilista: https://www.ilportaledellautomobilista.it/gms/dettaglionormativa.downloadallegato:download/249102/Abilitazioni$0020professionali.pdf
  - Testo esatto: «Il corso può essere frequentato: - **nei 18 mesi precedenti alla scadenza della CQC. (che viene rinnovata alla scadenza)**; - entro 2 anni dalla scadenza della CQC (che è rinnovata a decorrere dalla data di richiesta del duplicato e nelle more è precluso l'esercizio dell'attività professionale…); - oltre 2 anni dalla scadenza (… è richiesto anche l'esame finale)».
  - Inoltre: «il corso di formazione periodica deve essere terminato, al massimo, entro il giorno della scadenza».
- **Da dove vengono le cifre in conflitto**
  - 12 mesi: regola originaria del DM 16/10/2009, portata a 18 mesi dal DM 5/8/2011 (fonte ANCE, secondaria). I 12 mesi compaiono anche nella circolare MIT 2021 per il corso «integrale», riportata da fonte secondaria.
  - 3 anni e 6 mesi: compare nella circolare MIT del 19/11/2019, prot. 35677, citata da patente.it (fonte secondaria). In quel caso il nuovo quinquennio «decorre dalla data di presentazione della domanda» e non dalla scadenza: il titolare perde validità residua. Non ho letto la circolare originale.
- **In pratica**: per conservare la data di scadenza, il corso va fatto negli ultimi 18 mesi prima della scadenza. Va confermato con l'UMC competente, perché la scheda è dell'UMC di Padova.
- **Non verificato**: il testo vigente dell'art. 22 del D.Lgs. 286/2005 e del DM 30/7/2021 su Normattiva, e il contenuto della circolare MIT prot. 4499 del 17/02/2026 (https://www.mit.gov.it/normativa/circolare-protocollo-n-4499-del-17022026), che forse non riguarda la CQC.

## 4. Legge 132/2025 sull'intelligenza artificiale e AI Act art. 50

**VERDETTO: confermato.** Ho letto il testo integrale in Gazzetta Ufficiale, articolo per articolo.

- **Estremi**: Legge 23 settembre 2025, n. 132, «Disposizioni e deleghe al Governo in materia di intelligenza artificiale», GU Serie Generale n. 223 del 25/09/2025 (codice redazionale 25G00143), in vigore dal 10/10/2025.
  - GU: https://www.gazzettaufficiale.it/eli/id/2025/09/25/25G00143/sg
  - Normattiva: https://www.normattiva.it/uri-res/N2Ls?urn:nir:stato:legge:2025-09-23;132 (aggiornata al 26/06/2026; gli artt. 19, 24 e 26 risultano modificati dopo l'originale, ma il contenuto delle modifiche non è stato verificato).
- **Articoli rilevanti per un assistente personale usato da un privato**

| Articolo | Contenuto |
|---|---|
| Art. 1, c. 2 | La legge si interpreta e si applica in conformità al Reg. (UE) 2024/1689 (AI Act). |
| Art. 3 | Principi generali: trasparenza, autonomia e decisione umana, sicurezza, non discriminazione. |
| Art. 4, c. 3 | Le informazioni sul trattamento dei dati legato all'IA vanno date «con linguaggio chiaro e semplice», così che l'utente conosca i rischi e possa opporsi. |
| Art. 4, c. 4 (minori) | Sotto i 14 anni, l'accesso alle tecnologie IA e il relativo trattamento dei dati richiedono il consenso di chi esercita la responsabilità genitoriale. Dai 14 ai 18 anni il minore può consentire da solo, purché le informazioni siano «facilmente accessibili e comprensibili». |
| Art. 11, c. 2 (lavoro) | L'uso dell'IA deve essere «sicuro, affidabile, trasparente». Il datore di lavoro o il committente informa il lavoratore (art. 1-bis D.Lgs. 152/1997). Rilevante se l'assistente è usato nel lavoro di autista dipendente. |
| Art. 13 (professioni intellettuali) | L'IA serve solo ad «attività strumentali e di supporto», con prevalenza del lavoro intellettuale. Il professionista comunica al cliente i sistemi IA che usa «con linguaggio chiaro, semplice ed esaustivo». Vale per i professionisti che l'utente consulta, non per il privato. |
| Art. 25 (diritto d'autore) | Modifica l'art. 1 della L. 633/1941: sono protette solo le opere dell'ingegno «umano», «anche laddove create con l'ausilio di strumenti di intelligenza artificiale, purché costituenti risultato del lavoro intellettuale dell'autore». Introduce l'art. 70-septies: estrazione di testo e dati (TDM) tramite IA consentita nei limiti degli artt. 70-ter e 70-quater. |
| Art. 26 (penale) | Aggravante comune art. 61 n. 11-decies c.p. per reati commessi con IA come «mezzo insidioso». Nuovo **art. 612-quater c.p.**: chi diffonde senza consenso immagini, video o voci falsificati con IA «idonei a indurre in inganno», causando danno ingiusto, è punito con la reclusione da 1 a 5 anni, a querela di parte. Nuovo art. 171, c. 1, lett. a-ter L. 633/1941: TDM illecito. Aggravanti IA anche per aggiotaggio (art. 2637 c.c.) e manipolazione del mercato (art. 185 TUF). |

- **AI Act, art. 50: VERDETTO confermato.** Commissione UE, «Quick Facts: Transparency rules for AI systems», ultimo aggiornamento 29/07/2026: https://digital-strategy.ec.europa.eu/en/factpages/quick-facts-transparency-rules-ai-systems
  - Testo: «These transparency rules apply from 2 August 2026».
  - Eccezione: «Grace period for marking obligation until December 2026» per i sistemi generativi immessi sul mercato prima del 2/8/2026, introdotto dall'«AI Omnibus».
  - La stampa specializzata dà l'Omnibus come Reg. (UE) 2026/1744 con proroga al 2/12/2026. Il numero del regolamento e la data esatta non sono verificati sulla GUUE, perché EUR-Lex non era raggiungibile.
  - Nota non verificata oggi: per la definizione di «deployer» dell'art. 3(4) AI Act, che esclude l'uso «personale non professionale», gli obblighi del deployer (art. 50, paragrafi 3-4) non riguarderebbero il privato. Restano a carico del fornitore gli obblighi dell'art. 50, paragrafi 1-2.

## 5. Aree poco documentate (ricerca contenuta)

### (a) Android: «notification cooldown»
**VERDETTO: confermato per Android 15; Android 16 non verificato.**
- Fonte: https://developer.android.com/develop/ui/compose/notifications (pagina senza data)
- È una funzione di Android 15 (API 35). Per notifiche ripetute riduce visibilità, volume e vibrazione per un massimo di circa 2 minuti.
- Sono escluse le notifiche critiche. L'utente può disattivarla in Impostazioni > Notifiche.
- L'help Android (https://support.google.com/android/answer/9079661) indica come eccezioni chiamate, sveglie, conversazioni prioritarie e allerte di emergenza.
- Nessuna fonte primaria trovata su modifiche in Android 16.

### (b) Google Duplex / «Call for me»: frase di avviso a inizio chiamata
**VERDETTO: ancora incerto.**
- La pagina primaria https://support.google.com/business/answer/7690269 (senza data, © 2026) dice: «These calls are monitored and recorded for quality assurance».
- Offre l'opt-out a voce («Please stop calling my business») o dalle impostazioni del Business Profile.
- La frase esatta con cui la chiamata si presenta all'inizio non compare. Nessuna pagina primaria su «Call for me» trovata.

### (c) Diritto UE dei consumatori
**VERDETTO: confermato da fonti ufficiali UE, ma senza lettura diretta del testo EUR-Lex** (vuoto oggi).
- Recesso: Dir. 2011/83/UE art. 9, recesso in 14 giorni senza motivo per i contratti a distanza e fuori dai locali commerciali. Per le merci il termine decorre dalla consegna.
  - Fonti: linee guida della Commissione, GU C 525/2021 (https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=OJ%3AC%3A2021%3A525%3AFULL) e https://commission.europa.eu/system/files/2019-07/crd_guidance_en_0_updated_0.pdf
- Garanzia: Dir. 2019/771 art. 10, il venditore risponde dei difetti di conformità che si manifestano entro 2 anni dalla consegna.
  - Presunzione di 1 anno, che lo Stato membro può portare a 2.
  - Gli Stati possono fissare durate più lunghe (art. 10, paragrafo 3).
  - Fonte: https://commission.europa.eu/law/law-topic/consumer-protection-law/consumer-contract-law/consumer-sales-and-guarantees_en

### (d) Camion con Android Automotive OS
**VERDETTO: parzialmente confermato (solo Volvo Trucks).**
- Volvo Group, aprile 2021 (https://www.volvogroup.com/en/news-and-media/news/2021/apr/untapped-potential-of-truck-software.html): Volvo Trucks è stato tra i primi a lanciare veicoli commerciali con «Android Automotive» embedded (versione 10).
- Il portale sviluppatori https://developer.volvotrucks.com/ descrive una piattaforma basata su Android Automotive nell'interfaccia di guida di FH, FH16, FM e FMX, con app di terzi.
- Scania, DAF e Renault Trucks: nessuna fonte primaria trovata.
- Il furgone Renault Trafic E-Tech (Renault Group, non Renault Trucks) adotterà AAOS per SDV da fine 2026. Questo risulta solo da stampa secondaria.
