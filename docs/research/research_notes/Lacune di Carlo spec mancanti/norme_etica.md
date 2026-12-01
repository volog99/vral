# Requisiti legali, etici e di sicurezza personale per Carlo (Italia/UE, novembre 2026)

Data: 2026-11-02 · Stato: note di ricerca, non parere legale · Autore: subagente ricerca (RICERCA-ASSISTENTI1)

Metodo: circa 20 ricerche web, fonti primarie dove possibile. Parte da `../Assistenti migliori e lacune di Carlo/safety_governance.md` (righe 299-364) e `verifiche.md` (righe 64-89), che coprono già: AI Act art. 50 e date, Omnibus IA, L. 132/2025 articolo per articolo, esenzione domestica di base (Lindqvist), SB 243, diritto di recesso 2023/2673. Qui non li ripeto: vado più a fondo sulle conseguenze per Carlo.
Legenda affidabilità: **[P]** fonte primaria letta o citata nella ricerca; **[S]** solo fonti secondarie (studi legali, stampa); **[C]** conoscenza pregressa, non riletta oggi: il link è alla fonte primaria, ma va verificata prima di scrivere la spec.
Copertura nel repo (sola lettura): ho fatto grep solo su titoli e intestazioni di `docs/superpowers/specs/`. Le specifiche esistenti sono 9; nessuna tratta guida, terzi, soldi, crisi o eredità.

## Tabella riassuntiva: requisiti che meritano una spec propria

### Takeaway
Ho trovato 16 requisiti. Le scoperte più importanti sono quattro:
1. L'art. 50(1) AI Act probabilmente vincola anche un sistema costruito «per uso proprio», perché messo in servizio.
2. L'archivio «mai cancellare» (D6) diventa un conflitto legale non appena entrano dati di terzi fuori dall'ambito domestico.
3. Dare a Carlo le proprie credenziali SCA può far perdere all'owner il rimborso PSD2, per colpa grave.
4. Nella cabina del camion (luogo di lavoro) l'inferenza delle emozioni da dati biometrici rischia il divieto dell'art. 5(1)(f).

### Cited Findings
Le fonti di ogni riga sono nelle sezioni che seguono.

### Inferences

