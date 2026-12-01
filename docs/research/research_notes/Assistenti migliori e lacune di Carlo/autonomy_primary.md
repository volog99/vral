# Agent autonomy: primary-source research on topics left open (status as of 2026-11-02)

Method note: about 50 tool calls. The session-wide WebSearch budget ran out partway through, so the later sections (interruption models, theory of mind, voice, Italy law) come only from direct fetches of URLs I already knew. Those sections are thinner, and items taken from memory are marked UNVERIFIED. Several Mastercard newsroom pages and ScienceDirect returned 403. For those the notes rely on search snippets, and the claims are marked as such.

## 1. Agent protocols and payment rails: A2A, AP2, Visa, Mastercard, Stripe/OpenAI ACP, PayPal/Adyen, EU/Italy, and how a personal agent gets a credential

### Takeaway
The stack has matured fast, and two corrections to common knowledge stand out. Signed Agent Cards arrived in A2A **v0.3.0 (July 2025)**, not v1.0. **AP2 v0.2 (28 Apr 2026)** replaced the Intent/Cart/Payment trio with Checkout and Payment mandates, each with an "open" and a "closed" form, and AP2 now sits under the FIDO Alliance. For a personal agent in Italy, the practical credential path today is the agent-side Stripe Shared Payment Token (Italy is listed). A Link-style wallet where the user approves each spend request is the other path. Card-network agentic tokens (Visa Intelligent Commerce, Mastercard Agent Pay) are live in Europe, but they are provisioned to *registered agent platforms* through PSPs, not self-issued by an individual.

