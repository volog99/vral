# Everyday-life domains for an all-round personal assistant (Italy-resident owner, 2025-2026)

Research date: 2026-11-02. Scope: life domains outside truck driving (driving/rest rules, tachograph, truck parking and CQC are covered elsewhere and were deliberately not researched). Notes on sources: many hits were affiliate or vendor blogs. Where a claim rests on one secondary source it is marked **[single source, unverified]**. Older items are marked with their year.

## 1. Personal finance (open banking, subscriptions, bills, budgeting, alerts, investments)

### Takeaway
In Italy the strongest "assistant-like" finance layer in 2026 is **inside a bank/neobank app**, not in a standalone aggregator. Revolut's AIR chat assistant launched in Italy on 1 Sep 2026 and works on the Revolut data the user can already see, and Revolut also aggregates external Italian bank accounts over PSD2. The famous standalone tools (YNAB, Copilot, Emma) are US- or UK-centred, with partial or no Italian bank coverage. PSD3/PSR will tighten open-banking API rules, but it probably will not apply before about 2028.

### Cited Findings
- **Revolut AIR** (AI by Revolut): launched in the UK on 9 Apr 2026 for about 13M customers. It covers spending insights, card controls, investment tracking, subscription management through chat, trip budgeting and eSIM purchase. Revolut says AIR accesses only the data the user can already see in the app, and it has not disclosed its AI provider — [Revolut newsroom](https://www.revolut.com/news/revolut_enters_new_era_of_money_intelligence_with_launch_of_ai_assistant/); [FinTech Weekly](https://www.fintechweekly.com/news/revolut-air-ai-assistant-uk-customers-launch-2026)
- AIR became available in Italy from **1 Sep 2026** as part of a European rollout. It is reached via Profilo > Chat > AIR, and Revolut warns that AI output may not always be accurate — [SmartWorld](https://www.smartworld.it/news/revolut-air-assistente-ai-finanze-disponibile-italia.html); [TuttoAndroid](https://www.tuttoandroid.net/news/2026/09/01/revolut-assistente-ai-integrato-air-come-funziona-1170319/); [PagamentiDigitali](https://www.pagamentidigitali.it/payment-innovation/revolut-porta-air-in-europa-lassistente-virtuale-per-spese-e-investimenti/)
- Revolut open banking for Italian customers lets them link accounts at Intesa Sanpaolo, UniCredit, UBI, Banco BPM and Poste Italiane and see balances and movements in one app, for free (older item, date of introduction not confirmed) — [TechPrincess](https://techprincess.it/revolut-open-banking/amp/)
- Competing bank assistants launched in March 2026: Starling (UK) and NatWest, an "agentic" assistant (UK) — [search summary of tech.eu / resultsense](https://www.resultsense.com/news/2026-04-10-revolut-launches-ai-assistant-uk) **[single source, unverified]**
- Some Italian incumbent banks offer built-in aggregators: Crédit Agricole Italia's "Collega tutti i tuoi conti" (built with Linxo), Banca Sella, and Sparkasse's aggregator at no extra cost — [AziendaBanca](https://www.aziendabanca.it/notizie/banche/credit-agricole-aggregatore); [Sparkasse PDF](https://www.sparkasse.it/wp-content/uploads/CS-Sparkasse_nuovo-servizio-aggregaconti.pdf)
- Money.it's "10 best apps 2026" (updated 20 Oct 2026) lists Money Manager, GoodBudget, Monefy, YNAB (about €4.99/month, direct bank link), N26 Spaces, Wallet (bank sync only on paid plans, upcoming-payment notifications), Splitwise, Expensify and Spendee. **No app is described as using PSD2**, and Spendee's support "non universale a tutte le banche italiane" — [Money.it](https://www.money.it/le-15-migliori-app-per-la-gestione-delle-spese)
- **Emma**: open-banking coverage across the UK and "much of Europe", good subscription detection. It gives cancellation *assistance* (step-by-step guides), not cancellation-as-a-service. Deleting an Emma account does not necessarily revoke the bank-side open-banking consent — [SubTracker](https://subtracker.io/alternatives/emma-app-alternative); [Emma how-to-cancel page](https://emma-app.com/how-to-cancel-monzo-plus). Basic tier is free and limited to 2 bank accounts — [Which?](https://www.which.co.uk/news/article/how-apps-can-help-you-spot-subscriptions-a0ag58e0gyOY)
- **YNAB** is reported to have no AI features. It is a manual, zero-based budgeting discipline — [era.app comparison](https://era.app/articles/era-vs-monarch-vs-copilot-vs-ynab) **[single source, unverified]**
- **Copilot Money**: AI assistant (added 2025) and automatic categorisation. Apple devices and web only, about $13/month or $95/year. Sources conflict on whether an Android app exists — [getfinny](https://getfinny.app/blog/ynab-vs-copilot-money-2026); [subger](https://subger.com/en/service/copilot-money). US-only bank aggregation is inferred, not confirmed (see Gaps).
- **Fintonic** (Spain) aggregates bank accounts, insurance and cards with daily updates. No source confirms it operates in Italy — [Finextra](https://www.finextra.com/newsarticle/30744/spanish-pfm-app-fintonic-raises-eur25m)
- **Satispay** (Italian) pays bollettini, pagoPA notices and **bollo auto/moto** in-app, and has had a bollo reminder since 2018. In 2026 the fee is €1 per payment (free for condominium pagoPA via BuildingPay). Cards and paid plans arrived from 7 Jul 2026 — [Money.it](https://www.money.it/cos-e-satispay-come-funziona-e-quanto-costa); [Punto Informatico](https://www.punto-informatico.it/bollo-auto-satispay/)
- **PSD3/PSR**: provisional agreement Nov 2025, texts to national representatives 22 Apr 2026. PwC Italy estimates Italian transposition Q3–Q4 2026 and application "probably in 2028". The reform adds more prescriptive API performance and uptime requirements. FIDA (open finance: insurance, pensions, investments) is expected around 2027 (uncertain) — [MoFo](https://www.mofo.com/resources/insights/260430-psd3-and-the-payment-services-regulation-key-developments); [PwC IT PDF](https://dpe.pwc.com/content/dam/pwc/it/it/publications/docs/pwc-direttiva-PSD3-regolamento-PSR.pdf); [Vixio](https://www.vixio.com/insights/pc-psd3-and-psr-set-reshape-open-banking-and-payment-security-eu)

### Inferences
- The mechanisms that matter: (a) PSD2 AIS read access through an aggregator (Tink, CBI Globe, Linxo and similar) with periodic re-consent; (b) recurring-transaction detection for subscriptions; (c) in-app actions only where the assistant *is* the bank (Revolut card freeze, Satispay payment). A third-party assistant can read but not act, unless it holds PIS permission.
- For an Italian owner, a realistic design is: aggregate read-only (licensed AISP or an export/CSV path), detect subscriptions and anomalies locally, and hand actions off to the bank app or Satispay. This is a gap none of the US apps fill in Italy.
- Bollo/pagoPA payment is a finance–bureaucracy crossover (Satispay, IO, home banking). The assistant should treat it as one flow: reminder, then amount lookup, then payment hand-off, then receipt archived.

### Gaps
- I could not confirm the current Italian PSD2 consent-renewal period (the EBA 180-day SCA exemption) or which aggregators (Tink, CBI Globe, Salt Edge) offer personal-use access in Italy. Search returned nothing specific.
- No Italian-market standalone subscription-cancellation service was found. Whether EU-wide "click to cancel" rules exist for Italy in 2026 was not researched.
- No source on anomaly/fraud-alert features in Italian PFM apps beyond banks' own card alerts.
- Investments overview: no Italian-specific aggregator (e.g., for BTP/ETF across brokers) was researched for lack of calls.

## 2. Italian tax and bureaucracy (730, F24, bollo, PEC, SPID/CIE, App IO, IT-Wallet, INPS, AdE, CUP, deadlines)

### Takeaway
The Italian state now pushes a lot of proactive signal to the citizen through **App IO**. In 2026 that includes Agenzia delle Entrate messages, "Le tue Scadenze" reminders, SEND legal notifications, pagoPA payments, regional bollo reminders and IT-Wallet documents. There is still **no citizen-facing API to IO**. The single most important new mechanism for an assistant builder is the Agenzia delle Entrate **API interoperability service for the Cassetto fiscale** (provvedimento n. 200918 of 6 Jul 2026). Taxpayers registered on Fisconline/Entratel, and delegated intermediaries, can request API access to cassetto fiscale data.

### Cited Findings
- **AdE cassetto fiscale API**: provvedimento n. 200918 of 6 Jul 2026 sets the rules for acquiring data, documents, acts and communications, including in bulk, via API interoperability services, implementing art. 23 D.Lgs. 1/2024. Users log in to the reserved area, browse a catalogue of interoperability services and request activation per service, accepting each service's conditions. It covers taxpayers enabled on Fisconline/Entratel, delegated intermediaries and authorised operators. It runs on an "API management" platform with separate technical specifications. No start date is given — [Fisco7](https://www.fisco7.it/2026/07/agenzia-delle-entrate-servizi-del-cassetto-fiscale-tramite-api/); [provvedimento PDF via Redigo](https://www.redigo.info/wp-content/uploads/2026/07/Provv_Cassetto-fiscale_06.07.26_def-1.pdf)
- **Delega unica** to intermediaries has been in force since 8 Dec 2025. It covers cassetto fiscale, e-invoicing and receipts, ISA and AdE-Riscossione services, and is submitted as a signed XML file by the intermediary — [OrizzonteScuola](https://www.orizzontescuola.it/fisco-digitale-dal-8-dicembre-in-vigore-la-delega-unica-per-i-servizi-online-dellagenzia-delle-entrate/); [Provv. 375356/2024](https://dirittobancario.it/wp-content/uploads/2024/10/Provvedimento-AE-n.-0375356_2024.pdf)
- **AdE on App IO** (Feb 2026):
  - Message types: compliance letters (2.4M scheduled for 2026), trusted-person authorisations and revocations, IBAN registration for refunds, filing reminders, separate-taxation calculations, contact changes, child tax code, intermediary delegations.
  - Over 20M notifications sent via IO in 2025 across more than 30 message types; 14M active IO users in Dec 2025.
  - The messages are often summaries; the full document sits in the cassetto fiscale. The channel is also meant to reduce phishing.
  — [Sky TG24](https://tg24.sky.it/economia/2026/02/17/fisco-agenzia-entrate-app-io-notifiche-novita-2026)
- AdE "Le tue Scadenze": personalised reminders for an approaching rent-contract deadline or an instalment payment — [QuiFinanza](https://quifinanza.it/fisco-tasse/agenzia-delle-entrate-app-io/808313/); [Punto Informatico](https://www.punto-informatico.it/app-io-nuovo-messaggio-agenzia-delle-entrate/)
- PagoPA docs: a payment notice sent as an IO "Premium" message needs no separate reminder, and reminders stop once paid through any channel — [PagoPA KB](https://docs.pagopa.it/kb-enti-messaggi/domande-frequenti/domande-e-risposte-sui-messaggi)
- **730 precompilato 2026**:
  - Viewable from 30 Apr 2026. Sources conflict on when accept, modify and send opened (14, 15 or 20 May).
  - Deadline 30 Sep 2026; one source cites a press release allowing submission until 2 Nov 2026 **[single source, unverified]**.
  - Accepting without changes removes documentary checks on third-party-reported expenses.
  — [CGIL Lazio](https://lazio.cgil.it/2026/04/730-precompilato-2026/); [Fiscal Focus](https://www.fiscal-focus.it/news-24/ore-14-39-730-precompilato-2026-quali-dati-restano-senza-controlli,3,183850); [Finanza e Fisco](https://www.finanzaefisco.com/730-2026-precompilato-al-via-la-consultazione-dal-30-aprile-online-il-portale-informativo-dellagenzia-delle-entrate-dedicato-e-il-calendario-completo-della-campagna-dichiarativa/?print=pdf); [Finanza e Fisco, assistenza](https://www.finanzaefisco.com/precompilata-assistenza-straordinaria-2026/)
- AI for tax: AdE uses AI for risk analysis to pick returns for formal checks (Piano 2026-2028). The AdE director says human intervention is always guaranteed. A free Fondazione Aidr chatbot guides 730 preparation (2025). Wolters Kluwer's Genya Dichiarativi Expert AI is for professionals (Mar 2026). Money.it warns about hallucinations — [ItaliaOggi](https://www.italiaoggi.it/economia-e-politica/opinioni/fisco-e-contribuenti-ci-sara-sempre-piu-ia-scwhs3on); [Edotto](https://edotto.com/articolo/fisco-digitale-ia-e-sicurezza-dei-dati-al-centro-della-strategia-dellagenzia); [Sky TG24 2025](https://tg24.sky.it/economia/2025/04/06/dichiarazione-redditi-2025-intelligenza-artificiale); [Wolters Kluwer](https://www.wolterskluwer.com/it-it/news/wolters-kluwer-launches-genya-dichiarativi-with-embedded-ai); [Money.it](https://www.money.it/come-usare-l-ai-per-fare-la-dichiarazione-dei-redditi)
- **IT-Wallet** (inside App IO):
  - In 2026 it holds three documents: driving licence, tessera sanitaria/TEAM and European Disability Card. It moved from pilot to operational phase in early Aug 2026.
  - Coming by end of 2026: ISEE, diploma and degree, enrolment certificates, ANPR certificates (residence, electoral card, political rights). Later: passport, transport passes, tickets. About 200 document types are planned by 2027.
  - Data is pulled from official sources (INPS, MIM, MUR, ANPR) and has legal validity equal to paper. Some documents need CieID rather than SPID. Documents work offline since IO 3.6.0.
  - Usage figures conflict: "about 5M citizens, 9M uploads" vs ">10M activations, 17M documents".
  — [TuttoAndroid 9 Sep 2026](https://www.tuttoandroid.net/news/2026/09/09/app-io-it-wallet-isee-certificati-anagrafici-in-arrivo-1171717/); [Money.it](https://www.money.it/it-wallet-come-funziona-cosa-contiene-portafoglio-digitale-italiano); [Pillitteri](https://pasqualepillitteri.it/news/711/it-wallet-200-documenti-app-io)
- EU rule: every Member State must provide at least one EU Digital Identity Wallet by **Nov 2026** — [search summary citing EU regulation](https://www.pymnts.com/?p=1376908) **[secondary]**
- **SEND** (PagoPA digital notifications with legal value, e.g. traffic fines):
  - Uses PEC or IO when available and otherwise falls back to paper. IO gives a courtesy notice when an act is deposited.
  - PNRR target was 6,400 bodies by Jun 2026; 1,921 municipalities integrated with PNRR funds (milestone passed).
  - A Mar 2026 Marche regional question flags access problems for vulnerable users.
  — [AgendaDigitale](https://www.agendadigitale.eu/cittadinanza-digitale/send-le-notifiche-della-pa-arrivano-su-io-e-costano-meno/); [Marostica PDF](https://marostica-api.municipiumapp.it/s3/3881/allegati/2026/polizialocale/note_come_funziona_la_notifica_digitale.pdf); [Punto Informatico](https://www.punto-informatico.it/send-obiettivo-pnrr-raggiunto-e-superato/); [Consiglio Marche](https://www.consiglio.marche.it/banche_dati_e_documentazione/atti_di_indirizzo_e_controllo/interrogazioni/pdf/inter193_12.pdf)
- **Bollo auto**: Regione Piemonte has sent IO reminders before the bollo deadline since Feb 2025, plus email via "Memobollo" — [Regione Piemonte](https://www.regione.piemonte.it/web/node/19914). Lombardy digitalises tributi communications with legal value — [Regione Lombardia](https://www.regione.lombardia.it/bollo-auto-e-tributi-regionali/tributi--regione-lombardia-digitalizza-le-comunicazioni-a-valore-legale)
- **Vehicle deadline apps** (private car; not truck-specific):
  - Telepass "Memo" (free; bollo and insurance under Veicoli).
  - ACI Memo / ACI Space.
  - Verifica RCA Italia (free / €3.29 Pro; RCA, bollo, revisione by plate).
  - iTarga Pro (€3.49 for notifications).
  — [Telepass](https://www.telepass.com/it/privati/servizi/memo); [Motor1](https://it.motor1.com/features/458738/bollo-auto-revisione-assicurazione-app-smartphone-migliori/); [Motor1 iTarga](https://it.motor1.com/features/485367/app-itarga-pro-assicurazione-bollo-revisione-auto/)
- **INPS Mobile / MyINPS**: push notifications on the status of applications, SPID/CIE login, estratto conto contributivo viewable and downloadable (new layout since INPS msg 2553 of 2 Sep 2025). Domestic-worker contributions can be paid via INPS Mobile and IO — [ECnews](https://www.ecnews.it/lavoro/imposte-contributi-e-premi/contributi-e-premi/le-funzionalita-dellapp-inps-mobile/); [Fiscal Focus](https://www.fiscal-focus.it/nuovo-estratto-conto-contributivo-inps,3,176087); [Centrofiscale](https://centrofiscale.com/estratto-conto-contributivo-inps-2026-guida/)
- **CUP / FSE 2.0**:
  - FSE 2.0 services include CUP booking, ticket payment and GP choice/revocation, but availability is regional ("potrebbero non essere ancora disponibili").
  - All Regions are required to use FSE 2.0 by 2026.
  - Lombardy: single regional CUP since 13 Apr 2026, online/app booking only for e-prescriptions, base booking without SPID using the e-prescription number and tessera sanitaria.
  - Toscana: CUP Online with move/cancel.
  - Access via SPID/CNS/CIE.
  — [Umbria vademecum](https://insalute.regione.umbria.it/wp-content/uploads/2026/01/Vademecum_cittadini.pdf); [LentePubblica](https://lentepubblica.it/pa-digitale/fascicolo-sanitario-elettronico-2-0/); [MilanoFree](https://www.milanofree.it/milano/cronaca/prenotare-esami-e-visite-in-lombardia-numero-unico-online-e-app.html); [Regione Toscana](https://www.regione.toscana.it/it/-/cup-online)

### Inferences
- The Italian "bureaucracy" domain is now mainly a **notification-ingestion and deadline-tracking problem**. Sources: IO, PEC, SEND, the cassetto fiscale and INPS. Only part of it is a form-filling problem. With no IO API, an assistant must ingest from the parts that are reachable:
  - PEC mailbox (IMAP);
  - cassetto fiscale (new AdE API, if a private individual can actually obtain it);
  - email copies and phone notifications (Android notification listener on the owner's phone);
  - documents the owner forwards.
- Accepting the 730 unchanged has a concrete benefit (no documentary checks on third-party expenses). An assistant should diff the precompilato against the owner's own receipts and expense records, and recommend "accept as is" vs "modify" with the trade-off stated.
- CUP booking is regional and heterogeneous. Per-region adapters would be needed; for Lombardy, the no-SPID booking path is the easiest to automate.
- IT-Wallet already stores the driving licence and tessera sanitaria. An assistant should not duplicate them. It should track expiry dates and point the owner to IO.

### Gaps
- Not verified: whether a private citizen (not an intermediary) can activate the AdE API in practice, which authentication it uses (likely OAuth/PDND or certificates) and its go-live date. The full technical specifications were not read.
- F24 automation (payment via home banking/CBI, F24 web) and PEC provider APIs were not researched in depth.
- No third-party consumer app found that automates Italian tax deadlines end-to-end. Most are CAF/professional software.
- The EUDI Wallet's Italian implementation timeline (IT-Wallet as EUDI) is not confirmed by a primary source.

## 3. Documents (scanning, OCR, classification, expiry extraction, digital IDs)

### Takeaway
The state of the art for a self-hosted personal document vault is **Paperless-ngx plus an LLM sidecar** (paperless-gpt, Paperless-AI). The sidecar does vision OCR, title/tag/correspondent suggestions and custom-field extraction, such as an expiry date. Consumer platforms (Gemini Personal Intelligence, Google Wallet ID pass) can *answer* "when does my passport expire" or store an ID. None was found that proactively *alerts* before expiry.

### Cited Findings
- **paperless-gpt** (icereed): Go service using LLMs and OCR services to suggest titles, tags, correspondents and **custom fields**, with Append/Update/Replace write modes. It has no built-in authentication, so it should not be exposed publicly. Tested with paperless-ngx 2.20.x and the 3.0.0 beta — [GitHub](https://github.com/icereed/paperless-gpt)
- **Paperless-AI** (clusterzx): auto-tagging, correspondent and type assignment, titles, OpenAI or Ollama backends, chat over documents. Users report custom fields often empty and a 120-char field limit in paperless-ngx — [euro-stack](https://euro-stack.com/solutions/paperless-ai); [GitHub discussion](https://github.com/clusterzx/paperless-ai/discussions/464)
- **paperless-aissist**: middleware for Ollama, OpenAI and Grok, with separate triggers for classification, OCR correction and custom fields — [Docker Hub](https://hub.docker.com/r/nyxtronlab/paperless-aissist) **[single source, maturity unverified]**
- **Google Wallet ID pass** (digital passport-based ID) in Italy and Ireland from 21 Oct 2026, gradual rollout, announced 4 Jun 2026 for Spain, Italy, France, Ireland and Estonia. It is for selected digital checks only: not a travel document and no replacement for the physical passport — [Sky TG24](https://tg24.sky.it/tecnologia/2026/06/09/id-pass-google-wallet); [Pillitteri](https://pasqualepillitteri.it/en/news/26401/google-wallet-passport-arrives-italy-id-pass); [QuiFinanza](https://quifinanza.it/innovazione/passaporto-digitale-google-wallet/997397/)
- Apple Wallet Digital ID: only US passport and state licences found. Nothing for Europe in the results — [PYMNTS](https://www.pymnts.com/?p=1376908)
- **Gemini Personal Intelligence**: connects Gmail, Photos, Search and YouTube and answers questions such as "when does my passport expire" from the user's data. It launched first for AI Pro/Ultra in the US. EU availability is conflicting: one report says worldwide, while a Google executive said Europe would come "later this year" with regulators. The Android Auto variant is not in Italy — [Gemini official](https://gemini.google/overview/personalization/); [Thurrott](https://www.thurrott.com/?p=334919); [Android Authority](https://www.androidauthority.com/gemini-personal-intelligence-expansion-3657523/); [QuotidianoMotori](https://www.quotidianomotori.com/automobili/gemini-android-auto-personal-intelligence/)
- Google Photos "Ask Photos" can retrieve details such as voucher expiration dates (2024 item) — [Android Authority](https://androidauthority.com/google-photos-ask-photos-3443283)
- **Garanteasy** (Italy, presented via Esprinet): cloud archive of receipts, manuals, warranties and extensions, with alerts before warranty deadlines. No app install needed — [Esprinet](https://esprinet.com/it/?p=1975253)

### Inferences
- The missing mechanism across products is **expiry extraction plus a proactive reminder**. Paperless sidecars can extract a date into a custom field, but scheduling the reminder is left to the user. Gemini answers only on demand. An owner-specific assistant that closes this loop (extract → calendar → nudge 60/30/7 days before) fills a real gap. Targets: patente, CIE, passport, tessera sanitaria, insurance, warranties, contracts.
- Combining IT-Wallet (official copies) with a local Paperless vault (everything else) avoids custody of state documents while still covering the long tail: utility contracts, payslips (cedolini), CU, medical reports.

### Gaps
- The Paperless-ngx official docs returned 403. Core features (Tesseract OCR, matching algorithms, mail consumption) are well known but were not verified from source here.
- No 2026 independent comparison of OCR accuracy on Italian documents.

## 4. Health and wellbeing (wearables, sleep and fatigue coaching, medication, records, mental health)

### Takeaway
Every major wearable vendor shipped an LLM coach in 2025-2026: Fitbit/Google Gemini coach, Oura Advisor, Whoop Coach, Garmin Active Intelligence, and Samsung's AI Health Assistant (beta). Most are paywalled, many are US- or English-first, and early reviews call them generic. On Android, **Health Connect** is the integration bus. Its FHIR Medical Records API is still experimental. Italy's medical-record backbone is the regional FSE 2.0.

### Cited Findings
- **Fitbit Gemini personal health coach**:
  - Public preview in the US (2025). Expanded in Feb 2026 to the UK, Canada, Australia, NZ and Singapore, including iOS. Later reports say 31 or 37 countries (they conflict).
  - The preview no longer requires Fitbit Premium, but the coach features are paid. Early coverage says English only.
  — [Google blog](https://blog.google/products/fitbit/personal-health-coach-public-preview/?linkId=17468246); [9to5Google](https://9to5google.com/2026/02/10/fitbit-coach-international-preview-ios/); [heise](https://heise.de/-11251771); [the5krunner](https://the5krunner.com/2026/02/12/fitbit-gemini-ai-coach-ios/). Italy is not confirmed.
- **Oura Advisor**: AI coach over sleep, activity and readiness scores, rolled out to all members (Mar 2025), membership required. Oura added a proprietary LLM for women's health in April 2026 — [BusinessWire 2025](https://www.businesswire.com/news/home/20250331565896/en/Oura-Advisor-an-AI-powered-Personal-Health-Companion-Now-Rolling-Out-to-All-Oura-Members); [Oura blog](https://ouraring.com/blog/pl/oura-advisor/)
- **Whoop Coach**: LLM (reported as OpenAI-powered) over strain, recovery and sleep history. Whoop is valued at $10.1B (Mar 2026) — [Wareable](https://www.wareable.com/?p=109925); [eMarketer](https://www.emarketer.com/topics/category/oura)
- **Garmin Connect+**: launched Mar 2025, $6.99/month or $69.99/year. "Active Intelligence" AI insights are in beta; existing features stay free. Early reviews found basic-maths errors, platitudes and incorrect information — [Garmin newsroom](https://www.garmin.com/en-US/newsroom/?p=5556); [TechRadar](https://www.techradar.com/health-fitness/smartwatches/garmins-new-subscription-ai-feature-is-hilariously-bad-so-far)
- **Samsung Health**: Medications feature (Dec 2023) with tiered reminders, watch alerts and Elsevier-licensed drug content. **Bedtime Guidance** picks an optimal bedtime from sleep data. The AI Health Assistant is a US-only beta, physician-validated, with coaching "planned" — [Samsung US newsroom](https://news.samsung.com/us/new-medications-tracking-feature-samsung-health); [Samsung US](https://www.samsung.com/us/samsung-health/); [Fierce Healthcare](https://www.fiercehealthcare.com/ai-and-machine-learning/samsung-launches-beta-version-ai-powered-health-assistant-across-us)
- **Medisafe**: reminders, refill alerts, drug-to-drug interaction warnings (US), caregiver "Medfriend". Mandatory paid subscription reported from 1 Jan 2026 (prices $27.99–$39.99/year vary by source) — [App Store](https://apps.apple.com/app/id573916946); [Pillo blog (competitor)](https://pillo.care/blog/medisafe-no-longer-free-best-free-alternatives)
- **Health Connect Medical Records API**:
  - Experimental, Jetpack 1.1.0-beta02, requires the Android 16 SDK.
  - FHIR R4 4.0.1 / 4.3.0; resources include AllergyIntolerance, Condition, Encounter, Immunization, Medication and lab observations.
  - Single person only; Play policy for medical-records access still being developed.
  — [Android Developers](https://developer.android.com/health-and-fitness/guides/medical-records); [PHR overview](https://developer.android.com/health-and-fitness/guides/personal-health-records/overview)
- **Mental wellbeing**: Headspace **Ebb** (motivational-interviewing companion; voice mode and enhanced memory Dec 2025) explicitly does not replace therapy or give diagnoses. A 2026 JMIR paper on 393,969 users is Headspace-affiliated. Independent clinical evidence for Ebb was not found, and Wysa evidence claims in roundups are unverified — [HLTH](https://hlth.com/insights/news/headspace-updates-ebb-ai-with-voice-mode-and-enhanced-memory-to-deepen-mental-health-support-2025-12-09); [JMIR Formative](https://formative.jmir.org/2026/1/e86904); [Figma/Headspace](https://www.figma.com/blog/headspace-ebb-ai-companion/)
- FSE 2.0 (see section 2): regional, SPID/CNS/CIE login, FHIR-based nationally. CUP booking and ticket payment are planned but uneven — [Umbria vademecum](https://insalute.regione.umbria.it/wp-content/uploads/2026/01/Vademecum_cittadini.pdf)

### Inferences
- The best mechanism is **vendor-agnostic ingestion via Health Connect** (sleep, HR, HRV, steps from Garmin, Samsung, Fitbit or Oura). Coaching runs on the owner's own model with the owner's own schedule context. That beats any single vendor coach, which knows nothing about shift patterns, calendar or finances.
- For a shift-working owner, sleep timing (cf. Samsung Bedtime Guidance) and recovery are the highest-value health features. Medication reminders with escalation (Samsung's tiered approach) and caregiver/escalation contacts are a cheap win.
- Medical records: the FSE has no citizen API. The feasible route is downloading referti PDFs into the document vault. Health Connect FHIR is future-proofing only (experimental).
- Mental wellbeing: the industry pattern is a "companion, not therapy" disclaimer plus crisis escalation. An assistant should copy this guard-rail, not compete clinically.

### Gaps
- Italian availability and language for the Fitbit coach, Samsung AI Health Assistant and Whoop Coach are not confirmed.
- No Italian medication-reminder or pharmacy app (e.g. linked to e-prescription / ricetta dematerializzata) was researched.
- No independent RCT evidence was retrieved for Wysa or Ebb.

## 5. Family and social (relationship CRM, keep-in-touch, birthdays, gifts, shared calendars and lists)

### Takeaway
Personal CRMs (Dex, Clay/Nexus, Monica, Mesh) supply the core mechanism: per-contact "keep in touch every N days" cadences, birthday and life-event reminders, and in Clay's Nexus, AI gift suggestions and meeting prep. Family organisers (Cozi, FamilyWall, Skylight) bring shared calendars and lists, and in 2026 they use **photo-to-calendar AI import** of school flyers and paper schedules.

### Cited Findings
- **Dex**: keep-in-touch Kanban board of who is due for follow-up. Premium $12/month, Professional $20/month (annual). Rated "best overall" by Happenstance — [Happenstance](https://happenstance.ai/guides/best-personal-crm); [Dex guide](https://getdex.com/guides/finding-the-right-personal-crm/) (vendor)
- **Monica** (open source, self-hostable): per-contact reminder intervals. No email, calendar or LinkedIn sync; CalDAV push only; single-user — [Dex review of Monica](https://getdex.com/blog/monica-review/) (competitor-authored)
- **Mesh**: best free plan, 1,000 connections, reminders and life updates — [Happenstance](https://happenstance.ai/guides/best-personal-crm). One directory says clay.earth is "now Mesh" **[single source, unverified]**
- **Clay Nexus** (AI): drafts emails, **suggests gifts**, gives contact insights, queries the network and preps meetings (launched 2023). Pricing reported as Free, Pro $10–20/month — [TechCrunch 2023](https://techcrunch.com/2023/05/16/personal-crm-app-clay-introduces-an-ai-helper-to-help-you-navigate-your-relationships); [toolsforhumans](https://toolsforhumans.ai/ai-tools/clay) **[pricing unverified]**
- **Cozi**: shared calendar, shopping lists, meal planning. Gold about $39/year; **Max** ($79–79.99/year) adds AI Event Import, AI Recipe Creator and AI Meal Planner. One-way calendar sync — [usecarly](https://www.usecarly.com/blog/best-family-organizer-apps/); [heynori](https://heynori.com/blog/family-operations-system/familywall-alternative-family-organizer-apps)
- **FamilyWall**: calendar, tasks, location sharing, messaging, from $4.99/month; no AI input — [heynori](https://heynori.com/blog/family-operations-system/familywall-alternative-family-organizer-apps)
- **Skylight Calendar 2** (Jan 2026): wall display plus app. Snap a photo of paper schedules and events are created — [TechCrunch](https://techcrunch.com/2026/01/07/skylight-debuts-calendar-2-to-keep-your-family-organized)

### Inferences
- The mechanisms to adopt are cadence-based nudges, birthday lead-time reminders with gift ideas drawn from notes, and photo-to-event import. For an owner who is away on the road, the high-value version is **"you've been away N days; call X; Y's birthday in 5 days; order gift Z to arrive by then"**. It combines the CRM, shopping and calendar domains.
- Monica shows that a self-hosted, privacy-first CRM is viable but weak on integrations. An owner-built assistant can be the integration layer (phone call log, WhatsApp or Telegram metadata, calendar).

### Gaps
- No Italian-specific family app found. Italian name-day (onomastico) reminders, a culturally relevant nudge, were not researched.
- No independent (non-vendor) 2026 comparison of personal CRMs.

## 6. Home (management, utilities, maintenance, smart home)

### Takeaway
Italian utilities have a strong public data source: the **ARERA/Acquirente Unico Portale Consumi**, with SPID/CIE login, meter readings and consumption for all one's electricity and gas supplies. Since 1 Oct 2025 users can share that metering data with third parties, and a 2026 renewal is under way. Home maintenance apps use asset inventory, manual lookup and recurring task reminders. Smart home is converging on **Home Assistant**, whose 2026 releases add local-LLM conversation integrations.

### Cited Findings
- **Portale Consumi** (ARERA + Acquirente Unico): lists every electricity and gas supply in the user's name with readings and consumption from the SII. Login via SPID/CIE, readings downloadable — [Punto Informatico](https://www.punto-informatico.it/portale-consumi-luce-gas/); [ARERA comunicato 2019](https://www.arera.it/comunicati-stampa/dettaglio/it/com-stampa/19/190627)
- Since 1 Oct 2025 the user chooses whether and with whom to share metering data, e.g. with a company preparing a personalised offer. ARERA resolution 268/2026/R/com of 23 Jul 2026 starts the renewal of Portale Offerte and Portale Consumi for more integrated data and personalised comparisons — [Segugio](https://tariffe.segugio.it/news-tariffe/luce-e-gas-come-cambiano-portale-offerte-e-portale-consumi-00047753.aspx) **[2026 resolution: single source]**
- **Centriq**: photograph appliances to get manuals, warranties and how-to videos (company claims 400k manuals from 12k brands). Maintenance reminders, e.g. HVAC filter or gutters — [This Old House](https://www.thisoldhouse.com/smart-homes/keep-track-of-home-maintenance-with-the-centriq-home-app); [dealroom](https://app.dealroom.co/companies/centriq_technology)
- **HomeZada**: home budgeting, inventory and maintenance with repeat reminders until done. **Dwellin**: digital home binder (manuals, warranties, service contacts, history) — [This Old House](https://www.thisoldhouse.com/smart-homes/this-home-organization-app-helps-you-tackle-home-repairs); [Dwellin App Store](https://apps.apple.com/us/app/dwellin-home-rewards-care/id1566306121?l=ko)
- **Home Assistant**: Assist natural-language control. Release 2026.8 reportedly ships first-party llama.cpp and LiteLLM conversation integrations; local voice (Whisper + Piper + local LLM via Wyoming) is judged ready for lights, locks and climate, not general knowledge — [home-assistant.io](https://www.home-assistant.io/); [privacysmarthome](https://www.privacysmarthome.com/guides/home-assistant-2026-8-local-ai-voice-ready-replace-cloud-2026/) **[2026.8 details single source]**
- **Alexa+** in Italy: early access since 15 Apr 2026, free during early access, then free with Prime (non-Prime €22.99/month reported). It books on TheFork, understands dialects (Italian adaptation by the Turin R&D centre) and controls existing smart-home devices — [Pillitteri](https://pasqualepillitteri.it/news/932/alexa-plus-italia-guida-assistente-ai-amazon); [Lycamobile](https://www.lycamobile.it/blog/en/alexa-plus-amazon-ai-assistant/); [GadgetBond](https://gadgetbond.com/amazon-alexa-plus-italy-launch/)

### Inferences
- The utility mechanism to build is a monthly pull or export of Portale Consumi data (SPID-gated, so probably manual export plus parsing), anomaly detection on consumption, and a comparison against Portale Offerte. This is an Italian-only advantage that general assistants lack.
- Maintenance should reuse the document vault: appliance purchase → warranty end date plus maintenance cadence (boiler check, caldaia/"bollino" inspection, filter changes) → reminders.
- For a software-building owner, Home Assistant is the natural smart-home back end. The assistant should talk to it via its API rather than re-implement device control.

### Gaps
- Italian boiler maintenance obligations (libretto d'impianto, controllo fumi) and condominium management apps were not researched.
- Bill-comparison services (Facile.it, SOStariffe, Segugio) and their switching automation were not researched.
- Home Assistant 2026.9/2026.10 details are from secondary sources and conflict.

## 7. Shopping (price tracking, auto-reorder, returns and warranty)

### Takeaway
Price tracking is mature: Keepa and CamelCamelCamel both support Amazon.it. **Agentic checkout** (Google, Nov 2025; "Universal Cart" 2026) watches prices and can buy within a budget, but it is US-only. Warranty and receipt tracking in Italy is served by niche services (Garanteasy). No consumer app was found that unifies receipts, warranties, returns and order tracking.

### Cited Findings
- **CamelCamelCamel**: free, supports Amazon IT among other locales, alert when the price drops below a target. **Keepa**: free charts; paid (€19/month) adds price alerts, sales rank, stock tracking and API — [Thunderbit IT](https://thunderbit.com/it/blog/best-online-price-tracker-tools); [Techbook](https://www.techbook.de/easylife/camelcamelcamel-amazon)
- **Google agentic checkout** (13 Nov 2025, US): track a price, get notified when it falls within budget, then buy automatically or after confirmation (sources conflict). Launch merchants were Wayfair, Chewy, Quince and some Shopify stores; an AI also calls local stores. Gemini app shopping is US-only, 18+ — [TechCrunch](https://techcrunch.com/2025/11/13/google-expands-ai-shopping-with-conversational-search-agentic-checkout-and-an-ai-that-calls-stores-for-you); [MediaPost](https://www.mediapost.com/publications/article/410659/google-launches-shopping-ai-agents-that-browse-ca.html); [SEJ](https://www.searchenginejournal.com/google-adds-ai-shopping-tools-across-search-gemini/560800/)
- **Universal Cart** (I/O 2026, US): price history, price-drop and restock watching, checkout via Google Pay or the merchant site — [letsdatascience](https://letsdatascience.com/news/google-rolls-out-universal-cart-in-us-811757d4) **[secondary]**
- **Garanteasy**: warranty archive with deadline alerts (see section 3) — [Esprinet](https://esprinet.com/it/?p=1975253). **Categorizr**: receipt scanner with serial numbers and warranty info (English) — [mwm.ai](https://mwm.ai/it/apps/categorizr-receipt-scanner/1455290524)
- Alexa+ Italy books restaurants via TheFork in one conversational flow — [Lycamobile](https://www.lycamobile.it/blog/en/alexa-plus-amazon-ai-assistant/)

### Inferences
- Missing in Italy: a **purchase ledger** built from order-confirmation emails. It would hold item, price, seller, the 14-day EU withdrawal deadline, the 2-year legal guarantee (garanzia legale) end date and the courier tracking number. It would also trigger price-drop and return-window reminders. All the data is already in the owner's mailbox, and a mail parser plus the document vault can build it.
- Auto-reorder of consumables is best done by predicting depletion from purchase history and asking first, given that agentic checkout is not available in Italy.

### Gaps
- Amazon.it "Iscriviti e risparmia" (Subscribe & Save) details, Italian comparators (Trovaprezzi, Idealo IT) and parcel trackers (e.g. Parcel, 17TRACK) were not researched.
- The legal deadlines above (14-day withdrawal, 2-year guarantee) are from general knowledge of EU/Italian consumer law and were **not verified with a source in this session**.

## 8. Legal and consumer rights (contract review, disputes, claims)

### Takeaway
"AI lawyer" consumer claims are discredited after the FTC's DoNotPay order: $193k, plus a ban on claiming lawyer-equivalence without evidence. The EU ODR platform closed on **20 Jul 2025**. In Italy the working channels are sectoral ADR bodies (conciliazione paritetica, regulator conciliation services), ECC-Net Italia for cross-border cases, and commission-based claim agencies for flights (AirHelp 35%). Consumer contract-review apps exist but are unverified marketing.

### Cited Findings
- **DoNotPay**: FTC complaint Sep 2024, order finalised early 2025 by a 5-0 vote. $193,000 payment, customer notices, and no advertising as equivalent to a human lawyer without evidence. The FTC said there was no testing that the bot performed at lawyer level. It was part of "Operation AI Comply"; the company rebranded as an "AI consumer champion" — [ABA Journal](https://www.abajournal.com/news/article/robot-lawyer-website-donotpay-settles-ftc-claims-it-couldnt-deliver-on-promises); [Public Citizen](https://clpblog.citizen.org/ftc-settles-with-ai-lawyer-donotpay/); [FTC](https://www.ftc.gov/node/86371)
- **EU ODR platform**: under Regulation (EU) 2024/3228 (in force 19 Jan 2025), no new complaints after 20 Mar 2025 and permanent closure with data deletion on 20 Jul 2025 — [CMS](https://cms.law/en/svk/legal-updates/the-odr-platform-is-closing-what-businesses-need-to-know); [iubenda](https://www.iubenda.com/en/blog/discontinuation-of-the-european-online-dispute-resolution-odr-platform/); [ECC Finland](https://www.ecc.fi/en/current/press-releases/the-european-online-dispute-resolution-odr-platform-will-be-discontinued-as-of-20-july-2025/)
- **Italian ADR**:
  - D.Lgs. 130/2015 transposes the ADR Directive 2013/11/EU.
  - Conciliazione paritetica is free for the consumer, apart from any consumer-association membership.
  - It is available if there is no reply, or an unsatisfactory one, within 30 days of a complaint.
  - Sector bodies are listed by each authority, e.g. Trenitalia's body with ART.
  — [MIMIT](https://www.mimit.gov.it/it/sceglilalternativa/strumenti/negoziazione-paritetica); [Trenitalia](https://www.trenitalia.com/it/informazioni/la-procedura-di-conciliazione.html); [Ticketone/Netcomm](https://www.ticketone.it/campaign/it/conciliazione-paritetica)
- **ECC-Net Italia**: free help with disputes against traders in the EU, UK, Norway and Iceland, and access to ADR — [ECC-Net Italia PDF](https://ecc-netitalia.it/wp-content/uploads/pdf_pubblicazioni/I-tuoi-diritti-di-consumatore-violati.pdf)
- **Flight claims**: EU261 compensation of €250–600 by distance. AirHelp takes a 35% commission on success; AirHelp+ (€39.99/year, bought before the disruption) waives it. A 2-year limit in Italy is reported **[secondary]** — [AirHelp IT guide](https://img.airhelp.com/passenger-rights-guide/2025/IT.pdf); [TheFlightClub](https://www.theflightclub.it/2025/06/volo-ritardo-cancellato-assistenza-legale-gratuita-airhelp-rimborsoitalia/amp/)
- **Consumer contract-review apps** (Sign Wise, LegalAI, Lease Check, ContractReview, Pact): clause risk flags, plain-language explanations, redline DOCX. They are vendor claims with no independent accuracy tests. The review must know the user's side (tenant or landlord), and hallucination is a stated concern — [Sign Wise App Store](https://apps.apple.com/app/id6759932515); [happycapy](https://happycapy.ai/tools/ai-contract-review); [Lucio](https://www.lucioai.com/blog/ai-contract-review-law-firms-2026)

### Inferences
- The defensible design is a **"consumer-rights clerk"**, not a lawyer. It tracks the complaint, starts the 30-day clock, drafts the reclamo (letter or PEC), and routes to the correct ADR body or ECC-Net when the clock runs out. It also prepares an EU261 claim directly, avoiding the 35% commission. The DoNotPay order is the boundary on marketing claims.
- Contract review is useful as a first pass on rental, energy, telco, insurance and employment contracts if it is grounded in the actual text with quoted clauses. It should not be presented as legal advice.

### Gaps
- Not covered: AGCOM ConciliaWeb (telco), the ARERA Servizio Conciliazione (energy), ABF (Arbitro Bancario Finanziario) and the IVASS arbitrator for insurance. These are the main Italian regulator channels and are worth a dedicated search.
- Italian legal-AI products for consumers (as opposed to law-firm tools) were not found.

## 9. Learning, career and personal growth

### Takeaway
Language learning has a strong AI-conversation layer: Duolingo Max Video Call and Roleplay, including Italian among the learnable languages. Spaced repetition has an evidence-backed scheduler (Anki's FSRS). Career coaching is mostly LinkedIn Premium's AI coach. For a software-building owner, FSRS-scheduled review of anything (vocabulary, regulations, tech notes) is the most reusable mechanism.

### Cited Findings
- **Duolingo Max**: Video Call with the AI character Lily, and Roleplay. Video Call reached Android in Jan 2025 for learners of English, Spanish, French, German, Portuguese and Italian — [Duolingo IR](https://investors.duolingo.com/news-releases/news-release-details/duolingo-launches-ai-powered-video-call-android); [Duolingo blog](https://blog.duolingo.com/duolingo-max). "Explain My Answer" is free for all users from Jan 2026 — [nibble-app](https://nibble-app.com/blog/is-duolingo-max-worth-it) **[secondary]**
- **Anki FSRS**:
  - Default scheduler option since Anki 23.10 (2023).
  - FSRS-6 (late 2025) was trained on about 700M reviews from about 20k users.
  - It reportedly needs 20–30% fewer reviews than SM-2 at 90% retention.
  — [Migaku](https://migaku.com/blog/language-fun/spaced-repetition-in-2026-what-actually-works-for-language-learners) **[figures secondary]**
- **LinkedIn AI**: natural-language job search, "Am I a good fit?", resume and cover-letter drafting. The Career Coach requires Premium Career; rollout by country is uneven — [Engadget](https://engadget.com/linkedins-ai-job-coach-can-write-your-cover-letters-and-edit-your-resume-130033553.html); [itsourcecode](https://itsourcecode.com/linkedin/linkedin-ai-job-search-career-coach/) **[tier detail unverified]**

### Inferences
- An assistant can embed an FSRS scheduler (open-source algorithm) for any learning goal. Audio-first learning (podcast-style reviews, voice conversation practice) fits an owner who spends long hours where screens are unusable. This is an inference, not researched.
- Career and growth for an owner who is both a driver and a builder could include tracking certification and licence renewals (outside this note's scope) and a portfolio or skills log for software work.

### Gaps
- Teal, Italian job platforms (InfoJobs, Indeed IT), formal course platforms and Italian public training (e.g. GOL, fondi interprofessionali) were not researched.
- The Duolingo Video Call tier structure in 2026 is uncertain.

## 10. Where general assistants (ChatGPT, Gemini, Alexa+, Siri) are still weak, and where specialised apps win

### Takeaway
In 2026, general assistants are good at conversation and on-demand retrieval over connected data. They are weak at:
1. Reliable proactive action: Alexa+ reliability complaints; Siri's personal-context features slipped to iOS 27.
2. EU and Italian availability: Gemini Personal Intelligence, Google agentic checkout and Samsung's AI coach are US-first.
3. Writing to regulated systems: banking, Italian PA, health records.
4. Domain correctness: Garmin AI errors, the DoNotPay order, tax hallucination warnings.

Specialised apps win where they own the data rail: the bank (Revolut AIR), the state (IO/SEND/AdE), the wearable sensors, or a curated database (Centriq manuals, Elsevier drug data).

### Cited Findings
- **Alexa+**:
  - Reviews in 2025-2026 report basic commands failing (alarms), smart-home sync problems, hallucinations and upsells to Amazon services.
  - Evidence is reviewer and podcast anecdotes, not a systematic study.
  — [9to5Mac](https://9to5mac.com/2025/08/09/alexa-plus-launch-bugs-delays-siri-comparison/); [Pogue](https://pogueman.substack.com/p/alexa-is-a-buggy-embarrassment); [BGR](https://bgr.com/2199927/weirdest-alexa-habits-users-encountered/)
- **Siri**: the Gemini-backed personal-context Siri expected in iOS 26.4 slipped. The 26.4 beta (17 Feb 2026) shipped without it, and Apple showed Siri AI at WWDC (8 Jun 2026) for iOS 27. Apple keeps its own models for personal context and privacy-sensitive operations, with Gemini for language — [iGeeksBlog](https://www.igeeksblog.com/apple-delays-gemini-powered-siri-features-ios-26-4-ios-27/); [tech-insider](https://tech-insider.org/ca/apple-siri-ai-google-gemini-2026/) **[secondary]**; Italy availability not found.
- **ChatGPT Pulse**:
  - Proactive overnight briefing from chats, memory and optional Gmail/Calendar connectors. Started as a Pro mobile preview.
  - Native connectors mostly read and search; acting needs custom MCP connectors.
  - App Directory renamed Plugin Directory in Jul 2026.
  — [YourStory](https://yourstory.com/ai-story/openai-chatgpt-pulse-pro-daily-briefings); [dragapp](https://www.dragapp.com/blog/best-chatgpt-plugins-and-connectors/) **[secondary]**; EU availability not found.
- **Gemini Personal Intelligence**: US first for paid tiers; Europe "later" pending regulators (conflicting reports) — [Android Authority](https://www.androidauthority.com/gemini-personal-intelligence-expansion-3657523/); [PYMNTS](https://www.pymnts.com/google/2026/google-enables-ai-assistant-gemini-to-draw-information-from-emails-and-photos/)
- **Alexa+ Italy strengths**: TheFork booking, dialect understanding, smart-home control — [Lycamobile](https://www.lycamobile.it/blog/en/alexa-plus-amazon-ai-assistant/)
- **Garmin AI** early insights were "basic maths, generic platitudes, outright incorrect information" — [TechRadar](https://www.techradar.com/health-fitness/smartwatches/garmins-new-subscription-ai-feature-is-hilariously-bad-so-far)
- **Revolut AIR** acts inside the bank's own data and controls (cards, subscriptions), which a general assistant cannot do — [Revolut](https://www.revolut.com/news/revolut_enters_new_era_of_money_intelligence_with_launch_of_ai_assistant/)
- Personal-data features in general assistants are US- or EU-delayed. Examples: Gemini Personal Intelligence via Android Auto "in Italia non arriva", and agentic checkout is US-only — [QuotidianoMotori](https://www.quotidianomotori.com/automobili/gemini-android-auto-personal-intelligence/); [TechCrunch](https://techcrunch.com/2025/11/13/google-expands-ai-shopping-with-conversational-search-agentic-checkout-and-an-ai-that-calls-stores-for-you)

### Inferences
- **Domain coverage map for gap-spotting.** For each domain: what general assistants cover, the specialised leader and its mechanism, and the Italy-specific opportunity.

| Domain | General assistants | Specialised leader (mechanism) | Italy-specific opportunity |
|---|---|---|---|
| Finance | Read-only Q&A if data is pasted | Revolut AIR (in-bank agent), Emma (PSD2 + recurring detection) | Multi-bank PSD2 aggregation + Satispay/pagoPA hand-off |
| Tax / PA | None (no IO API) | App IO (push), AdE API 2026, SEND | PEC + cassetto fiscale ingestion; 730 diff vs receipts |
| Documents | Gemini on-demand Q&A | Paperless-ngx + LLM sidecar (extraction) | Expiry → proactive reminder loop; IT-Wallet awareness |
| Health | Generic advice | Wearable coaches, Health Connect | Shift-aware sleep coaching; FSE PDF ingestion; regional CUP |
| Family / social | Calendar reminders | Dex / Clay cadences, Cozi / Skylight photo import | Away-from-home "call X" nudges; onomastici |
| Home | Alexa+ device control | Home Assistant, Centriq, Portale Consumi | ARERA consumption anomalies; boiler and maintenance calendar |
| Shopping | US-only agentic checkout | Keepa / CamelCamelCamel, Garanteasy | Email-derived purchase ledger with return and guarantee deadlines |
| Legal / consumer | Generic drafting (risky) | AirHelp (commission), contract-review apps | 30-day complaint clock → ADR / ECC-Net routing; DIY EU261 |
| Learning | Conversation practice | Duolingo Max, Anki FSRS | FSRS for any topic; audio-first sessions |

- Domains a team might **not yet have designed**:
  - Consumer-rights clerk (complaint clocks, ADR routing).
  - Purchase ledger (returns, guarantees, price drops).
  - Utility consumption via ARERA.
  - Home maintenance calendar.
  - Relationship-cadence CRM with gift lead time.
  - Document-expiry loop.
  - SEND/PEC legal-notice ingestion: legal deadlines start on delivery, so a missed notification has a cost.
  - Mental-wellbeing companion with crisis-escalation guard-rails.
  - Learning with FSRS.

### Gaps
- No systematic benchmark comparing general assistants on Italian-life tasks was found. The evidence is review anecdotes.
- EU availability of ChatGPT Pulse and connectors, Siri AI in Italian, and Gemini Personal Intelligence in Italy remains unconfirmed as of Nov 2026.
- Travel and mobility for personal life (non-truck), insurance management (RC, home, health policies), pensions planning, pets, and civic duties (voting, ANPR changes) are domains **not researched** in this note and may deserve separate coverage.
