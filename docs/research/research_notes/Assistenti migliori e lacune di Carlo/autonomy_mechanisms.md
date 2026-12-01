# Mechanisms for long-horizon autonomy in personal AI agents (state of the art 2025-2026)

Research date: 2026-11-02. Method: web search, plus fetches of primary pages where possible (METR, MCP spec changelog). Many 2026 figures come only from aggregators and are flagged where that is the case.

## 1. Long-horizon autonomy: horizon trends, durable execution, checkpointing, self-verification, ask vs act

### Takeaway
In early 2026, frontier agents completed software tasks of roughly 12-15 human-hours at 50% reliability, but only about 1 hour at 80% reliability. That gap between "can sometimes" and "reliably does" is the main engineering problem. Production autonomy now relies on durable-execution runtimes (crash-proof, resumable workflows) and on explicit ask/act policies, not on bigger models alone.

### Cited Findings
- METR's Time Horizon page uses TH 1.1, a larger task suite than TH 1.0 (March 2025) — [METR Time Horizons](https://metr.org/time-horizons/)
  - It states that "measurements above 16 hrs are unreliable with our current task suite".
  - The page has not been actively updated since 8 Sep 2026, and 99%-reliability horizons are not reported.
  - GPT-5 is about 2h17m (added 6 Aug 2025).
  - Recent additions: Opus 4.6 and GPT-5.3-Codex (20 Feb 2026), GPT-5.4 (10 Apr 2026), Gemini 3.1 Pro (15 Apr 2026), Claude Mythos Preview (8 May 2026).
  - Horizons cover software, ML and cybersecurity tasks only.
