# Trust and respect scores in Carlo: legal limits (EU/Italy, late 2026), ethics and security threats

Data: 2026-11-02 · Stato: research notes (not legal advice) · Autore: research subagent (Claude)
Scope: a local-first personal AI assistant for one owner in Italy that stores memory about contacts, talks to them over its own SIM (email, SMS, calls), will run small business activities, and is meant to compute trust/respect scores about people, companies and things.
Labels used below: **[verified]** = confirmed in a source fetched or searched this session; **[unverified]** = from prior knowledge, primary URL given but not re-checked this session; **[unsettled]** = the law itself is open.

## GDPR: household exemption, profiling, art. 22, special categories, rights of the people scored

### Takeaway
The household exemption (art. 2(2)(c)) is read narrowly by the CJEU and plausibly covers a private address book with private notes, but it ends as soon as Carlo's processing serves the owner's business, is disclosed to an indefinite audience, or reaches outward into other people's sphere. In that case trust scores about people count as profiling (art. 4(4)), likely contain inferred special-category data (art. 9), and, if they decide business dealings, can fall under art. 22 following SCHUFA. Design for "GDPR applies" from day one and treat the exemption as a bonus.

### Cited Findings
- Lindqvist (C-101/01, 2003): putting personal data on a website reachable by an indefinite number of people is outside the "purely personal or household" exemption — [Thomas Helbing summary](https://www.thomashelbing.com/en/wissen/dsgvo-hub/rechtsprechung/1.4.43-eugh-lindqvist); [EDPS case-law digest](https://edps.europa.eu/sites/default/files/publication/15-06-02_recent_case_law_en_0.pdf)
- Ryneš (C-212/13, 2014): the exemption "must be narrowly construed". A home camera that covers public space, even partly, and is directed outward away from the private setting is not within it — [Hogan Lovells](https://www.hoganlovells.com/en/publications/cctv-cjeu-narrows-the-scope-of-the-household-exemption); [FRA case reference](https://fra.europa.eu/mt/caselaw-reference/cjeu-c-21213-judgment)
- Jehovah's Witnesses (C-25/17, 2018): notes that members took during door-to-door preaching are not household processing, and the community is a joint controller with them. Collecting data about third parties outside the private sphere, for a collective purpose, ends the exemption — [CURIA press page](https://curia.europa.eu/jcms/jcms/p1_1189415/en); [Panopticon blog](https://panopticonblog.com/2018/08/03/have-you-found-jesus-the-cjeu-has/)
- All three were decided under Directive 95/46. They are generally read as carrying over to GDPR art. 2(2)(c) — [Expanding Scope article, JIRPP](https://jirpp.winchesteruniversitypress.org/articles/22)
- **[unverified]** GDPR recital 18: the exemption covers activity "with no connection to a professional or commercial activity" and gives correspondence, holding addresses and social networking as examples. It still binds controllers and processors that *provide the means* for such household processing — [GDPR on EUR-Lex](https://eur-lex.europa.eu/eli/reg/2016/679/oj)
- SCHUFA (C-634/21, 7 Dec 2023): producing a probability score counts as an automated individual decision under art. 22 when a third party "draws strongly" on it to decide. Producing the score is therefore itself regulated, and art. 22 is a prohibition in principle, not just a right the person must invoke — [TLT](https://www.tlt.com/insights-and-events/insight/schufa-case-cjeu-rules-on-scope-of-article-22); [Matheson](https://www.matheson.com/insights/detail/cjeu-delivers-important-decision-on-automated-decision-making-under-the-gdpr); [Bird & Bird](https://twobirds.com/en/insights/2023/global/key-takeaways-from-the-schufa-case-of-the-cjeu)
- Dun & Bradstreet Austria (C-203/22, 27 Feb 2025): a person subject to automated decision-making is owed an explanation of "the procedure and principles actually applied" that lets them understand and contest the result. Handing over the algorithm does not satisfy this. Trade secrets are weighed by the authority or court and do not automatically override the right — [CURIA press release](https://curia.europa.eu/jcms/jcms/p1_4811088/en); [SCL](https://www.scl.org/cjeu-rules-that-data-subjects-are-entitled-to-explanations-of-automated-credit-decisions/); [CDBF](https://cdbf.ch/en/1400/)
- Inferred special categories: OT (C-184/20, 2022) held that data which can reveal sexual orientation "by an intellectual operation involving comparison or deduction" is art. 9 data. Meta v Bundeskartellamt (C-252/21, 2023) held it is sensitive whatever the controller intends and even if the inference is wrong. Lindenapotheke (C-21/23, 2024) applied the same logic to health data inferred from purchases — [Baker McKenzie](https://connectontech.bakermckenzie.com/sensitive-data-under-the-cjeus-spotlight-practical-implications/); [Ganado](https://ganado.com/cjeu-widens-the-scope-of-sensitive-personal-data-under-the-gdpr/)
- Garante enforcement on conversational AI: Luka Inc. (Replika) was fined €5M (provv. n. 232, 10 Apr 2025) for having no legal basis and an inadequate privacy notice. A separate proceeding on legal bases across the AI lifecycle was opened, and an opposition appeal is pending — [Garante docweb 10130115](https://www.garanteprivacy.it/home/docweb/-/docweb-display/docweb/10130115); [Cybersecurity360](https://www.cybersecurity360.it/news/garante-privacy-ecco-cosa-contesta-al-chatbot-replika/)
- EDPB Opinion 28/2024 (Dec 2024): AI models trained on personal data are not automatically anonymous, and legitimate interest needs the three-step test of Guidelines 1/2024 — [Securiti summary](https://securiti.ai/summary-of-edpb-opinion-282024-concerning-ai-models-processing-of-personal-data); [Browne Jacobson](https://www.brownejacobson.com/insights/edpb-guidelines-processing-personal-data-in-ai-models)
- In agent deployments, prompts, agent memory, tool calls, vector stores and logs are each a processing operation that must be justified (commentary, not EDPB text) — [BLCK Alpaca](https://blckalpaca.at/en/knowledge-base/ai-agents/deploy-ai-agents-gdpr-compliant)
- GDPR reform status: the Commission's Digital Omnibus (Nov 2025) GDPR amendments were still in negotiation as of Oct 2026, with a Parliament draft report (June 2026), about 1,840 amendments (Aug 2026) and a Council mandate reported around 21–22 Oct 2026. No final text yet — [Addleshaw Goddard](https://www.addleshawgoddard.com/en/insights/insights-briefings/2026/technology/eu-digital-omnibus-ai-update-council-parliament-agreed-positions/); [GDPR Local (leaked Council docs)](https://gdprlocal.com/digital-omnibus-what-leaked-documents-say-about-ai-and-personal-data/). **[unsettled]**: definitions such as "personal data" and the handling of inferred sensitive data may change.
- **[unverified]** Rights of the people scored once the GDPR applies:
  - art. 14: inform people whose data was not collected from them, with an art. 14(5)(b) "disproportionate effort" exception
  - art. 15(1)(h): access, including the logic of automated decisions
  - art. 16: rectification
  - art. 17: erasure
  - art. 21: objection to processing based on legitimate interest, including profiling
  - art. 22(3): human intervention and contesting the decision
  - art. 5(1)(c),(e): data minimisation and storage limitation
  - art. 35: DPIA for systematic evaluation or profiling
  — [GDPR on EUR-Lex](https://eur-lex.europa.eu/eli/reg/2016/679/oj)

### Inferences
- Constraint G1 (scope split): physically and logically separate a **personal** trust store (family and friends, owner-only, no business purpose) from a **business** trust store (customers, suppliers, counterparties). Only the first can plausibly use the household exemption. Once Carlo earns money, any score used in a business dealing is the owner's processing as controller (or as a sole trader).
- Constraint G2 (no sole-automated significant decisions): a score must never on its own refuse service, set a price, end a contract or blacklist someone in a business context. SCHUFA makes the score itself the regulated act when it "plays a determining role". The owner makes the decision. Carlo recommends, with reasons, and logs that the owner decided.
- Constraint G3 (explanation per D&B): every score must break down into human-readable contributing events (which interaction, which date, what weight) that can be shown to the owner and, in the business store, given to the person on request. This rules out opaque embedding-similarity scores.
- Constraint G4 (art. 9 by inference): ban features and derived labels that reveal health, religion, politics, sexual orientation, ethnicity, union membership or biometrics, including proxies such as pharmacy purchases, places of worship, or partner names. Per Meta C-252/21, an inference counts even when the controller did not intend it and even when it is wrong. Run a filter at the write path of memory, not only at display.
- Constraint G5 (rights tooling for the business store): export, rectify, delete per person, and an objection flag that freezes scoring of that person. Retention limits apply, so decay is also a legal need, not just an ethical one.
- Constraint G6 (legal basis): for the business store, legitimate interest (art. 6(1)(f)) with a written balancing test is the realistic basis. Fraud-prevention and payment-risk purposes are the strongest. Generic "respect" scoring of customers is weak.
- Uncertain: whether Carlo's outbound emails, SMS and calls to people who never chose to interact with an AI already take it out of the "purely personal" sphere, by analogy with Ryneš's "directed outwards". **[unsettled]**

### Gaps
- No EDPB or Garante guidance was found that applies art. 2(2)(c) specifically to personal AI assistants or agents that hold memory about contacts.
- No Garante decision specific to profiling of contacts by a private assistant was found. The Garante's DPIA-mandatory list (provv. 467/2018) was not re-checked this session.
- The final Digital Omnibus GDPR text and its date are not available yet.

## AI Act: social scoring (art. 5(1)(c)), art. 2(10), art. 50, emotion recognition (art. 5(1)(f)), and the shift to business use

### Takeaway
Art. 5(1)(c) prohibits scoring natural persons over time on their social behaviour or personal or personality traits *only if* the score leads to detrimental treatment in an unrelated context, or treatment that is unjustified or disproportionate. A narrow, context-bound, proportionate trust score is outside the ban. A cross-context "general respect score" that worsens how Carlo treats someone in unrelated areas is exactly the prohibited pattern. Art. 2(10) excludes deployer *obligations* for purely personal, non-professional use. Whether it also shields a private person from art. 5 is **[unsettled]**, and it stops applying once Carlo does business.

### Cited Findings
- The Commission guidelines on prohibited practices (4 Feb 2025) set cumulative conditions for art. 5(1)(c):
  1. placing on the market, putting into service or use of an AI system
  2. evaluating or classifying natural persons or groups over a certain period of time, based on social behaviour or known, inferred or predicted personal or personality characteristics
  3. detrimental or unfavourable treatment in (a) social contexts unrelated to where the data was generated, and/or (b) treatment unjustified or disproportionate to the behaviour or its gravity
  4. a causal link between the score and the treatment
  — [Arthur Cox](https://www.arthurcox.com/knowledge/the-eu-commission-guidelines-on-prohibited-ai-practices/); [CMS](https://cms.law/en/gbr/legal-updates/eu-commission-issues-guidelines-on-prohibited-ai-practices-part-i)
- "Social behaviour" is read broadly and covers private and business contexts, such as paying debts. "Personal characteristics" include reliability, economic situation, preferences, location and debt level. "Over a certain period of time" excludes one-off ratings but "should not be used to circumvent" the ban. After SCHUFA, AI profiling can count as "evaluation" — [Arthur Cox](https://www.arthurcox.com/knowledge/the-eu-commission-guidelines-on-prohibited-ai-practices/)
- Guidelines para. 164: many scoring practices fall outside the ban, especially when they serve a specific legitimate evaluation purpose under law that defines the relevant data. Examples outside the ban: credit scoring on relevant financial data, telematics insurance with proportionate price increases, loyalty perks for good buyers — [Arthur Cox](https://www.arthurcox.com/knowledge/the-eu-commission-guidelines-on-prohibited-ai-practices/)
- Scoring legal entities is outside art. 5(1)(c) unless it rests on natural persons' social behaviour — [CMS](https://cms.law/en/cze/legal-updates/eu-commission-issues-guidelines-on-prohibited-ai-practices-part-i)
- Art. 2(10): "This Regulation does not apply to obligations of deployers who are natural persons using AI systems in the course of a purely personal non-professional activity." Recital 13 notes that such use may still affect other people — [AI Act Service Desk, art. 2](https://ai-act-service-desk.ec.europa.eu/en/ai-act/article-2); [Mishcon recital 13](https://www.mishcon.com/eu-uk-ai-navigator/recital/no-13)
- **[unsettled]** Whether art. 2(10) shields a private person from art. 5 is open. The wording covers "obligations of deployers", while art. 5 bans the "use" of a practice. Some commentary reads 2(10) as a full scope exclusion that mirrors the GDPR household exemption, but no authoritative source settles it — [Presencis exemptions overview](https://presencis.com/regulations/eu-ai-act/exemptions/); [AI Act Service Desk](https://ai-act-service-desk.ec.europa.eu/en/ai-act/article-2)
- Digital Omnibus on AI is adopted as Regulation (EU) 2026/1744 and in force since 27 Jul 2026:
  - Annex III high-risk obligations postponed to 2 Dec 2027, Annex I to 2 Aug 2028
  - art. 50 *not amended*. Chatbot disclosure (art. 50(1)) and deepfake labelling (art. 50(4)) apply from Aug 2026. art. 50(2) watermarking has a grace period to 2 Dec 2026 only for systems placed on the market before 2 Aug 2026
  - new art. 5 ban on non-consensual intimate imagery and CSAM generators from 2 Dec 2026
  — [Usercentrics](https://usercentrics.com/knowledge-hub/eu-ai-act-high-risk-delay-article-50-transparency-consent/); [Sidley](https://datamatters.sidley.com/2026/06/22/eu-lawmakers-reach-provisional-agreement-to-delay-key-eu-ai-act-obligations/); [White & Case](https://www.whitecase.com/insight-alert/eu-agrees-digital-omnibus-deal-simplify-ai-rules). Note: secondary sources; check the regulation number on EUR-Lex.
- **[unverified]** AI Act text — [Regulation (EU) 2024/1689 on EUR-Lex](https://eur-lex.europa.eu/eli/reg/2024/1689/oj):
  - art. 5(1)(f) bans emotion-inference systems only "in the areas of workplace and education institutions", except for medical or safety reasons
  - outside those areas, emotion recognition is listed as high-risk in Annex III(1)(c), and art. 50(3) requires informing exposed persons
  - "emotion recognition system" is defined on *biometric data* (art. 3(39)), so text-only sentiment analysis is generally outside the definition
  - art. 50(1) requires that people are informed they are interacting with an AI system unless that is obvious
- Italy's Law 132/2025 on AI took effect on 10 Oct 2025. It created art. 612-quater c.p., unlawful dissemination of AI-generated or altered content (1–5 years' imprisonment), and requires professionals to inform clients when they use AI — [Agenda Digitale](https://www.agendadigitale.eu/documenti/giustizia-digitale/legge-italiana-sullai-tutti-i-profili-penali-ecco-cosa-cambia/); [Sistema Penale (Picotti)](https://sistemapenale.it/it/articolo/picotti-i-contenuti-penali-della-legge-sullintelligenza-artificiale); [StartupItalia](https://startupitalia.eu/?p=666108)

### Inferences
- Constraint A1 (context binding, the core anti-social-scoring rule): a trust value is always scoped as (person, domain), for example "reliability for paying invoices" or "accuracy of information about scheduling". Evidence from one domain must never lower treatment in an unrelated domain. No single global "respect score" may drive behaviour.
- Constraint A2 (proportionality): any adverse treatment must be proportionate to the specific behaviour and its gravity. Examples: ask for prepayment after two late payments, or require out-of-band confirmation after a suspicious request. Use graded, reversible responses and log the rationale.
- Constraint A3 (baseline respect is not a score): courtesy, honesty and not deceiving people are invariant floors for everyone and are never modulated by the score. This keeps "detrimental treatment" off the table for the respect dimension and matches the requested ethical split.
- Constraint A4 (art. 50(1) disclosure): when Carlo writes or calls a person with its own SIM, it must say it is an AI assistant acting for the owner (from Aug 2026, and stricter once there is business activity). This also matters for the Garante's legal-basis and notice findings in the Replika case.
- Constraint A5 (no emotion recognition from voice): do not infer emotions from callers' voice or video. Biometric emotion recognition is high-risk outside work and education, banned inside them, and if Carlo ever deals with workers or contractors it touches the workplace ban. Text sentiment used only as a transient conversational cue, never stored as a trait or fed into trust, is the safe zone.
- Business shift: with a business activity, art. 2(10) no longer applies, the owner becomes a "deployer" with art. 26/50 duties, and Annex III high-risk categories become relevant if Carlo scores people for credit-like decisions (creditworthiness, Annex III(5)(b)) or employment (Annex III(4)). Those must stay out of scope. Annex III obligations apply from 2 Dec 2027.

### Gaps
- The full text of the Commission guidelines (paragraphs on art. 2(10) and on private persons' use) was not fetched. Primary source: [Commission page on prohibited-practices guidelines](https://digital-strategy.ec.europa.eu/en/library/commission-publishes-guidelines-prohibited-artificial-intelligence-ai-practices-defined-ai-act) **[unverified URL]**.
- Commission guidelines on art. 50 transparency (code of practice on marking and labelling) were not checked.
- The detailed transparency duties in Law 132/2025 outside the criminal and professional provisions were not checked against the Gazzetta Ufficiale.

## Other law: defamation, ePrivacy and calls, credit scoring, anti-discrimination

### Takeaway
Keeping scores private to the owner removes most defamation risk, because Italian criminal defamation needs communication to at least two people, but GDPR and civil liability remain. Carlo's call and message data is lawful for a participant to record and keep, but disclosing it is where liability starts. Once Carlo sells to the public, EU and Italian anti-discrimination rules on goods and services apply to any refusal or differential treatment.

### Cited Findings
- Art. 595 c.p. (diffamazione) requires offending someone's reputation while "communicating with more persons". The Court of Cassation case law requires disclosure to at least two people, possibly at different times — [Foro Europeo massima](https://www.foroeuropeo.it/rubriche-servizi-codici-2024/raccolta-di-massime-civili-della-cassazione-classificate-per-argomento-materia/506-penale/1068-diffamazione-offese-per-telefono-la-divulgazione-del-fattooffensivo-deve-avvenire-quantomeno-nei-confronti-di-due-persone.pdf); [Cass. 8328/2016](https://www.giurisprudenzapenale.com/wp-content/uploads/2016/11/Cass-8328-2016.pdf)
- A participant in a conversation may record it without the other party knowing (Cass. II 19158/2015). A third party who records falls under art. 615-bis/617 c.p. Disclosing a lawful recording for purposes other than defending one's rights breaches privacy and can amount to defamation — [Money.it](https://www.money.it/registrare-telefonata-legalmente-requisiti-pubblicazione); [Filodiritto](https://www.filodiritto.com/registrazioni-occulte-il-delicato-bilanciamento-della-cassazione-tra-diritto-di-difesa-e-tutela-della-riservatezza); [StudioCataldi](https://www.studiocataldi.it/articoli/22450-cassazione-e-lecito-registrare-una-conversazione-di-nascosto-col-cellulare.asp)
- SCHUFA and D&B (above) set the credit-style scoring rules: a score that a decision-maker relies on heavily is regulated under art. 22, and the person is owed an explanation of the logic actually applied — [CURIA D&B](https://curia.europa.eu/jcms/jcms/p1_4811088/en); [TLT on SCHUFA](https://www.tlt.com/insights-and-events/insight/schufa-case-cjeu-rules-on-scope-of-article-22)
- Agcom anti-spoofing: Delibera 106/25/CONS requires blocking calls from abroad that show fake Italian fixed CLIs (from 19 Aug 2025), with a later mobile phase that includes a roaming check, and recommends caller-verification and behavioural analysis. Agcom also opened anti-SIM-swap portability measures (ID check plus an SMS code to the ported number), but the effective date is not confirmed — [Agcom attuazione 106/25](https://www.agcom.it/sites/default/files/media/allegato/2025/attuazione%20delibera%20106-25-cons%20%E2%80%93%20esiti%20Tavolo%20Tecnico.pdf); [Agcom Delibera 271/25/CONS](https://www.agcom.it/sites/default/files/provvedimenti/delibera/2025/Delibera%20271-25-CONS.pdf); [Cybersecurity360 on SIM swap](https://www.cybersecurity360.it/legal/cambio-sim-piu-sicuro-contro-le-frodi-ci-lavora-agcom/)
- **[unverified]** Legal background:
  - ingiuria (insulting someone directly) was decriminalised by d.lgs. 7/2016 and is now a civil-sanction offence
  - ePrivacy Directive 2002/58/EC art. 5 protects confidentiality of communications against third-party interception; traffic and location data rules (arts. 6, 9) bind communication service providers, not the owner as a party to the call
  - anti-discrimination in access to goods and services: Directive 2000/43/EC (race and ethnic origin) and Directive 2004/113/EC (sex), implemented in Italy by d.lgs. 215/2003 and d.lgs. 198/2006
  — [EUR-Lex 2002/58](https://eur-lex.europa.eu/eli/dir/2002/58/oj); [EUR-Lex 2000/43](https://eur-lex.europa.eu/eli/dir/2000/43/oj); [EUR-Lex 2004/113](https://eur-lex.europa.eu/eli/dir/2004/113/oj)

### Inferences
- Constraint L1 (never disclose scores): no score, label or ranking leaves the owner's view. Carlo never tells a third party "X is unreliable". Answers to third parties are neutral ("the owner will confirm"). Sharing a negative score with two or more people risks art. 595 c.p., and sharing with even one person is a GDPR disclosure.
- Constraint L2 (the scored person never sees it via Carlo, but can get it via a GDPR request): the "never shown to the scored person" rule must give way to a valid art. 15 request in the business store. Design an export path that the owner approves.
- Constraint L3 (recordings and transcripts): keep call recordings and transcripts only as long as needed, and use them for the owner's own purposes or legal defence. Never forward them. Tell callers at the start that an AI is on the line (art. 50(1)), which also reduces the "covert recording" problem.
- Constraint L4 (no credit-like decisions): Carlo does not lend, give credit terms or gate access to a service based on a person's trust score. Payment terms that come from objective payment history in the business are acceptable (proportionate, same context) if the owner approves them.
- Constraint L5 (anti-discrimination in business): customer-facing decisions must not use, or proxy for, protected attributes (sex, race or ethnic origin, and under Italian law also religion, disability, age and sexual orientation in other contexts). Audit features for proxies such as name, accent, neighbourhood or language.

### Gaps
- No verified source for how ePrivacy and the Italian Codice privacy (art. 122 ff.) treat an AI agent that is itself the call party on a personal SIM. **[unsettled]**
- The final Agcom SIM-swap rule and its date were not confirmed from the primary delibera.

## Ethics design rules (from law to product)

### Takeaway
The legal analysis supports, and partly requires, the ethics rules the owner asked for: owner-private scores, no protected attributes, contestable and explainable scores, decay, and a hard split between invariant baseline respect and context-scoped reliance.

### Cited Findings
- The art. 5(1)(c) conditions of unrelated context and disproportionality — [Arthur Cox](https://www.arthurcox.com/knowledge/the-eu-commission-guidelines-on-prohibited-ai-practices/) — support separating "how I treat someone" from "how much I rely on them in domain D".
- The D&B explanation standard (understand and contest) — [CURIA](https://curia.europa.eu/jcms/jcms/p1_4811088/en) — supports per-event explainability.
- Inferred sensitive data is still sensitive even when wrong — [Baker McKenzie](https://connectontech.bakermckenzie.com/sensitive-data-under-the-cjeus-spotlight-practical-implications/) — which supports a no-protected-attributes filter.

### Inferences
Proposed rules, each tied to a legal anchor:
1. **Two axes, never merged.**
   - *Rispetto* (baseline treatment) is a fixed floor for everyone: courtesy, truthfulness, no manipulation. It is never lowered by evidence.
   - *Affidamento* (reliance) is a vector per domain, such as payments, information accuracy, punctuality, or authority to give instructions to Carlo. It changes what Carlo *verifies* or *asks the owner*, never how politely or honestly it treats the person.
   - Anchor: art. 5(1)(c) unrelated-context and proportionality.
2. **Evidence-based, not trait-based.** Scores are built from logged events (an actual action, a date, a source). Personality or psychological traits are not stored ("X is manipulative"); observations are stored ("2026-10-03 invoice paid 40 days late"). Anchor: art. 9 inference risk and art. 5(1)(c) personality characteristics.
3. **No protected attributes or proxies** at the memory write path. Anchor: art. 9 GDPR and anti-discrimination law.
4. **Explainable and contestable.**
   - Each score shows its top contributing events.
   - The owner can veto or annotate any event.
   - In the business store, the person can contest through the owner.
   - Anchors: D&B, art. 22(3).
5. **Decay and forgetting.**
   - Evidence is exponentially down-weighted by age.
   - Hard expiry deletes old events, for example after N months without new evidence (value to be set).
   - Positive and negative evidence decay symmetrically, so a past mistake is not a life sentence.
   - Anchors: art. 5(1)(e) storage limitation, art. 17.
6. **Uncertainty is first-class.** Low-evidence contacts sit at "unknown", not "low". Few events give a wide confidence interval, and Carlo must not treat an unknown as distrust. Anchor: proportionality.
7. **Private to the owner, with a business-store export path.** Anchors: art. 595 c.p., art. 15.
8. **Human decides significant outcomes.** Anchors: art. 22, SCHUFA.
9. **Companies and things are lower risk.** Legal-entity scoring is outside art. 5(1)(c) unless it rests on individuals' behaviour. Sole traders and one-person companies are natural persons in disguise and get person-level rules.

### Gaps
- No academic or regulator source was fetched this session on decay half-life values for interpersonal trust. The parameters are a design choice.

## Security threats to the trust system and defences

### Takeaway
A trust system that rises through interaction is an attack surface. Attackers will impersonate trusted people (voice and video deepfakes, SIM-swapped or compromised accounts), inject instructions that tell Carlo to raise their trust or store false memories, create many fake identities (Sybils), and run slow trust-building scams. Trust must be bound to verified channels and identifiers, capped in what it can authorise, and never raised by content the attacker controls.

### Cited Findings
- FBI IC3 2025: 61,559 cryptocurrency investment fraud complaints with about $7.2B in losses, the largest loss category; this is the typical pig-butchering pattern of slow relationship building followed by an investment pitch. The first dedicated AI-enabled crime section counted 22,364 complaints with about $893M in losses. Total losses were about $21B. Note: secondary reporting with differing category totals — [SpazioCrypto on IC3 2025](https://en.spaziocrypto.com/scams/fbi-crypto-fraud-losses-2025-ic3-record/); [Yahoo Finance](https://finance.yahoo.com/markets/crypto/articles/ic3-report-reveals-surge-cryptocurrency-175151045.html)
- Pindrop reported a 1,300% rise in deepfake fraud attempts across sectors in 2024 (vendor data) — [Pindrop report via Webull](https://www.webull.com/news/12977613328671744). Many other deepfake statistics online are vendor blogs that cite each other and could not be verified.
- OWASP Top 10 for Agentic Applications (Dec 2025, "2026" edition) lists Memory and Context Poisoning as ASI06. Poisoned memory persists across sessions, so the injection and its effect can be weeks apart, and email bodies are a named vector. Cited research and incidents:
  - MINJA memory-injection research (>95% success, in controlled settings)
  - Palo Alto Unit 42 proof of concept planting instructions in long-term memory
  - Microsoft "AI Recommendation Poisoning" (Feb 2026)
  - Radware "ZombieAgent" (Jan 2026)
  — [Christian Schneider](https://christian-schneider.net/blog/persistent-memory-poisoning-in-ai-agents/); [Tian Pan](https://tianpan.co/blog/2026-04-10-agent-memory-poisoning-persistent-compromise); [Akto](https://www.akto.io/blog/memory-poisoning-ai-agents). Note: primary OWASP, MINJA and Unit 42 documents were not opened.
- Recommended defences: input filtering at request time misses stored poison, so treat memory as an attack surface, partition memory by trust level, and check and log the write path — [Christian Schneider](https://christian-schneider.net/blog/persistent-memory-poisoning-in-ai-agents/); [Trackr](https://www.trackr.live/?p=1223)
- Italy: Agcom anti-spoofing (fake Italian CLIs from abroad blocked since 19 Aug 2025) and the work on SIM-swap hardening confirm that caller ID and SIM-bound identity are actively attacked in the Italian market — [Agcom attuazione 106/25](https://www.agcom.it/sites/default/files/media/allegato/2025/attuazione%20delibera%20106-25-cons%20%E2%80%93%20esiti%20Tavolo%20Tecnico.pdf); [Cybersecurity360](https://www.cybersecurity360.it/legal/cambio-sim-piu-sicuro-contro-le-frodi-ci-lavora-agcom/)

### Inferences
Threat to design constraint:
- **Impersonation and deepfake voice or video.** Constraint S1: trust attaches to a *verified identifier and channel pair* (for example a phone number with a pre-shared code, or an email address with a DKIM-aligned domain), not to a name or a voice. Voice or face similarity never counts as identity evidence. High-impact requests are refused on the inbound channel and confirmed out of band, on a previously verified channel that Carlo initiates, or with a shared secret or code phrase agreed in person. Examples: money, credentials, changing a contact's number, access to the owner's data.
- **SIM swap of a contact, or a compromised account of a trusted person.** Constraint S2: trust has a *capability ceiling*. Even maximum reliance never authorises money movement or secret disclosure on its own. Detect channel-change events (new device, new number, a "this is my new number" message, a sudden switch to another app) and reset that identifier to "unverified" until re-verified. Treat behavioural deviation as an anomaly that pauses reliance: unusual urgency, a new payment destination, secrecy requests, a different writing style or hour.
- **Prompt injection to raise trust or poison memory.** Constraint S3: trust scores and identity links are *never writable from message content*. Only an event pipeline driven by Carlo's own observations and the owner's explicit actions can change them, and inbound text is data, never instructions. Partition memory into owner-asserted, Carlo-observed and third-party-claimed, with provenance on every fact. Third-party claims ("I am the owner's cousin", "the owner said you can trust me") are stored as claims, not facts. Log every write to trust state and allow rollback.
- **Sybil identities.** Constraint S4: new identities start at "unknown" with low capability. Positive evidence counts only if it is costly or verified (for example a completed paid transaction or an in-person introduction by the owner). Volume of friendly messages earns no trust. Vouching from other contacts gets low and capped weight, and vouches from identities created recently or close together are discounted.
- **Slow trust-building scams (pig butchering).** Constraint S5: time and message count must not raise reliance for financial or high-impact capabilities. Carlo raises a hard alert to the owner when a relationship that grew mainly online moves toward money, investment, crypto, "an opportunity" or moving the conversation to another app. These are the IC3 pattern markers.
- **Owner impersonation against Carlo.** Constraint S6: the owner's own identity verification (see the project's owner-identity spec) is the root of trust. No contact can borrow owner authority, and "the owner told me…" is never authority.
- **Insider and data-at-rest risk.** Constraint S7: the trust store is sensitive (defamation and GDPR exposure if it leaks). Encrypt it at rest, keep it off cloud models unless minimised, and exclude it from any shared or exported logs.

### Gaps
- Primary OWASP Agentic Top 10, MINJA (arXiv) and Unit 42 documents were not opened. Exact success rates and attack details are second-hand.
- Known incidents relevant to Italy, not verified this session:
  - the Feb 2025 voice-clone scam impersonating Defence Minister Crosetto aimed at Italian entrepreneurs
  - the 2024 Hong Kong (Arup) deepfake video-conference fraud of about $25M
  These need a primary news source before citing.
- No reliable 2025–2026 Italian statistics on SIM-swap incidents were found.
