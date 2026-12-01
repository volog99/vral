# Personal data outside the PC: what a "record everything, never delete" memory does not capture yet

Date: 2026-11-01. Scope: one owner in Italy, Android phone, Windows PC. Excludes sources already planned: AI chat transcripts, Telegram bot traffic, weekly browser history, GitHub issues/PRs/runs, IMAP email, supplier invoices (Anthropic/OpenAI/GitHub/DeepSeek), Android companion export, Desktop/Documents versions.
Method: web research, about 20 searches/fetches. Primary sources preferred. Claims that only secondary sources support are marked as such. Claims with no source are listed under Gaps or Inferences, never as findings.

Main finding: the biggest risk is not volume, it is **provider-side expiry windows**. These are the clocks that destroy data if nothing copies it out:
- Android notification history: 24 h.
- Android usage events: "a few days".
- Google security events: 28 days.
- Microsoft account sign-ins: about 30 days.
- Health Connect: 30 days for a newly granted reader.
- GitHub security log: 90 days.
- Android call log: about 500 rows.
- Google auto-delete: 18 or 36 months.
- SPID identity-provider log: 24 months.
- Full e-invoice files at the Agenzia Entrate: about 2 years.
- Bank right to copies: 10 years.

Each clock dictates a cadence. Those cadences must be faster than the weekly browser snapshot already planned.

## 1. Google, Microsoft and Apple account exports: which data expires

### Takeaway
Google Maps Timeline is no longer in the cloud or in Takeout. It lives on the phone, and the only exports are an on-device JSON export and an opt-in encrypted backup. The memory system must pull it from the phone. Separately, Google auto-delete defaults (18 months for Web & App Activity and Location, 36 months for YouTube on accounts created from June 2020) silently erase history. Google's security activity view shows only 28 days, and Microsoft's personal sign-in activity shows about 30 days.

