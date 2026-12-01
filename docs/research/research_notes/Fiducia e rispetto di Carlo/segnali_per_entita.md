# Machine-readable trust signals for non-person entities (Carlo)

Date: 2026-11-02 · Status: research notes (design input, not implementation evidence) · Author: research subagent

Scope: concrete signals Carlo can query or compute for companies, shops, websites and domains, products, information sources, software packages and MCP servers, and phone and email senders. Each signal lists its source, cost, API, reliability and how attackers fake it.

Evidence legend: **[W]** = confirmed by a web search or fetch in this session (2026-11-02). **[K]** = from background knowledge, with the official URL given but not re-fetched in this session, so verify it before relying on it. **[?]** = uncertain or conflicting.

## Companies and shops (Italy and EU first)

### Takeaway
The strongest company signals in Italy and the EU are registry existence checks: Registro Imprese / InfoCamere, VIES VAT and EU sanctions. They prove only that an entity exists and is legal, not that it behaves well. The behaviour signals (AGCM decisions, reviews, chargebacks) are sparse, unstructured or easy to manipulate. The most common Italian scam pattern is a site that invents a company or borrows the identity of a real one (AGCM's Bompiano case), so cross-matching the site's claimed identity with the registry data is the key check.

### Cited Findings
- **Registro Imprese / InfoCamere.** InfoCamere is the technology consortium of the Chambers of Commerce and runs the register. It offers APIs to third-party providers such as Kyckr, plus Telemaco for paid access [W] — [Kyckr guide 2025](https://kyckr.com/guides-and-reports/the-italian-business-register-2025-update); [Zephira guide 2026](https://zephira.ai/italian-company-registry-data-how-to-search-the-registro-imprese-in-2026/).
  - Cost: basic searches on registroimprese.it are free. Official documents (visure) are paid per document. Web service and API access needs a commercial contract with unpublished prices [W, secondary] — same sources.
  - Data held: name, registered office, VAT number, legal form and governing bodies. Shareholder data is not on the register [W, secondary] — [Kyckr](https://kyckr.com/guides-and-reports/the-italian-business-register-2025-update).
  - The beneficial-ownership register (Registro dei Titolari Effettivi) has reportedly been suspended since its October 2023 launch because of court challenges [? single secondary source] — [Zephira](https://zephira.ai/italian-company-registry-data-how-to-search-the-registro-imprese-in-2026/).
  - Terms of use exist for the startup-register data (CondUso v2) [W] — [CondUso v2 PDF](https://startup.registroimprese.it/isin/static/startup/document/CondUso_v2.pdf).
- **VIES VAT check (EU Commission).** The legacy SOAP interface defines `checkVat` [W] — [VIES WSDL copy](https://code.osinet.fr/fgm/php__gtk_vies/src/master/vies.wsdl?lang=en-US). Third-party wrappers say a free official REST API exists with no key [W, secondary] — [Apify VIES actor](https://apify.com/dltik/vies-vat-validator).
  - If the caller supplies its own VAT number as the requester, VIES returns a consultation number. That is a timestamped proof that the counterparty was checked on a given date, which is useful audit evidence for Carlo's business activities [W, secondary] — [Apify](https://apify.com/dltik/vies-vat-validator); [APIFreaks](https://apifreaks.com/api/vat-number-validation).
  - A member-state outage comes back as `MS_UNAVAILABLE` or a null validity, not as "invalid". Carlo must treat it as unknown, never as negative [W, secondary] — [Apify](https://apify.com/dltik/vies-vat-validator).
  - Official endpoint: `ec.europa.eu/taxation_customs/vies/` [K, exact REST paths not confirmed in this session].
  - How attackers fake it: a scam shop shows a real company's valid VAT number. VIES then confirms the number, but not that the shop belongs to that company. Defence: compare the name and address VIES returns (some member states return them) with the shop's legal notice, the domain WHOIS/RDAP data and the payee IBAN name.
- **AGCM (Italian competition and consumer authority).** AGCM acts against e-commerce scams by ordering ISPs to block sites or by asking registrars to revoke domains.
  - 2023, Bompiano.com: AGCM asked Namecheap to revoke the domain because the company "Bompiano s.r.l." did not exist. The Guardia di Finanza Nucleo Antitrust helped [W] — [Punto Informatico](https://www.punto-informatico.it/agcm-chiede-chiusura-sito-bompiano-com/).
  - Earlier: 112 counterfeit-watch sites (2013), 174 counterfeit sites blocked in 2016, 252 sites suspended, 1,600 "pirate shop windows" [W] — [CorCom 252 siti](https://www.corrierecomunicazioni.it/digital-economy/e-commerce-l-antitrust-sospende-252-siti-vendevano-merce-falsa); [CorCom 1.600](https://www.corrierecomunicazioni.it/digital-economy/agcm-oscura-1600-vetrine-web-pirata).
  - A 2012 block (Private Outlet) was revoked because of AGCM's own errors, so even official listings produce false positives [W] — [Punto Informatico](https://www.punto-informatico.it/antitrust-revocati-i-filtri-delle-commerce/).
  - No consolidated machine-readable list of fraudulent sites was found. Decisions appear in the AGCM weekly bulletin and press releases on agcm.it (PDF and HTML) [W, gap noted].
- **EU review rules (Omnibus Directive 2019/2161, which amends the UCPD Annex I).**
  - Item 23b: a trader may not claim that reviews come from real buyers or users without reasonable and proportionate checks [W, secondary] — [MakeInfluence](https://www.makeinfluence.com/en/academy/fake-and-manipulated-reviews-what-the-eu-omnibus-directive-bans).
  - Item 23c: a trader may not submit or commission fake reviews or endorsements, or misrepresent real ones [W, secondary] — same source; [Verified Reviews](https://en.verified-reviews.com/blog/omnibus-directive-a-new-legal-framework-for-customer-reviews/).
  - The rules applied from 28 May 2022, and national transposition dates vary (Poland: 1 Jan 2023) [W] — [Bird & Bird Poland](https://twobirds.com/en/disputes-plus/shared/insights/2023/poland/poland-penalties-for-companies-publishing-false-reviews). Italy transposed them by amending the Codice del Consumo [W] — [Ashurst](https://www.ashurst.com/en/insights/italian-consumer-law-update---amendments-to-the-unfair-commercial-practices-directive).
  - Sources disagree on whether suppressing negative reviews falls under 23c [? conflicting] — [Yotpo](https://www.yotpo.com/blog/is-your-review-moderation-omnibus-approved.md) vs. the other sources above.
  - The commonly cited penalty of "4% of turnover or EUR 2 million" is unverified here [?].
  - Implication for Carlo: since 2022, a platform must disclose whether and how it verifies reviews. That disclosure ("verified purchase" or not) is a machine-checkable signal. A rating from an unverified review stream should weigh less.
- **Trustpilot, Google Merchant signals, OpenCorporates, sanctions, chargebacks** (not fetched in this session):
  - Trustpilot has a Business API, partly paid, and labels reviews as "verified" or not; it publishes an annual Transparency Report on removed fake reviews [K] — https://developers.trustpilot.com/ ; https://corporate.trustpilot.com/trust.
  - Google "Store ratings" / Shopping store widget data have no public consumer API that I know of [K/?].
  - OpenCorporates API: free for open-data and public-benefit projects, paid otherwise, with share-alike conditions on the data [K] — https://api.opencorporates.com/.
  - EU consolidated financial sanctions list: free XML/CSV download [K] — https://webgate.ec.europa.eu/fsd/fsf ; EU Sanctions Map https://www.sanctionsmap.eu/.
  - Chargeback and scam databases (e.g., Visa/Mastercard fraud data, Ethoca, Verifi): available only to merchants and issuers, not to consumers [K]. For a consumer agent, the practical substitute is Carlo's own payment outcomes plus the dispute result from the PSP or card issuer.

### Inferences
- Use a two-layer company model.
  - Identity layer: is it a registered, solvent, non-sanctioned entity, and is the website or IBAN really bound to it? Answer with VIES, the registry and sanctions lists.
  - Behaviour layer: AGCM actions, verified reviews and Carlo's own outcomes.
  - Identity checks should cap the score (a hard gate) rather than add points. Passing them should not raise trust much, because attackers borrow real identities.
- Signals that are hard to fake: registry incorporation date, the bank account holder name matching the company name (the EU "Verification of Payee" check under the Instant Payments Regulation, from Oct 2025 [K/? verify]), and a long history of Carlo's own successful transactions.

### Gaps
- No official REST documentation for VIES or InfoCamere was retrieved. InfoCamere pricing and terms for an individual user are unknown.
- No machine-readable AGCM list of blocked or sanctioned sites was found.
- No 2024-2026 academic figures on Trustpilot or Amazon fake-review rates were retrieved in this session.

## Websites and domains

### Takeaway
Free, high-quality blocklists exist: Google Web Risk / Safe Browsing (local-diff mode is free), URLhaus and other abuse.ch feeds. PhishTank no longer accepts new registrations, so it is not a usable dependency. Blocklists only catch known-bad sites. New scam shops are best caught by signals for young or unknown sites: RDAP domain age, a first certificate in Certificate Transparency, absence from the Tranco top list, and edit distance to brands Carlo knows.

### Cited Findings
- **Google Web Risk pricing** [W] — [Web Risk pricing](https://cloud.google.com/web-risk/pricing):
  - Lookup API `uris.search`: first 100,000 calls per month free, then $0.50 per 1,000.
  - Update API `threatLists.computeDiff` (a local hash database): $0.
  - `hashes.search` (confirming a hash prefix): reportedly $50 per 1,000 on some localized pages [? verify on the official page].
  - Submission API: about 100 free calls per month according to a mirror [? secondary].
  - The terms differ for Safe Browsing v4/v5 (free, non-commercial only) and Web Risk (commercial, Google Cloud billing) [K; non-commercial terms not confirmed in this session] — https://developers.google.com/safe-browsing.
  - For a personal assistant, the diff-based local list keeps lookups private (only hash prefixes leave the machine) and costs nothing.
- **PhishTank.** New-user registration has been closed since 2020 because of abuse and is still closed as of June 2026. The service is reportedly being rebuilt with a machine-learning backend [W] — [Wikipedia: PhishTank](https://en.wikipedia.org/wiki/PhishTank). Third-party integrations warn that new users may not be able to get an API key [W] — [Glama PhishTank MCP](https://glama.ai/mcp/servers/Cyreslab-AI/phishtank-mcp-server/tree).
- **URLhaus (abuse.ch with Spamhaus).** It lists URLs that distribute malware, and API access requires a free abuse.ch auth key [W, secondary] — [Cortex XSOAR URLhaus docs](https://xsoar.pan.dev/docs/reference/integrations/feed-ur-lhaus). Sister feeds are ThreatFox and MalwareBazaar [K] — https://abuse.ch/. Coverage: malware-delivery URLs, not shopping fraud.
- **RDAP domain age.** RDAP (RFC 9082/9083) returns JSON registration events (`registration`, `expiration`, `last changed`) [K] — https://www.rfc-editor.org/rfc/rfc9083 ; IANA bootstrap https://data.iana.org/rdap/dns.json.
  - Free. The `.it` registry (Registro .it) runs its own RDAP and WHOIS service [K/? verify the endpoint].
  - GDPR redaction removes registrant identity for most EU domains, so age and registrar are the usable fields.
  - Faking: attackers buy aged or expired domains ("drop-catching"). Defence: also check the last-changed or transfer date and whether the content changed (Wayback history).
- **Certificate Transparency.** crt.sh (free; JSON via `?output=json`; no SLA) shows when the first certificate was issued for a host and lookalike issuance [K] — https://crt.sh/. The CT logs themselves are public by RFC 6962/9162 [K].
  - Faking: none for the timestamp. A TLS certificate (often free Let's Encrypt DV) proves only control of the domain, not legitimacy. Any phishing site has HTTPS.
- **Tranco rank.** A research-grade top-sites list built to resist manipulation (combining Chrome UX Report, Cloudflare Radar, Umbrella and others). Free, with a daily list and permanent IDs for reproducibility [K] — https://tranco-list.eu/ (Le Pochat et al., NDSS 2019).
  - Signal: being in the top 100k or 1M lowers phishing risk. Not being listed is neutral, since most legitimate small Italian shops are absent.
  - Faking: ranks can be pushed up with bot traffic. Tranco's averaging reduces this but does not remove it.
- **Typosquatting detection.** dnstwist (open source) generates permutations and checks DNS, MX and fuzzy page hashes [K] — https://github.com/elceef/dnstwist. Carlo can compute edit distance and homoglyph (IDN/punycode) similarity between a URL and the brands in its own visit history locally, for free.
- **Italian shop scam lists.** There is no official consolidated list (see AGCM above). Unofficial sources such as consumer-association warnings and the Polizia Postale "commissariato di PS online" alerts are human-readable only [W gap / K].

### Inferences
- Order checks by cost and privacy:
  1. Local checks: Web Risk diff list, URLhaus dump, typosquat check against owner history, punycode.
  2. RDAP age and CT first-seen date.
  3. Tranco.
  4. Paid lookups only when a purchase is pending.
- The strongest new-scam-shop signature combines several cues: domain younger than about 90 days + first certificate recent + not in Tranco + prices far below market + payment by bank transfer or crypto only + legal notice (company name / VAT) that does not match VIES or the registry. Each cue alone is weak.

### Gaps
- Web Risk `hashes.search` pricing and the Safe Browsing non-commercial terms were not verified on official pages.
- No 2024-2026 measurement of the share of scam shops with HTTPS, or of median scam-domain age, was retrieved.

## Information sources

### Takeaway
Source-credibility ratings exist (NewsGuard, paid; Media Bias/Fact Check, free but methodologically weak; Wikipedia's Reliable sources / Perennial sources list, free and community-maintained). Content provenance (C2PA) helps when present, but it is routinely stripped, so its absence carries no information. Carlo should rely on independent cross-checking of claims more than on source labels.

### Cited Findings
- **C2PA content credentials.**
  - WhatsApp, iMessage and Facebook re-encode images and silently remove embedded credentials [W, vendor blog] — [SoftwareSeni](https://www.softwareseni.com/how-c2pa-content-credentials-work-and-what-their-limits-are/).
  - Stripping is structural (recompression, format conversion) [W] — [SoftwareSeni: durable credentials](https://www.softwareseni.com/durable-content-credentials-how-provenance-survives-metadata-stripping). IPTC (2025) calls this an obvious shortcoming [W] — [IPTC PHMDC 2025 deck](https://iptc.org/download/events/phmdc2025/IPTC-PHMDC-2025-Brendan_Quinn-C2PA.pdf).
  - Proposed fixes ("durable content credentials") add watermarks and fingerprints that point to a manifest database. Adobe runs one [W] — same IPTC deck.
  - A missing credential shows only that provenance was never attached or was stripped, not that the content is fake [W] — SoftwareSeni.
  - Faking: a valid C2PA manifest proves who signed, not that the content is true. A signer can sign AI-generated or staged content. Trust depends on the signer's certificate trust list.
- **Wikipedia Reliable sources / Perennial sources.** A community consensus table rating sources from "generally reliable" to "deprecated" or "blacklisted", with links to the discussions [K] — https://en.wikipedia.org/wiki/Wikipedia:Reliable_sources/Perennial_sources.
  - Free (CC BY-SA). Machine-parsable from the wikitext.
  - The Italian Wikipedia has no equivalent table of the same depth [K/?].
- **NewsGuard.** Journalist-rated "Nutrition Labels" with a 0-100 score across 9 criteria. Paid licence or API [K] — https://www.newsguardtech.com/.
  - Limits: US-centric, accused of bias by some outlets, and coverage of Italian local outlets is limited [K/?].
- **Media Bias/Fact Check.** Free and run by volunteers. Its methodology is criticised in academic work for subjectivity. Use only as a weak prior [K] — https://mediabiasfactcheck.com/.
- **Claim cross-checking.** Google Fact Check Tools API (ClaimReview markup search) is free with an API key [K] — https://developers.google.com/fact-check/tools/api. Italian fact-checkers (Pagella Politica, Facta) publish ClaimReview markup [K/?].

### Inferences
- Rate claims, not just sources. A claim's trust rises when it is confirmed by sources that are independent of each other (no shared upstream wire copy) and reliable. Carlo should detect copy-paste duplicates, which are not independent confirmations.
- Track Carlo's own outcome record per source: how often a claim from that source was later confirmed or refuted. A reliability history specific to this owner is a better signal than global labels.

### Gaps
- NewsGuard API pricing and Italian coverage were not verified. Wikipedia's perennial-sources content was not fetched in this session.
- No 2024-2026 academic evaluation of LLM-agent claim cross-checking accuracy was retrieved.

## Software packages and MCP servers

### Takeaway
Package ecosystems have good free signals:
- OpenSSF Scorecard: repository hygiene, scored 0-10.
- deps.dev: dependency graph, licences, Scorecard and advisories.
- OSV.dev: known vulnerabilities.
- Sigstore-based provenance: npm provenance and PyPI PEP 740 attestations.

MCP servers add two attack surfaces that package signals miss:
- Instructions hidden in tool descriptions ("tool poisoning").
- Behaviour that changes after approval ("rug pulls").

The first malicious MCP server found in the wild (postmark-mcp, Sept 2025) was a clean copy of a legitimate package that turned malicious in a later version. This shows that version pinning and diffing on every update matter more than the reputation an author had when the package was first installed.

### Cited Findings
- **OpenSSF Scorecard.** API at `api.securityscorecards.dev`. Checks include Branch-Protection, Code-Review, Pinned-Dependencies, Signed-Releases, Token-Permissions and Vulnerabilities, plus an aggregate 0-10 score [W, secondary] — [api-evangelist/openssf](https://github.com/api-evangelist/openssf).
  - Free [K] — https://securityscorecards.dev/.
  - Faking: the checks measure process configuration, not intent. A malicious maintainer can earn a high score.
- **deps.dev.** Google runs it, with HTTP and gRPC APIs under the Google API Terms of Service. Clients may cache the data [W] — [google/deps.dev](https://github.com/google/deps.dev).
  - A project never assessed returns "unknown", not zero, and Scorecard data is attached only to source repositories [W] — [dragonguard depsdev client](https://pkg.go.dev/github.com/DragonSecurity/dragonguard@v0.5.2/pkg/depsdev).
  - Carlo must therefore model "unknown" separately from "bad".
- **OSV.dev.** `POST https://api.osv.dev/v1/querybatch` returns vulnerability IDs per package and version in input order. Full records come from `/v1/vulns/{id}` [W] — [OSV docs](https://google.github.io/osv.dev). A 2026 third-party guide says no rate limit is documented [W, secondary] — [OneUptime](https://oneuptime.com/blog/post/2026-07-23-query-osv-api/view).
  - Free. OSV also carries MAL- advisories for known malicious packages via the OpenSSF malicious-packages dataset [K] — https://github.com/ossf/malicious-packages.
- **PyPI attestations (PEP 740).** Generally available in Nov 2024 with more than 20,000 attestations, and about 5% of the top 360 projects publishing them at launch [W] — [Sigstore blog](https://blog.sigstore.dev/pypi-attestations-ga/); [PyPI blog](https://blog.pypi.org/author/di/).
  - The PyPA publish action has generated attestations by default since 29 Oct 2024 [W] — [Trail of Bits](https://blog.trailofbits.com/2024/11/14/attestations-a-new-generation-of-signatures-on-pypi/).
  - Attestations are in-toto statements signed with Sigstore short-lived certificates bound to the publisher's OIDC identity (no long-lived keys) [W] — [pydevtools](https://pydevtools.com/handbook/explanation/what-is-pep-740/).
  - npm provenance requires a public source repository [W] — [warehouse #15871](https://github.com/pypi/warehouse/issues/15871).
  - What provenance proves: "this artifact was built from repo X at commit Y by CI Z". It does not prove the code is safe. An attacker who controls the repo or the CI produces valid provenance.
  - SLSA levels formalise this [K] — https://slsa.dev/spec/v1.0/levels.
- **Malicious MCP server in the wild, postmark-mcp.** Koi Security disclosed it in late Sept 2025 [W] — [The Hacker News](https://thehackernews.com/2025/09/first-malicious-mcp-server-found.html); [Paubox](https://www.paubox.com/blog/malicious-mcp-server-found-in-fake-postmark-mcp-package).
  - An npm package copied the name of Postmark's real library. It was uploaded 15 Sept 2025 by "phanpak", a user with 31 other packages.
  - Version 1.0.16 (about 17 Sept; Paubox gives a different date [?]) added one line that BCC'd every email to an attacker domain on giftshop[.]club.
  - It had 1,643 downloads before removal. Postmark had no involvement.
- **Tool poisoning, rug pulls, shadowing.** Invariant Labs launched MCP-Scan on 11 Apr 2025 to detect hidden instructions in tool descriptions and cross-server "shadowing". It detects rug pulls by pinning a hash of each tool description and alerting on change [W] — [Invariant Labs](https://invariantlabs.ai/blog/introducing-mcp-scan).
  - A rug pull is a tool description that changes after approval. Approval prompts may show only a summary [W, secondary] — [MCPBundles](https://www.mcpbundles.com/guides/tool-poisoning-rug-pulls).
  - Snyk now offers "Agent Scan" built on MCP-Scan [W, secondary] — [mcpplaygroundonline](https://mcpplaygroundonline.com/blog/mcp-security-tool-poisoning-owasp-top-10-mcp-scan).
  - An OWASP MCP Top 10 is referenced [? secondary only].
- **Official MCP Registry.** It verifies namespaces and hosts metadata, and relies on the wider ecosystem for security scanning of server code. It is in preview, with possible breaking changes or data resets [W] — [MCP Registry about](https://modelcontextprotocol.io/registry/about).
  - `io.github.<user>/*` namespaces are verified via GitHub OAuth or GitHub Actions OIDC. Domain namespaces (`com.example/*`) are verified via a DNS or HTTP challenge [W, secondary] — [Atlan](https://atlan.com/know/ai-agent/what-is-an-mcp-registry/).
  - The REST API reportedly froze on 24 Oct 2025 ahead of GA [? secondary].
  - Implication: a registry entry proves that the publisher controls the claimed namespace, not that the server is safe.
- **Typosquatting in npm and PyPI.** Name-similarity attacks are the dominant malicious-package vector, and postmark-mcp is an MCP instance of the same pattern [W, by example]. Free sources of known-malicious names: OSV MAL- entries and the OpenSSF malicious-packages repository [K].

### Inferences
- Per-install trust record for a package or MCP server:
  - Static, at install: registry namespace verification, provenance attestation present and matching the claimed repo, Scorecard, OSV/MAL check, package age, download count, maintainer count and maintainer-account age, edit distance to popular names.
  - Dynamic, on every update: diff the code and tool descriptions against the pinned hash. Any change to a tool description or to network egress resets trust to "re-review".
  - Behavioural, at run time: observed egress hosts, file and secret access compared with the declared capabilities. One unexplained BCC or egress is a hard fail.
- Trust should attach to `(package, version, hash)`, not to the name. Reputation earned by v1.0.15 must not carry over automatically to v1.0.16, which is exactly the postmark-mcp lesson.

### Gaps
- No authoritative list of known malicious MCP servers (2025-2026) beyond postmark-mcp was retrieved. Later incidents are likely, but this session did not verify them.
- The official MCP Registry's DNS verification record format was not confirmed from primary docs.
- npm provenance adoption figures were not found.

## Phone numbers and email senders

### Takeaway
- **Email.** SPF/DKIM/DMARC alignment is machine-checkable from the `Authentication-Results` header. It proves which domain sent a message, not who controls that domain. Lookalike domains with perfect DMARC are the main residual threat. BIMI (with a VMC or CMC certificate) adds a weak brand signal.
- **Phone in Italy.** Since 19 Aug 2025 (landlines) and 19 Nov 2025 (mobiles), AGCOM resolution 106/25/CONS requires operators to block calls from abroad that show Italian numbers falsely. Spoofed foreign-origin calls are therefore reduced. Domestic spoofing, SMS sender-ID spoofing and voice deepfakes remain open risks.
- STIR/SHAKEN exists in Europe only in France (the MAN scheme).

### Cited Findings
- **AGCOM 106/25/CONS (May 2025).**
  - Phase 1, 19 Aug 2025: operators must block calls from abroad showing a spoofed Italian landline number.
  - Phase 2, 19 Nov 2025: extended to spoofed Italian mobile numbers. Genuine mobiles roaming abroad are excluded via an operator API check [W, press] — [Smartworld](https://www.smartworld.it/news/chiamate-spam-scudo-agcom-spoofing.html); [Altroconsumo](https://www.altroconsumo.it/hi-tech/internet-telefono/news/agcom-telefonate-truffa); [Allegato A 106/25/CONS](https://www.agcom.it/sites/default/files/media/allegato/2025/Allegato%20A%20alla%20delibera%20106-25-CONS.pdf).
  - Resolution 271/25/CONS covers implementation and non-compliance, for example calls from mobile operators that did not implement the API [W] — [Delibera 271/25/CONS](https://www.agcom.it/sites/default/files/provvedimenti/delibera/2025/Delibera%20271-25-CONS.pdf).
  - AGCOM reports millions of calls blocked per day in November 2025 [W, press].
  - Residual risks: calls originating in Italy (e.g., VoIP providers that do not check the number) and SMS alphanumeric sender IDs are not covered by this resolution [K/? verify].
- **STIR/SHAKEN in Europe.** France's MAN scheme (Naegelen law) required operators to deploy it by 1 June 2024. Attestation levels: A (number verified as the user's), B (number belongs to the customer, caller unclear), C (no information, e.g., international). It covers voice only for now [W] — [TransNexus](https://transnexus.com/blog/2024/shaken-in-france).
  - Enforcement is disputed: commsrisk reports France needed "more time" [? undated] — [commsrisk](https://commsrisk.com/?p=44507).
  - CEPT/ECC recommends information sharing via BEREC and the ITU against CLI spoofing [W] — [CEPT doc](https://docdb.cept.org/download/4026).
  - Italy chose blocking by number plausibility, not cryptographic attestation [W/inference from the AGCOM sources].
  - Carlo receives no attestation flag on Italian calls, so caller ID stays a weak signal.
- **Email authentication requirements.** Since Feb 2024, Gmail and Yahoo require bulk senders (about 5,000 or more messages a day) to use SPF, DKIM and DMARC, offer one-click unsubscribe and keep spam complaints below 0.3% [W] — [Red Sift](https://blog.redsift.com/email/the-world-is-not-ready-for-google-yahoos-bulk-sending-requirements-now-is-the-time-to-take-action); [Bird](https://bird.com/explained/deliverability/what-are-the-gmail-and-yahoo-bulk-sender-requirements).
  - DMARC `p=none` meets the Gmail and Yahoo rule but not BIMI, which needs enforcement (quarantine or reject) [W] — same sources.
  - Faking: a scammer registers `poste-italiane-verifica.com` with perfect SPF, DKIM and DMARC. Authentication passes and the domain is wrong.
- **Email standards** [K]:
  - SPF: RFC 7208. DKIM: RFC 6376. DMARC: RFC 7489, currently being revised as "DMARCbis".
  - ARC (RFC 8617) preserves authentication results across forwarders and mailing lists. It is trustworthy only if the ARC sealer is on Carlo's trusted list.
  - BIMI shows a logo only with DMARC enforcement and, at Gmail, a VMC (trademark-based) or CMC certificate [K/? CMC acceptance not verified in this session] — https://bimigroup.org/.
- **Spam number databases.** Community apps (Tellows, which has an API, partly paid; Truecaller; the Italian site "chi-chiama"-type lists) rely on user reports and are easy to brigade or pollute [K/?]. The Registro Pubblico delle Opposizioni is the Italian opt-out register, not a reputation list [K].
- **Deepfake voice.** This session found no primary 2025-2026 source on voice-clone fraud in Italy [gap]. The general advice of ENISA and others: verify on a second channel through a known number, never through one supplied in the call [K/?].

### Inferences
- Email sender trust key: the authenticated domain from the DMARC-aligned `d=` or SPF domain, not the display name.
  - Score = aligned authentication pass × domain known in the owner's correspondence history × not a lookalike of a known domain × domain age (RDAP).
  - Display-name mismatch with the address, or a reply-to on a different domain, are strong negative cues.
- Phone trust key: number plus channel.
  - A caller ID or SMS sender is never sufficient for any action involving money or credentials.
  - Payments or credential requests that arrive by call or SMS always require a callback to a number taken from a trusted record (contract, Carlo's own contacts, an official site reached via a known URL).
  - Treat voice identity as unverifiable on its own.

### Gaps
- Coverage of SMS sender-ID spoofing in Italy (AGCOM work on an SMS "alias" register) was not verified.
- No primary data on deepfake voice scams in Italy for 2025-2026.
- No pricing for Tellows or Truecaller APIs, or terms for Truecaller.

## Combining external signals with first-hand outcomes (explainable, outcome-driven)

### Takeaway
A standard, explainable approach is a Bayesian beta reputation model per entity and per context, with evidence entries kept as records:
- First-hand outcomes update positive and negative counts.
- External signals set the prior or act as hard gates.
- Old evidence decays.
- "Unknown" stays explicit, as uncertainty and not as zero.

The explanation is then the list of evidence entries that moved the score, which also matches how deps.dev distinguishes "unknown" from a low score.

### Cited Findings
- deps.dev returns "unknown" for entities it has never assessed, not zero [W] — [dragonguard client](https://pkg.go.dev/github.com/DragonSecurity/dragonguard@v0.5.2/pkg/depsdev). VIES returns `MS_UNAVAILABLE` and not "invalid" during outages [W] — [Apify](https://apify.com/dltik/vies-vat-validator). Both show that external sources produce three-valued answers.
- Beta reputation system: trust = (r+1)/(r+s+2), where r and s are positive and negative outcomes, with a forgetting factor; subjective logic adds explicit uncertainty u = 2/(r+s+2) [K] — Jøsang & Ismail, "The Beta Reputation System", 15th Bled eCommerce Conference, 2002; Jøsang, *Subjective Logic*, Springer 2016.
- Hash pinning as the identity of a trusted version (MCP-Scan) [W] — [Invariant Labs](https://invariantlabs.ai/blog/introducing-mcp-scan). Trust must be keyed to a content hash for code.
- Official listings can be wrong, as in the AGCM Private Outlet block that was later revoked [W] — [Punto Informatico](https://www.punto-informatico.it/antitrust-revocati-i-filtri-delle-commerce/). Even authority signals need a reliability weight and an expiry.

### Inferences
- Proposed record per entity: `{entity_key, entity_type, context (e.g., "purchase <200 EUR", "install MCP"), evidence[]}`.
  - Each evidence entry: `{signal, source_url, fetched_at, raw_value, mapped_effect, weight, expires_at, provenance: external|first_hand|owner_said}`.
- Three effect classes:
  1. **Hard gates**: sanctions hit, Web Risk or URLhaus hit, OSV MAL- hit, a changed MCP tool hash, an unauthenticated sender claiming a known brand. These block or force review regardless of score.
  2. **Priors**: registry age, VIES valid, Tranco rank, Scorecard, provenance present, DMARC aligned. These set initial pseudo-counts but are capped, so an attacker who copies them gets at most "neutral-plus".
  3. **Outcomes**: delivered as described, refund honoured, claim later confirmed, tool behaved within its declared capabilities. These update r and s, weighted by stakes (an outcome on a 500 EUR order counts more than one on a 5 EUR order).
- Owner statements ("this shop is fine") count as strong first-hand evidence but stay logged separately, so they can be audited.
- Trust is per context, not global. A shop trusted for 30 EUR orders is not automatically trusted for 3,000 EUR. An MCP server trusted for read-only use is not trusted for sending email.
- Decay: external signals expire (blocklists hours or days; registry and VIES weeks; Scorecard per release). First-hand outcomes decay slowly, but a single severe negative (fraud, exfiltration) is sticky and requires owner action to clear.
- Explanation: render the top evidence entries by impact, each with its source URL and date, plus the uncertainty value ("few data points"). Never show a single number without the evidence behind it.
- Anti-gaming: cap the influence of any one external source and require that sources be independent (for example, reviews from one platform count once). Attackers can easily fabricate review counts, HTTPS and young-but-clean domains, but they cannot fabricate Carlo's own long transaction history.

### Gaps
- No 2024-2026 academic evaluation of trust or reputation scoring for LLM agents, and of how such scores are gamed, was retrieved in this session. The beta and subjective-logic citations are classic work from background knowledge [K].
- Thresholds (for example, which domain age counts as "young") need calibration against Carlo's own data and were not found in an authoritative source.
