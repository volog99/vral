# Assistants and tools for professional truck drivers in Italy/EU (deep gaps, 2025-2026)

Research date: 2026-11-02. Scope: closes gaps left by the earlier note (which covers 561/2006, Mobility Package basics, smart tacho v2 deadlines, Webfleet/Michelin/ZF APIs, Qdriver, Trucker Timer, RIO Timed, SNAP, Truck Parking Europe, Sygic Truck basics, EU DDAW/ADDW, art. 173 CdS, CQC basics, trasferta tax limits, 730 dates). Process note: the session's shared WebSearch budget ran out after about 35 searches, so the Android Automotive in trucks, hands-free devices and loneliness/family-contact items are thinner than the rest (see Gaps).

## 1. Apps not yet covered (parking, navigation, communities)

### Takeaway
No single app covers Italy well. The useful mix is Truckfly by Michelin (truck GPS since Aug 2025, POIs, community), TransParking (community occupancy with a break-trigger), CoPilot Truck or HERE WeGo Pro (offline truck routing with ADR/tunnel profiles), and Sygic (Android Auto). Trucker Path, Kravag, Google Maps and Waze are not useful for an Italian long-haul driver. An assistant should combine several POI sources and not rely on one.

### Cited Findings
- **TRANSPark (IRU/ITF)**: free app for secure truck parking. The App Store listing claims 60+ countries. An IRU/ITF brochure says about 3,000 parking areas, verified by national authorities and road transport associations, plus route planning, fuel prices and border waiting times. The last update seen is Sept 2022, so it is probably stale. — [App Store](https://apps.apple.com/app/id852979509); [ITF brochure](https://itf-oecd.org/sites/default/files/docs/transparke_0.pdf)
- **TransParking (publisher "Trucker Apps", eu.transparking)** is a different product from TRANSPark. It is free, its community reports free or occupied spots, and listings show showers, toilets, Wi-Fi and security. The Android version was updated Mar 2026, with about 500k+ installs (search-result summary, unverified on Play). — [AppFollow](https://appfollow.io/android/truck-parking-transparking/eu.transparking?country=us); [Similarweb](https://similarweb.com/app/google/eu.transparking)
- TransParking "will immediately prompt the next available parking lot as soon as the tachograph 'calls' for a break". Users earn points that feed a driver ranking. — [Trans.INFO](https://trans.info/en/driver-not-bother-forwarder-find-parking-spaces-route-83734); [AppFollow](https://appfollow.io/android/truck-parking-transparking/eu.transparking?country=us)
- "Truckerapps" is the Google Play developer name behind TransParking (v3.5.1 on APKPure). I found no separate "Trucker Forum" product. — [APKPure](https://apkpure.com/transparking/eu.transparking/amp)
- **Kravag Truck Parking (R+V/KRAVAG)**: the official FAQ describes **Germany only**. It books overnight spots in the yards of KRAVAG-insured haulage companies for €7/night including sanitary facilities, with a digital key in the app. About 1,000 KRAVAG customers have their own yards. Italy is not mentioned. — [R+V FAQ](https://www.ruv.de/presse/kravag-truck-parking/faqs-kravag-truck-parking)
  - Conflict: a trade article (summarised by search) claims 34,000 places and 600,000 spaces Europe-wide. This probably mixes it up with Truck Parking Europe. Treat as unverified. — [eurotransport.de](https://www.eurotransport.de/logistik/spedition-und-logistik/gemeinschaftlicher-gedanke-bei-parkplatzsuche-kravag-app-unterstuetzt-lkw-fahrer/)
- **Truckfly by Michelin**: a truck GPS mode launched in Europe on 4 Aug 2025. It asks for height, length, weight and cargo type, and avoids roads closed to HGVs. It costs €6.99/month with no commitment. Michelin claims 125,000+ specialised POIs in Europe (restaurants, showers, truck parks, fuel). User counts conflict (615,000 vs 330,000). — [Michelin](https://www.michelin.com/publications/produits-et-services/truckfly-by-michelin-innove-et-lance-le-poids-lourd-des-gps); [Truckfly GPS business](https://lp.truckfly.com/en/gps-business)
- Truckfly has had real-time motorway traffic alerts for truckers with VINCI Autoroutes (France) since Dec 2022. — [VINCI Autoroutes](https://www.vinci-autoroutes.com/fr/conseils/conducteur-de-poids-lourd/info-trafic-truckfly/)
- Truckfly POI pages for Italian service areas list showers, lit parking, reefer plugs and CCTV. They work as a per-area amenity database. — [Truckfly POI example](https://www.truckfly.com/en/poi-details/area-di-servizio-autostrade/37951/)
- **Trucker Path**: North America only. The App Store lists "500,000+ truck stops in USA & Canada", and I found no evidence of European coverage. — [App Store](https://apps.apple.com/us/app/trucker-path-truck-gps-map/id782746890)
- **Google Maps**: no consumer truck mode in Europe. Google offers "Large Vehicle Routing" only to businesses, through the Routes / Route Optimization APIs. — [autoevolution](https://www.autoevolution.com/news/google-announces-large-vehicle-routing-hinting-at-truck-navigation-in-google-maps-274322.html); [Google EEA Routes API note](https://developers.google.com/maps/comms/eea/routes?hl=pl)
- **Waze**: I found no source for a truck mode. The only vehicle-specific mode found is motorcycle (2017). — [GSMArena](https://m.gsmarena.com/waze_update_brings_ok_waze_voice_commands_new_motorcycle_mode-news-28507.php)
- **HERE WeGo Pro**: truck navigation app launched Feb 2025. Consumer and Pro features ship in one app, with Pro behind a paid subscription. The truck profile covers height, width, length and weight, hazmat classes, EU tunnel categories A–E, and an optional max speed. Routing avoids no-truck roads, turn restrictions, hazmat/tunnel rules, truck speed limits and time-dependent restrictions. It has offline maps and truck parking search. Release notes mention fixes for CarPlay/Android Auto. — [HERE press](https://here.com/about/press-releases/here-technologies-unveils-here-wego-pro-a-truck-navigation-app-for-safer); [HERE truck features](https://docs.here.com/wego-pro/docs/truck-features); [HERE resolved issues](https://docs.here.com/wego-pro/docs/resolved-issues)
- **CoPilot Truck (Trimble Maps / Transporeon)**: offline-first commercial navigation for Auto, LCV and HGV across Europe, with vehicle profiles and ADR compliance. App Store v10.28.2.391 is dated 26 Sep 2025. US prices are $9.99/month and $119.99/year, and EU prices vary. 27 languages. — [Transporeon](https://www.transporeon.com/en/platform/mapping-and-routing/copilot-truck-navigation); [App Store](https://apps.apple.com/app/id504677517); [Trimble dev](https://developer.trimble.com/docs/copilot)
- **Sygic Truck** supports Android Auto over USB or wireless. The truck version arrived on Android Auto in Jan 2024. Sources conflict on the tier needed (Premium vs Premium+). — [Sygic manual](https://www.manula.com/manuals/sygic/sygic-truck-navigation/24.5/en/topic/android-auto-connectivity); [GoogleWatchBlog](https://www.googlewatchblog.de/2024/01/android-auto-neue-navigation-sygic/); [mobiflip](https://www.mobiflip.de/shortnews/sygic-navigation-fuer-lkw-und-wohnmobile-unterstuetzt-android-auto/)
- Other EU truck navigators seen: Eurowag Navigation (ex-RoadLords, 40+ countries, offline in premium) and PTV TruckNavigator. — [Eurowag blog](https://si.eurowag.com/blog/best-navigation-apps-for-trucks)
- **Italian driver communities**: I found no notable public Italian trucker Telegram or Facebook community through search. One documented case is relevant to design: a messaging group sharing police checkpoint and speed-camera positions in Canicattì (AG) led to **62 people sent to trial**, including truck drivers, for "interrupting and disturbing police control services". — [QuotidianoMotori](https://www.quotidianomotori.com/automobili/gruppo-whatsapp-autovelox/)
- The 2021 Green Pass truckers' strike was organised in WhatsApp/Telegram groups without unions. Chat groups are where Italian drivers actually organise. — [Centro Meteo Italiano](https://www.centrometeoitaliano.it/salute/coronavirus-smantellati-canali-telegram-contro-il-green-pass-ecco-quali-e-cosa-succede-111530/)

### Inferences
- The assistant's parking/POI layer should merge several sources: Truckfly (amenities), TransParking (occupancy), SNAP/Truck Parking Europe (bookable, already covered) and SSTPA lists (security level). No single source covers Italy well.
- For routing, delegate to a truck-routing engine (HERE, Trimble, Sygic) through deep links or SDKs. Do not build routing in-house.
- A community feature that relays police checkpoint positions is a legal risk in Italy. Restrict community features to parking, amenities, traffic and incidents.

### Gaps
- Exact TransParking install count, current Truckfly user count, and Truckfly coverage density in Italy: not verified.
- Names and sizes of active Italian trucker Telegram/Facebook groups: not found.
- Whether any of these apps exposes a public API (other than HERE/Trimble SDKs and SNAP): not verified.

## 2. Telematics APIs, DDD download/parsing, and driver reading their own card on Android

### Takeaway
Fleet APIs (Samsara EU) expose remaining driving time and DDD files, but only to the employer's account. The legal route for the driver is art. 33(2) Reg. 165/2014: the company must give drivers copies of their downloaded card data on request. Technically, the driver can read their own card with a USB/Bluetooth smart-card reader on Android (Driver Card Reader, Tachogram, Autosert). Live data can come from the tachograph over Bluetooth (VDO SmartLink, or the ITS interface of 2016/799 Appendix 13 with driver consent). Open-source parsing is immature: the Go tachoparser projects list all parsing as TODO. flespi has a hosted Gen1/Gen2v1/Gen2v2 parser.

### Cited Findings
- **Samsara**: `GET /fleet/hos/clocks` returns each driver's remaining drive, shift and cycle time, current duty status and time to next break. For EU fleets Samsara captures driver and VU .ddd files, downloadable through returned URLs. `GET /fleet/drivers/tachograph-activity/history` on `api.eu.samsara.com` returns parsed activity states (DRIVING, WORK, BREAK/REST). — [Samsara dev docs](https://developers.samsara.com/docs/tms-compliance)
- Samsara "Smart Compliance" (EU driving/rest times) was announced for April 2026, with private previews first. It was timed ahead of the 1 July 2026 extension of tacho rules to international LCVs of 2.5–3.5 t. — [Bus2Bus](https://www.bus2bus.berlin/en/newsroom/comply-with-driving-times-thanks-to-the-smart-compliance-solution.html); [ELA](https://www.ela.europa.eu/assets/lcv2026/index.html?etrans=es)
- **Remote download in Italy**: Geotab (RDL module) and Frotcom sell remote download of driver card and VU data with scheduled downloads and missing-data alerts. These are vendor claims. — [Geotab IT](https://www.geotab.com/it/blog/scarico-dati-tachigrafo-modulo-rdl/); [Frotcom IT](https://info.frotcom.com/it-IT/blog/2021/12/perche-il-download-del-tachigrafo-remoto-e-cosi-importante-i-gestori-di-flotte)
- Download frequency, from a secondary source citing the Dutch ILT: driver card at least every 28 days, VU at least every 90 days. — [Trans.INFO](https://trans.info/en/841-days-without-a-tachograph-reading-and-someone-else-s-card-in-the-cab-series-of-fines-follows-511307)
- **Driver's legal right**: Art. 33(2) Reg. 165/2014 says transport undertakings "shall also give copies of data downloaded from driver cards to the drivers concerned who request them, together with printed paper versions of those copies". — [Reg. 165/2014 art. 33](https://www.legislation.gov.uk/eur/2014/165/article/33) (UK mirror of the EU text; EU consolidated: [EUR-Lex](https://eur-lex.europa.eu/eli/reg/2014/165/2024-12-31/eng/pdf))
- At a check, the driver must produce the driver card and the records for the current day plus the previous 28 days (56 days for vehicles under art. 2(2a) of 561/2006, i.e. LCVs). — [Reg. 165/2014 art. 36](https://www.legislation.gov.uk/eur/2014/165/section/36)
- **Android card-reader apps** (these need a USB or Bluetooth smart-card reader):
  - **Driver Card Reader** (eu.lobol.drivercardreader): reads the card, saves .ddd, one-off price with a free trial. — [Motor1 IT](https://it.motor1.com/features/543693/come-funziona-driver-card-reader/); [AppFollow](https://appfollow.io/android/driver-card-reader-pro/eu.lobol.drivercardreader_noad?country=fi)
  - **Tachogram**: Android (Google Play, Huawei), card reader sold separately, subscription, calculates remaining driving time under EU rules. — [Tachogram](https://tachogram.com/app)
  - **Autosert Tacho**: Android and iOS, with its own reader or a third-party one. — [Autosert](https://www2.autosert.ee/tacho/en/app/)
  - ASG Trans 002 reader with a free Android app, and AETRControl MiniManager (server storage of .ddd). — [ASG](https://asgtrans.com/en/p/productos-y-servicios/digital-tachograph-d-a-c-2-14); [AETRControl](https://mwm.ai/apps/aetrcontrol-minimanager/1488277303)
- **Live link to the tachograph**:
  - The VDO Counter calculates remaining driving and rest time in real time. It is shown on the DTCO (from 2.0a), or on the phone through DTCO SmartLink (Bluetooth) and the VDO Driver app. Driver History needs DTCO 2.2. The "Tachograph Driver App" on Play is v1.0.6, last updated 2022, so it may be stale. — [APKCombo VDO Driver](https://apkcombo.com/vdo-driver/de.continental.main.activity/); [Chrome-stats](https://chrome-stats.com/d/com.continental.tachographapp); [Transport Engineer](https://www.transportengineer.org.uk/content/news/intelligent-transport-one-step-nearer-with-smartphone-link)
  - DTCO 4.1 has an integrated Bluetooth module for the ITS interface and mobile tachograph apps. — [Continental DTCO 4.1 brochure](https://continental-aftermarket.com/media/6168/brochure-dtco-41-vf.pdf)
  - The standard is Reg. (EU) 2016/799 Annex IC Appendix 13 (ITS interface): Bluetooth 4.2+, pairing, and NMEA 0183. Personal data, including geolocation, is available only "after the verifiable consent of the driver". — [2016/799 App. 13 (Gibraltar mirror)](https://gibraltarlaws.gov.gi/legislations/commission-implementing-regulation-eu-2016799-annex-ic-appendix-13-8502)
- **Open-source parsers**:
  - kyburz-switzerland-ag/tachoparser (Go, AGPL-3.0, 62 stars, 23 commits) and its fork traconiq/tachoparser (v0.2.0, Aug 2026). Both READMEs list parsing of Gen1/Gen2/Gen2v2 card and VU data and signature verification under "TODO". Both have a `dddparser` CLI (stdin to JSON) and a `dddserver` gRPC server (port 50055). They need ERCA/MSCA public keys, which are fetched with bundled scripts. The README wording is ambiguous: "decode and verify" vs the TODO list. Test before relying on them. — [GitHub kyburz](https://github.com/kyburz-switzerland-ag/tachoparser); [pkg.go.dev traconiq](https://pkg.go.dev/github.com/traconiq/tachoparser)
  - readESM: a viewer/converter (ESM/DDD to HTML or plaintext), with GitHub forks baekgaard/readesm and roidelapluie/readesm. — [baekgaard](https://github.com/baekgaard/readesm); [roidelapluie](https://github.com/roidelapluie/readesm)
  - mbelletti/tachograph-reader (C#, card/VU to XML). — [GitHub](https://github.com/mbelletti/tachograph-reader)
  - way-platform/tachograph-go: Gen1/Gen2 status unverified. — [skills.sh](https://www.skills.sh/way-platform/tachograph-go/tachograph)
  - flespi (hosted) tacho-file-parse plugin: Gen1, Gen2v1 and Gen2v2 for driver card and VU files. It outputs JSON structured per 2016/799 (DF_Tachograph_G2, EF_Driver_Activity_Data and so on) and rejects workshop, control and company cards. Pricing is not stated. — [flespi KB](https://flespi.com/kb/tacho-file-parse-plugin)
- **Remote checks (DSRC)**: Italy has used DSRC remote early detection since June 2023. The Polizia Stradale tested it on the A1 Florence–Bologna. Smart tacho v2 transmits 25 parameters (gen1: 19): continuous, daily, weekly and fortnightly driving, manipulation, card absence, calibration, power interruptions and so on. A remote flag is not a fine; the decision follows a physical stop. All enforcement authorities have had to carry readers since 19 Aug 2024. Article dated 16 Jul 2025. — [Trans.INFO IT](https://trans.info/it/controlli-tachigrafo-dsrc-414573)

### Inferences
- Phase 1 for a single-driver assistant: read the driver's own .ddd (exported from a card-reader app, or the copy obtained under art. 33(2)) and parse it with a tested parser. Phase 2: a live Bluetooth link to the tachograph, which needs DTCO 4.x ITS pairing plus driver consent, or a VDO/Stoneridge SDK.
- Remote early detection means the assistant's "remaining time" warnings matter more: the DSRC beacon reports the same counters police see. The assistant should mirror the 25 DSRC parameters as a "what the police beacon sees now" view.
- Because Go tachoparser is AGPL, using it as an external process or service avoids licence contamination of a .NET product. Check this with the owner.

### Gaps
- Whether Gen2v2 driver cards (2023+) are readable by the cheap Android reader apps: not verified.
- Public ITS-interface SDKs from VDO or Stoneridge for third-party apps: not found (search budget ran out).
- Italian tachograph analysis service bureaus (studi/agenzie offering analysis): only telematics vendors were found; no independent Italian list.

## 3. Italian renewals: ADR, patente C/CE, CQC, carta tachigrafica

### Takeaway
All four documents run on 5-year cycles, but with different rules. ADR: refresher course plus exam in the last year, with the new validity running from the old expiry. Patente C/CE: every 5 years up to 65, then every 2 years at the Commissione Medica Locale, with an annual attestato at 65–68 for combinations over 20 t, and no >20 t driving after 68. CQC: 35-hour course with no exam, valid up to 2 years after expiry. Carta tachigrafica: 5 years, renewal at the Camera di Commercio at least 15 working days before expiry, about €37, often through the TACI platform. An assistant can compute all these deadlines from four dates plus the driver's birth date.

### Cited Findings
- **ADR CFP**: valid 5 years. Renewal needs a refresher course plus a written quiz exam. — [patente.it](https://www.patente.it/ecom.dll/noAjax?idm=371); [Portale dell'Automobilista doc](https://www.ilportaledellautomobilista.it/gms/dettaglionormativa.downloadallegato:download/204855/Abilitazioni$0020professionali.pdf)
  - The course can be attended in the last year of validity. If the exam is passed before expiry, the new 5 years run from the old expiry date. — [Provincia di Trento](https://www.provincia.tn.it/Servizi/CFP-ADR-Conseguimento); [certifico](https://www.certifico.com/id/5790)
  - With an expired certificate the driver cannot carry dangerous goods. — [art. 315 DPR 495/1992](https://leggeinchiaro.it/articolo-315-regolamento-codice-strada/)
  - Exam format and cost conflict between sources: 15 questions with 5 errors allowed, vs 25 questions with 6 errors in 45 minutes; €700 for base plus tank. Unverified. — [in3giorni](https://in3giorni.com/faq/chi-rilascia-l-adr); [qualcherisposta](https://qualcherisposta.it/dove-si-prende-adr)
- **Patente C1/C1E/C/CE**: renewed every 5 years until 65, with a medical by a certifying doctor. After 65, renewal is every 2 years and the visit is at the CML. — [MIT rinnovo patente](https://www.mit.gov.it/rinnovo-patente); [Provincia TN scadenze](https://www.provincia.tn.it/po/content/download/21512/314607/file/Scadenze+patente+di+guida.pdf)
  - From 65 to 68, driving combinations over 20 t needs an annual attestato after a specialist CML visit. Over 68, the C/CE is not revoked but is limited to ≤20 t. — [Missionline](https://www.missionline.it/mission-fleet-post/rinnovo-della-patente/); [QuotidianoMotori](https://www.quotidianomotori.com/automobili/limite-eta-patente-guida/)
  - Fixed costs are €10.20 diritti plus €16.00 bollo (PagoPA N004), plus the visit. The procedure can start up to 4 months before expiry. — [SicurAuto](https://www.sicurauto.it/guide-utili/rinnovo-patente-di-guida/)
- **CQC (merci)**: valid 5 years, renewed with 35 hours of periodic training (modules of 7 hours) with no final exam. Holders of both persone and merci CQC do the common part plus one specific part, still 35 h. — [patente.it](https://www.patente.it/ecom.dll/noAjax?idc=1811); [SicurAuto](https://www.sicurauto.it/guide-utili/cqc-patente-a-cosa-serve-costo-e-rinnovo/)
  - Enrolment window: sources conflict. One says up to 3 years 6 months before expiry, another says 18 months before. Verify on the MIT site. — [SicurAuto](https://www.sicurauto.it/guide-utili/cqc-patente-a-cosa-serve-costo-e-rinnovo/); [Randstad](https://www.randstad.it/come-trovare-lavoro/rinnovo-cqc-patente-c/)
  - A course finished within 2 years of expiry renews without an exam. Beyond that, an "esame di ripristino" is needed. The application goes to the UMC competent for the seat of the course provider (MIT circular, 19 Nov 2019). — [Assolombarda](https://www.assolombarda.it/servizi/mobilita-e-trasporti/informazioni/carta-di-qualificazione-del-conducente-aggiornamenti-su-corsi-e-formazione-periodica)
  - Allowed absences conflict (5 h vs 6 h). Cost is about €200 (commercial sources). — [patente.it](https://www.patente.it/ecom.dll/noAjax?idc=2457); [MotoriMagazine](https://www.motorimagazine.it/patente-cqc-costi-reali-rinnovo-e-modi-per-spendere-meno/)
  - Authorised schools: autoscuole and approved training bodies authorised by the Motorizzazione. No official searchable list was found.
- **Carta tachigrafica (conducente)**: valid 5 years. Renewal at the Camera di Commercio of residence (or the issuing one), at least 15 working days before expiry. Brescia accepts it only in the 30 days before expiry and only through the online TACI platform. Others accept PEC or the counter. Cost €37. The old card is returned, and the renewed card becomes valid from the old one's expiry date. — [CCIAA Brescia](https://bs.camcom.it/print/pdf/node/669); [CCIAA Mantova](https://www.mn.camcom.gov.it/files/Toolbar/CartaConducente.pdf); [CCIAA Ferrara](https://www.fe.camcom.it/print/pdf/node/1627); [Michelin Connected Fleet IT](https://connectedfleet.michelin.com/it/blog/carta-tachigrafica)
- **Sleep apnoea and licence**: Ministry of Health decree (3 Feb 2016): screening through interview (snoring, obesity, drug-resistant hypertension, diabetes), questionnaire and test. For medium-low risk the validity is limited to 1 year for group 2 (C, CE, D, DE). Moderate or severe OSAS with excessive daytime sleepiness blocks issue or renewal until treated. Sources date from 2016–2018. — [Motor1](https://it.motor1.com/news/216741/patente-colpo-sonno-apnee-notturne/); [SicurAuto](https://www.sicurauto.it/news/apnee-notturne-ecco-le-istruzioni-sul-rinnovo-della-patente/); [LeggiOggi](https://www.leggioggi.it/apnee-notturne-nuovi-test-e-questionari-per-patente-guida/)

### Inferences
- A "scadenzario" covering patente, CML attestato, CQC, ADR, carta tachigrafica, medical certificate, and the company's copia licenza comunitaria is a cheap, high-value feature. It needs only dates plus the date of birth (for the 65 and 68 thresholds). Suggested reminders: ADR 12 months, CQC 18–24 months, carta tachigrafica 30–45 days, patente 4 months.
- A treated OSAS diagnosis can cut licence validity to 1 year. The scadenzario must accept a medically shortened expiry, not compute 5 years blindly.

### Gaps
- Official MIT text on the CQC enrolment window (3.5 years vs 18 months): not confirmed.
- Current ADR exam format and fees from the MIT/Motorizzazione: not confirmed.
- A national list of authorised CQC schools: not found.

## 4. Fines, roadside checks, documents in cab, pre-check

### Takeaway
Fines in Italy depend on the size of the breach. Under art. 174 CdS, exceeding daily driving time starts at €41–165, rises to €433–1,735 above 20%, and rest violations start at €218–868. Art. 179 (no card inserted, non-functioning tachograph) is €866–3,464, doubled for tampering, with 15 days to 3 months licence suspension. The employer pays €333–1,331 per employee. Checks increasingly start with a DSRC remote pre-selection. An assistant can pre-check card insertion, the 28-day records, the documents list and its own computed counters.

### Cited Findings
- **Art. 174 CdS amounts** (Brocardi text updated 25/04/2026):
  - Daily driving exceeded: €41–165. Daily rest not observed: €218–868.
  - Breach over 10%: €325–1,301 (driving), €379–1,519 (rest). Over 20%: €433–1,735.
  - Weekly driving over 10%: €271–1,084. Weekly rest over 10%: €379–1,519. Weekly over 20%: €408–1,634.
  - Breaks not respected: €168–672.
  - Missing service-register extract or timetable: €333–1,331.
  - Driving despite an order to stop: €1,919–7,679 plus immediate licence withdrawal.
  - Employer: €333–1,331 per employee involved. The company is jointly liable with the driver.
  - Violations committed in another member state and found in Italy are sanctioned in Italy.
  - [Brocardi art. 174](https://brocardi.it/codice-della-strada/titolo-v/art174.html)
- Licence points under art. 174 (2025 table): comma 5 driving 2 points, rest 5 points; comma 6 10 points; comma 7 1–5 points. — [certifico](https://certifico.com/component/attachments/download/42943)
- The Ispettorato del Lavoro can also impose art. 174 sanctions (Cass. 20594/2016). INL circular 1076 of 24/05/2022 covers how the comma 14 calculation per employee works. — [ANCE](https://ance.it/2016/12/autotrasporto-la-dpl-pu-sanzionare-il-mancato-rispetto-dei-tempi-di-guida-e-riposo/?print=pdf); [patente.it](https://www.patente.it/normativa/articolo-174-cds?idc=437)
- **Art. 179 CdS amounts**: circulating without a tachograph, with a non-compliant or non-functioning one, or **without inserting the driver card**: €866–3,464, doubled for seal tampering or alteration. Speed limiter: €967–3,867. Licence holder who puts such a vehicle on the road: €831–3,328. Three comma-3 violations in a year suspend the licence (licenza) for that vehicle for 1 year. Driving licence suspension is 15 days to 3 months; tampering with the limiter means revocation. Fermo of the vehicle applies if not fixed within 10 days of the formal warning. Using another driver's record counts as non-insertion (Cass. 14440/2010). — [Brocardi art. 179](https://brocardi.it/codice-della-strada/titolo-v/art179.html)
  - Older sources give different figures (€716–2,867; ASAPS €1,698–6,792 for seals), probably earlier revaluations or the doubled amount. — [ASAPS](https://asaps.it/downloads/files/pag_24-246.pdf); [leggeinchiaro](https://leggeinchiaro.it/articolo-179-codice-della-strada/)
  - July 2025 ruling: a missing cover on the rear connectors is not in itself proof of deliberate tampering, and a €1,732 fine was annulled. — [Trans.INFO IT](https://trans.info/it/la-copertura-mancante-non-prova-la-manomissione-del-tachigrafo-417983)
  - Case law conflicts on the criminal concurrence (art. 437 c.p.) for tampering: Cass. 36705/2019 says administrative only, Cass. 40187/2022 differs. — [LeggiOggi](https://www.leggioggi.it/cronotachigrafo-la-manomissione-e-punita-in-modo-non-uniforme-dallautorita-competente/); [Studio Cerbone](https://www.studiocerbone.com/?p=468533)
- **Roadside check procedure**: an Interior Ministry circular (Jan 2025, n. 300/STRAD/1/0000001751) approved a new roadside-check list model for road haulage, adding a field "E3" on vehicle equipment checks. A MIT decree (Jul 2025) refers to the coordination body under art. 7 of Dir. 2006/22. — [certifico circular](https://certifico.com/full-plus/circolare-n-300-strad-1-0000001751-u-2025-del-21-01-2025)
- Polizia Stradale 2025 totals: 1,602,794 infringements, 63,537 licences withdrawn, 41,788 registration documents withdrawn. These are not split out for HGVs. — [Sky TG24](https://tg24.sky.it/economia/2026/01/05/multe-stradali-2025-dati); [AutoMoto](https://www.automoto.it/news/patenti-ritirate-a-raffica-cosa-sta-succedendo-sulle-strade-italiane.html)
- **Documents in cab** (assembled from several sources; no single official list was found):
  - Patente plus CQC.
  - Carta di circolazione and insurance (art. 180 CdS).
  - Driver card plus records for today and the previous 28 days.
  - Certified copy of the licenza comunitaria for international hire-and-reward (Reg. 1072/2009; LCV 2.5–3.5 t since 22 May 2022). The original stays at the company seat and copies come from the Motorizzazione.
  - CMR for international transport, or DDT/transport document. National third-party transport also uses the "scheda di trasporto" (now largely superseded by any equivalent document; see the MIT circular).
  - For ADR: transport document plus written instructions in the cab.
  - Posting declaration (Mobility Package) where applicable.
  - Digital documents can be accepted by agents according to an Interior Ministry clarification.
  - [Provincia TN copia licenza](https://www.provincia.tn.it/po/Servicos/Mercadorias-c-terceiros-Copia-autenticada-da-licenca-comunitaria); [MIT form](https://mit.gov.it/nfsmitgov/files/media/documentazione/2023-07/Allegato%202%20Circolare%20prot.%20numero%2026033%20del%2030%20dicembre%202021.pdf); [Assolombarda slides](https://assolombarda.it/servizi/mobilita-e-trasporti/appuntamenti/il-contratto-di-trasporto-su-strada/slides-avv-margiotta-normativa-trasporto-merci-17-3.22); [MIT circular art. 46-ter](https://mit.gov.it/nfsmitgov/files/media/normativa/2016-05/CIRCOLARE%20ART%2046%20TER.pdf); [certifico ADR 2025](https://certifico.com/merci-pericolose/documenti-merci-pericolose/documenti-riservati-trasporto-adr/adr-2025-documenti-di-bordo-in-cabina-di-guida); [Reg. 165/2014 art. 36](https://www.legislation.gov.uk/eur/2014/165/section/36)

### Inferences
- Pre-check features:
  - A "pre-departure checklist" by trip type (national / international / cabotage / ADR) with photo capture of each document and expiry extraction.
  - A daily check that the card is inserted and the mode is correct.
  - An alert when daily driving goes over the limit, with the fine band estimated from the art. 174 percentage tiers.
  - A "manual entry" reminder after ferry/train or a card-out period.
- Computing a fine estimate is useful but must be labelled as an estimate. The amounts are revalued every two years and the employer shares liability.

### Gaps
- 2025-specific Italian statistics on tachograph infringements at roadside: not found.
- Whether the art. 174/179 amounts above already include the latest ISTAT revaluation: Brocardi says its text is current to 25/04/2026, but this was not cross-checked on Normattiva.
- An official consolidated MIT/Interior list of cab documents: not found.

## 5. Life on the road: security, services, health, loneliness

### Takeaway
Italy is a top-3 cargo-theft country in Europe: 867 TAPA incidents in March 2026, second only to Germany. Almost all thefts happen in unsecured parking; only 5 of the classified cases were in certified areas. Certified secure parking in Italy is scarce: an unverified figure gives about 4,943 spaces in 35 areas. Driver health data is poor: about 34% obese, about 43–51% at risk of sleep apnoea, and frequent back pain. Loneliness data for Italy was not found.

### Cited Findings
- TAPA EMEA, March 2026: Italy 867 incidents, second after Germany (1,295), ahead of France (850), out of 5,719 incidents in 51 countries. Of the classified incidents, 400 happened in unprotected or improvised parking and only 5 in certified secure areas. Location was unspecified in over 77% of reports. Trailer intrusion with tarpaulin cutting was 64.36% of cases (3,681). Article dated 22 May 2026. — [Trans.INFO IT](https://trans.info/it/furti-di-merci-l-italia-e-seconda-in-europa-867-colpi-in-un-mese-477323)
- June 2026: Germany 440, Italy 320, Spain 280. The BSI/TT Club 2025 report ranks Germany, Italy, UK, France and Spain highest, with facility thefts growing in Italy. About 40% of EU cargo thefts happen in unsecured parking or rest areas. — [Trans.INFO IT](https://trans.info/it/furti-nel-trasporto-merci-a-giugno-aumentano-le-segnalazioni-tapa-493600); [Trans.INFO IT 2024-25](https://trans.info/it/i-furti-di-merci-diminuiscono-ma-il-valore-dei-carichi-rubati-raddoppia-499752)
- The most targeted goods in Italy are clothing, apparel and pharmaceuticals. Main motorways and industrial hubs are the hotspots; no specific provinces are named. TAPA: "the lack of access to secure parking is a global problem, of which Italy is a glaring example" (Dec 2024). — [Shipping Italy](https://shippingitaly.it/2024/12/01/rischio-furto-del-carico-sempre-piu-elevato-nel-trasporto-merci-in-italia)
- Nov 2025: Trasportounito complained of fewer police checks and higher theft risk. — [Shipping Italy](https://www.shippingitaly.it/2025/11/20/trasportounito-denuncia-meno-controlli-di-polizia-e-piu-rischio-furti-per-lautotrasporto/?output=pdf)
- **Secure parking capacity**:
  - EU deficit is about 390,000 certified spaces (report, June 2025), possibly 483,000 by 2040. TEN-T requires certified secure parking every 150 km on the core network by 31 Dec 2040. — [Trans.INFO IT](https://trans.info/it/un-ora-persa-e-20-chilometri-in-piu-trovare-parcheggio-e-ancora-difficile-501867) (via search summary)
  - Italy: "only 4,943 spaces in 35 areas" certified to the EU standard. The date is unclear and the figure is unverified. Pass4Core targeted 1,357 certified spaces by 2025. — [Trans.INFO IT](https://trans.info/it/un-parcheggio-per-camion-con-350-posti-sorgera-lungo-un-importante-arteria-stradale-italiana-452967) (via search summary); [RAM programma SSTPA (PDF, 2025-06, not readable: >10 MB)](https://www.ramspa.it/sites/default/files/2025-06/ram_programma_sviluppo_sstpa_mims_def.pdf)
  - Enilive Truck Point, San Giuliano Milanese: SSTPA Gold, 64 secure spaces. SEA Malpensa is building the first secure HGV park there. — [Motor1](https://it.motor1.com/news/813684/enilive-truck-point-san-giuliano/); [Air Cargo Italy](https://aircargoitaly.com/sea-avvia-gara-per-il-parcheggio-sicuro-per-lautotrasporto-a-malpensa/?output=pdf)
  - Geotab (13 Oct 2025): SSTPA areas are still unevenly distributed in Italy. — [Geotab IT](https://www.geotab.com/it/blog/truck-parking-normativa-e-soluzioni/)
- **Services**:
  - The Italian motorway network has 476 service areas, on average about 29.2 km apart per direction (ART). — [ART AIR 130/2022](https://www.autorita-trasporti.it/wp-content/uploads/2022/08/Relazione-AIR-delibera-n.-130_2022_signed.pdf)
  - Autostrade per l'Italia finished phase 1 of its toilet refurbishment in 40+ service areas (€12M).
  - Autobrennero area pages list showers and reefer plugs (e.g. Adige Ovest: 2 showers). — [Autobrennero Adige Ovest](https://www.autobrennero.it/it/in-viaggio/sosta-e-servizi/aree-di-servizio/area-di-servizio/adige-ovest_12_a/); [Autobrennero Campogalliano Ovest](https://www.autobrennero.it/it/in-viaggio/sosta-e-servizi/aree-di-servizio/area-di-servizio/campogalliano-ovest-_30_a/)
- **Health**:
  - Federservice survey "La salute vien guidando" of Italian drivers: 42% overweight, 33.6% obese, more than a third at risk of metabolic syndrome, 43% at risk of sleep apnoea, 10% already diagnosed. — [Uomini e Trasporti PDF](https://www.uominietrasporti.it/wp-content/uploads/2023/03/volume-la-salute-vien-guidando-web.pdf)
  - Guglielmi et al. 2018 (526 Italian drivers): 51.1% at risk of OSA, 17.3% with poor sleep quality. Garbarino et al. 2018 (949 drivers): 27.5% insomnia, with almost double the crash risk. — [Unicatt](https://publires.unicatt.it/it/publications/sleep-quality-obstructive-sleep-apnea-and-psychological-distress--8/); [PubMed](https://pubmed.ncbi.nlm.nih.gov/26988880/); [Sleep Review](https://sleepreviewmag.com/sleep-disorders/breathing-disorders/obstructive-sleep-apnea/italian-researcher-says-sleep-breathing-screenings-should-be-required-for-truckers/)
  - Emilia-Romagna 2025 study "Il camionista dimenticato" (121 drivers): back and legs are the critical pain areas. — [Regione ER](https://salute.regione.emilia-romagna.it/prp/aree-tematiche/sicurezza-e-salute-in-ambiente-di-vita-e-di-lavoro/ambiente-lavoro-2025/il-camionista-dimenticato.pdf); [presentation](https://salute.regione.emilia-romagna.it/prp/aree-tematiche/sicurezza-e-salute-in-ambiente-di-vita-e-di-lavoro/ambiente-lavoro-2025/presentazione_ambientelavoro_dilello.pdf)
  - The ETF fatigue study names poor working conditions as a main cause of lack of sleep. — [ETF IT summary](https://www.etf-europe.org/wp-content/uploads/2021/06/Fatigue-SUMMARY-IT.pdf)
- **Workforce**: IRU puts the Italian driver shortage at about 9% and the European one at 13%. 660,000 EU drivers will retire by 2030. Nearly half of Europe's truck drivers are over 55 (trans.info headline). — [IRU preview PDF](https://www.iru.org/sites/default/files/2026-06/IRU%20Intelligence%20Briefing%20preview%20-%20Global%20Driver%20Shortage%20Report%202025.pdf); [Trans.INFO](https://trans.info/en/nearly-half-of-europe-s-truck-drivers-are-over-55-europe-is-not-running-out-of-freight-it-is-running-out-of-drivers-502002)

### Inferences
- A security-aware stop planner is the strongest differentiator:
  - Rank planned stops by security level (SSTPA level > fenced > service area > lay-by).
  - Warn when the break deadline would force an unsecured stop near an Italian industrial hub, and suggest stopping earlier.
  - Log the stop for insurance purposes.
- Health features should be voice-first and gentle: sleep-quality check-ins and snoring/OSA self-screen reminders tied to the licence renewal, posture breaks during the 45-minute pause, and meal suggestions from POIs. Avoid anything that looks like medical advice.
- An older driver population (many over 55) means the assistant must stay usable with large text and voice, and must track the 65/68 licence thresholds.

### Gaps
- Loneliness and family contact among Italian drivers: no Italy-specific study found (search budget ran out). The ETF and IRU material only mentions "long time away from home" in general.
- The exact number of SSTPA-certified spaces in Italy as of 2026: the RAM/MIMS PDF could not be read.
- Province-level theft hotspots in Italy: not published in the sources found.

## 6. Pay and contract: CCNL Logistica, Trasporto Merci e Spedizione; posting declarations

### Takeaway
The CCNL is not open for renewal in 2026. It was renewed on 6 Dec 2024 (union approval 27 Jan 2025) and runs to 31 Dec 2027. The second pay tranche took effect in January 2026, at about +€37–40/month for most driving levels. National trasferta from 1 Jan 2025: €23.80 / €35.02 / €43.16 for 6–12 h / 12–18 h / 18–24 h. Posting declarations are filed by the employer on the EU IMI portal (postingdeclaration.eu), not by the driver.

### Cited Findings
- Renewal signed 6 Dec 2024 after about a year of negotiation. Filt-CGIL, Fit-CISL and Uiltrasporti confirmed it on 27 Jan 2025. Valid to 31 Dec 2027. — [Legacoop circular](https://legacoop.coop/wp-content/uploads/2024/12/Circolare-rinnovo-ccnl-merci-e-logistica-6-dicembre-.pdf); [ecnews](https://www.ecnews.it/lavoro/news-del-giorno/ccnl-autotrasporto-merci-logistica-sciolta-riserva-ipotesi-rinnovo/); [Informatore Navale](https://informatorenavale.it/news/ccnl-logistica-trasporto-merci-e-spedizione-rinnovato-oggi-6-dicembre-fino-al-31-dicembre-2027?output=pdf)
- Overall increases: up to +€260 for driving staff and up to +€230 for non-driving staff, plus a new EPA (paywalled detail). — [Fiscal-Focus](https://www.fiscal-focus.it/infografica/schede-infografica/ccnl-logistica-e-trasporti-cosa-cambia-dopo-il-rinnovo,3,182766)
- **January 2026 tranche, driving staff** (monthly increase on minimum pay; article dated 3 Dec 2025):

  | Level | Increase |
  |---|---|
  | C3 | +€40.15 |
  | B3 | +€40.00 |
  | A3 | +€39.85 |
  | F2 | +€38.95 |
  | E2 | +€38.80 |
  | D2 | +€38.65 |
  | H1 | +€37.45 |
  | G1 | +€37.30 |

  A further revision is due in January 2027. — [Trans.INFO IT](https://trans.info/it/dal-2026-nuova-spinta-al-costo-del-lavoro-nel-trasporto-merci-443546); [BusinessOnline](https://www.businessonline.it/news/ccnl-trasporto-e-logistica-nuova-rata-di-aumenti-al-via-nel-2026-chi-interessato-importi-e-quando-saranno-pagati_n80530.html)
- National trasferta (indennità) from 1 Jan 2025: €23.80 (6–12 h), €35.02 (12–18 h), €43.16 (18–24 h), about +€2 per band compared with the old art. 62. — [Edotto](https://edotto.com/articolo/logistica-trasporto-merci-rinnovo)
- Working time: art. 11-bis allows up to 47 h/week for discontinuous driving work, provided trasferta is regularly paid (case-law comment). A reduction to 42 h was among the union demands and I could not confirm it was adopted. The USB union calls the deal "little money, a lot of hours". — [ItaliaOggi](https://www.italiaoggi.it/diritto-e-fisco/lavoro-e-previdenza/autotrasportatori-e-lavoro-straordinario-discontinuita-accertabile-senza-contratto-aziendale-x2fpygfb); [CNA Firenze](https://www.firenze.cna.it/wp-content/uploads/2024/12/Lavori-di-rinnovo-CCNL-autotrasporto-–-Esito-concertazione-OO.SS_.-8.11-–-10.11-2024.pdf); [USB](https://logistica.usb.it/leggi-notizia/ccnl-logistica-i-sindacati-concertativi-fanno-un-regalo-ai-padroni-1638.pdf)
- Separate side agreements: a Federdat protocol (15 Apr 2025), and the managers' CCNL (Confetra–Manageritalia, 22 Dec 2025). — [IPSOA](https://www.ipsoa.it/documents/quotidiano/2025/04/28/ccnl-logistica-trasporto-merci-spedizioni-federdat); [ADAPT](https://www.bollettinoadapt.it/wp-content/uploads/2026/01/I112-CCNL-Dirigenti-Autotrasporto-22-12-2025.pdf)
- Payslip items typical for drivers: trasferta, straordinario, notturno and others. — [Fiscomania](https://fiscomania.com/autotrasportatori-elementi-tipici-della-busta-paga/)
- **Posting (Dir. 2020/1057, from 2 Feb 2022)**: road transport operators submit posting declarations through the multilingual IMI public interface at postingdeclaration.eu, under Impl. Reg. 2021/2179. They also upload documents when a host member state requests them. — [EC posting rules](https://transport.ec.europa.eu/transport-modes/road/mobility-package-i/posting-rules_en)
  - The declaration is valid up to 6 months and produces a document/QR given to the driver (vendor source, unverified). Documents must be sent within 8 weeks of a request (vendor source). Pure bilateral operations are not posting. — [Eurofiscalis](https://www.eurofiscalis.com/en/posted-drivers/); [postedworkers.nl](https://english.postedworkers.nl/faq/when-is-there-posting-during-road-transport/when-is-there-posting-during-road-transport)

### Inferences
- A payslip checker can check:
  - the minimum pay for the level against the CCNL tables, including the Jan 2026 tranche;
  - trasferta days times the band amounts against the driver's own activity log (the tachograph places data gives country entries and the hours away);
  - night-work hours.
  This is valuable because the driver's own .ddd gives an independent record. Label the results "verify with a CAF or union".
- The assistant should read and store the posting declaration (photo or QR) the employer provides and show it at a roadside check. Detecting cabotage or cross-trade from the tachograph place and border-crossing records can remind the driver to ask the employer for the declaration.

### Gaps
- Full minimum-pay tables per level for 2026, and the exact overtime and night-work percentages in the 2024–27 text: not retrieved (the official text is at CNEL, code I100).
- The official Q&A on in-cab copies of posting declarations: the EC PDF was not machine-readable here.

## 7. Voice-first in-cab tech: Android Auto, Android Automotive, CarPlay, legal voice use

### Takeaway
The main EU trucks (Volvo FH/FH16 with the INFOHIGH package, the Mercedes Actros family, Scania new generation) offer Apple CarPlay. Volvo and Mercedes also offer Android Auto, and Scania historically used MirrorLink for Android. I found no evidence of Android Automotive OS ("Google built-in") in European heavy trucks. Projection (Android Auto) is therefore the realistic target: an assistant on the phone should support Android Auto messaging/voice templates and work hands-free. Truck navigation apps on Android Auto include Sygic, and HERE WeGo Pro probably (its notes mention Android Auto fixes).

### Cited Findings
- Volvo FH/FH16 INFOHIGH information package: supports Apple CarPlay and Android Auto, with a side display that is mandatory to meet the EU GSR. — [Volvo Trucks factsheet](https://stpi.it.volvo.com/STPIFiles/Volvo/FactSheet/SPK-DADO,SPK-DDR_Eng_03_339811915.pdf)
- An aftermarket box adds wireless CarPlay/Android Auto to the original screen of 2025 Volvo F-series trucks. — [Navinc](https://www.navinc.nl/appplay-carplay-android-auto-set-volvo-truck-2025-f-serie-lvds)
- Mercedes-Benz Actros: Multimedia Cockpit standard, "interactive" as an option (12.3-inch primary display). External devices integrate through Apple CarPlay and Android Auto, operated from the secondary display. — [Mercedes-Benz Trucks Actros comfort](https://mercedes-benz-trucks.com/en_GB/models/actros-l/comfort/working-drive-comfort.html); [Daimler Truck press](https://daimlertruck.com/en/newsroom/pressrelease/the-truck-cab-revolution-ten-questions-and-answers-on-the-connected-and-intuitively-operable-multimedia-cockpit-in-the-mercedes-benz-actros-46968111)
- Scania (2017): Apple CarPlay on the Scania Infotainment System with a 7-inch touch screen and the Voice Control option, over USB, with Siri. Android support was through MirrorLink at that time. Current status is unverified. — [Automotive World](https://www.automotiveworld.com/news/new-truck-generation-scania-introducing-apple-carplay/); [Motor1](https://www.motor1.com/news/141859/big-trucks-getting-apple-carplay)
- Android Automotive OS ("Google built-in") is documented for Volvo/Polestar passenger cars. No truck source was found. — [Automotive World](https://www.automotiveworld.com/news/volvo-cars-now-lead-dev-partner-for-androids-car-software/)
- Legal frame in Italy: L. 177/2024 (in force 14 Dec 2024) tightened art. 173. Using a phone in hand costs €250–1,000 plus 15 days to 2 months suspension, and repeat offences cost €350–1,400 plus 1–3 months. Sources conflict on suspension length; verify on Normattiva. Hands-free use that does not require the hands is the allowed route (details in the earlier note). — [SicurAuto](https://www.sicurauto.it/news/codice-della-strada/cellulare-alla-guida-norme-e-sanzioni/); [StudioCataldi](https://www.studiocataldi.it/articoli/47152-nuovo-codice-della-strada-l-uso-del-cellulare-alla-guida.asp)
- The tachograph ITS interface (Bluetooth) and VDO SmartLink give a phone app live counters. This lets a voice assistant answer "how much driving time do I have left?" without the driver touching anything. — [Continental DTCO 4.1](https://continental-aftermarket.com/media/6168/brochure-dtco-41-vf.pdf); [APKCombo VDO Driver](https://apkcombo.com/vdo-driver/de.continental.main.activity/)

### Inferences
- Target Android Auto (communication and navigation-adjacent app categories) rather than Android Automotive for trucks. Keep the core voice loop on the phone with a Bluetooth headset or the truck's hands-free system, so it also works in older cabs without projection.
- Design every in-motion interaction as voice-only with no screen touch. Defer anything needing reading or typing to the 45-minute break or the daily rest, when the vehicle is stationary. Speed or tachograph mode ("driving" vs "rest") can gate the UI.

### Gaps
- Current (2025–2026) smartphone integration specs for Scania, DAF, MAN, Iveco S-Way and Renault Trucks: not checked, because the search budget ran out.
- Whether any OEM ships Android Automotive OS in EU heavy trucks: no evidence found, and not ruled out.
- An Italian list of "approved" hands-free devices: art. 173 sets functional criteria (no hands), not a type-approval list. The current wording was not re-read on Normattiva.