| # | Requisito | Norma o fonte (URL) | Si applica a Carlo? Perché | Cosa deve fare il sistema | Priorità | Spec proposta (nome) |
|---|---|---|---|---|---|---|
| 1 | Dire che è un'IA a chi interagisce con lei, al più tardi alla prima interazione | AI Act art. 50(1) e (5), art. 3(11) «messa in servizio… per uso proprio» — https://artificialintelligenceact.eu/article/50/ · https://artificialintelligenceact.eu/article/3/ | **Probabilmente sì** per i terzi (messaggi o chiamate a nome dell'owner). L'owner-sviluppatore è «fornitore» anche per uso proprio; l'esenzione dell'art. 2(10) copre solo gli obblighi del *deployer*. Incerto. | Avviso fisso e non disattivabile («sono l'assistente IA di V. Ryzhuk») nel primo messaggio o nella prima frase di ogni canale verso terzi. Con l'owner basta l'evidenza. | ALTA (in vigore dal 2/8/2026) | `TRASPARENZA-TERZI` |
| 2 | Niente tecniche manipolative e niente sfruttamento delle vulnerabilità (età, situazione socio-economica) | AI Act art. 5(1)(a)-(b) e Linee guida della Commissione, febbraio 2025 — https://www.insideprivacy.com/artificial-intelligence/european-commission-guidelines-on-prohibited-ai-practices-under-the-eu-artificial-intelligence-act/ | **Sì.** La proattività, la fiducia crescente e la persona «sfacciata» (skill `carlo`) sono vettori di persuasione. Conta l'effetto oggettivo, non l'intenzione. | Catalogo delle tecniche vietate (urgenza falsa, colpa, lusinga per ottenere permessi); il controllo «nudge» blocca le richieste di più autonomia formulate in modo emotivo; audit delle richieste di permesso. | ALTA | `ANTI-MANIPOLAZIONE` |
| 3 | Nessun riconoscimento delle emozioni da dati biometrici sul luogo di lavoro (la cabina) | AI Act art. 5(1)(f), art. 3(39) — https://artificialintelligenceact.eu/article/5/ · https://www.stibbe.com/publications-and-insights/feeling-watched-transparency-obligations-for-emotion-recognition-and | **Incerto, rischio reale.** Il camion è luogo di lavoro. La fatica è uno stato fisico e non un'emozione, quindi è ammessa; c'è anche un'eccezione per sicurezza o medicina. L'umore dedotto da testo non è «biometrico». | Vietare ogni inferenza di emozioni da voce, volto o battito quando l'owner è in servizio. Consentire solo il rilevamento della fatica, a fini di sicurezza e dichiarato. L'umore da testo resta permesso solo fuori servizio. | ALTA | `SENSORI-CABINA` |
| 4 | Dati di terzi: limiti dell'esenzione domestica | GDPR art. 2(2)(c) e considerando 18; CGUE C-212/13 *Ryneš* — https://curia.europa.eu/jcms/jcms/P_152318 | **Sì, a strati.** Le chat con familiari sono attività domestica. Colleghi, datore di lavoro, clienti e riprese di spazi pubblici o comuni escono dall'esenzione. | Etichetta di ambito su ogni record (`domestico` / `lavoro` / `pubblico`); per lavoro e pubblico valgono le regole GDPR piene (minimizzazione, finalità, conservazione). | ALTA | `DATI-TERZI` |
| 5 | Conservazione e cancellazione dei dati di terzi rispetto all'archivio «mai cancellare» | GDPR art. 5(1)(e), art. 17 — https://eur-lex.europa.eu/eli/reg/2016/679/oj [C] | **Conflitto aperto con D6** (`docs/superpowers/specs/2026-10-31-memoria-design.md:23`, `:258` esclude anche la cancellazione crittografica). Per i dati in ambito lavoro o pubblico l'interessato può ottenere la cancellazione. | Decisione dell'owner: (a) i dati di terzi non domestici non entrano mai nell'archivio integrale, ma solo come riassunto senza identificativi; oppure (b) eccezione a D6 con un «sigillo» a chiave distruggibile solo per richieste legali di terzi, registrato nell'audit. | ALTA | `CONSERVAZIONE-TERZI` |
| 6 | Rete di casa: presenza dei dispositivi sì, contenuto delle comunicazioni no | c.p. art. 617-quater (intercettazione telematica), 617-quinquies, 615-ter — https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art617quater.html | **Sì.** Captare il traffico di dispositivi di familiari o ospiti è un reato autonomo, anche in casa propria. La scoperta passiva (ARP, mDNS, DHCP) dà solo metadati di presenza. | Solo inventario dei dispositivi (MAC, nome, presenza); niente DPI né sniffing dei contenuti, nemmeno «per sicurezza»; MAC degli ospiti pseudonimizzato; informativa breve ai conviventi. | ALTA | `RETE-CASA` |
| 7 | Segretezza della corrispondenza (lettura di messaggi altrui) | Cost. art. 15; c.p. art. 616 — https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art616.html [C] | **Sì**, se Carlo legge account o telefoni di altri, anche dei familiari. Gli account dell'owner sono legittimi. | Allow-list degli account: solo quelli dell'owner; mai accedere a dispositivi o account di terzi, nemmeno su richiesta dell'owner; rifiuto motivato. | MEDIA | dentro `DATI-TERZI` |
| 8 | Guida: niente uso del telefono a mano, interazione solo vocale | CdS art. 173 c. 2 e 3-bis come modificato dalla L. 177/2024 (in vigore dal 14/12/2024: 250-1.000 €, -5 punti, sospensione) — https://www.gazzettaufficiale.it/eli/id/2024/11/29/24G00195/sg [C] · https://www.italiaoggi.it/economia-e-politica/attualita/codice-della-strada-cosa-rischia-chi-guida-con-lo-smartphone-in-mano-le-novita-dal-14-dicembre-hvr6pda9 | **Sì, critico.** L'owner guida mezzi pesanti; rischio per la vita e per la patente, che è il suo reddito. | Stato «IN GUIDA» rilevato da GPS e velocità (o Android Auto). Durante la guida: nessuna notifica visiva, nessuna richiesta di conferma tattile, coda dei messaggi non urgenti consegnati in pausa, voce breve con una sola domanda alla volta. | ALTA | `MODALITA-GUIDA` |
| 9 | Interazioni sincronizzate con le pause obbligatorie | Reg. (CE) 561/2006 art. 7 (pausa di 45' dopo 4h30) — https://eur-lex.europa.eu/eli/reg/2006/561/oj [C]; Raccomandazione 2008/653/CE sulle HMI di bordo — https://eur-lex.europa.eu/eli/reco/2008/653/oj [C] | **Sì.** La finestra naturale per approvazioni, firme e spese è la pausa. | Planner che sposta le richieste non urgenti alla pausa prevista; mai spingere l'owner a fermarsi o a sforare i tempi per rispondere. | MEDIA | dentro `MODALITA-GUIDA` |
| 10 | Dati di lavoro: tachigrafo, app di flotta, GPS del datore | Statuto dei lavoratori art. 4 (L. 300/1970); Garante, provv. 16/01/2025 su tachigrafo e GPS — https://www.agendadigitale.eu/sicurezza/privacy/tracciamento-gps-sul-lavoro-come-rispettare-statuto-dei-lavoratori-e-gdpr/ [S]; L. 132/2025 art. 11 | **Indiretto.** L'art. 4 vincola il datore, non l'owner. Rischi per Carlo: (a) dati riservati dell'azienda nell'archivio; (b) se l'owner condivide report di Carlo con il datore, Carlo diventa uno strumento di controllo su sé stesso o sui colleghi. | Ambito `lavoro` separato; mai esportare verso il datore dati su colleghi; i dati del tachigrafo restano dell'owner, solo per il suo uso (difesa nelle contestazioni, tempi di guida). | MEDIA | `DATI-LAVORO` |
| 11 | Pagamenti: nessuna consegna delle credenziali SCA all'agente | PSD2 (Dir. 2015/2366) art. 69, 74, 97 — https://eur-lex.europa.eu/eli/dir/2015/2366/oj [C]; in Italia D.Lgs. 11/2010 | **Sì.** Se l'owner passa a Carlo PIN, OTP o login bancari, la banca può invocare la «colpa grave» (art. 74) e negare il rimborso di operazioni fraudolente. | Carlo non custodisce credenziali SCA. Usa strumenti delegati: carta virtuale con plafond, token agentici (Visa/Mastercard, `verifiche.md` §2), approvazione SCA fatta dall'owner sul telefono. Limiti per singola operazione, giornalieri e per esercente. | ALTA | `MANDATO-SPESA` |
| 12 | Frodi, impersonificazione, verifica del beneficiario (PSD3/PSR) | Accordo politico del 27/11/2025, regime operativo dopo circa 21 mesi — https://www.williamfry.com/knowledge/psr-psd3-eu-payment-services-legislation-is-agreed/ [S]; Verification of Payee (Reg. UE 2024/886) [C] | **Sì**, in prospettiva: per avere il rimborso di una frode da impersonificazione serve una denuncia e una segnalazione rapida. | Rilevare richieste di pagamento anomale (nuovo IBAN, urgenza, nome che non corrisponde); fascicolo pronto per denuncia e reclamo (log firmato, mandato, cronologia). | MEDIA | dentro `MANDATO-SPESA` |
| 13 | Crisi: autolesionismo, emergenza medica, incidente | SB 243 come benchmark (già in `safety_governance.md:351`); risorse italiane: 112, Telefono Amico 02 2327 2327 — https://www.lespresso.it/c/attualita/2026/09/08/suicidi-prevenzione-giornata-mondiale-giovani-telefono-amico-italia/64569 [S] | **Sì, eticamente.** Non trovo un obbligo legale UE specifico per un uso personale; è un dovere di diligenza. | Protocollo di crisi deterministico (non lasciato al modello): riconoscimento, risposta empatica breve, 112 e Telefono Amico, contatto fidato pre-designato solo se l'owner l'ha autorizzato prima; mai fare da terapeuta; registro dell'evento. Per incidente o malore in guida: proposta di chiamare il 112 con la posizione. | ALTA | `PROTOCOLLO-CRISI` |
| 14 | Dipendenza emotiva e consigli medici, legali o fiscali | Garante, provv. n. 232 del 10/04/2025 su Replika (5 milioni di euro: basi giuridiche, trasparenza, verifica dell'età) — https://garanteprivacy.it/home/docweb/-/docweb-display/docweb/10132048 · https://www.privacylaws.com/reports-gateway/articles/uk140/uk140replika/ [S]; L. 132/2025 art. 4 c. 4 (minori) | **Parziale.** L'owner è adulto e unico utente. Familiari o minori in casa possono però parlare con Carlo. | Promemoria periodici di «sono un'IA» nelle conversazioni lunghe di tipo affettivo; rinvio a professionisti per salute e diritto; modalità ospite per terzi; minori di 14 anni bloccati senza consenso genitoriale. | MEDIA | `BENESSERE-LIMITI` |
| 15 | Responsabilità, log e arresto | AI Act art. 12 (log, solo alto rischio, non applicabile); PLD 2024/2853, recepimento entro il 9/12/2026, software = prodotto — https://www.insideprivacy.com/uncategorized/eu-member-states-begin-rolling-out-new-product-liability-rules/ [S] | **Sì, in pratica.** Gli atti di Carlo sono giuridicamente atti dell'owner. La PLD si applica solo se Carlo viene distribuito ad altri. | Ricevuta firmata per ogni atto esterno (chi ha autorizzato, livello di fiducia, input). Arresto immediato da voce, panel e Telegram, che revoca i mandati attivi. Esiste già in parte: `EmergencyStop` (`2026-10-31-identita-design.md:55`), `AuditLedger` (`2026-10-31-memoria-design.md:47`). Manca la revoca dei mandati esterni. | ALTA | `RESPONSABILITA-ATTI` |
| 16 | Morte o incapacità dell'owner: archivio, caveau, obblighi in corso | Codice privacy art. 2-terdecies (diritti sui dati del defunto, divieto scritto dell'interessato) — https://brocardi.it/codice-della-privacy/parte-i/titolo-i/capo-iii/art2terdecies.html; c.c. art. 404 (amministrazione di sostegno) [C] | **Sì.** L'archivio non si cancella mai e il caveau è cifrato: senza istruzioni, gli eredi non ci accedono, oppure ci accedono a tutto. | «Testamento digitale» firmato: cosa va a chi, cosa resta sigillato (divieto ex art. 2-terdecies c. 2), fiduciario designato. Dead-man switch a più livelli con verifica di identità. Stop automatico di spese e abbonamenti. In caso di incapacità: sola lettura e notifica al fiduciario. | MEDIA | `EREDITA-DIGITALE` |

Righe fuori tabella, da tenere presenti:
- **GPAI.** Carlo usa modelli di terzi. Diventa «fornitore GPAI» solo se il suo fine-tuning supera 1/3 del calcolo d'addestramento originale; con LoRA locali piccoli non succede. Priorità bassa: va solo documentato.
- **Cyber Resilience Act** e **PLD.** Contano solo se Carlo viene distribuito ad altri: tenerli come vincolo futuro nella roadmap, non come spec adesso.

### Gaps
- Non ho verificato su EUR-Lex o in Gazzetta Ufficiale i testi marcati [C].

## AI Act: quali obblighi per un assistente personale e per il suo sviluppatore

### Takeaway
L'esenzione per uso personale (art. 2(10)) toglie gli obblighi del *deployer*, non quelli del *fornitore*. L'owner che costruisce Carlo per sé lo «mette in servizio per uso proprio», quindi l'art. 50(1) verso i terzi resta plausibilmente applicabile. I divieti dell'art. 5 valgono per chiunque metta in servizio o usi un sistema.

### Cited Findings
- **Art. 2(10):** il regolamento non si applica agli obblighi dei deployer persone fisiche che usano l'IA per attività puramente personale non professionale — https://artificialintelligenceact.eu/article/2/ [C]
- **Art. 3(11):** la «messa in servizio» è la fornitura per il primo uso direttamente al deployer «o per uso proprio» — https://artificialintelligenceact.eu/article/3/ [C]
- **Art. 50(1):** l'obbligo è del fornitore. L'informazione va data al più tardi alla prima interazione (50(5)) — https://artificialintelligenceact.eu/article/50/ [P]
- **Art. 5(1)(f), divieto di inferire le emozioni sul luogo di lavoro:** eccezione per motivi medici o di sicurezza. Le Linee guida della Commissione trattano la fatica come stato fisico, non come emozione — https://www.lewissilkin.com/en/insights/2025/02/17/understanding-the-eu-ai-acts-prohibited-practices-key-workplace-and-advertising-102k011 [S]; https://www.stibbe.com/publications-and-insights/feeling-watched-transparency-obligations-for-emotion-recognition-and [S]
- **L'eccezione di sicurezza è stretta:** non copre il «benessere» in generale — https://cdt.org/insights/eu-ai-act-brief-pt-4-ai-at-work/ [S]
- **GPAI**
  - Gli obblighi valgono dal 2/8/2025; i poteri di enforcement della Commissione dal 2/8/2026 — https://www.mayerbrown.com/en/insights/publications/2025/08/eu-ai-act-news-rules-on-general-purpose-ai-start-applying-guidelines-and-template-for-summary-of-training-data-finalized [S]
  - Chi modifica un modello diventa fornitore se usa più di 1/3 del calcolo originale (valori di riserva: 1/3 di 10^23 FLOP). Gli obblighi riguardano solo la modifica — https://www.mhc.ie/capsule/latest/eu-commission-consultation-on-draft-general-purpose-ai-guidelines [S]
- **Digital Omnibus:**
  - La parte IA è stata separata e approvata dal Consiglio il 29/6/2026 (già in `safety_governance.md:325`).
  - La parte GDPR (procedura 2025/0360(COD)) è ancora una proposta a ottobre 2026. L'adozione è attesa tra fine 2026 e il primo semestre 2027 — https://www.innovires.com/en/blog/digital-omnibus-gdpr-edpb-edps-stanovishche-2-2026.html [S]; https://data.consilium.europa.eu/doc/document/ST-10729-2026-INIT/en/pdf [P, non letto per intero]

### Inferences
- **Art. 50(1) verso i terzi.** L'interpretazione «fornitore per uso proprio» non l'ho vista confermata da una fonte ufficiale su un caso identico. Comunque l'avviso costa poco ed elimina anche il rischio di inganno ex art. 5(1)(a). Spec `TRASPARENZA-TERZI`.
- **Art. 5(1)(f) in cabina.**
  - La regola più sicura: nessun segnale biometrico (voce, volto, frequenza cardiaca da smartwatch) usato per dedurre emozioni mentre l'owner è in servizio.
  - Il rilevamento della fatica è ammesso se dichiarato come funzione di sicurezza.
  - Il «tono» dei messaggi scritti non è biometrico, quindi resta fuori dal divieto.
- **Architettura «modello sostituibile»** (memoria owner): ogni cambio di provider va rivalutato rispetto alla soglia GPAI solo se si fa fine-tuning pesante.

### Gaps
- Non ho trovato una guida ufficiale (AI Office o AGID/ACN) su sistemi costruiti da un privato per sé stesso.
- Non so se le leggi nazionali di attuazione della L. 132/2025 (deleghe a 12 mesi, scadute il 10/10/2026) aggiungano obblighi. La versione Normattiva al 26/06/2026 segnala modifiche agli artt. 19, 24 e 26 non verificate (`verifiche.md:70`).

## GDPR e dati di terzi (familiari, colleghi, persone nei messaggi, dispositivi di rete, sensori)

### Takeaway
L'esenzione domestica copre la vita privata dell'owner, ma si rompe in tre punti tipici per Carlo:
- dati su colleghi o sul datore di lavoro (legame professionale);
- sensori che vedono spazi pubblici o comuni (*Ryneš*);
- condivisione verso fuori.

In quei casi entrano conservazione limitata e diritto alla cancellazione dei terzi, incompatibili con D6 così com'è scritto.

### Cited Findings
- **CGUE C-212/13 *Ryneš* (11/12/2014):** una telecamera domestica che riprende anche la strada pubblica non è attività «esclusivamente personale o domestica» — https://curia.europa.eu/jcms/jcms/P_152318 [P]; https://huntonak.com/privacy-and-information-security-law/cjeu-adopts-strict-approach-use-cctv [S]
- **Dalla Direttiva al GDPR:** la stessa lettura restrittiva vale per l'art. 2(2)(c) — https://www.thomashelbing.com/en/wissen/dsgvo-hub/rechtsprechung/1.4.20-eugh-rynes [S]
- **Garante, telecamere private:** devono inquadrare solo la proprietà dell'owner; niente aree pubbliche o comuni e niente audio dei passanti — https://www.open.online/2023/11/09/garante-privacy-provvedimento-telecamere-private-spazi-pubblici [S]; FAQ del Garante: https://www.garanteprivacy.it/garante/doc.jsp?ID=1457505 [P, non letto]
- **Garante vs Replika (provv. 232/2025, 5 milioni di euro)**
  - Violazioni: assenza di basi giuridiche granulari, art. 5, 12 e 13 (trasparenza; policy solo in inglese), verifica dell'età carente.
  - Aperta una nuova istruttoria sull'addestramento del modello — https://www.privacylaws.com/reports-gateway/articles/uk140/uk140replika/ [S]; https://www.agendadigitale.eu/sicurezza/privacy/replika-sanzionata-dal-garante-ecco-le-falle-nel-sistema-di-verifica-delleta/ [S]
- **Rete di casa e codice penale:**
  - Captare il traffico di una rete altrui è un'ipotesi di 617-quater; l'accesso a una rete protetta è 615-ter — https://www.filodiritto.com/laccesso-alle-reti-senza-fili-condotte-penalmente-rilevanti-dal-wardriving-al-piggybacking [S]; https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art617quater.html [P]
  - Il caso dei dispositivi dei familiari sulla rete propria non è trattato direttamente dalle fonti trovate.
- **Repo:** già coperto il divieto per i record `confidential` di arrivare ai prompt dei modelli API (`docs/superpowers/specs/2026-10-31-memoria-design.md:203`); D6 «mai cancellare» (`:23`, `:112`, `:258`).

### Inferences
- **Ambito di ogni record.** Serve un'etichetta di «ambito giuridico» per record (domestico / lavoro / pubblico) accanto a quella di riservatezza. Senza, Carlo non può sapere quali regole valgono.
- **Conflitto con D6.** Per i terzi non domestici, la soluzione meno costosa e più rispettosa della volontà dell'owner è non ingerirli integralmente: entra un riassunto pseudonimo, con l'originale nel sistema sorgente (es. Telegram), che resta del terzo. Alternativa: un'eccezione formale a D6, che però richiede una decisione dell'owner. **Domanda per l'owner.**
- **Autovalutazione stile DPIA.** Il GDPR non la impone a un privato in ambito domestico, ma per i sensori (GPS, rete, eventuali telecamere) una scheda per sensore è buona pratica (finalità, chi è ripreso, durata, chi è informato). Diventa obbligatoria se esce dall'ambito domestico (art. 35 GDPR [C]).
- **Rete di casa.** Inventario e presenza dei dispositivi sono plausibilmente leciti in casa propria. Il contenuto delle comunicazioni no, nemmeno dei figli adulti o del partner.

### Gaps
- Non ho trovato linee guida del Garante specifiche su assistenti IA agentici o sul monitoraggio della rete domestica (2024-2026).
- Le linee guida EDPB sull'art. 2(2)(c) per agenti IA non risultano pubblicate; le note CNIL (agosto 2026) e AEPD sono già in `safety_governance.md:337`.

## Diritto italiano: L. 132/2025, Statuto dei lavoratori, corrispondenza, intercettazioni

### Takeaway
- L'art. 4 dello Statuto vincola il datore, non l'owner. Il rischio per Carlo è il riuso dei dati di lavoro (tachigrafo, GPS di flotta, chat aziendali) e il diventare strumento di controllo dei colleghi.
- Art. 15 Cost. e art. 616-617-quater c.p. pongono limiti netti: niente account o dispositivi altrui, niente contenuto del traffico di terzi.

### Cited Findings
- **Garante, provv. 16/01/2025:** sanzione a un'azienda per GPS e tachigrafo senza la procedura dell'art. 4 (accordo sindacale o autorizzazione ITL). Il tachigrafo non sempre identifica il conducente effettivo — https://www.agendadigitale.eu/sicurezza/privacy/tracciamento-gps-sul-lavoro-come-rispettare-statuto-dei-lavoratori-e-gdpr/ [S]
- **Provvedimento del 28/05/2026** («l'accordo sindacale è condizione necessaria ma non sufficiente»): fonte singola, non verificato — https://www.dirittobancario.it/?p=153952 [S]
- **L. 132/2025 art. 11:** l'uso dell'IA al lavoro deve essere sicuro, affidabile e trasparente, con informativa del datore (`verifiche.md:78`) [P]
- **Art. 616 c.p.:** violazione della corrispondenza, anche informatica — https://brocardi.it/codice-penale/libro-secondo/titolo-xii/capo-iii/sezione-v/art616.html [C]
- **Art. 617-quater c.p.:** l'installazione degli apparati (617-quinquies) resta assorbita quando l'intercettazione avviene — https://miolegale.it/codici/codice-penale/art-617-quinquies/ [S]

### Inferences
- **Registrazioni in cabina.** Se Carlo registra conversazioni in cabina con colleghi o clienti, la giurisprudenza che consente di registrare le conversazioni a cui si partecipa [C, non verificata oggi] copre l'owner presente, non Carlo che ascolta quando l'owner è assente. Regola: microfono attivo solo con l'owner presente e mai per terzi in sua assenza.
- **Dati del tachigrafo.** Quelli scaricati dalla carta del conducente sono utili all'owner per difendersi da contestazioni. Vanno trattati come dati personali dell'owner nell'ambito `lavoro`, senza mescolarli con dati di colleghi.

### Gaps
- Non so se l'owner sia dipendente, socio o padroncino: cambia l'applicabilità dello Statuto e il peso dell'ambito «lavoro». **Domanda per l'owner.**

## Sicurezza alla guida

### Takeaway
Il CdS vieta l'uso a mano di telefoni e smartphone durante la guida. Dal 14/12/2024 la sanzione è 250-1.000 €, -5 punti, con sospensione della patente. Per un autista professionista la patente è il reddito: Carlo deve avere una modalità guida deterministica solo voce, con differimento dei messaggi alle pause obbligatorie.

### Cited Findings
- **L. 177/2024 (GU 29/11/2024, in vigore dal 14/12/2024)** modifica l'art. 173 c. 3-bis. Prima violazione: 250-1.000 €, -5 punti. La sospensione è riportata come 15 giorni-2 mesi da una fonte e 15-30 giorni da un'altra (**conflitto da verificare sul testo**) — https://www.italiaoggi.it/economia-e-politica/attualita/codice-della-strada-cosa-rischia-chi-guida-con-lo-smartphone-in-mano-le-novita-dal-14-dicembre-hvr6pda9 [S]; https://provinceditalia.it/wp-content/uploads/2026/02/novita_codice_strada_UPI_scuole_VR.pdf [S]
- **Sospensione breve** (nuovo art. 218-ter CdS), applicabile anche al cellulare — https://www.studiocataldi.it/articoli/47152-nuovo-codice-della-strada-l-uso-del-cellulare-alla-guida.asp [S]
- **Reg. 561/2006:** pausa di 45' dopo 4h30 di guida — https://eur-lex.europa.eu/eli/reg/2006/561/oj [C]
- **Principi europei sulle HMI di bordo:** Raccomandazione 2008/653/CE — https://eur-lex.europa.eu/eli/reco/2008/653/oj [C]
- **Android Automotive sui camion:** già trattato in `verifiche.md:115`.

### Inferences
- **Il pericolo sta nel design.** Il vivavoce è lecito, ma un assistente che chiede «conferma con un tocco» induce l'uso a mano. La conferma deve essere solo vocale o differita.
- **Rilevamento della guida.** Velocità sopra soglia da GPS, Android Auto o Bluetooth del mezzo, con isteresi. In dubbio va considerato «in guida» (fail-closed).
- **Mai mettere fretta.** Carlo non deve mai sollecitare risposte che inducano a fermarsi in modo non sicuro o a violare i tempi di guida.

### Gaps
- Non ho trovato linee guida UE 2024-2026 specifiche sugli assistenti vocali a bordo. Il Reg. 2019/2144 (ADDW) riguarda i veicoli, non le app.

## Soldi: PSD2/PSD3, pagamenti avviati dall'agente, responsabilità, frodi

### Takeaway
- PSD2 protegge il pagatore dalle operazioni non autorizzate, ma non in caso di colpa grave nella custodia delle credenziali: delegarle a un agente è un rischio diretto per l'owner.
- PSD3/PSR (accordo del 27/11/2025) rafforzano i rimborsi per l'impersonificazione e la verifica del beneficiario, ma non disciplinano gli agenti IA.

### Cited Findings
- **PSD3/PSR:**
  - Accordo politico provvisorio del 27/11/2025; regime operativo dopo una transizione stimata di circa 21 mesi.
  - Se un truffatore avvia o modifica una transazione, questa è non autorizzata e il PSP risponde dell'intero importo.
  - Rimborso per l'impersonificazione del PSP condizionato a denuncia e segnalazione.
  - Obbligo di verificare la corrispondenza tra nome e IBAN del beneficiario.
  - Fonti: https://www.williamfry.com/knowledge/psr-psd3-eu-payment-services-legislation-is-agreed/ [S]; https://www.taylorwessing.com/en/insights-and-events/insights/2025/11/eu-lawmakers-strike-a-deal-on-payments-reforms [S]
- **Le fonti non trattano gli agenti IA come iniziatori di pagamento** — stessa ricerca (assenza di evidenza).
- **PSD2:**
  - art. 69: l'utente custodisce le credenziali personalizzate;
  - art. 74: con dolo o colpa grave l'utente sopporta tutte le perdite (altrimenti la franchigia è fino a 50 €);
  - art. 97: SCA.
  - Fonte: https://eur-lex.europa.eu/eli/dir/2015/2366/oj [C]
- **Strumenti agentici di Visa e Mastercard:** già in `verifiche.md:32`.

### Inferences
- **Lo schema giusto è il mandato.** Carlo prepara, l'owner autorizza con SCA sul proprio dispositivo. Oppure Carlo usa uno strumento proprio e limitato: carta virtuale prepagata, come già previsto per il Mac Studio («carta prepagata», memoria owner).
- **Limiti di spesa.** Devono stare sia nello strumento (plafond della carta) sia in Carlo (doppia barriera). Ogni pagamento produce una ricevuta firmata utile per il reclamo e per il recesso (`safety_governance.md:358`).

### Gaps
- Non ho trovato una posizione di EBA o Banca d'Italia sugli agenti IA e la colpa grave. L'interpretazione «delegare le credenziali = colpa grave» è mia, non verificata in giurisprudenza ABF.

## Dovere di diligenza: crisi, consigli, dipendenza emotiva, vulnerabilità

### Takeaway
Nell'UE non c'è un obbligo specifico di protocollo di crisi per l'uso personale. Ci sono però il divieto dell'art. 5 di sfruttare le vulnerabilità, il precedente Replika del Garante (trasparenza ed età) e lo standard di fatto SB 243. Per un owner solo e spesso in viaggio, il protocollo di crisi va scritto nel codice, non lasciato al modello.

### Cited Findings
- **Telefono Amico Italia 02 2327 2327:** oltre 4.200 chiamate nel primo semestre 2026; WhatsApp 324 011 7252 (dato 2024). Orari in conflitto tra fonti: 24h secondo LaPresse 2026, 9-24 secondo fonti 2024 — https://lespresso.it/c/attualita/2026/09/08/suicidi-prevenzione-giornata-mondiale-giovani-telefono-amico-italia/64569 [S]; https://www.lapresse.it/salute/2026/09/09/suicidio-in-italia-numeri-sfide-e-i-rischi-delle-notti-senza-sonno/ [S]; https://www.telefonoamico.it/z_site2021/wp-content/uploads/CS_2024_PrevenzioneSuicidio.pdf [P]
- **112 numero unico europeo** — https://www.unobravo.com/risorse-di-aiuto [S]
- **Replika:** blocco nel 2023, sanzione nel 2025, verifica dell'età carente — https://iapp.org/news/a/italy-s-dpa-reaffirms-ban-on-replika-over-ai-and-children-s-privacy-concerns [S]
- **L. 132/2025 art. 4 c. 4:** sotto i 14 anni serve il consenso genitoriale (`verifiche.md:77`) [P]

### Inferences
- **Persona «sfacciata».** La persona di Carlo («sfacciato/autonomo», memoria owner) richiede un limite esplicito: nessuna strategia relazionale per aumentare uso, dipendenza o fiducia. La fiducia cresce solo per prove (memoria «autonomia conquistata»), mai per pressione emotiva.
- **Contatto fidato.** Va designato in anticipo, con un consenso dell'owner che specifichi cosa può essere comunicato. Senza consenso preventivo, Carlo indica solo le risorse e non chiama nessuno.

### Gaps
- Non ho trovato una legge italiana o UE 2025-2026 sui «companion AI» equivalente a SB 243. Non ho verificato i numeri di Samaritans Onlus né l'esistenza di una linea del Ministero della Salute.

## Responsabilità e controllo

### Takeaway
Gli atti di Carlo sono imputati all'owner. Servono quindi:
- prova di cosa è stato autorizzato;
- revoca immediata dei mandati;
- uno stop che fermi anche gli effetti esterni, non solo i processi.

Il repo ha già audit firmato ed `EmergencyStop`; manca il collegamento con i mandati esterni.

### Cited Findings
- **Direttiva 2024/2853 (PLD):** recepimento entro il 9/12/2026; il software, IA compresa, è un prodotto; presunzioni probatorie per la complessità tecnica. Vale per i prodotti immessi sul mercato — https://www.insideprivacy.com/uncategorized/eu-member-states-begin-rolling-out-new-product-liability-rules/ [S]; https://connections.nortonrosefulbright.com/post/102jpjp/revised-product-liability-directive-introducing-rules-on-strict-liability-for-ai [S]
- **Repo:**
  - `AuditLedger`, catena HMAC più ricevute Ed25519 (`docs/superpowers/specs/2026-10-31-memoria-design.md:47`);
  - `EmergencyStop` in `ProfileCodes` (`docs/superpowers/specs/2026-10-31-identita-design.md:55`);
  - approvazione e autonomia del coordinatore (`docs/superpowers/specs/2026-10-31-coordinatore-design.md:185`).

### Inferences
- **Responsabilità verso terzi.** Se Carlo resta un sistema per uso proprio, la PLD non protegge l'owner verso sé stesso: la responsabilità verso terzi è dell'owner (responsabilità civile generale). Per questo servono un'assicurazione RC o almeno limiti stretti sugli atti verso terzi.
- **Proposta di direttiva sulla responsabilità IA.** [C] La Commissione ne ha annunciato il ritiro nel programma di lavoro 2025; non verificato oggi.

### Gaps
- Non ho trovato fonti su come un giudice italiano qualifichi un contratto concluso da un agente IA a nome dell'utente.

## Morte o incapacità dell'owner (eredità digitale)

### Takeaway
L'art. 2-terdecies del Codice privacy permette a eredi, mandatari e familiari di esercitare i diritti sui dati del defunto, salvo divieto scritto e inequivoco dell'interessato. Un archivio mai cancellato più un caveau cifrato richiedono un testamento digitale esplicito, altrimenti si ha o tutto perso o tutto esposto.

### Cited Findings
- **Art. 2-terdecies, chi può agire:** chi ha un interesse proprio, il mandatario dell'interessato, chi agisce per ragioni familiari meritevoli; l'interessato può vietarlo per iscritto, con divieto revocabile; le clausole generiche delle piattaforme non bastano — https://brocardi.it/codice-della-privacy/parte-i/titolo-i/capo-iii/art2terdecies.html [P]; https://www.agendadigitale.eu/cittadinanza-digitale/eredita-digitale-e-mandato-post-mortem-quali-regole-e-come-gestirlo/ [S]
- **Giurisprudenza:** i tribunali hanno concesso agli eredi l'accesso ai dati iCloud del defunto (Milano) e ai contenuti digitali (Venezia), anche contro i termini contrattuali — https://www.agendadigitale.eu/cultura-digitale/eredita-digitale-che-ci-insegna-la-sentenza-di-milano-su-apple/ [S]
- **Considerando 27 GDPR:** i dati dei defunti sono lasciati agli Stati membri — stessa fonte [S]

### Inferences
- **L'archivio contiene anche i terzi.** Includendo dati di terzi, il fiduciario erediterebbe dati altrui: il testamento digitale dovrebbe prevedere il sigillo predefinito delle conversazioni con terzi.
- **Incapacità.** Serve una modalità distinta dalla morte: sola lettura, nessun atto economico, notifica al fiduciario. Va collegata alla verifica d'identità esistente (memoria «verifica identità owner») per evitare attivazioni fraudolente del dead-man switch.

### Gaps
- Non ho verificato il testo dell'art. 404 c.c. né come un amministratore di sostegno possa chiedere l'accesso ai sistemi di Carlo.
- Non esiste una prassi notarile consolidata per il «testamento digitale» di un assistente IA.