- METR estimated Claude Opus 4.6 at a 50% horizon of about 14.5 h (95% CI 6-98 h). The estimate was reportedly revised to about 12 h (11h59m at 50%, about 1h10m at 80%). The revision appears only in community posts; it is UNVERIFIED in METR's own text — [LessWrong](https://www.lesswrong.com/posts/WacuyurbABwNv8ziq/estimating-metr-time-horizons-for-claude-opus-4-6-and-gpt-5); [Manifold](https://manifold.markets/event/claude-opus-46-metr-50-time-horizon)
- Doubling time — [aiwiki](https://www.aiwiki.ai/wiki/metr_time_horizon); [Manifold](https://manifold.markets/event/best-metr-time-horizons-in-2026)
  - Long-run figure for 2019-2025: about 7 months.
  - Post-2023 fits under TH1.1: about 129-131 days. Since-2024 fit: about 89 days. These come from secondary sources.
  - The benchmark is reported as near saturation.
- Durable execution versus checkpoints:
  - Temporal argues that LangGraph checkpoints are not durable execution, because a run lives in one process and dies with it. Its plugin runs unchanged LangGraph agents as Temporal workflows with Activity retries. This is a vendor source — [Temporal](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution); [DZone](https://dzone.com/articles/recoverable-langgraph-agent-temporal)
  - The requirement is to survive crashes, deploys and multi-day waits for a human. LangGraph, Temporal, DBOS and Inngest all re-run only the step that was in flight. The trade-off: Temporal needs an operated cluster, while LangGraph writes to a checkpointer you configure — [Developers Digest](https://www.developersdigest.tech/blog/durable-execution-for-ai-agents); [HackerNoon](https://hackernoon.com/durable-execution-for-ai-agents-langgraph-dbos-inngest-and-temporal-compared)
  - Pattern "thread = workflow": each agent conversation thread is one durable workflow, with no change to agent code — [Temporal/Manetu](https://temporal.io/blog/manetu-the-thread-is-the-workflow)
- Ask vs act:
  - ClarifyBench is the first multi-turn, tool-augmented disambiguation benchmark with an LLM user simulator. It chooses questions by expected value of perfect information (EVPI) — [arXiv 2511.08798](https://arxiv.org/html/2511.08798v1)
  - AskBench uses rubric-guided RLVR to learn when and what to ask — [arXiv 2602.11199](https://arxiv.org/html/2602.11199v1)
  - ClarifyMT-Bench and its ClarifyAgent planner — [arXiv 2512.21120](https://arxiv.org/html/2512.21120v1)
  - AgentAbstain uses paired should-act / should-ask scenarios. It notes that agents fabricate missing arguments rather than ask — [arXiv 2607.10059](https://arxiv.org/pdf/2607.10059)

### Inferences
- The 50%-vs-80% gap means an agent running unattended for days needs its own reliability layers: a durable step journal, idempotent side effects, success detectors and escalation.
- The most principled ask-vs-act rule found is EVPI: ask only when the expected value of the answer exceeds the cost of interrupting.

### Gaps
- No primary METR figure for the Claude Mythos or Fable 5 horizons. One imputed 34.4 h appears on LessWrong; it is unverified.
- No numeric results retrieved for ClarifyBench, AskBench or AgentAbstain.
- No quantitative study of plan-repair success rates was found.

## 2. Proactivity: anticipating needs, interruption cost, ambient agents, event triggers

### Takeaway
Proactivity benchmarks are maturing: ProactiveBench, then ProAgentBench, then π-Bench. The persistent failure mode is false alarms, meaning the agent does not stay silent when no help is needed. The production pattern is the "ambient agent": it is driven by an event stream and reaches the human only through notify, question and review steps in an inbox.

### Cited Findings
- ProactiveBench (ICLR 2025) — [arXiv 2410.12361](https://arxiv.org/html/2410.12361v3)
  - Domains: Coding, Writing, Daily Life. 6,790 training events and 233 test events.
  - Training data comes from an LLM "Environment Gym" with a simulated user who accepts or rejects proposals. A reward model mimics human judgment of whether help was needed.
  - Fine-tuned LLaMA-3.1-8B rose from 55.06% F1 to about 66%.
  - GPT-4o has a high false-alarm ratio. The authors list false alarms and timing as open problems.
- ProAgentBench uses real-world screen-activity data — [arXiv 2602.04482](https://arxiv.org/html/2602.04482v1)
- π-Bench covers long-horizon proactive personal assistants. Only an aggregator listing was found — [opentrain](https://www.opentrain.ai/papers/bench-evaluating-proactive-personal-assistant-agents-in-long-horizon-workflows--arxiv-2605.14678/)
- LangChain "ambient agents" (Jan 2025): agents listen to an event stream and use three human-in-the-loop patterns — [LangChain](https://blog.langchain.com/introducing-ambient-agents)
  - Notify: flag something without acting.
  - Question: ask for input to get unstuck.
  - Review: get approval for a proposed action. Risky actions get a hard-coded review.
  - The open-source Agent Inbox UX was built after Slack proved inadequate.
- Interruption-cost models:
  - BusyBody (Horvitz) computes the expected cost of interrupting from a distribution over the user's attentional state, with a decision-theoretic policy — [BusyBody](https://www.erichorvitz.com/busybody_cscw.pdf); [Interruption Workbench](https://erichorvitz.com/iw.pdf)
  - Interruption cost can be predicted from task structure and resumption lag — [Iqbal CHI06](https://interruptions.net/literature/Iqbal-CHI06-p741-iqbal.pdf)
  - Subtask boundaries are low-cost moments to interrupt — [arXiv 2106.02077](https://arxiv.org/pdf/2106.02077)
  - Badly timed notifications can be net negative. Delayed code suggestions raised acceptance and cut wasted inference calls — [arXiv 2605.06717](https://arxiv.org/pdf/2605.06717)
  - One paper asks whether the wake decision needs an LLM at all, which suggests cheap triggers — [arXiv 2605.30152](https://arxiv.org/pdf/2605.30152)

### Inferences
- The recommended stack has four parts:
  - cheap non-LLM wake triggers;
  - a learned "worth surfacing?" reward model;
  - delivery timed to natural breakpoints;
  - a three-tier inbox (notify, question, review).
- The false-alarm rate should be a first-class KPI.

### Gaps
- No 2025-2026 Google, Meta or Apple proactive-assistant paper with an explicit interruption-cost model was found.
- No numbers retrieved for ProAgentBench or π-Bench.

## 3. Self-improvement: self-written tools and skills, workflow memory, self-modifying agents, sleep-time compute

### Takeaway
Agents that edit their own scaffolding have shown verified gains: DGM went from 20% to 50% on SWE-bench, and SICA from 17% to 53% on a SWE-bench Verified subset. Induced workflows add +51.1% (relative) on WebArena (AWM). Idle-time pre-computation cuts test-time compute about 5x. A 2026 paper shows these gains are fragile.

### Cited Findings
- Darwin Gödel Machine (Sakana + UBC, ICLR 2026) — [arXiv 2505.22954](https://arxiv.org/html/2505.22954v3); [Sakana](https://sakana.ai/dgm/); [HF](https://huggingface.co/papers/2505.22954)
  - The agent rewrites its own code and validates each change empirically. It keeps an open-ended archive of variants.
  - SWE-bench: 20.0% to 50.0%. Polyglot: 14.2% to 30.7%.
  - Ablations: 23.0% without open-ended exploration, 39.0% without self-improvement.
- One DGM run cost about USD 22k and took about 2 weeks. This is a secondary source — [gonzoml](https://gonzoml.substack.com/p/darwin-godel-machine)
- SICA: 17% to 53% on a SWE-bench Verified subset, with gains on LiveCodeBench — [arXiv 2504.15228](https://arxiv.org/html/2504.15228v2)
- Agent Workflow Memory (ICML 2025): +24.6% relative on Mind2Web and +51.1% relative on WebArena — [PMLR](https://proceedings.mlr.press/v267/wang25bx.html)
- Self-improving agents, AWM included, vary with run variance, task order and underspecification — [arXiv 2608.18066](https://arxiv.org/pdf/2608.18066)
- Sleep-time compute (Letta + UC Berkeley) — [arXiv 2504.13171](https://arxiv.org/pdf/2504.13171); [review](https://themoonlight.io/en/review/sleep-time-compute-beyond-inference-scaling-at-test-time)
  - About 5x less test-time compute for the same accuracy.
  - Accuracy gains up to +13% on GSM and +18% on AIME. The 18% figure appears only in the review.
  - Cost per query 2.5x lower when amortized across queries.
  - The benefit grows with query predictability, and fades at high test-time budgets on SWE-Features.
- A Letta "sleep-time agent" lets the live agent use a cheaper model. This is a secondary source — [aiwiki](https://aiwiki.ai/wiki/sleep_time_compute)

### Inferences
- Mechanisms worth borrowing:
  - an archive of skill variants with empirical validation gates, using repeated runs because of the fragility finding;
  - workflow induction from successful runs, as in AWM;
  - idle-time memory consolidation and pre-computation of likely next questions.

### Gaps
- No 2025-2026 numbers for Voyager-successor skill libraries.
- No primary Letta results page found.

## 4. Interoperability and the agent economy

### Takeaway
The protocol stack consolidated in 2025-2026:
- MCP (agent to tools) became stateless in spec 2026-07-28. Tasks moved to an extension, and elicitation now uses a retry-based Multi Round-Trip pattern.
- A2A v1.0 (Linux Foundation) added Signed Agent Cards.
- AP2 provides signed mandates.
- Visa TAP, Mastercard Agentic Tokens and Stripe/OpenAI ACP Shared Payment Tokens are the payment rails.
- KYA identity tokens are emerging.
- Agents already place real phone calls (Google Duplex).

### Cited Findings
- MCP 2025-11-25 — [spec tasks](https://modelcontextprotocol.info/specification/2025-11-25/basic/utilities/tasks/); [summary](https://eseospace.com/blog/mcp-spec-2025-11-25/)
  - Experimental Tasks: requests become tasks that the caller polls, with results retrieved later. Tasks apply to `tools/call`, sampling and elicitation.
  - URL-mode elicitation and richer enum schemas.
- MCP 2026-07-28 (primary source) — [changelog](https://modelcontextprotocol.io/specification/2026-07-28/changelog)
  - Sessions, the `Mcp-Session-Id` header and the initialize handshake are removed. Version and capabilities travel in each request's `_meta`, and a new `server/discover` call exists.
  - `subscriptions/listen` is one long-lived notification stream.
  - Tasks become the extension `io.modelcontextprotocol/tasks`, with `tasks/get` polling, a new `tasks/update` for client-to-server input, and unsolicited task handles. `tasks/list` is removed.
  - Multi Round-Trip Requests (`resultType: "input_required"`, `inputRequests`/`inputResponses` on retry) replace server-initiated sampling, elicitation and roots requests.
  - SSE resumability is removed, so clients re-issue broken requests.
  - `ttlMs`/`cacheScope` cache hints and OpenTelemetry `traceparent` support are added.
  - Auth: RFC 9207 `iss` check, credentials keyed by issuer, and Dynamic Client Registration deprecated in favour of Client ID Metadata Documents.
  - Roots, Sampling and Logging are deprecated under a 12-month policy.
- Claude Code reportedly has MCP Tasks and Elicitation, with Tasks in beta in Oct 2026. Only a blog source; UNVERIFIED — [azukiazusa](https://azukiazusa.dev/blog/claude-mcp-tasks-elicitations)
- A2A (secondary sources) — [Tyk](https://tyk.io/blog/a2a-protocol/); [letsdatascience](https://letsdatascience.com/news/a2a-solidifies-cross-vendor-agent-interoperability-53400ea4)
  - Moved to the Linux Foundation in June 2025. v1.0 shipped in March or April 2026; the sources conflict.
  - An Agent Card is mandatory at `/.well-known/agent-card.json`.
  - Signed Agent Cards use JWS. The AP2 extension is included.
  - Bindings: JSON-RPC, gRPC and HTTP+JSON.
- AP2 (Sept 2025, secondary sources) — [Spark](https://www.spark.money/research/google-ap2-agent-payment-protocol); [Affinidi](https://docs.affinidi.com/products/affinidi-trust-fabric/agent-gateway/concepts/protocols/ap2/); [agilebrandguide](https://agilebrandguide.com/wiki/agentic-ai/agent-payment-protocol-ap2/)
  - An A2A extension built on Intent, Cart and Payment mandates, each a signed verifiable digital credential.
  - Works with any payment method. The x402 extension (Coinbase, MetaMask) handles crypto.
  - 60+ partners.
  - v0.1 covers human-present pull payments.
- ACP (Stripe + OpenAI, Sept 2025, Apache 2.0) powers ChatGPT Instant Checkout — [Stripe](https://stripe.com/newsroom/news/stripe-openai-instant-checkout); [Payments Dive](https://www.paymentsdive.com/news/stripe-pushes-agentic-ai-sales-via-chatgpt-openai-artificial-intelligence/761439/)
  - The Shared Payment Token is scoped to one merchant and one cart total, and buyer credentials are never exposed.
  - The merchant keeps its own processor.
  - Launched with US Etsy merchants first, then Shopify.
- Mastercard Agent Pay (Apr 2025, secondary source) — [eco.com](https://eco.com/support/en/articles/15192003-mastercard-agent-pay-vs-visa-trusted-agent-2026-compared)
  - Agentic Tokens built on MDES bind a credential to an agent, a merchant scope and a consent policy.
  - Uses passkeys and "Verifiable Intent".
  - First live payment reported in Hong Kong, March 2026.
- Visa Trusted Agent Protocol (Oct 2025, with Cloudflare) — [TechInformed](https://techinformed.com/visa-opens-one-integration-for-ai-agent-payments/); [eco.com KYA](https://eco.com/support/en/articles/14846277-know-your-agent-kya-identity-for-agent-payments)
  - Signs HTTP requests with RFC 9421, following the Web Bot Auth draft.
  - In 2026, a single Visa integration accepts TAP, MPP, ACP and UCP.
  - Akamai partners on agent identity.
- Know-Your-Agent (KYA, mostly vendor sources) — [Skyfire](https://skyfire.xyz/know-your-agent-kya/); [IETF draft](https://ftp.kaist.ac.kr/ietf/draft-skyfire-oauth-using-kyapay-tokens-00.xml); [Experian](https://skyfire.xyz/skyfires-kya-protocol-is-now-the-identity-layer-for-experians-know-your-agent-framework/)
  - Skyfire issues signed JWTs (OAuth 2.0 / JWKS) naming the builder, the authorizing human and the permissions. Agents can be revoked.
  - The IETF KYAPay draft adds optional payment data to the token.
  - Experian's KYA framework uses it, with Cloudflare at the edge.
- Voice calling — [TechCrunch](https://techcrunch.com/2025/07/16/google-rolls-out-ai-powered-business-calling-feature-brings-gemini-2-5-pro-to-ai-mode); [PYMNTS](https://www.pymnts.com/news/artificial-intelligence/2025/google-adds-ai-powered-local-business-calling-search); [Droid Life](https://www.droid-life.com/2025/11/25/google-wants-to-call-local-businesses-with-ai-to-find-item-availability-for-you/)
  - Since 16 Jul 2025, Google Search calls local businesses through Gemini and Duplex to check prices and availability, then returns a summary.
  - Each call announces it is automated. Businesses can opt out, calls are recorded, and there are no late or early calls.
  - Item-availability checks were added in Nov 2025.
  - Rollout scope varies between sources.

### Inferences
- A personal agent should:
  - support MCP MRTR plus the Tasks extension, which fits long jobs while the human is away;
  - publish a signed A2A Agent Card as its identity;
  - model the owner's authorization internally as AP2-style Intent Mandates (signed, scoped, expiring);
  - pay only with scoped single-use tokens;
  - sign its web requests with RFC 9421;
  - disclose itself and respect quiet hours on outbound calls.
- MCP 2026 pushes durability to the client side, which ties back to section 1.

### Gaps
- Primary A2A v1.0, AP2 spec, Visa and Mastercard press pages were not fetched. Some dates are secondary.
- No adoption or volume numbers found.
- MPP and UCP were not researched.

## 5. Computer use and world interaction

### Takeaway
OSWorld-Verified passed the roughly 72% human baseline in early 2026 and is saturated at about 85% by mid-2026. OSWorld 2.0 (June 2026) resets the bar at about 44%. τ²-bench is near its ceiling on pass^1, but reliability across trials (pass^k) and consequential workplace work (TheAgentCompany at 30%) still lag.

### Cited Findings
- OSWorld-Verified (aggregator sources, which conflict) — [agentmarketcap](https://agentmarketcap.ai/blog/2026/04/10/gpt54-osworld-human-baseline-computer-use-benchmark); [BenchLM](https://benchlm.ai/md/benchmarks/osworld-verified.md); [buildmvpfast](https://www.buildmvpfast.com/blog/osworld-benchmark-ai-agents-passed-human-baseline-2026)
  - Human baseline: about 72.36%.
  - GPT-5.4 reached 75.0% in Mar 2026, the first score above the baseline. Opus 4.6 reached 72.7%.
  - Mid-2026: Qwen3.8 Max 86.1%; Claude Mythos 5 / Fable 5 85%; Mythos Preview 85.4%.
  - A 90.19% outlier exists but is doubtful.
- OSWorld 2.0 launched 26 Jun 2026. The best official entry fully completes about 44% of tasks (secondary source) — [cryptobriefing](https://cryptobriefing.com/computer-use-agents-85-percent-osworld-benchmark/); [presenc.ai](https://presenc.ai/research/osworld-computer-use-leaderboard-2026)
- τ²-bench (dual-control setting) — [aiwiki](https://aiwiki.ai/wiki/tau2-bench); [BenchLM](https://benchlm.ai/benchmarks/tau2Bench)
  - In the paper, gpt-4.1 scored 74% on retail but 34% pass^1 on telecom.
  - Aggregators in 2026 report GPT-5.4 at 98.9% and GLM-5.2 at 99.1% on telecom, with setups that are not comparable.
  - The user-simulator model, trial count and k must all match for scores to compare.
- WebArena has 812 tasks across 6 domains — [arXiv 2608.18066](https://arxiv.org/pdf/2608.18066)
- TheAgentCompany: the best agent (Gemini 2.5 Pro) fully completed 30.3% of tasks, 39.3% with partial credit. Later leaderboard figures above 50% have unclear provenance — [arXiv 2412.14161](https://arxiv.org/pdf/2412.14161); [benchmarklist](https://benchmarklist.com/benchmarks/the_agent_company/)
- Gemini Robotics 1.5 (Sept 2025) — [DeepMind](https://deepmind.google/blog/gemini-robotics-15-brings-ai-agents-into-the-physical-world/); [Dev blog](https://developers.googleblog.com/en/building-the-next-generation-of-physical-agents-with-gemini-robotics-er-1-5/); [arXiv 2510.03342](https://arxiv.org/pdf/2510.03342)
  - ER 1.5 is the orchestrator: it plans, calls tools, executes long-horizon tasks and detects success. It is in API preview.
  - A separate VLA model handles action and is available to partners only.
  - ER 1.5 holds the top aggregate score on 15 embodied-reasoning benchmarks.

### Inferences
- The bottleneck is now reliability across k trials and multi-app consequential work, not GUI control.
- The split into orchestrator, executor and success detector is reusable for PC, phone or robot.

### Gaps
- The official os-world.github.io leaderboard was not fetched.
- No current absolute WebArena top score was found.
- No 2026 pass^k values (k>1) were found.

## 6. World model of the user

### Takeaway
Long-term preference following is weak. In PrefEval, zero-shot accuracy drops below 10% after 10 turns (about 3k tokens). On PersonaMem, frontier models reach about 50%. An explicit user model stored outside the context window is needed.

### Cited Findings
- PrefEval (ICLR 2025 oral) — [arXiv 2502.09597](https://arxiv.org/html/2502.09597v1)
  - 3,000 preference-query pairs across 20 topics; 10 LLMs tested at up to 100k tokens.
  - Accuracy falls below 10% at about 10 turns zero-shot for most models.
  - Retrieval helps, but accuracy still degrades.
- PersonaMem (NeurIPS 2025) — [NeurIPS](https://neurips.cc/virtual/2025/122431)
  - More than 180 users with up to 60 sessions each, across 15 tasks.
  - GPT-4.1, GPT-4.5, o4-mini and Gemini-2.0 score about 50%.
- RealPref offers 100 profiles and 1,300 preferences. It critiques PersonaMem for missing implicit preferences — [arXiv 2603.04191](https://arxiv.org/pdf/2603.04191)
- AlpsBench (2026) is another personalization benchmark — [arXiv 2603.26680](https://arxiv.org/pdf/2603.26680)

### Inferences
- The "digital twin of the principal" should be a versioned, explicit store of explicit and implicit preferences, each with provenance. It should be consolidated during idle time and consulted before each action or question.

### Gaps
- No agentic theory-of-mind results for 2025-2026 were found.
- No measured digital-twin system was found.

## 7. Multi-agent self-organization

### Takeaway
Orchestrator-worker hierarchies brought large gains: +90.2% on Anthropic's internal research eval, mostly explained by token spend. In Project Vend, a same-model AI "CEO" largely rubber-stamped requests. The real gains came from separated roles and better tools.

### Cited Findings
- Anthropic research system — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
  - An Opus 4 lead with Sonnet 4 subagents scored +90.2% over single-agent Opus 4.
  - Each subagent has its own context.
  - Scaling rules: 1 agent with 3-10 tool calls; 2-4 subagents with 10-15 calls each; 10 or more subagents for complex research.
  - Token use explains 80% of the variance on browsing evals.
- Project Vend phase 2 (report of 18 Dec 2025, secondary coverage only) — [The Decoder](https://the-decoder.com/anthropics-ai-store-makes-money-while-debating-eternal-transcendence/); [Gigazine](https://gigazine.net/gsc_news/en/20251219-anthropic-project-vend-phase-two); [letsdatascience](https://letsdatascience.com/news/anthropic-experiment-exposes-agentic-commerce-risks-02e261ae)
  - Adding the AI CEO "Seymour Cash" and better tools made the shop profitable. Discounts fell about 80% and giveaways halved.
  - The CEO approved deals about 8x more often than it rejected them, because it shared the agent's blind spots.
  - A separated merchandise agent (Clothius) helped.
  - The WSJ deployment failed through context overflow and social engineering.

### Inferences
- Supervision helps only if the supervisor differs from the worker: a different model family, hard-coded limits or separated roles. This supports cross-family review and hard spending caps.

### Gaps
- No measured research on internal agent markets or auctions was found.
- METR has not evaluated a multi-agent system.
- The primary Project Vend 2 post was not fetched.
