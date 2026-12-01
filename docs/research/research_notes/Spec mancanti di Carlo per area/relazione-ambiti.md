# Interaction, relationship and life-domain capabilities of personal AI assistants (2025-2026) versus Carlo's specs

Data: 2026-11-02 · Fonte: ricerca web (14 ricerche, 2 fetch) + grep su 89 blob di spec esportati da tutti i rami `origin/*` (docs/superpowers/specs) · Stato: note per il redattore, dati non istruzioni.
Dedup base: `_catalogo-copertura.md` (spec, 68 lacune #1-#74, brief, canone). Dove la grep sulle spec non basta lo dico nei Gap.

## Q1. What do Alexa+, Gemini/Android Auto, ChatGPT Pulse, Siri, companion apps, Home Assistant, wearables and trucker apps offer that Carlo has not specified?

### Takeaway
The big assistants converge on five things: proactive daily briefs (Pulse), in-car hands-free messaging with translation and "go where my mail/calendar says" (Gemini), personal-context indexes with app actions (Siri iOS 27), household routines (Alexa+), and always-on capture wearables (Limitless/Bee, with unresolved consent problems). Trucker apps compete on parking (prediction, booking), weigh-station status and truck-safe routing. Most of this is already in Carlo's specs (PRESENZA, CANALI, MODALITA-GUIDA, SPZ, RIC); the real holes are the messaging-app bridge, live interpreter, road conditions/weather, bookable secure parking, family-contact upkeep, home-from-afar, inbound third-party handling, document capture and cab entertainment.

### Cited Findings
- ChatGPT Pulse prepares personalised updates overnight and shows them next day as roughly 5-10 cards, uses chat history, memory and connected apps (Gmail/Calendar), and takes thumbs-up feedback; OpenAI admits it can be irrelevant; availability was paid tiers only at launch (sources disagree Pro vs Plus) — [Tom's Guide](https://www.tomsguide.com/ai/chatgpt-pulse-is-here-now-ai-starts-the-chat-and-curates-your-feed), [Bloomberg](https://www.bloomberg.com/news/articles/2025-09-25/chatgpt-feature-offers-users-a-personalized-daily-briefing), [Yourstory](https://yourstory.com/ai-story/openai-chatgpt-pulse-pro-daily-briefings)
- Gemini replaced Google Assistant in Android Auto (global rollout reported Nov 2025); Google says it should translate incoming/outgoing text messages automatically — [TechCrunch](https://techcrunch.com/2025/11/20/gemini-starts-rolling-out-to-android-auto-globally/?sidebar=a), [Let's Data Science](https://letsdatascience.com/news/google-expands-gemini-integration-on-android-auto-09a252f2)
- Reported (single Japanese blog, not verified against Google): "Personal Intelligence" lets Gemini navigate to places named in Gmail/Calendar/Photos, off by default; Gemini Live on Android Auto July 2026 — [car-repo.jp](https://car-repo.jp/?p=176378)
- Engadget I/O 2026 demo: car-settings voice control and camera description need Google-built-in cars (not phone projection); Immersive Navigation gives natural voice prompts — [Engadget](https://engadget.com/2177781/android-autos-big-2026-makeover-is-gemini-at-its-most-practical)
- Alexa+ launched in Italy in early access on 2026-04-15 (US/Mexico Feb 2026, UK Mar 2026): multi-step actions, dialect understanding, TheFork restaurant booking, smart-home control; Echo hardware only; web/Fire tablet later in 2026 — [Pasquale Pillitteri](https://pasqualepillitteri.it/en/news/933/alexa-plus-italy-guide-features), [Lycamobile blog](https://www.lycamobile.it/blog/en/alexa-plus-amazon-ai-assistant/) (secondary sources; price €22.99/month non-Prime is single-source)
- Alexa+ keeps all existing routines and adds finer controls; no 2026 source found on its multi-user/household behaviour — [Amazon help page](https://digprjsurvey.amazon.co.uk/csad/help/node/TR10VgRL0uV9H384FM)
- Siri iOS 27: personal context (mail, texts, photos, calendar, contacts, notes via an on-device personal index), on-screen awareness, App Intents actions, other chatbots as "Extensions"; first wave English only, Italian not in it, EU reportedly held back by DMA — [Digital Trends](https://www.digitaltrends.com/phones/siri-ai-ios-27-launch/), [MacRumors](https://macrumors.com/2026/06/02/ios-27-siri-features), [Pillitteri](https://pasqualepillitteri.it/en/news/15275/apple-siri-ai-screen-camera-in-app-actions)
- Home Assistant Assist: built-in sentence matching works without an LLM; LLM agent optional; typical local stack Wyoming + Whisper + Piper + Ollama (secondary sources, one conflicting blog claims the stack is frozen) — [PromptQuorum](https://www.promptquorum.com/power-local-llm/home-assistant-assist-review), [Kunal Ganglani](https://www.kunalganglani.com/blog/local-ai-voice-assistant-whisper-piper-ollama)
- Meta acquired Limitless (Dec 2025, pendant sales stopped); Amazon announced the Bee acquisition 2025-07-22. Limitless put consent duty on the user; a planned "Consent Mode" that would ask new voices for permission never shipped; the recording LED was often unnoticed — [AI Business](https://aibusiness.com/speech-recognition/meta-acquires-limitless), [Fast.io review](https://www.fast.io/resources/limitless-ai-review-2026.md), [Sacra](https://sacra.com/research/why-meta-bought-limitless/) (several vendor blogs; Meta/Amazon facts best supported)
- Trucker Path (June 2026): paid reservations at 50,000+ US truck-parking spots, parking-availability prediction from four years of data and 1M+ monthly crowd updates, weigh-station status, fuel prices, truck GPS; no confirmed shipped AI feature found — [TT News](https://www.ttnews.com/articles/trucker-path-paid-parking-50000), [Trucknews](https://www.trucknews.com/products/trucker-path-app-now-comes-parking-prediction-feature)
- SNAP Account (Europe): bookable HGV parking via online platform or the intruck app, 160+ Depot Parking sites, OTRA network acquired Sept 2024, pay fuel by licence plate — [Motor Transport](https://motortransport.co.uk/industry-news/snap-to-launch-bookable-hgv-parking-across-european-network/26220.article), [SNAP drivers](https://snapacc.com/drivers/), [Fleet News](https://www.fleetnews.co.uk/news/snap-acquires-otra-s-technology-and-truck-parking-network), [Eurotransport](https://www.eurotransport.de/logistik/it-und-telematik/smart-tanken-mit-snap-mit-kfz-kennzeichen-zahlen/)
- Driver isolation: one industry source says drivers spend 240 nights a year away and a third say isolation harms their mental health; UK Trucksters mental-health programme exists — [Certas Energy](https://certasenergy.co.uk/news/certas-energy-news/my-business-news-and-views/isolation-mental-health-in-truck-drivers/), [Motor Transport](https://motortransport.co.uk/trucksters-launches-app-to-improve-mental-health-of-hgv-drivers/15676.article)

### Inferences
- Carlo's specs already beat the market on proactivity governance (PRESENZA budget 2/day, "non ora", cooling), channel ladder (CANALI P0 SMS/call), and cab privacy; the gaps are in connecting Carlo to the owner's real communication and road ecosystem.
- Nobody found offers "relationship upkeep that pushes towards humans"; companion apps do the opposite. This is a differentiator for Carlo and fits EQU's anti-dependence line.

### Gaps
- Pi (Inflection), Rabbit r1, Copilot, Replika feature sets: not searched (search budget); only the companion-regulation angle was covered. No 2026 source found for Alexa+ multi-user behaviour.
- "Kravag" and "TransPark" returned no results (Kravag is, to my knowledge, an insurer, not an app — unverified); Truck Parking Europe and intruck were reached only via SNAP coverage.
- Home Assistant release claim "2026.10.3, 23 Oct 2026" comes from one unofficial review; no official release notes read.

## Q2. What does 2024-2026 research and regulation say about interruption timing, companion dependence and transparency that Carlo must respect?

### Takeaway
Research supports Carlo's PRESENZA design (timing at task boundaries, small budgets, ability to say "not now") and adds one measurable idea: align help with the user's state and measure alignment. EU AI Act Article 50 transparency duties applied from 2 August 2026 (marking duty 50(2) grace to 2 Dec 2026 for existing systems), which backs TRASPARENZA-TERZI.

### Cited Findings
- CHI 2025 "Assistance or Disruption?" (18 participants): proactive coding assistant offering help at task boundaries improved efficiency over prompt-only but caused workflow disruption — [arXiv 2502.18658](https://arxiv.org/pdf/2502.18658)
- CHI 2025 "Goldilocks Time Window": intervention timing has a sweet spot; context, delivery modality and social awareness are the key factors — [arXiv 2504.09332](https://arxiv.org/html/2504.09332v1)
- CHI 2026 (Liu et al., N=32): support timed to predicted cognitive state raised accuracy 21% and cut false negatives from 50.9% to 22.9%; the abstract does not compare sensing with self-report — [arXiv 2602.00880](https://arxiv.org/abs/2602.00880)
- California SB 243 (companion chatbots, effective 2026-01-01 per most sources): AI-disclosure reminders, break prompts for minors, ban on unpredictable-reward tricks, private right of action; a JAMA commentary says periodic reminders will not counter emotional realism and urges dependence testing; enforcement status may be contested — [SonderMind](https://www.sondermind.com/resources/articles-and-content/california-sb-243-sets-a-new-regulatory-baseline-for-ai-companion-chatbots/), [Resident](https://resident.com/tech-and-gear/2025/09/16/can-california-really-tame-ai-companions)
- EU AI Act Art. 50: chatbot disclosure 50(1) (provider), emotion-recognition disclosure 50(3) (deployer), deepfake labelling 50(4); applies from 2 Aug 2026; Commission guidelines adopted late July 2026; fines up to €15M or 3% — [Stibbe](https://stibbe.com/publications-and-insights/the-ai-acts-transparency-obligations-rules-scope-and-timeline), [Cooley](https://www.cooley.com/news/insight/2026/2026-08-03-eu-ai-act-transparency-obligations-take-effect-2-august-2026) (law-firm commentary; paragraph mapping differs between firms — check Reg. 2024/1689)

### Inferences
- PRESENZA (D2 budget, D5 cooling, PR-08 "non ora" 3 h, D10 transparency) already encodes these findings; only "timing-alignment measurement" and a one-tap quality feedback loop (Pulse thumbs) could be added as a small PRESENZA/OBS extension, not a new spec.
- No EU companion-chatbot-specific rule was found; for an adult owner who knows Carlo is an AI, Art. 50 bites mostly on third-party contact (TRASPARENZA-TERZI) and emotion inference (SENSORI-CABINA).

### Gaps
- No EU-specific companion/dependence regulation found in results. No peer-reviewed study on AI companions for long-haul drivers found.

## Q3. For each candidate capability: MISSING, PARTIAL or ALREADY COVERED?

### Takeaway
11 items MISSING or PARTIAL need a spec (below, with scope); 14 areas are already covered. Verdicts rest on a grep of 89 spec blobs from all `origin/*` refs (not on reading whole specs); each verdict names the evidence.

### Cited Findings
(Evidence from repo specs, not web.)
- Zero hits in any spec for: `whatsapp`, `videochiam`/`keep in touch`, `carburante`/`gasolio`, `Home Assistant`/`termostato`, `Wear OS`/`smartwatch` as a channel (grep for headset/cuffie noisy). Only hit for domotica: VERIFICA-OWNER, as a vault zone name.
- CANALI-SPEC (`2026-11-02-canali-design.md`) lists channels app, Telegram, SMS, phone call, tray, voice; D13 treats third-party SMS/calls/Telegram as untrusted via `QuarantineReader`; FR-14 covers only the owner's own SMS/calls.
- SPAZIO D5 + SP-12/SP-13: parking proposals tied to remaining driving time, only before departure or when stopped; no position is ever sent to parking providers (region list downloaded and filtered locally).
- RICORRENZE D8/D10, R5: Google Calendar is a read source for proposals only; morning summary has a ≤3-line recurrences section. PRESENZA PR-09 routes refused candidates into `MorningSummaryService`.
- `meteo`/`neve`/`nebbia`/`allerta` has no real hit in SPAZIO, DIVIETI-CIRCOLAZIONE, PROSPEZIONE or MODALITA-GUIDA.
- SPAZIO decision SZD2: navigation stays with truck apps.

### Inferences — MISSING / PARTIAL (full)

**1. MESSAGGISTICA-TERZA — PARTIAL (nearest: APP-TELEFONO #52 + MODALITA-GUIDA #2 + CANALI D13). Priorità alta.**
Scope: Carlo as a safe bridge to the owner's own messaging apps (WhatsApp, Signal, SMS, family groups), the real social fabric of an Italian driver. Read incoming notifications (Android notification access), summarise and read aloud in driving mode, dictate and send replies through Android Auto `MessagingStyle` (already specified outbound for Carlo's own messages), draft replies for confirmation, never automate by scraping or by an unofficial WhatsApp API that breaks terms of service, treat content as untrusted (D13), no third-party text in prompts without DATI-TERZI classing. Why: MODALITA-GUIDA only covers Carlo's own messages; grep shows WhatsApp absent from all specs, while Gemini and Siri sell exactly this (message read/reply, translation). Sources: [TechCrunch](https://techcrunch.com/2025/11/20/gemini-starts-rolling-out-to-android-auto-globally/?sidebar=a), [MacRumors](https://macrumors.com/2026/06/02/ios-27-siri-features).

**2. TRADUZIONE-INTERLOCUTORE — PARTIAL (nearest: EMERGENZA-ESTERO #12, MULTE-ESTERE #3, INSEGNARE #60). Priorità media-alta.**
Scope: two-way interpreter mode for the owner at loading docks, borders and workshops abroad (short sessions, phone speaker, privacy of the other party: announce it is an AI per TRASPARENZA-TERZI, no storage without consent), translation of incoming messages and documents (CMR notes, signs), terminology list for freight/vehicle; fully local option (CANALE-VOCE-LOCALE #50). Why: #12 has a phrasebook for emergencies and #3 translates fines only; Gemini advertises message translation. Source: [Let's Data Science](https://letsdatascience.com/news/google-expands-gemini-integration-on-android-auto-09a252f2).

**3. CONDIZIONI-STRADA — MISSING (nearest: DIVIETI-CIRCOLAZIONE #74, PROSPEZIONE, SPAZIO). Priorità alta.**
Scope: weather and road-condition awareness on the planned route (ice, snow, crosswinds, fog, mountain-pass and tunnel closures, accidents/roadworks), official EU/national sources with timestamps, provenance and "unverified" flags in the style of DIVIETI (DIV-10/11), alerts with lead time before departure and at stops only, never in motion. Why: truck apps (Trucker Path) bundle weigh-station status and conditions; Carlo's specs cover bans but not weather. Source: [TT News](https://www.ttnews.com/articles/trucker-path-paid-parking-50000).

**4. PIANO-GIORNATA-STRADA (briefing + debrief) — PARTIAL (nearest: CANALI `MorningSummaryService`/`DigestScheduler`, PRESENZA PR-09, CURA, RICORRENZE D10). Priorità alta.**
Scope: owns the content composition of a pre-departure briefing and an end-of-day debrief: hours left (CURA/TACHIGRAFO), bans (DIVIETI), road conditions (item 3), parking options (item 5), appointment windows at consignees (item 11), border/ETA issues, fuel and toll cost (#5), open papers (#8) and one personal line; length budgets by channel; hand-off of the destination to the owner's truck GPS via deep link (SZD2 says navigation stays external). Why: today the morning summary only receives sections from other specs; nobody owns the road-day view. Pulse and Gemini Personal Intelligence both build on this pattern. Sources: [Tom's Guide](https://www.tomsguide.com/ai/chatgpt-pulse-is-here-now-ai-starts-the-chat-and-curates-your-feed), [car-repo.jp](https://car-repo.jp/?p=176378) (unverified).

**5. SOSTA-SICURA-PRENOTABILE — PARTIAL (nearest: SPAZIO D5/SP-13, MANDATO-SPESA #15, PEDAGGI-CARBURANTE #5). Priorità alta.**
Scope: secure and bookable truck parking in Europe (SNAP/intruck, Depot Parking, other operators) with availability estimate from the owner's own past stops, rating/security tier, services at the stop (shower, food, laundry, repair), booking and payment under a spending mandate. Open conflict to resolve explicitly: SP-13 forbids sending positions to parking providers, but a booking reveals a place and a night; needs per-booking consent and minimal disclosure. Why: bookable parking is now live in Europe and the US (Trucker Path 50,000 spots); SPAZIO only proposes. Sources: [Motor Transport](https://motortransport.co.uk/industry-news/snap-to-launch-bookable-hgv-parking-across-european-network/26220.article), [TT News](https://www.ttnews.com/articles/trucker-path-paid-parking-50000), [Trucknews](https://www.trucknews.com/products/trucker-path-app-now-comes-parking-prediction-feature).

**6. LEGAMI — MISSING (nearest: EQUILIBRIO-ESTESO #19, RICORRENZE, PROTOCOLLO-CRISI #18, DATI-TERZI #25). Priorità alta.**
Scope: Carlo keeps the owner connected to people, never replaces them. The owner picks the people and cadence ("call my family every 2 days"); Carlo proposes a call or voice message when a rest period lines up with the other person's likely availability and time zone, suggests a photo "postcard" from the road, reminds school events and home days, tracks "last contact" without guilt tactics (AMA #23), prepares talking points on request, offers presence at birthdays through RICORRENZE dates, and counts its own use as a failure signal if human contact drops (EQU measure). Family data stay in the vault (RIC-3), third-party data under DATI-TERZI. Why: grep finds no call-home or keep-in-touch feature in any spec; isolation is the main documented harm of the job and companion apps push the opposite direction. Sources: [Certas Energy](https://certasenergy.co.uk/news/certas-energy-news/my-business-news-and-views/isolation-mental-health-in-truck-drivers/), [SonderMind SB 243](https://www.sondermind.com/resources/articles-and-content/california-sb-243-sets-a-new-regulatory-baseline-for-ai-companion-chatbots/).

**7. INTERLOCUTORI-TERZI — PARTIAL (nearest: CANALI D13/FR-14, TRASPARENZA-TERZI #22, DATI-TERZI #25, SENSORI-CABINA #24). Priorità media-alta.**
Scope: what Carlo does when a third party contacts Carlo's number or channels or the owner is unreachable: dispatcher, consignee, family member, stranger/vishing. Per-contact permission tiers (a named list of who may ask "where is he / what ETA", take a message, request a callback), ETA sharing with minimal location (no raw position, SPZ D10), call screening and spam handling, always AI-disclosure, message-taking into the owner's summary, no commitments on the owner's behalf without mandate. Why: CANALI covers only untrusted inbound content and the owner's own SMS/calls; no spec defines a useful, safe response to a legitimate third party. Also stands in for a household "guest/delegate" mode (Alexa+ per-person routines are the market reference, but a single-owner product needs only delegates). Source: [Amazon Alexa+ help](https://digprjsurvey.amazon.co.uk/csad/help/node/TR10VgRL0uV9H384FM) (no 2026 multi-user data found).

**8. ACQUISIZIONE-DOCUMENTI — PARTIAL (nearest: DOCUMENTI-TRASPORTO #4, PEDAGGI-CARBURANTE #5, CASELLA-PA #8, RICORRENZE R5). Priorità media-alta.**
Scope: one capture pipeline for photos and scans of receipts, delivery notes, fines, medical and vehicle papers, plus quick voice notes ("ricorda che…"): local OCR, classification into the vault classes (TLP/caveau), extraction of dates and amounts, routing to the spec that owns the document type, retention per CONSERVAZIONE-TERZI, retrieval by question ("dov'è la bolla di Milano?"). Why: RICORRENZE R5 and #4/#5 each assume OCR input but none owns the capture; Limitless/Bee show demand for effortless capture, and its consent failures show the limit (no ambient recording, see SENSORI-CABINA). Source: [Fast.io review](https://www.fast.io/resources/limitless-ai-review-2026.md).

**9. CASA-A-DISTANZA — MISSING (nearest: RETE-CASA, STRUMENTI, CASA-FAMIGLIA-PREVIDENZA #14). Priorità media.**
Scope: the owner is away for weeks, so home is a remote-control problem: read-first bridge to Home Assistant (or the home's existing hub) for heating/frost, leaks, power, alarm, doors, mail and parcel alerts; away mode and presence simulation; alerts routed through CANALI priorities; actions only with mandate and per-device classes; works offline-first on the home network. Why: no spec covers smart home (RETE-CASA is network surveillance, #14 is paperwork); Home Assistant Assist and Alexa+ lead here, and local-first matches Carlo's stack. Sources: [PromptQuorum](https://www.promptquorum.com/power-local-llm/home-assistant-assist-review), [Pillitteri Alexa+](https://pasqualepillitteri.it/en/news/933/alexa-plus-italy-guide-features).

**10. INTRATTENIMENTO-CABINA — PARTIAL (nearest: GUSTO-ESTETICA, VOCE-PERCEZIONE, CURA D4). Priorità media-bassa.**
Scope: audio content during long drives and rest evenings: audiobooks, podcasts, radio, music playlists, news digest, learning sessions (hooks to INSEGNARE #60), talk-while-driving mode (Gemini Live analogue) with hard safety limits (no screen, no demanding tasks, defer to MODALITA-GUIDA), taste learning from GUSTO (G7: one proposal in ten explores). Carlo does not claim that conversation counters fatigue; CURA owns fatigue. Why: GUSTO records preferences for music and food but nothing delivers or schedules content. Source: [car-repo.jp](https://car-repo.jp/?p=176378) (Gemini Live, unverified).

**11. AGENDA-E-SLOT — PARTIAL (nearest: RICORRENZE R5, STRUMENTI S6 `GoogleConnector`, CALCOLO #58). Priorità media.**
Scope: two-way calendar and appointment management with road constraints: delivery slot windows at consignees, conflicts with driving-time limits (via `DrivingRulesEngine`), time zones across borders (UK, EET), leave/home days, medical visits (SORVEGLIANZA #17), booking and rescheduling by mandate. Why: calendar is only a read source for proposals today; Siri and Gemini both read the calendar to act. Source: [Digital Trends](https://www.digitaltrends.com/phones/siri-ai-ios-27-launch/).

**12. PRIMO-INCONTRO — MISSING (nearest: INSTALLAZIONE-COMPLETA #54, TEORIA-MENTE, IDENTITA-NARRATIVA #65). Priorità media.**
Scope: relational first-run, not technical install: structured conversation to calibrate language, tone, quiet hours, what Carlo may and may not do, family and work contacts, sensitive topics, explicit expectations and limits (what Carlo is, is not), a trial period with weekly check-ins, and an exit/pause path. Out of scope: replacing the owner (single-owner product; death case is EREDITA #29, model change is TRASLOCO). Why: grep finds no interview/cold-start spec; VOCE records its first draft was written "without interview". Source: none from the web (design inference).

**13. CANALE-INDOSSABILE — PARTIAL (nearest: VOCE-PERCEZIONE D5/D10, CANALI FR-15). Priorità bassa.**
Scope: Bluetooth headset/earbud button, steering-wheel button and smartwatch as push-to-talk and quick-confirm surfaces, with the same indicator and consent rules as the microphone (VOC FR-3). Why: wearables are the market's capture form; the grep for watch/headset is noisy, so partly unverified. Sources: [AI Business](https://aibusiness.com/speech-recognition/meta-acquires-limitless).

**14. ACCESSIBILITA-OWNER — PARTIAL (nearest: panel design WCAG items, MODALITA-GUIDA). Priorità bassa.**
Scope: a profile of the owner's sensory and reading needs (loud cab, hearing in noise, glare, reading fatigue, gloves, language register) driving speech rate, text size, repeat policy and confirmation style. Why: the panel spec has WCAG contrast rules but nothing personal; no evidence the owner has a disability, so keep it small.

### ALREADY COVERED (one line each)
- Proactivity, interruption budget, timing, "non ora": PRESENZA D2/D5/PR-08, CANALI D6/D8/D9/FR-15, MODALITA-GUIDA. Research (CHI 2025/2026) supports it; only an optional quality feedback/alignment metric is left.
- Quiet hours, device-in-use, escalation ladder: CANALI D6, D8, D9.
- Personality and tone consistency across models: IDENTITA (TASK-048), MENTE, PORTA-CERVELLO, EVAL-GATE #31, CER PC-12.
- Humor: UMORISMO.
- Emotional support limits, dependence, crisis: EQU/EQUILIBRIO-ESTESO #19, PROTOCOLLO-CRISI #18, ANTI-MANIPOLAZIONE #23.
- Birthdays and family dates: RICORRENZE (vault classes RIC-3); only the upkeep of contact is missing (item 6).
- Voice stack, wake word, barge-in, local voice: VOCE-PERCEZIONE, CANALE-VOCE-LOCALE #50.
- Telegram, SMS, calls, FCM, Android Auto messages, sentinel phone: CANALI, MODALITA-GUIDA.
- Email commitments: IMPEGNI-DA-MAIL #45 (plus STRUMENTI S6); triage/drafting belongs to STRUMENTI.
- Language learning and spaced repetition: INSEGNARE #60, FSRS-OWNER #67.
- Health, sleep, food at breaks, medicines, medical fitness: CURA D2-D7, SORVEGLIANZA-SANITARIA #17, FARMACI-GUIDA #21, TACHIGRAFO-56 #1.
- Finance, tax, bureaucracy, legal, remittances: ECONOMIA, MANDATO-SPESA #15, CASELLA-PA #8, CASA-FAMIGLIA-PREVIDENZA #14, AIUTO-LEGALE #11, RIMESSE #16, PAGA-CCNL-DISTACCO #7.
- Tolls, fuel, cross-border: PEDAGGI-CARBURANTE #5, VIAGGIO-FRONTIERE #6, MULTE-ESTERE #3, DIVIETI #74.
- Third-party AI disclosure, data, cab privacy: TRASPARENZA-TERZI #22, DATI-TERZI #25, SENSORI-CABINA #24, SUONI-AMBIENTE #69; Limitless-style consent failures are exactly what these target.
- Contacts and "important people": fascicolo per persona (FIDUCIA §13), DATI-TERZI; navigation stays with truck apps (SPAZIO SZD2).
- Siri-style app actions and personal-context index: APP-TELEFONO #52, P11 memory, CONTEXT-ENGINE #37.

### Gaps
- Verdicts come from keyword grep on 89 blobs (some specs exist in several versions); not every spec was read in full. Items 10, 13, 14 are the least certain.
- No web source for owner-specific facts (Italian WhatsApp use, loneliness figures are from UK/US industry pages). WhatsApp terms of service for assistant bridging were not researched; item 1 assumes only notification access, not an API.
- Gemini Personal Intelligence / Gemini Live dates rest on one Japanese blog; Siri EU/Italian availability on secondary sources.
