# Life domains of an all-round personal assistant, focused on an Italian HGV truck driver (2025-2026)

Research date: 2026-11-02. Budget: 17 tool calls (10 searches, 4 fetches, one of them failed). Most search results are secondary sources (trade press, consumer sites). Primary sources are flagged where used: EUR-Lex, MIT circulars via certifico.com, and vendor pages. Coverage is strongest on the truck-driver and Italian bureaucracy domains. It is thin on generic consumer domains (finance apps, family, learning, home, legal); see Gaps. Items marked "unverified" come from a single secondary source.

## Domains and the best assistants/features in each (finance, bureaucracy, health, travel, shopping, family, learning, home, legal, career)

### Takeaway
No single general assistant covers the Italian bureaucracy domain. The deadline signals sit in state channels that an assistant has to read or mirror: app IO / IT-Wallet for licence expiry, the Agenzia Entrate reserved area for the 730, and MIT/Motorizzazione for the CQC. Gemini, Alexa+ and ChatGPT are reviewed as uneven on day-to-day personal-assistant work, and no review tested bill or document handling.

### Cited Findings
**Bureaucracy and documents (Italy)**
- IT-Wallet inside app IO holds the driving licence, the tessera sanitaria and the European disability card. A guide dated April 2026 says the CIE was still not available in the wallet. — [pasqualepillitteri.it](https://pasqualepillitteri.it/news/711/it-wallet-200-documenti-app-io)
- App IO notifies the user when the driving licence is close to expiry. This comes from a 2024 article and is unverified for 2026. — [moto.it](https://www.moto.it/news/patente-digitale-su-io-app-gia-nel-2024-ecco-come-funzionera.html)
- One source claims the platform also warns about ID-card renewal. This conflicts with the CIE not being in the wallet. — [techprincess.it](https://techprincess.it/?p=723492)
- IO/IT-Wallet needs SPID or CIE login. — [altroconsumo.it](https://www.altroconsumo.it/vita-privata-famiglia/servizi-e-contratti/news/documenti-app-io)
- The digital document does not replace the physical one, which stays valid until expiry. — [smartworld.it](https://www.smartworld.it/news/it-wallet-patente-tessera-sanitaria-digitali.html)
- Over 10 million Italians are reported to use IT-Wallet. — [smartworld.it](https://www.smartworld.it/news/it-wallet-app-io-documenti-digitali-patente.html)
- A 2024 article predicted IT-Wallet would move to a separate app by 2025 (unverified). — [fastweb.it](https://www.fastweb.it/fastweb-plus/digital-magazine/it-wallet-tutto-quello-che-ce-da-sapere/)

**Personal finance / tax (Italy)**
- 2026 calendar for the 730 precompilato: consultation opens 30 Apr 2026, sending opens 14 May 2026, and the deadline is 30 Sep 2026. Modello Redditi PF is due 30 Nov 2026. — [Altroconsumo](https://www.altroconsumo.it/730/compila-il-730/730-come-dove-quando/come); [mysolution.it](https://www.mysolution.it/fisco/informazioni/news/2026/03/31/il-730-precompilato-2026-sara-disponibile-sul-sito-dellagenzia-delle-entrate-a-partire-dal-30-aprile-2026.-il-termine-ultimo-per-linvio-della-dichiarazione-dei-redditi-sia-in-modalita-precompilata-che-ordinaria-e-fissato-al-30-settembre-2026/)
- Sources conflict on when sending opens: 14 May (Altroconsumo / official FAQ), 15 May ([quifinanza](https://quifinanza.it/fisco-tasse/730-precompilato-2026-guida/972741/)) or 20 May ([centrofiscale](https://centrofiscale.com/730-precompilato-2026-calendario-scadenze/)).
- Filing by 30 June makes a refund in July-September more likely (secondary source). — [centrofiscale.com](https://centrofiscale.com/730-precompilato-2026-calendario-scadenze/)
- Flat trasferta allowances are exempt from IRPEF and contributions up to EUR 46.48/day in Italy and EUR 77.47/day abroad. Anything above that counts as pay. — [qonto.com](https://qonto.com/it/tips/sme/indennita-trasferta-tutto-cio-che-ce-da-sapere)
- From 2025 (Legge di Bilancio 2025), the employer can deduct trasferta expenses only if they were paid traceably. — [edotto.com](https://edotto.com/articolo/trasferta-e-tracciabilita-delle-spese-novita-per-aziende-e-lavoratori)

**General assistants (cross-domain)**
- Alexa+ is called "a poor-performing smart home assistant, a poor-performing personal assistant, and a poor-performing chatbot". — [Spyglass](https://spyglass.org/broken-alexa-plus.md)
- In a head-to-head test, Alexa+ came out as the assistant used through the day, and Gemini as the one people sit down with. — [Tom's Guide](https://www.tomsguide.com/ai/i-tested-gemini-vs-alexa-with-the-same-5-prompts-the-winner-surprised-me)
- Gemini scheduled actions on personal accounts need Google AI Pro/Ultra. Gemini cannot import accumulated ChatGPT context. — [Android Authority](https://www.androidauthority.com/things-gemini-still-cant-do-vs-chatgpt-3687922/)
- ChatGPT Scheduled Tasks are described as not general autonomous browser automation, and agent mode is said to have been superseded by a longer-task product (single secondary source, unverified). — [itechguides](https://www.itechguides.com/?p=358144)

### Inferences
- The truck driver has a dozen independent expiry clocks: patente C/CE, CQC, carta tachigrafica, medical visit, ADR (if held), CIE, tessera sanitaria, and the 730 window. Only the licence expiry has a confirmed state-side push (IO). A unified expiry register fed by document photos/OCR fills a real gap.
- The 730 and trasferta work is a once-a-year, high-value job that general assistants do not do for Italy: check the CU trasferta amounts against the thresholds and track employer reimbursements.

### Gaps
- Not searched in this budget:
  - subscription and bill trackers, and Italian PSD2 budgeting aggregators
  - F24 payment by app, PEC, INPS app features
  - health (sleep, medications, CUP booking, Fascicolo Sanitario Elettronico, wearables)
  - shopping and price tracking, family and birthdays
  - learning, home management, legal and consumer rights, career
- The report writer must not treat these domains as covered by this note.
- No review was found that tests Gemini, ChatGPT or Alexa+ on Italian bureaucracy (SPID, IO, AdE).

## Truck-driver specific: rules, apps, telematics, certificates, pay

### Takeaway
The legal core is fixed: Reg. 561/2006, as amended by Mobility Package Reg. 2020/1054, plus smart tachograph v2. Remaining driving time (RDT) is mature in fleet telematics (Webfleet, Michelin, ZF Scalar, RIO) and is exposed through APIs, but on the fleet side. Specialised apps win on their own ground: Sygic Truck for truck navigation with Android Auto, and SNAP / Truck Parking Europe for bookable parking.

### Cited Findings
**Driving and rest rules**
- Reg. 561/2006 limits:
  - Daily driving 9h, extendable to 10h twice a week.
  - Weekly driving 56h, and 90h over two weeks.
  - A 45-min break after 4h30, which can be split 15+30.
  - Daily rest 11h, reducible to 9h.
  - Weekly rest 45h, reducible to 24h.
  - Source: [EUR-Lex 561/2006](https://eur-lex.europa.eu/eli/reg/2006/561/oj/ita)
- A new daily rest must start within 24h of the end of the previous rest. — [CCIAA Mantova PDF](https://www.mn.camcom.gov.it/files/Toolbar/RegCE561.pdf)
- Mobility Package rules:
  - No regular weekly rest, and no rest over 45h, in the cab.
  - The carrier must return the driver home or to the operational centre at least every 4 weeks.
  - Two consecutive reduced weekly rests are allowed abroad if the driver takes at least 4 weekly rests in 4 weeks; the driver should then be able to return home after 3 weeks.
  - The vehicle must return to its registration country every 8 weeks.
  - Sources: [NJORD Law](https://www.njordlaw.com/new-rules-on-driving-and-rest-periods-have-now-come-into-force); [tachogram.com](https://tachogram.com/da/blog/2021/03/22/mobility-package-regulation-taking-two-consecutive-reduced-weekly-rests); [ETF](https://www.etf-europe.org/news/mobility-package-driving-and-rest-time-rules-apply-today)
- From 1 Jul 2026, the rules extend to goods vehicles of 2.5-3.5t in international transport or cabotage, and these vehicles need a smart tachograph v2. Source: MIT circular 9674 of 16 Apr 2026. — [certifico.com](https://www.certifico.com/full-plus/circolare-mit-prot-n-9674-del-16-aprile-2026)
- Smart tachograph v2 retrofit deadline:
  - Italy: 18 Aug 2025 — [certifico.com, Min. Interno circ. 7 Nov 2024](https://certifico.com/trasporto/trasporto-strada/circolare-min-interno-prot-n-33865-del-7-novembre-2024)
  - Latvian authority: 19 Aug 2025 — [atd.lv](https://atd.lv/en/node/20734)

**Remaining driving/rest time apps**
- Qdriver (iOS) shows real-time and historical driving/rest data and remaining times, and downloads DDD files. — [App Store](https://apps.apple.com/nz/app/qdriver/id6478607301)
- Trucker Timer tracks hours against EU rules. — [App Store](https://apps.apple.com/app/id555938334)
- RIO Timed shows daily, weekly and fortnightly times. A remaining-time signal needs VDO DTCO >= 2.1 or Stoneridge SE5000 >= 7.6. — [RIO Timed PDF](https://rio.cloud/fileadmin/Marketplace/RIO/Products/Timed/Localized/it-IT/Timed_DOS.pdf)
- Tacho Live (Wialon) shows progress bars computed from tachograph and driver-card data. — [Wialon](https://wialon.com/en/marketplace/application/jaxicloud-fleet-management)

**Fleet telematics: what an assistant could read**
- Webfleet:
  - RDT comes from live tachograph data and is corrected with card/VU downloads (Tachograph Manager Plus / TachoShare Plus).
  - Default rules are EU 561; WTD or local rules can be selected.
  - Each infringement triggers a dispatcher alert.
  - "Remaining Driving Distance" draws the map area reachable within the RDT, taking into account traffic, dimensions and load.
  - RDT is exportable through the WEBFLEET.connect API (fields not listed).
  - The page describes no driver-side display.
  - Source: [Webfleet RDT](https://www.webfleet.com/en_gb/webfleet/products/webfleet/features/remaining-driving-times/)
- Tachograph Manager Plus downloads card data daily and VU data every 7 days, and shows real-time RDT. — [Webfleet datasheet](https://media.webfleet.com/fl_attachment/media/doc/datasheets/tacho-manager/wf-tacho-manager.en.pdf)
- Michelin Connected Fleet Tachograph API: live driver status and remaining drive time, for TMS/dispatch use. — [Michelin docs](https://docs.connectedfleet.michelin.com/solution/tacho/api-uses)
- ZF Scalar: remaining driving/rest counters by driver ID. — [ZF Scalar](https://developers.zf-scalar.com/reference/driving-and-resting-times-overview)
- Geotab's TAC module covers real-time driving/rest management. — [Geotab](https://www.geotab.com/it/blog/vantaggi-telematica-modulo-tac/)

**Truck parking**
- SNAP rolled out bookable parking on European freight corridors through summer 2025. It has 650+ sites and uses plate recognition for payment. — [trans.info](https://trans.info/en/snap-bookable-parking-410908); [Truck & Driver](https://www.truckanddriver.co.uk/?p=16156)
- SNAP acquired OTRA's technology and part of its network in 2024. — [Fleet News](https://www.fleetnews.co.uk/news/snap-acquires-otra-s-technology-and-truck-parking-network)
- Truck Parking Europe is a free app. Sources disagree on its size: 1M+ downloads, 52,000+ listed areas, and only dozens of bookable lots in an earlier report. — [FreightWaves](https://www.freightwaves.com/news/technology-truck-parking-europe-is-helping-truckers-book-secure-parking-spots-online); [International Fleet World](https://internationalfleetworld.com/free-pan-european-truck-parking-app-highlights-over-10000-parking-options/)

**Navigation and in-cab devices**
- Sygic Truck & RV:
  - Truck-specific maps avoid unsuitable roads, and the maps are stored on the device, so it works offline — [Sygic manual](https://www.manula.com/manuals/sygic/sygic-truck-navigation/1/en/topic/product-info)
  - Android Auto and CarPlay need a paid add-on — [Sygic manual](https://www.manula.com/manuals/sygic/sygic-truck-navigation/24.5/en/topic/android-auto-connectivity)
  - A German outlet says Premium+ is needed, which conflicts with the manual — [mobiflip](https://www.mobiflip.de/shortnews/sygic-navigation-fuer-lkw-und-wohnmobile-unterstuetzt-android-auto/)
  - Anecdotal complaints: silent voice on some head units, and routes that leave the highway for villages — [unitQ](https://unitq.com/unitq-scorecards/sygictruck)
  - Eurotransport rated its display and truck routing as exemplary — [eurotransport.de](https://www.eurotransport.de/logistik/it-und-telematik/sygic-truck-navigation-anzeige-und-lkw-route-sind-vorbildlich/)

**Fatigue and drowsiness**
- EU GSR2: DDAW has been mandatory for new vehicles since July 2024. ADDW, an infrared camera on head and eyes, became mandatory on 7 Jul 2026. — [Smart Eye](https://smarteye.se/blog/how-smart-eye-can-help-bus-and-truck-manufacturers-navigate-gsr/); [Seeing Machines](https://seeingmachines.com/?p=6406)
- Volvo upgraded Driver Alert Support, and Mercedes-Benz Trucks is expanding assistance systems in 2026. — [Facts Magazine](https://www.factsmagazine.co.uk/?p=24728); [Automotive World](https://www.automotiveworld.com/news/mercedes-benz-trucks-to-expand-assistance-systems-in-2026/)

**CQC, licence, medical**
- The CQC is valid 5 years and is renewed with a 35-hour periodic course: mandatory attendance, no exam. — [Randstad](https://www.randstad.it/come-trovare-lavoro/rinnovo-cqc-patente-c/); [SicurAUTO](https://www.sicurauto.it/guide-utili/cqc-patente-a-cosa-serve-costo-e-rinnovo/)
- Sources conflict on how early the course can start: 18 months or 3.5 years before expiry. — [motorimagazine](https://www.motorimagazine.it/patente-cqc-costi-reali-rinnovo-e-modi-per-spendere-meno/)
- Patente C has a separate expiry from the CQC, and renewal needs a medical visit. — [Randstad](https://www.randstad.it/come-trovare-lavoro/rinnovo-cqc-patente-c/)
- Over 65, renewal is every 2 years through the commissione medica locale, with a 20t limit (unverified, single source). — [patente.it](https://www.patente.it/ecom.dll/noAjax?idc=1811)
- While renewal is pending, a copy of the application is valid. — [fiscoetasse](https://www.fiscoetasse.com/rassegna-stampa/22172-PatenteCQC%3Ainattesadelrinnovovalecopiadelladomanda.html)
- Sardinia offers regional CQC renewal vouchers. — [Regione Sardegna PDF](https://agenziaregionaleperillavoro.regione.sardegna.it/documenti/44_864_20251211154228.pdf)

**Pay and expenses**
- Under the CCNL Logistica, Trasporto merci e Spedizioni, most drivers get no trasferta allowance or expense refund. — [quotidianopiu](https://www.quotidianopiu.it/dettaglio/16048706/deduzione-forfettaria-trasferte-autotrasportatori-serve-spesa-effettiva)
- AdE ruling 136/2026: a haulier that pays no allowance cannot use the flat deduction under art. 95 c.4 TUIR. — [risposta 136/2026](https://www.fiscoetasse.com/files/22190/risposta-136-2026.pdf); [edotto](https://edotto.com/articolo/trasferte-autotrasporto-deduzione-forfetaria-solo-con-spese-sostenute)
- The CCNL was amended on 15 Apr 2025. It was in force from 1 May 2023 to 30 Apr 2026, so a renewal is pending. — [IPSOA](https://www.ipsoa.it/documents/quotidiano/2025/04/28/ccnl-logistica-trasporto-merci-spedizioni-federdat)

### Inferences
- Highest-value truck features:
  1. A live "time left" and break plan: rules from 561 and the Mobility Package, computed from the owner's own log or DDD file, and checked against employer telematics where available.
  2. A parking suggestion matched to the time left (Webfleet's "remaining driving distance" idea combined with SNAP / Truck Parking Europe data).
  3. A tracker for the 4-week return home and for weekly-rest compensation.
  4. An expiry register for CQC, licence, medical visit, tachograph card and ADR, with lead times (CQC courses must be booked months ahead).
  5. A check of payslip and CU trasferta amounts against the 46.48 / 77.47 thresholds and the CCNL.
- Telematics APIs are fleet-owned and need the employer's consent. The owner-side route is DDD driver-card reading or manual activity logging.

### Gaps
- No results this budget:
  - TRANSPark, Truckerapps, Trucker Path (EU) and Kravag
  - Samsara EU tachograph/HOS API
- Not verified this session:
  - ADR renewal rules
  - official MIT medical intervals by age for C/CE
  - tachograph card validity
- Aftermarket fatigue devices and wearables: not searched.

## Mobile-first realities: hands-free legality in Italy, offline use, battery

### Takeaway
In Italy, art. 173 CdS, tightened by L. 177/2024 from 14 Dec 2024, allows only fully hands-free use. Any handling of the phone, even at a red light, costs EUR 250-1,000, 5 points and a suspension. The assistant must be voice-only while the vehicle moves, and screen tasks should be deferred to breaks. Offline truck navigation already exists (Sygic), and the assistant's core functions need the same offline behaviour.

### Cited Findings
- Art. 173 CdS:
  - Bans devices that need hands off the wheel, even temporarily.
  - Allows hands-free or earpiece use with adequate hearing in both ears and no hands needed. A circular of 28/12/2021 specifies not even one hand.
  - Volume must be reasonable.
  - The ban applies at red lights and in queues.
  - Source: [SicurAUTO 2026](https://www.sicurauto.it/news/codice-della-strada/cellulare-alla-guida-norme-e-sanzioni/)
- Sanctions after L. 177/2024:
  - First offence: EUR 250-1,000, 5 points, suspension of 15 days to 2 months.
  - Repeat within 2 years: EUR 350-1,400, 10 points, suspension of 1-3 months.
  - Immediate short suspension: 7 days (10-19 points) or 15 days (1-9 points), doubled if there is an accident.
  - Source: [SicurAUTO 2026](https://www.sicurauto.it/news/codice-della-strada/cellulare-alla-guida-norme-e-sanzioni/); [Studio Cataldi](https://www.studiocataldi.it/articoli/47152-nuovo-codice-della-strada-l-uso-del-cellulare-alla-guida.asp)
- The February 2024 draft figure (15 days) is outdated. — [LaPresse](https://www.lapresse.it/cronaca/2024/02/22/codice-della-strada-15-giorni-di-sospensione-per-chi-usa-cellulare/)
- Sygic does not primarily need a connection, because maps are on the device. — [Sygic manual](https://www.manula.com/manuals/sygic/sygic-truck-navigation/1/en/topic/product-info)
- One user reports that Google Maps will not navigate an imported GPX route, and suggests OsmAnd with Android Auto (anecdotal). — [camperforum.nl](https://camperforum.nl/viewtopic.php?p=2430803)

### Inferences
- For a professional driver a suspension also means lost work. "Vehicle moving" should be a hard mode: voice only, short answers, and anything that needs the screen queued for the next break, whose time the 561 timer knows.
- Breaks and rests are the windows for bureaucracy, finance and family tasks.

### Gaps
- No source on whether a fixed holder with a one-tap voice trigger is tolerated.
- No art. 173 rules specific to professional drivers were found.
- Battery and connectivity of always-on cab voice assistants: not searched.

## Where general assistants are still weak and specialised apps win

### Takeaway
In every truck-specific domain checked, specialised apps or fleet systems win: rest-time compliance, truck routing, bookable parking, tachograph data, and the CQC/licence clocks. General assistants are reviewed as inconsistent even at basic personal-assistant work. The opportunity is to orchestrate these sources behind a voice interface that is legal while driving, not to duplicate them.

### Cited Findings
- Alexa+ is judged poor as a smart-home assistant, a personal assistant and a chatbot. — [Spyglass](https://spyglass.org/broken-alexa-plus.md)
- Gemini automation is paywalled and tied to its ecosystem (e.g. music only through YouTube Music). — [Android Authority](https://www.androidauthority.com/things-gemini-still-cant-do-vs-chatgpt-3687922/)
- RDT logic depends on tachograph version and firmware. — [RIO Timed PDF](https://rio.cloud/fileadmin/Marketplace/RIO/Products/Timed/Localized/it-IT/Timed_DOS.pdf)
- Truck routing needs maps aware of dimensions and load. — [Sygic manual](https://www.manula.com/manuals/sygic/sygic-truck-navigation/1/en/topic/product-info); [Webfleet](https://www.webfleet.com/en_gb/webfleet/products/webfleet/features/remaining-driving-times/)

### Inferences
- Domains that are probably underdesigned, to check against the spec:
  - rest planning under 561 and the Mobility Package
  - parking tied to time left
  - the 4-week return-home tracker
  - expiry register for CQC, licence, medical visit, tachograph card and ADR
  - trasferta/CU checks in the 730 window
  - payslip versus CCNL checks (renewal pending after 30 Apr 2026)
  - a driving-legal voice-only mode
  - offline-first core functions
  - schedule-based fatigue risk: GSR2 cab systems already exist, so the assistant adds value only through schedule or wearables

### Gaps
- No systematic 2025-2026 benchmark of general assistants across life domains was found.
- No IRU, Trasportoeuropa or Uomini e Trasporti data on truckers' voice-assistant use was reached.