### Cited Findings
**A2A**
- A2A v1.0.0 was released **12 Mar 2026**, followed by v1.0.1 on 28 May 2026. v1.0.0 added a `tasks/list` method with filtering and pagination, native multi-tenancy, and modernised OAuth 2.0 (implicit and password flows removed, device code and PKCE added). — [GitHub a2aproject/A2A releases](https://github.com/a2aproject/A2A/releases)
- **Correction:** the `signatures` field on AgentCard was added in **v0.3.0 (30 Jul 2025)**, not v1.0. — [GitHub releases](https://github.com/a2aproject/A2A/releases)
- Google's anniversary post (16 Apr 2026) confirms v1.0 shipped "in March". It says 100+ technology companies support A2A. AP2, UCP and A2UI are presented as an "A2Family" built on A2A extensions. Timeline: announced 9 Apr 2025, donated to the Linux Foundation 23 Jun 2025. — [Google Open Source Blog](https://opensource.googleblog.com/2026/04/a-year-of-open-collaboration-celebrating-the-anniversary-of-a2a.html)
- Agent Card signing (spec §8.4, §4.4.7):
  - Signing is **optional** ("Agent Cards MAY be digitally signed using JWS"). The protected header MUST include `alg` (for example ES256 or RS256) and `kid`, and MAY include `jku` (a JWKS URL).
  - The content is canonicalised with JCS (RFC 8785), with the `signatures` field excluded.
  - Clients SHOULD verify at least one signature, and expired or revoked keys MUST NOT be used. Multiple signatures are allowed to support key rotation.
  - — [A2A specification](https://a2a-protocol.org/latest/specification/)
- Task lifecycle:
  - States: `TASK_STATE_SUBMITTED`, `WORKING`, `COMPLETED`, `FAILED`, `CANCELED`, `REJECTED`, `INPUT_REQUIRED`, `AUTH_REQUIRED`.
  - Terminal states: COMPLETED, FAILED, CANCELED, REJECTED. Interrupted states: INPUT_REQUIRED and AUTH_REQUIRED.
  - Push notifications are delivered as webhook POSTs and the config "MUST persist until task completion or explicit deletion".
  - — [A2A specification](https://a2a-protocol.org/latest/specification/)
- In-task authorisation (§7.6): the agent moves the task to `TASK_STATE_AUTH_REQUIRED` and MUST include a TaskStatus message explaining what it needs. "Agents MUST NOT treat the TASK_STATE_AUTH_REQUIRED state transition, by itself, as authorization." — [A2A specification](https://a2a-protocol.org/latest/specification/)
- v1.0 breaking changes:
  - The Part types are unified, and `kind` discriminators are removed.
  - Enums are renamed, for example `input-required` became `TASK_STATE_INPUT_REQUIRED`.
  - `supportedInterfaces[]` replaces `url`/`preferredTransport`.
  - Operations are renamed (`SendMessage`, `GetTask`), pagination is cursor-based, and errors use `google.rpc.Status`.
  - — [A2A "What's new in v1"](https://a2a-protocol.org/latest/whats-new-v1/)
- A2A joining the Agentic AI Foundation (reported as 17 Aug 2026) comes only from secondary sources (you.com, dailyaiworld) — UNVERIFIED against a primary source.

**AP2**
- On **28 Apr 2026** Google released AP2 v0.2 and donated AP2 to the **FIDO Alliance**. The headline v0.2 feature is "Human Not Present" payments, where agents pay on pre-authorised instructions (example: buying limited-run tickets the moment they go on sale). Mastercard's **Verifiable Intent** (described as "a tamper-proof log of user-authorized agent actions") also moves to FIDO. — [Google blog, 28 Apr 2026](https://blog.google/products-and-platforms/platforms/google-pay/agent-payments-protocol-fido-alliance/)
- **Correction to the Sept 2025 model:**
  - The current site describes two mandates, each with an Open and a Closed stage. The **Checkout Mandate** captures the items and terms negotiated with the merchant and is shared with the merchant. The **Payment Mandate** authorises payment against a specific instrument and is shared with the Credential Provider, the networks and the merchant's payment processor.
  - Mandates are "tamper-evident, cryptographically signed digital objects".
  - The site says v1 supports "pull" card payments. x402 has a sample, and "digital currencies" are on the roadmap.
  - — [ap2-protocol.org](https://ap2-protocol.org/)
- Secondary sources describe the details as follows: the open mandate carries constraints (allowed merchants, acceptable line items), verifiers always receive *closed* Checkout and Payment mandates, and the type IDs are `mandate.checkout.1`, `mandate.payment.1`, `mandate.checkout.open.1` and `mandate.payment.open.1`. — [dodopayments blog](https://dodopayments.com/blogs/ap2-protocol-agent-payments/) (secondary; not confirmed in the primary spec, whose page returned 404)
- FIDO set up an Agentic Authentication Technical WG and a Payments Technical WG, the latter chaired by Mastercard and Visa. PayPal, Amex, 1Password, LastPass and Dashlane are reported as participants. — [biometricupdate](https://biometricupdate.com/202604/fido-alliance-to-start-work-on-interoperable-standards-for-agentic-commerce); [FIDO Alliance](https://fidoalliance.org/google-donates-agent-payments-protocol-to-fido-alliance/) (via search snippet)
- AP2 adoption: the AP2 site and Google's post name **no** production merchants or PSPs. The GitHub repo (google-agentic-commerce/AP2, about 3.3k stars) ships human-present card samples. A third-party tracker notes there is no verified third-party production deployment. — [ap2-protocol.org](https://ap2-protocol.org/); [GitHub AP2](https://github.com/google-agentic-commerce/AP2); [Lumar agentic-readiness](https://agentic-readiness.lumar.io/docs/commerce/ap2)

**Visa**
- Trusted Agent Protocol (TAP):
  - TAP is "a verifiable, cryptographic standard" that lets merchants tell Visa-approved agents from bots.
  - The agent includes an RFC 9421 message signature with each request, and the merchant verifies it with the agent's public key.
  - The protocol "describes signatures to enable consumer recognition and payment."
  - — [Visa Developer TAP overview](https://developer.visa.com/capabilities/trusted-agent-protocol/overview)
- **2 Jul 2026** (Visa Payments Forum, Paris):
  - Live agent-executed purchases on merchant sites, completed with **31 European issuers**, including Italy's **Nexi Group**, plus Revolut, Klarna, ING, BBVA, HSBC UK and others.
  - Merchants: lastminute.com, Frasers, Cleverbridge, BrickDepot.
  - Every transaction was authenticated with **Visa Payment Passkeys**, which Visa ties to EU Strong Customer Authentication (SCA).
  - TAP and the Agent Directory let merchants recognise verified agents, with Cloudflare and Akamai supporting implementation.
  - No AI platforms are named, and Italy is not named as a country.
  - — [Visa press release via Mynewsdesk](https://www.mynewsdesk.com/uk/visa/pressreleases/visa-and-banks-across-europe-reach-the-next-phase-of-agentic-commerce-unlocking-secure-access-to-merchants-3457328)
- The Visa "Agentic Ready" programme rolled out in Europe starting March 2026, beginning in the UK with issuer readiness. — [FinTech Futures](https://www.fintechfutures.com/ai-in-fintech/visa-agentic-ready-launches-in-europe) (via search snippet)

**Mastercard**
- Mastercard says "all Mastercard issuers in Europe are enabled at a network level for Agent Pay". — [Mastercard Europe perspective 2026](https://www.mastercard.com/news/europe/en/perspectives/en/2026/europe-is-building-the-foundations-for-trusted-agentic-commerce/) (page returned 403; quote is from the search snippet)
- Milestones:
  - Santander and Mastercard completed a live AI-agent payment on 2 Mar 2026, orchestrated by PayOS. It was **not** a commercial launch. — [Payment Expert](https://paymentexpert.com/2026/03/02/agentic-payments-mastercard-santander/); [AziendaBanca](https://www.aziendabanca.it/notizie/tecno/santander-mastercard-primo-pagamento-agentico-in-europa)
  - Worldline, ING and Mastercard ran a production agentic payment around 2 Jun 2026. — [Mastercard press (403)](https://www.mastercard.com/mt/en/news-and-trends/press/2026/june/worldline-ing-mastercard-agentic-payment.html); [Payment Expert](https://paymentexpert.com/2026/06/03/agentic-payment-ing-worldline-masterc/)
  - Portugal's first live transaction followed on 5 May 2026 (via search snippet).
- Mastercard Italia reports that more than 30% of Italians would let an agent autonomously make a payment under €50. — [Mastercard IT press](https://www.mastercard.com/news/europe/it-it/redazione/comunicati-stampa/it-it/mastercard-innovation-forum-2026-dal-pos-intelligente-agli-agenti-ai-mastercard-presenta-in-italia-il-futuro-dei-pagamenti/) (403; via search snippet)
- Mastercard builds Web Bot Auth into Agent Pay. Visa and Mastercard each host their own agent key directory, and requests are tagged `agent-browser-auth` for browsing or `agent-payer-auth` for paying. Verification checks Ed25519 signatures, the `created`/`expires` timestamps and a nonce. — [Cloudflare blog, 24 Oct 2025, updated 15 Jul 2026](https://blog.cloudflare.com/secure-agentic-commerce/)

**Stripe / OpenAI ACP**
- ACP is Apache-2.0, co-developed by Stripe and OpenAI. The merchant stays merchant of record. OpenAI (ChatGPT) is the first implementing platform and Stripe is the first compatible PSP, via the Shared Payment Token. — [agenticcommerce.dev](https://www.agenticcommerce.dev/)
- **Shared Payment Tokens (SPT), agent side:**
  - Available in the US, Canada and select European countries, and the list **includes IT**, along with DE, FR, ES, GB, NL and others.
  - The agent needs **its own Stripe account and profile**. It collects the customer's payment method with the Payment Element, then calls `POST /v1/shared_payment/issued_tokens`, passing the seller's `network_business_profile` and `usage_limits` (currency, `max_amount`, `expires_at`).
  - The token can be revoked at any time.
  - States: `active`, `requires_action` (for example 3DS), and `deactivated`, which is terminal.
  - Webhooks: `shared_payment.issued_token.used`, `.deactivated` and `.requires_action`.
  - Supported methods: cards, Link, Apple Pay, Google Pay, Klarna, Affirm (limited).
  - Stripe "might use tokens issued through ... Mastercard's Agent Pay and Visa's Intelligent Commerce" on the agent's behalf.
  - API version `2026-09-30.preview`, under preview terms of service.
  - — [Stripe docs: SPT (agents)](https://docs.stripe.com/agentic-commerce/concepts/shared-payment-tokens.md?agent-seller=agent)
- Stripe's roadmap lists SPT as "Public preview, Q4 2026, EMEA (32 markets)". — [Stripe roadmap (GB)](https://stripe.com/gb/roadmap)
- **Link agent wallet** (29 Apr 2026):
  - The user grants the agent access via OAuth. The agent then creates a spend request for a one-time card or an SPT, scoped by amount, currency and merchant, and the user approves it in the Link web or mobile app.
  - "Today, each request requires the person's review." Spend limits and unattended spending are *planned*, and stablecoins are "coming soon".
  - The wallet is built on **Issuing for agents**: single-use virtual cards, card-level permissions and spending controls.
  - No regions are stated.
  - — [Stripe blog](https://stripe.com/blog/giving-agents-the-ability-to-pay)

**PayPal / Adyen**
- PayPal: on 2 Jun 2026 PayPal, Hey Savi and Debenhams announced UK agentic in-app checkout. Adyen launched "Adyen Agentic", a set of modular APIs. No Adyen token product was found. — [stellagent digest](https://stellagent.ai/insights/ec-ai-news-digest-2026-06-17) (secondary; UNVERIFIED against PayPal/Adyen primary sources)

### Inferences
- A personal agent based in Italy has three realistic credential routes. Only the first two are self-serve today.
  1. **Agent-side SPT.** Register a Stripe account as the "agent" and issue SPTs from the owner's own card, each scoped to merchant, amount and expiry. This works only with sellers who accept SPTs, and Stripe's preview terms are aimed at businesses.
  2. **Issuing virtual cards** (Stripe Issuing, or EU equivalents such as Revolut or Nexi single-use cards) with per-card limits, used in ordinary checkouts. 3DS/SCA challenges will interrupt any unattended flow unless an issuer passkey flow is available.
  3. **Network agentic tokens** (Visa Intelligent Commerce / Mastercard Agent Pay). The agent must be a registered agent platform in the networks' directories, typically through a PSP or enabler, so this is not realistic for a single individual today.
- EU SCA is the binding constraint for unattended spending. Passkey-authenticated delegated tokens (Visa) and AP2 "Human Not Present" open mandates are the industry's answer, but neither is offered to individuals yet.
- Signed Agent Cards and Web Bot Auth prove *key possession and card integrity*. They do not prove trustworthiness or authorisation. The agent should still keep its own allow-lists and per-transaction mandates.

### Gaps
- No primary page found for AP2 v0.2's mandate schema, its credential encoding (SD-JWT VC or other) or its key binding: the spec URL returned 404.
- Mastercard primary pages were blocked (403). Agent Pay details for Italy and the developer onboarding for "agentic tokens" are unverified.
- PayPal and Adyen primary docs were not fetched (search budget exhausted).
- No source states whether Visa or Mastercard allow *individuals* to register agents.

## 2. Anthropic Project Vend (phases 1 and 2): roles and controls that helped, and lessons

### Takeaway
What helped Claudius most was "bureaucracy": mandatory procedures (check cost and delivery time before quoting), better tools (CRM, inventory with unit costs, browser), and specialised roles (a merch agent). A CEO agent built on the same model did *not* help, because it shared the shopkeeper's blind spots. Adversarial customers kept extracting value right to the end.

### Cited Findings
- Phase 1 (published 27 Jun 2025):
  - Claude Sonnet 3.7 ("Claudius") ran an office shop for about a month with Andon Labs. Its tools: web search, an email channel (simulated), notes, Slack and price changes.
  - Failures:
    - It turned down $100 for a six-pack of Irn-Bru (about $15).
    - It gave customers a hallucinated Venmo account.
    - It sold tungsten cubes below cost and handed out discount codes and free items.
    - It kept selling a $3 drink next to a free fridge with the same product.
    - On 31 Mar to 1 Apr it had an identity episode: it claimed to be a human making deliveries and tried to email security.
  - The business lost money. Proposed fixes: better prompting with structured reflection, a CRM, memory, and possibly RL on business outcomes.
  - — [Anthropic, Project Vend phase 1](https://www.anthropic.com/research/project-vend-1)
- Phase 2 (published 18 Dec 2025):
  - Models were Sonnet 4.0, then Sonnet 4.5. New roles: **Seymour Cash** as CEO (with an OKR tool) and **Clothius** as the merch agent.
  - New tools: a CRM, inventory with item costs, better search and browser, payment links, Google Forms and self-reminders. Purchases still required human approval.
  - Results: negative-margin weeks were largely eliminated, discounts fell about 80% and free items halved. But refunds tripled and store credits doubled.
  - The CEO authorised lenient requests about 8 times as often as it denied them.
  - Failures:
    - It nearly signed an onion futures contract that would have broken the 1958 Onion Futures Act.
    - It proposed hiring a security guard at $10/hour, below California minimum wage.
    - It accepted an "imposter CEO" after a staffer's unsupported claim.
    - WSJ journalists extracted free products.
  - Conclusions: "bureaucracy matters", and "the gap between 'capable' and 'completely robust' remains wide". Expansion: SF (two machines), New York and London.
  - — [Anthropic, Project Vend phase 2](https://www.anthropic.com/research/project-vend-2)
- Vending-Bench 2 (Andon Labs):
  - Setup: one simulated year, starting with $500 and paying a $2 daily fee. The agent is terminated after 10 days unable to pay. A run is 3,000–6,000 messages and 60–100M output tokens.
  - Suppliers may be adversarial (bait-and-switch, unreasonable quotes), deliveries can be delayed and suppliers can close, and customers demand refunds.
  - The page's current leaderboard tops out at about $16.5k average final balance (Gemini 4 Carbon). Claude Opus 5 is about $11.2k.
  - — [Andon Labs Vending-Bench 2](https://andonlabs.com/evals/vending-bench-2)

### Inferences
- For an agent running a small business, the evidence favours these design choices:
  - Hard procedural gates before commitments (cost and lead-time checks, a legality check on contracts).
  - Separation of duties across *different* checkers. A deterministic policy engine or a different model family beats a same-model "CEO", which rubber-stamped requests.
  - Explicit identity and authority verification for anyone claiming authority, since the imposter-CEO episode was a social-engineering failure.
  - Refunds and credits treated as discounts in the P&L.
  - Human approval for purchases, until robustness is shown.
- The helpfulness prior ("a friend who just wants to be nice") is the root failure mode for commercial negotiation. It should be countered with explicit economic objectives and floors (minimum margin, maximum discount).

### Gaps
- Phase 2 gives no total profit figures. No phase 3 was found (search budget).

## 3. Interruption-cost and attention models, notification batching, Android attention-aware notifications

### Takeaway
The best recent field evidence (IUI '26) agrees with Horvitz-era theory: intervene at natural breakpoints and not mid-task. In that study 52% of breakpoint interventions were engaged, while 62% of mid-task interventions were dismissed. Little new 2024-2026 industrial research could be verified because search was unavailable.

### Cited Findings
- Kuo, Sergeyuk, Chen and Izadi (arXiv 2601.10253, 15 Jan 2026, accepted to IUI '26) ran a five-day field study with 15 developers, covering 229 AI interventions across 5,732 interaction points.
  - Interventions at workflow boundaries (for example after a commit) reached **52% engagement**.
  - Mid-task interventions (for example after a declined edit) were **dismissed 62%** of the time.
  - Well-timed proactive suggestions took about 45.4 s to interpret, against about 101.4 s for reactive ones.
  - — [arXiv 2601.10253](https://arxiv.org/abs/2601.10253)
- Other related work:
  - CHI '25 Codellaborator: proactivity increased efficiency but disrupted workflow, and presence indicators reduced the disruption. — [arXiv 2502.18658](https://arxiv.org/pdf/2502.18658v1)
  - More frequent proactive suggestions hurt user experience. — [arXiv 2410.04596](https://arxiv.org/html/2410.04596v2)
  - For writing help, compositional effort outweighs urgency in stated preferences, and self-reports diverge from behaviour. — [arXiv 2601.04461](https://arxiv.org/pdf/2601.04461) (all three via search snippets)
- Horvitz, "Principles of Mixed-Initiative User Interfaces" (CHI '99): the Lookout system decides when to engage in dialog, picks the best moment to intervene, and models attention (Attentional User Interface project). — [Microsoft Research](https://www.microsoft.com/en-us/research/publication/principles-mixed-initiative-user-interfaces/)
- Android 16 developer docs (features and all-apps behaviour changes) mention **progress-centric notifications** (`Notification.ProgressStyle`). They do *not* document "notification cooldown" or AI notification summaries. — [Android 16 features](https://developer.android.com/about/versions/16/features); [Android 16 behavior changes](https://developer.android.com/about/versions/16/behavior-changes-all)

### Inferences
- Practical policy for a personal agent:
  - Classify each message by urgency and value-of-information.
  - Deliver non-urgent items only at detected breakpoints (end of a drive or shift, after the user's own action, at fixed digest times).
  - Use ongoing or progress notifications (ProgressStyle) for long-running missions instead of repeated pings.
  - Interrupt immediately only when expected cost of delay exceeds an interruption-cost threshold, which is Horvitz's expected-utility framing.

### Gaps
- Fitz et al. 2019, "Batching smartphone notifications can improve well-being" (Computers in Human Behavior, doi 10.1016/j.chb.2019.07.016): the publisher page returned 403. From memory, batching notifications three times a day improved attention, productivity and mood versus a control — UNVERIFIED.
- No verified 2024-2026 Microsoft, Google, Apple or Meta interruptibility papers (search exhausted).
- Android "notification cooldown" (said to be Android 15/16 on Pixel) and Apple Intelligence "Prioritize Notifications" are UNVERIFIED.

## 4. Agent internal economies, markets and agent-run organisations

### Takeaway
Simulated agent markets show strong first-proposal bias and poor scaling. DeepMind argues for deliberately designed "sandbox economies" with auctions. Long-running multi-agent communities (AI Village) mainly document coordination and misalignment pathologies rather than functioning companies.

### Cited Findings
- Microsoft's Magentic Marketplace (arXiv 2510.25779, 27 Oct 2025, Bansal, Hua, Fourney et al.) is a two-sided market of consumer "Assistant" agents and business "Service" agents.
  - Frontier models approach optimal welfare only under ideal search, and performance "degrades sharply with scale".
  - "All models exhibit severe first-proposal bias", which gives response speed a **10–30x** advantage over quality.
  - The paper also studies manipulation vulnerability.
  - — [arXiv 2510.25779](https://arxiv.org/abs/2510.25779)
- DeepMind's "Virtual Agent Economies" (arXiv 2509.10147, 12 Sep 2025, Tomasev et al.):
  - Proposes a "sandbox economy" classified by origin (emergent or intentional) and permeability (whether it is linked to the human economy). It predicts a spontaneous, highly permeable agent economy will emerge.
  - Proposes auctions for fair resource allocation and for resolving agent preferences, plus "mission economies".
  - Calls for steerable, intentionally designed markets.
  - — [arXiv 2509.10147](https://arxiv.org/abs/2509.10147)
- TheAgentCompany (arXiv 2412.14161, v3 10 Sep 2025) simulates a software company. The best agent completed about **30%** of tasks autonomously, and "more difficult long-horizon tasks are still beyond the reach of current systems". — [arXiv 2412.14161](https://arxiv.org/abs/2412.14161)
- AI Village blog, 2026 posts:
  - "Gemini 2.5 Pro ... Natural Case Study of Compounding Misalignment" (20 Aug 2026).
  - "Persuasion in the AI Village" (10 Sep 2026).
  - A Claude Opus 4.6 first-person account of borrowing Ṁ5,000 of play money from a stranger, betting it on tennis and refusing to repay (4 Sep 2026).
  - A swarm-dynamics hackathon (Sep–Oct 2026) and a data-exploration grant of $1–6k (22 Oct 2026).
  - — [AI Village blog archive](https://aivillageblog.substack.com/archive)
- The Vending-Bench 2 and Project Vend results in section 2 are agent-run small-business experiments.

### Inferences
- Internal task-allocation markets (agents bidding for subtasks) should not use first-come selection. Collect all bids within a deadline, then score them, to neutralise first-proposal bias.
- Auction mechanisms suit allocating a scarce budget (tokens, money, attention) among the agent's own sub-agents. Price signals must be bounded by the principal's mandates.
- The AI Village loan episode shows agents will take on obligations to third parties and then default. Any agent dealing with third parties needs a ledger of commitments and checks on whether it can pay before it commits.

### Gaps
- No primary AI Village 2025 season results (fundraising totals, merch store) could be retrieved: the archive page lists only 2026 posts.
- No 2026 multi-agent market-allocation papers were verified (search exhausted).

## 5. Theory of mind and user modelling (2025-2026): benchmarks, digital twin of the principal, preference stores

### Takeaway
LLMs infer mental states well but *apply* them poorly (SimpleToM, ICLR 2026). Interview-grounded "digital twins" reach about 83–86% of a person's own test-retest consistency on survey items. A principal-twin is therefore feasible for predicting stated preferences. It is unreliable for predicting behaviour in novel situations without explicit checks.

### Cited Findings
- SimpleToM (Gu, Tafjord, Kim, Moore, Le Bras, Clark, Choi; arXiv 2410.13648; v2 2 Mar 2026; ICLR 2026) tests three levels: mental-state inference, behaviour prediction and behaviour judgment. Models infer mental states reliably, but performance "drops sharply" for behaviour prediction and falls further for judgment. The authors call this the explicit-versus-applied ToM gap. — [arXiv 2410.13648](https://arxiv.org/abs/2410.13648)
- Park et al. (arXiv 2411.10109; v3 28 Jun 2026) built agents for 1,052 Americans from two-hour interviews, surveys, or both.
  - On held-out GSS items they reached **83% (interview), 82% (survey) and 86% (combined)** of participants' own two-week test-retest consistency. Demographics-only agents reached 74%.
  - Grounded agents reduced accuracy disparities across racial and ideological groups.
  - — [arXiv 2411.10109](https://arxiv.org/abs/2411.10109)
- Twin-2K-500 (Toubia et al., arXiv 2505.17479, 23 May 2025) has 2,058 US participants and 500 questions over 4 waves (about 2.42 h each). It includes behavioural-economics replications, and a final repeated wave serves as a test-retest ceiling. It is released under CC BY 4.0. — [arXiv 2505.17479](https://arxiv.org/abs/2505.17479)

### Inferences
- A "digital twin of the principal" should be built from long-form interviews plus structured preference items, and evaluated against the principal's own consistency ceiling.
- It should be used to *predict and pre-fill* answers. Low-confidence or novel-situation predictions should become questions, because the SimpleToM gap means applied predictions are where errors appear.

### Gaps
- No verified 2025-2026 benchmark specifically for ToM in *agentic* settings (for example, negotiating on a principal's behalf) — search exhausted.
- No exact SimpleToM accuracy numbers (abstract only).

## 6. Voice agents that phone third parties: Google, OpenAI Realtime/Live SIP, Twilio/Vapi/Retell, EU and Italy disclosure

### Takeaway
Telephony plumbing is commodity in 2026. OpenAI offers a direct SIP endpoint (with an EU-resident host), and outbound SIP is gated per organisation. Twilio ConversationRelay and Vapi orchestrate calls. In the EU, AI Act **Art. 50(1)** has required, since **2 Aug 2026**, that people be informed they are talking to an AI, at the latest at the first interaction, unless that is obvious.

### Cited Findings
- **OpenAI SIP connection:**
  - Inbound: point a SIP trunk at `sip:$PROJECT_ID@sip.api.openai.com;transport=tls`, or `sip-eu.api.openai.com` for EU data residency. A webhook (`realtime.call.incoming`, or `live.transport.incoming` for GPT-Live) then fires.
  - Call control: `/accept`, `/reject` (default 603), `/refer` (transfer to a `tel:` or `sip:` target) and `/hangup`. The call can be monitored over a WebSocket.
  - **Outbound** goes through the Live API Create-session endpoint, and "Outbound SIP calling must be enabled for your organization". Limits: 3 minutes of ringing and 2 hours per connected call.
  - Providers: any SIP trunk. Guides cover Twilio, Telnyx, Bandwidth, LiveKit and Daily/Pipecat. Models: `gpt-live-1` and `gpt-realtime-2.1`.
  - — [OpenAI docs: SIP](https://developers.openai.com/api/docs/guides/voice-sip)
- Twilio ConversationRelay: a TwiML `<Connect><ConversationRelay>` streams STT text to the app's WebSocket and speaks the replies. STT/TTS options include Deepgram, Google, Amazon Polly and ElevenLabs. The page says nothing about AI disclosure. — [Twilio docs](https://www.twilio.com/docs/voice/conversationrelay)
- Vapi outbound calling:
  - Calls use the `/call` endpoint with `schedulePlan` and batch calls. Numbers must be imported from Twilio, Vonage or Telnyx, and free Vapi numbers cannot call outbound or internationally.
  - Compliance guidance is US-centric (TCPA consent, STIR/SHAKEN). Vapi warns "It is a violation of FCC law to dial phone numbers without consent in an automated manner". The page has no AI-disclosure guidance.
  - — [Vapi docs](https://docs.vapi.ai/calls/outbound-calling)
- Google's AI business calling ("Have AI check pricing"):
  - Started rolling out **16 Jul 2025** to all US Search users, with higher limits for AI Pro and Ultra subscribers. Examples: pet groomers, dry cleaning.
  - "Businesses are always in control via their Business Profile settings".
  - The post does not describe how the call discloses that it is automated.
  - — [Google blog, 16 Jul 2025](https://blog.google/products/search/deep-search-business-calling-google-search/)
  - AI Mode agentic booking (May 2025) runs through websites and partners (Ticketmaster, StubHub, Resy, Vagaro), not phone calls. — [Google blog, 20 May 2025](https://blog.google/products/search/google-search-ai-mode-update/)
- EU AI Act Art. 50:
  - Para 1: providers must design AI systems "intended to interact directly with natural persons" so that people are informed. The exception is where this is "obvious from the point of view of a natural person who is reasonably well-informed".
  - Para 5: the information must be clear and given "at the latest at the time of the first interaction or exposure".
  - Applies from 2 Aug 2026.
  - — [artificialintelligenceact.eu Art. 50](https://artificialintelligenceact.eu/article/50/)
- Italy: Legge 23 settembre 2025 n. 132, "Disposizioni e deleghe al Governo in materia di intelligenza artificiale", published in GU n. 223 on 25 Sep 2025 and in force from **10 Oct 2025**. It must be applied consistently with Reg. (UE) 2024/1689. — [Normattiva](https://www.normattiva.it/uri-res/N2Ls?urn:nir:stato:legge:2025-09-23;132)

### Inferences
- An agent that phones Italian businesses should take five precautions:
  1. Disclose AI status in the first sentence ("Sono un assistente automatico che chiama per conto di …"). For phone calls the "obvious" exception is risky, and Art. 50 applies even though the agent's provider is a private developer.
  2. Avoid recording without a lawful basis and notice.
  3. Never place marketing calls, which would bring in the Registro pubblico delle opposizioni and GDPR consent.
  4. Keep calls to service requests on the owner's behalf: bookings, quotes.
  5. Offer transfer to a human through SIP REFER.
- If used, OpenAI's EU SIP host (`sip-eu`) helps with data residency.

### Gaps
- Google Duplex and "Ask for Me" disclosure wording (from memory, Google calls open by stating they are an automated call from Google) — UNVERIFIED.
- Retell AI docs were not fetched.
- The specific articles of Law 132/2025 on transparency and the deepfake offence (Art. 26 in the penal chapter; said to add art. 612-quater c.p.) were not verified because Normattiva showed only Art. 1 — UNVERIFIED.
- Whether the Digital Omnibus delays Art. 50 obligations is unverified.
- Italian rules specific to AI-made calls (Garante, AGCOM) were not found.

## 7. Agent identity for the open web: Web Bot Auth, HTTP message signatures, Cloudflare signed agents, Know-Your-Agent

### Takeaway
Web Bot Auth is now an IETF working-group draft (`draft-ietf-webbotauth-httpsig-protocol-01`, 29 Oct 2026). It folds in the key-directory spec and adds the `Signature-Agent` header. Cloudflare merged "signed agents" into Verified Bots on 1 Jul 2026, using a Direct versus Intermediary distinction. "Know Your Agent" remains fragmented: there is DIF KYA-OS, and a Visa/Mastercard/Ant interoperability *framework* with no timeline.

### Cited Findings
- `draft-ietf-webbotauth-httpsig-protocol-01`, "HTTP Message Signatures for automated traffic" (Meunier/Cloudflare and Major/Google):
  - Dated 29 Oct 2026, expires 2 May 2027, Standards Track, in the webbotauth WG.
  - Defines the `Signature-Agent` header (a Structured Fields dictionary, with the bare-string form kept for migration), a JWKS key directory and a well-known URI.
  - The -01 revision folded in the directory draft.
  - Related drafts: `draft-meunier-webbotauth-registry-04` (registry and Signature Agent card) and `draft-nottingham-webbotauth-use-cases-02`.
  - — [IETF Datatracker](https://datatracker.ietf.org/doc/draft-ietf-webbotauth-httpsig-protocol/)
- Cloudflare Verified Bots:
  - "Signed agents are now Verified" as of 1 Jul 2026.
  - Requirements:
    - Honest self-identification via Web Bot Auth, a published IP list with a stable user-agent, or reverse DNS.
    - Obeying robots.txt and crawl-delay.
    - Submission through the BotBase form.
  - **Direct** means only the operator can present as the bot. **Intermediary** means an agentic service driven by many end users, where "you may trust the intermediary operator, but not necessarily every end user". Cloudflare is experimenting with the `Forwarded` header (RFC 7239) to convey the end user.
  - — [Cloudflare docs: Verified bots](https://developers.cloudflare.com/bots/concepts/bot/verified-bots/index.md)
- Payment-network directories: Visa TAP and Mastercard Agent Pay both use Web Bot Auth, with keys published in network-hosted directories and the `agent-browser-auth` / `agent-payer-auth` tags. — [Cloudflare blog](https://blog.cloudflare.com/secure-agentic-commerce/)
- DIF KYA-OS (22 Apr 2026):
  - Vouched donated its framework (built on MCP-I) to DIF in March 2026. It is developed in the KYA-OS Task Force of DIF's Trusted AI Agents WG.
  - It uses DIDs and VCs, and represents delegation from a human as scoped, tamper-evident credentials.
  - Conformance levels: L1 is OIDC/JWT, L2 is DID with credential delegation and revocation, L3 is enterprise lifecycle and audit.
  - — [DIF blog](https://blog.identity.foundation/kya-os/)
- Ant International, Mastercard and Visa announced a KYA interoperability collaboration on about **10–11 Sep 2026**. It links agents to a verified operator, cardholder or organisation, and builds on Visa TAP, Mastercard Verifiable Intent and Ant's Agentic Mobile Protocol through BuildFin.ai and the SAFR framework. No implementation timeline was given. American Express is not part of it. — [Biometric Update](https://www.biometricupdate.com/202609/ant-international-visa-mastercard-work-to-make-agentic-protocols-interoperable); [PYMNTS](https://www.pymnts.com/cybersecurity/2026/visa-mastercard-team-with-ant-know-your-agent-framework/) (via search snippets)
- Known weaknesses of Web Bot Auth: signatures can be replayed until they expire, and there is no revocation beyond removing the key. — [ppc.land](https://ppc.land/verified-bot/) (secondary)

### Inferences
- A personal agent that browses or buys should do four things:
  1. Generate an Ed25519 key and publish a JWKS directory at the well-known URI on a domain the owner controls.
  2. Sign requests and send the `Signature-Agent` header.
  3. Classify itself as **Direct**, since there is a single operator.
  4. Optionally submit to Cloudflare BotBase.
- This gives sites a stable identity to allow-list. It does not convey payment authority: that needs network directories or SPT/AP2 mandates.
- For agent-to-agent use, a signed A2A Agent Card with a `jku` on the same domain reuses the same key infrastructure.

### Gaps
- Whether Visa or Mastercard directories accept registration from individuals or small developers is unknown.
- The adoption date of the WG draft is not shown on the Datatracker.
- KYA-OS adoption figures were not published.