### Cited Findings
**Maps Timeline (Location History) moved to the device, 2024-2025**
- Google moved Timeline to on-device storage. Web access ended "once the transition is complete". Users who did not migrate by their deadline would have only the last 90 days exported to their first signed-in device. Data older than 90 days would be deleted — [TechRadar](https://www.techradar.com/phones/youve-got-more-time-the-great-google-maps-timeline-switch-gets-a-new-deadline-date); [Android Authority](https://androidauthority.com/google-maps-killing-timeline-web-access-3449017)
- Deadlines differed per user: 19 Nov and 1 Dec 2024 at first, then dates such as 6 Apr 2025 and 9 Jun 2025 — [TechRadar](https://www.techradar.com/phones/youve-got-more-time-the-great-google-maps-timeline-switch-gets-a-new-deadline-date); [Yahoo Tech](https://tech.yahoo.com/general/articles/google-puts-date-maps-timelines-230941507.html)
- In March 2025 some users lost Timeline history early, including one whose auto-delete was set to "never". This is a data-loss incident caused by the provider, not by the user — [Gigazine](https://gigazine.net/gsc_news/en/20250321-google-map-timeline-history-missing); [PhoneArena](https://www.phonearena.com/news/google-accidentally-erases-users-timeline-data_id168748)
- Official help: Timeline backup is optional. It requires auto-delete to be off and can take a few days to reflect changes. Deleting the backup does not delete the data on the device — [Google Maps Help 14169818](https://support.google.com/maps/answer/14169818)
- On Android, the local export is at Settings > Location > Location services > Timeline > "Export Timeline data". It produces a JSON file on the device (some EU users report CSV). Backups to Google run over Wi-Fi while charging and idle, and are end-to-end encrypted — [Android Authority](https://www.androidauthority.com/android-google-maps-location-history-3491255/); [MileageWise (vendor)](https://www.mileagewise.com/timeline-exporter/)
- Third-party vendors claim that Takeout and desktop export no longer cover Timeline. Only a vendor source says this, so treat it as unverified — [MileageWise](https://www.mileagewise.com/timeline-exporter/)

**Google auto-delete defaults**
- Since June 2020, new accounts (and users turning on Location History or Web & App Activity for the first time) default to auto-delete after 18 months. YouTube history defaults to 36 months. Users can choose 3 months, 18 months or no deletion. The default does not apply to accounts that existed before — [9to5Google](https://9to5google.com/2020/06/24/google-auto-delete-history/); [Laptop Mag](https://laptopmag.com/news/google-will-auto-delete-your-data-by-default-but-theres-a-catch)
- Every source found dates from 2020-2022. None confirmed that the default is unchanged in 2026 — [Thurrott](https://www.thurrott.com/?p=236978)

**Google security events**
- Google Account "Recent security activity" shows events and alerts from the **last 28 days**: new-device sign-ins, password changes, recovery info changes, data download requests — [Google Account Help 6076895](https://support.google.com/accounts/answer/6076895); [Google guidebook](https://guidebooks.google.com/online-security/account-hacked/review-security-notifications)
- Gmail's "Last account activity" shows sign-in times, but no retention period is documented — [Gmail Help 45938](https://support.google.com/mail/answer/45938?hl=en)

**Microsoft personal account**
- The Recent activity page is at account.live.com/Activity — [Microsoft Support 13782](https://support.microsoft.com/en-us/help/13782)
- For personal accounts it shows about the **last 30 days**. Microsoft Q&A answers and community posts say so, not an official support article — [Microsoft Q&A](https://learn.microsoft.com/en-us/answers/a/37639); [ElevenForum](https://www.elevenforum.com/t/view-recent-sign-in-activity-of-your-microsoft-account.18964/)
- A personal Microsoft account must be signed into at least once every 2 years, or it is closed as inactive. This is an account-loss risk, not a data-capture item — [Microsoft account activity policy](https://support.microsoft.com/help/4511051)

### Inferences
- Take the Timeline from the phone, not from the cloud. Add it to the Android companion: ask the owner to run "Export Timeline data" monthly (Android allows no silent programmatic access), or prompt them to do it. Store the JSON verbatim. Volume is small: a few MB per year of semantic segments (estimate).
- Turn Google auto-delete OFF for Web & App Activity, YouTube and Timeline, then take a full Google Takeout every quarter. Otherwise the 18 and 36-month windows erase data the memory never saw.
- Suggested Takeout product set, from general knowledge (unverified in this session):
  - My Activity: covers Search, YouTube, Assistant, Gemini, Maps, Play and Discover.
  - Google Account: may contain "Access log activity", a longer sign-in log.
  - Others: Calendar (ICS), Contacts (VCF), Drive, Photos (JSON sidecars with EXIF and GPS), Google Pay, Play Store purchases, Fit/Health, Keep, Chrome, YouTube comments and subscriptions, Gemini Apps activity.
- Poll the 28-day Google and 30-day Microsoft security views at least weekly, or take a screenshot or scrape. A Takeout every 90 days cannot cover a 28-day window unless "Access log activity" really holds more.
- Apple: the owner uses Android, so Apple matters only if an Apple ID exists. Apple's tool is privacy.apple.com, "Request a copy". Not researched here.

### Gaps
- Not confirmed: whether Takeout "Access log activity" keeps more than 28 days.
- Not verified: the exact 2026 product list in Takeout, and whether Google Fit APIs were shut down in favour of Health Connect (widely reported for 2025-2026; no source fetched).
- Not found: whether Gemini Apps activity defaults to 18-month auto-delete (needs a fresh check).
- Not checked: Google Photos Takeout export fidelity (EXIF stripped or kept, JSON sidecars).

## 2. Android phone data exportable without root

### Takeaway
Several phone logs are short rolling buffers:
- Notification history: 24 h by default.
- Raw usage events: "a few days".
- Call log: commonly reported at about 500 entries.
- Health Connect: 30 days for an app reading other apps' data, unless it holds the history permission.

A companion app with the right permissions can capture them, but only if it runs often: daily for usage and notification data, continuously for notifications.

### Cited Findings
- **Notification history**: the AOSP default retention is **24 h**. Turning the feature off deletes the history. From Android 11 — [AOSP: Notification history](https://source.android.com/docs/core/display/notification-history?hl=en); [9to5Google](https://9to5google.com/2022/04/13/what-is-notification-history/). Inference: an app holding a NotificationListenerService permission can record every notification as it arrives, including the text of WhatsApp and Signal messages.
- **App usage (UsageStatsManager)**:
  - Data is aggregated into daily, weekly, monthly and yearly intervals. Access needs PACKAGE_USAGE_STATS, a special-access permission the user grants in Settings — [Android developers: UsageStatsManager](https://developer.android.com/reference/android/app/usage/UsageStatsManager)
  - Raw events are kept "only for a few days". Only a third-party mirror of the reference text says so — [Mirror of reference docs](https://iut-fbleau.fr/docs/android/reference/android/app/usage/UsageStatsManager.html)
  - Retention of the daily, weekly and monthly aggregates is not documented.
- **Call log**: blogs say most phones keep 100-500 entries, with the oldest overwritten. There is no official documentation of a fixed cap — [Wide Angle Software](https://wideanglesoftware.com/amp/android-call-history.php); [NextPit forum](https://nextpit.com/forum/432891/how-long-is-your-phone-s-call-history)
- **Health Connect**:
  - An app can read only 30 days before its first permission grant, unless it holds `PERMISSION_READ_HEALTH_DATA_HISTORY` (availability depends on the installed Health Connect version) — [Android developers: read data](https://developer.android.com/guide/health-and-fitness/health-connect/develop/read-data)
  - Uninstalling the app resets that history window — [Android developers: read data](https://developer.android.com/guide/health-and-fitness/health-connect/develop/read-data)
  - On Android 14 and later there is no limit for an app reading its own data — [Android developers FAQ](https://developer.android.com/guide/health-and-fitness/health-connect/develop/frequently-asked-questions?hl=ja)
  - Users can revoke history or background reads in Health Connect settings — [Android Authority](https://www.androidauthority.com/health-connect-historical-background-reads-3443726)
- **Location**: the Timeline export above is the official path. Raw GPS needs the companion app's own location permission.

### Inferences
- What a non-root companion can export, from general Android knowledge (unverified in this session):
  - Call log (READ_CALL_LOG) and SMS and MMS (READ_SMS). Google Play limits these permissions to default-handler apps or approved exceptions. Sideloaded builds avoid that limit, and the owner's companion may be sideloaded.
  - RCS chats in Google Messages are not exposed through the SMS provider. The only paths are manual export or notification capture.
  - Contacts and calendar providers.
  - Wi-Fi scan results (SSID/BSSID) and Bluetooth bonded devices; the connection history needs ongoing logging.
  - Photo EXIF via MediaStore. ACCESS_MEDIA_LOCATION is needed to read GPS tags.
  - Digital Wellbeing screen time, which is derived from UsageStats.
- Cadence: NotificationListener continuously; usage events and Wi-Fi/BT daily; call log and SMS daily, since the call-log ring buffer is the main loss risk; Health Connect daily, granting the history permission once.
- Volume estimates: notifications about 1-5 MB per month as text; usage events about 1 MB per day; SMS and calls under 10 MB per year; health about 10-50 MB per year; photos already dominate at GB per year (likely already covered by the planned Documents and Desktop versions or the companion export).
- Privacy note: notification and SMS capture records **third parties' messages**. Section 6 covers this.

### Gaps
- Not documented: UsageStatsManager retention per interval (daily, weekly, monthly). The Android source code would settle it; not fetched.
- Not researched: Samsung, Xiaomi and other OEM differences (notification log, call-log cap).
- Not researched: Google Messages RCS export options in 2026.

## 3. Account security trails and API usage logs

### Takeaway
Every provider keeps only a short window of security events: GitHub 90 days, Google 28 days, Microsoft about 30 days. Telegram's export carries active sessions, web sessions and the history of username and phone changes. Usage and cost data:
- **Anthropic**: the legacy Admin usage and cost endpoints do not work for individual accounts (an Organization must be set up). Daily buckets are capped at 31 per request. No retention period is published, so pull it regularly.
- **OpenAI**: org-level `/v1/organization/costs` and usage endpoints need an `sk-admin-` key.

### Cited Findings
- **GitHub**: the personal security log covers the **last 90 days**. Export is JSON or CSV from the security log page, filterable by action, actor, repo and created — [GitHub Docs: Reviewing your security log](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/reviewing-your-security-log). Third-party advice is to export audit logs regularly, because the UI keeps about 90 days — [Mitiga](https://www.mitiga.io/blog/now-you-see-me-github-logs)
- **Telegram**:
  - The official JSON export can include `sessions` (the Active Sessions list, with last active time, last IP and country) and `web_sessions` (sites logged into with Telegram) — [Telegram Data Export Schema](https://core.telegram.org/import-export)
  - It also carries account info, including the IP address history and the history of username and phone changes — [Telegram Data Export Schema](https://core.telegram.org/import-export)
  - The export runs from Telegram Desktop: Settings > Advanced > Export Telegram data — [Telegram Data Export Schema](https://core.telegram.org/import-export)
  - This is the owner's personal chat history and contacts, not the bot traffic already planned.
- **Anthropic Console**:
  - "The Admin API is unavailable for individual accounts". An Organization must be set up first — [Claude Docs: Usage and Cost API](https://platform.claude.com/docs/en/build-with-claude/usage-cost-api)
  - Endpoints: `/v1/organizations/usage_report/messages` (buckets of 1m/1h/1d, at most 1,440/168/31 buckets per request) and `/v1/organizations/cost_report` (daily only, in USD) — [Claude Docs: Usage and Cost API](https://platform.claude.com/docs/en/build-with-claude/usage-cost-api)
  - Both endpoints are now labelled legacy. The "Usage and Cost Analytics API" is recommended for new integrations — [Claude Docs: Usage and Cost API](https://platform.claude.com/docs/en/build-with-claude/usage-cost-api)
  - Data appears within about 5 minutes. Polling once per minute is supported. Usage can be grouped by API key ID, and the List API Keys endpoint gives the key inventory — [Claude Docs: Usage and Cost API](https://platform.claude.com/docs/en/build-with-claude/usage-cost-api)
  - No retention period is published — [minware blog (secondary)](https://www.minware.com/blog/how-to-get-reporting-data-out-of-claude-code)
- **OpenAI**:
  - Organization usage and cost endpoints (`/v1/organization/costs`, `/v1/organization/usage/completions`, daily buckets) need an Admin key (`sk-admin-…`). Sources disagree on who can create one: Owner only, or Owner/Admin — [Sumo Logic docs](https://www.sumologic.com/help/docs/send-data/hosted-collectors/cloud-to-cloud-integration-framework/openai-source/); [Harness docs](https://developer.harness.io/cloud-cost-management/integrations/ai-providers/openai.md)
  - The current day may have incomplete cost data — [Sumo Logic docs](https://www.sumologic.com/help/docs/send-data/hosted-collectors/cloud-to-cloud-integration-framework/openai-source/)
- **Italian public identity (SPID)**:
  - Identity providers must keep a transaction register of authentication requests for **24 months** — [AgID Avviso SPID n.41 (OIDC)](https://www.agid.gov.it/sites/default/files/repository_files/spid-avviso-n41-integrazione_ll.gg_._openid_connect_in_spid.pdf); [InfoCamere SPID privacy notice](https://www.caor.camcom.it/sites/default/files/contenuto_redazione/modulistica/files/InfoCamere_Informativa_Privacy_SPID.pdf)
  - Service providers keep logs for 24 months (DPCM 24/10/2014, art. 13) — [PMI.it](https://www.pmi.it/?p=92610)
  - An identity unused for 24 months is revoked. This is an account-loss risk — [AgID obblighi gestori](https://www.agid.gov.it/sites/default/files/repository_files/regole_tecniche/obblighi_dei_gestori_e_dei_titolari.pdf)
  - Inference: most SPID identity providers show the user an access history (storico accessi) in their personal area. Scrape it or export it periodically.

### Inferences
- Minimum security-trail cadence: GitHub security log monthly (90-day window); Google and Microsoft activity weekly; Telegram export monthly (sessions are a snapshot, so the diffs matter); SPID access history quarterly; bank app login history per provider.
- The Anthropic usage gap matters for this owner. The project spends on Anthropic. Invoices are planned, but per-key and per-model usage is not. If the account is individual, the Admin API is closed, and the only paths are (a) creating an Organization or (b) the Console Usage and Cost pages (manual CSV, or a browser scrape). Pull 31-day daily windows monthly; it is tiny (KB).
- Secrets inventory (to the encrypted compartment), never plaintext in the main store:
  - 2FA recovery codes: Google, Microsoft, GitHub, Anthropic, OpenAI, the registrar, Telegram's cloud password hint.
  - TOTP seeds or the authenticator export.
  - Passkey list per account.
  - API key **IDs and metadata only**, from the providers' list endpoints, never the key values.
  - Trusted devices per account.
- Missing from the plan entirely: **OAuth third-party app grants**, the apps with access to Google, GitHub or Microsoft. Snapshot them monthly; they are the main persistent-compromise vector.

### Gaps
- Not checked: OpenAI and Anthropic personal account security logs (login history). I found no documentation that one exists.
- Not checked: DeepSeek usage API.
- Not found: the retention of the Anthropic Usage and Cost Analytics API (the new one).
- Not researched: Google Takeout "Access log activity" depth (see section 1).

## 4. Finances, purchases, tax and the ryzhukai.net domain

### Takeaway
In Italy the bank must hand over copies of the last 10 years of operations on request (art. 119(4) TUB, within 90 days, at production cost). Anything older can be lost. At the Agenzia Entrate, invoice *data* stays for about 8 years, but the full XML e-invoice files only until 31 Dec of the second year after receipt (Provvedimento 24/02/2024). Download the received e-invoices (purchases, utilities, telco) at least yearly.

### Cited Findings
- Art. 119(4) TUB: the client may obtain, at their own cost and within 90 days, copies of documentation on single operations of the **last ten years**. The bank may charge only production costs — [Studio Cataldi](https://www.studiocataldi.it/articoli/36394-il-diritto-di-copia-dei-documenti-bancari.asp); [Brocardi](https://www.brocardi.it/notizie-giuridiche/banca-obbligata-fornire-copia-degli-estratti-conto-bancari/1101.html)
- Commentators disagree on whether the 10 years run from each operation or from the account's closure, and on whether contracts are covered. Tribunale di Modena 2017 excluded contracts — [Studio Cataldi on >10 years](https://www.studiocataldi.it/articoli/45237-si-possono-chiedere-alla-banca-gli-estratti-conto-dopo-10-anni.asp); [Tribunale di Modena 7/3/2017](https://www.cloudfinance.it/uploads/studi-e-ricerche/giurisprudenza/giurisprudenza-anatocismo-e-usura-conti-correnti/Tribunale-di-Modena-7-marzo-2017.pdf)
- E-invoices (Fatture e Corrispettivi), per AE Provvedimento 24/02/2024 n.105669:
  - "Dati fattura" are available until 31 Dec of the 8th year after receipt.
  - The **full e-invoice files** are available until 31 Dec of the **2nd year** after receipt by SdI.
  - Source: [Provvedimento AE 24/02/2024 (PDF)](https://www.dirittobancario.it/wp-content/uploads/2024/03/Provvedimento-AE-24-febbraio-2024-n.-105669.pdf)
  - No 2025-2026 changes were verified.

### Inferences
- Gap items and how to get them:
  - (a) **Bank and card movements**: monthly CSV or PDF statements from home banking. PSD2 AIS aggregators are an option, but they need a licensed third party and a re-consent every 90-180 days, so manual or bank-native export is simpler for one person. 10-year right of copy as a backstop; small volume (MB per year).
  - (b) **E-invoices received** (B2C invoices from Italian suppliers: utilities, telco, Amazon IT, and others): bulk download from the Agenzia Entrate reserved area every year, before the 2-year expiry.
  - (c) **Cassetto fiscale**: tax returns, F24 payments, the pre-filled 730, Fascicolo Sanitario Elettronico medical expenses. A yearly PDF and XML pull.
  - (d) **App-store and marketplace purchases**: Google Play order history (Takeout), Amazon "Request my data".
  - (e) **Subscriptions inventory**: derived from the card statements plus Google Play subscriptions.
  - (f) **ryzhukai.net**: registrar account (WHOIS and contact history, renewal invoices, the auth code in the secrets store); a periodic DNS zone export (dig AXFR is usually blocked, so use the registrar UI export or record-by-record queries); Certificate Transparency history (crt.sh query by domain, public, append-only, so safe and cheap); hosting access logs (they rotate, often 7-30 days on shared hosting, unverified).
- Retention risk ranking: hosting logs (days) > bank web UI (often 12-24 months visible online, unverified) > e-invoice files (2 years) > SPID logs (24 months) > bank legal copy (10 years).
- PSD2 consent rules, Italian bank-specific exports and CBI Globe were not researched. They would be worth a follow-up only if automated bank import is wanted.

### Gaps
- Not checked: the PSD2 AIS re-consent interval after the 2023 RTS change (90 days to 180 days, from memory, unverified).
- Not checked: the specific bank's online-statement horizon.
- Not checked: hosting provider log retention for ryzhukai.net. The provider is unknown.

## 5. Other messaging, social, voice and calendar

### Takeaway
WhatsApp's built-in export caps out at about 40,000 messages without media and about 10,000 with media (third-party figures; no official page found), so per-chat exports are lossy. The local encrypted backup on the phone is the complete copy. Telegram's personal export is complete and well specified (JSON schema).

### Cited Findings
- WhatsApp "Export chat" limits: about 40,000 messages without media and about 10,000 most recent with media. Older media shows as "omitted" with no warning. Third-party sources only — [Tenorshare](https://www.tenorshare.com/whatsapp-tips/whatsapp-export-more-than-40000-messages.html); [dev.to guide](https://dev.to/chattopdf/whatsapp-chat-export-complete-guide-iphone-android-zip-pdf-2026-10lo); [FoneTool](https://www.fonetool.com/app-management/how-to-export-large-whatsapp-chat.html)
- Telegram personal export covers chats, contacts, sessions and account history in documented JSON — [Telegram Data Export Schema](https://core.telegram.org/import-export)

### Inferences
- Gap items, from general knowledge (unverified this session):
  - WhatsApp "Request account info" (a GDPR report: metadata, groups, contacts, not messages).
  - Signal has no export on Android except its encrypted local backup; notification capture is the realistic path.
  - LinkedIn "Get a copy of your data" (messages, connections, an index of what you viewed).
  - Discord data package (all messages sent, by request; it can take up to 30 days).
  - Voice notes and call recordings on the phone (media files, covered if the companion copies media).
  - Google Calendar via Takeout ICS, or CalDAV pulled daily (cheap, and it captures edits).
- The NotificationListener capture (section 2) is the universal fallback for any messenger without an export. It records message previews from third parties.
- Volume: chat text is tens of MB per year, media is GB per year. Text first, and put media under a size budget.

### Gaps
- No official WhatsApp help page confirming the 40k/10k limits was fetched.
- Not researched: Signal, LinkedIn and Discord export details and 2025-2026 changes.

## 6. Physical, home, telecom and legal frame (GDPR household exemption, Italian law)

### Takeaway
A one-person memory of one's own life generally falls under GDPR's household exemption (Art. 2(2)(c)). The CJEU reads it narrowly: once recording covers public space or is shared outward, GDPR applies (Ryneš C-212/13). For home devices: router, DHCP and smart-device logs about the owner's own network are low-risk. Cameras, and logs of guests or neighbours, are the risky part. Italian telco traffic data is kept by operators for 24 months (phone), 12 months (internet) and 30 days (unanswered calls), extendable to 72 months, but only judicial authorities can access it. The owner's own record comes only from bills and the operator's personal area.

### Cited Findings
- CJEU Ryneš (C-212/13, 11/12/2014): a home camera that covers public space, even partly, is not a "purely personal or household activity" — [Thomas Helbing summary](https://www.thomashelbing.com/en/wissen/dsgvo-hub/rechtsprechung/1.4.20-eugh-rynes); [EU Law Radar](https://eulawradar.com/case-c-21213-rynes-data-from-private-cctv-cameras-overlooking-public-spaces-and-private-homes/)
- The Irish DPC advises that domestic CCTV should capture only the owner's own property, and warns of liability for damages otherwise — [Irish DPC: Domestic CCTV](https://www.dataprotection.ie/ga/node/524)
- Commentary argues that the court's spatial test is both too broad and too narrow — [Inforrm (Lorna Woods)](https://inforrm.org/2014/12/17/bringing-data-protection-home-the-cjeu-rules-on-data-protection-law-and-home-cctv-lorna-woods/)
- Italian art. 132 Codice privacy: telephone traffic is kept 24 months, internet traffic 12 months, unanswered calls 30 days. Law 167/2017 art. 24 extends this to **72 months** for serious crimes. Access is only by reasoned judicial decree. The Garante called the 72-month period disproportionate — [Cybersecurity360](https://www.cybersecurity360.it/?p=47218); [Leggeinchiaro](https://leggeinchiaro.it/?p=45109); [Brocardi art.132](https://www.brocardi.it/codice-della-privacy/parte-ii/titolo-x/capo-i/art132.html)

### Inferences
- Home gap items:
  - Router: DHCP leases, connected-device list, WAN IP changes, firmware and admin login log. Most consumer routers keep only an in-RAM log lost on reboot, so poll via syslog or a daily scrape.
  - Printer job log.
  - Smart-device vendor exports (via their GDPR access requests).
  - Energy and gas bills, and meter readings (Italian smart meter data is in the Portale Consumi ARERA / Acquirente Unico, unverified this session).
  - Telco bills with call detail ("traffico dettagliato"), downloaded from the operator area. The operator keeps traffic data, but it is not obtainable by the owner except through the bill detail.
  - Car, Telepass, public transport and parking apps.
  - Package deliveries.
- Legal risk per category:
  - Low: own accounts, finances, location, health (sensitive, art. 9, but household use).
  - Medium: messages, contacts, call logs, notification capture (third-party data; household is fine while kept private and never published or shared by the assistant).
  - High: camera or audio recording of others, or sending third-party content to cloud LLMs. That moves processing to a provider and arguably out of "purely personal" use.
  - Design rule (inference): third-party content stays local and encrypted. Cloud-model calls get redacted summaries.
- Italian criminal law also matters for any audio capture. Recording a conversation one takes part in is generally lawful; capturing conversations one is not part of is "interferenze illecite" (art. 615-bis c.p.). Not verified this session; legal confirmation needed before any ambient audio feature.
- "Never delete" conflicts with others' rights only if the store is ever shared or leaves household use. The exemption does not cover publishing, so the panel and any sharing features need an export filter.

### Gaps
- No EDPB primary text was fetched: Guidelines 3/2019 on video devices; any 2025-2026 opinion on personal AI or lifelogging and the household exemption.
- Not researched: Quantified Self and lifelogging community write-ups (for example the HPI and Quantified Self forums, karlicoss "HPI" and "promnesia"). They would offer ready-made exporters, a useful follow-up.
- Not researched: ARERA smart-meter data access or Italian router-vendor log retention.
