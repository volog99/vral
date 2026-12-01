# Collective mind behind one voice: multi-LLM collaboration, state of the art 2024-2026

Data: 2026-11-01 · Stato: research notes (design input, not evidence of implementation) · Autore: research subagent (Claude Opus 5.5) for task MENTE-SPEC1

Scope: architectures where several LLMs (local open-weight + cloud) work on a shared workspace while the owner hears one voice (a local model with Carlo's fine-tuned adapters). Results from before 2025 are marked **[older]**. Where only an abstract or search snippet was seen, it is marked **[abstract only]** / **[snippet]**.

## 1. Global-workspace / blackboard / society-of-mind architectures

### Takeaway
Blackboard designs are back as a measured, competitive alternative to orchestrator-worker. Two 2025 papers report gains over strong baselines at lower token cost. In both, an LLM "control unit" or central agent arbitrates. Global Workspace Theory (GWT) papers from 2025-2026 are mostly architectural proposals with little or no quantitative evidence. None of the sources found gives a rigorous per-contribution attribution scheme; attribution is implicit in who wrote which blackboard entry.

### Cited Findings
- **LbMAS (Han & Zhang, arXiv 2507.01701, Jul 2025).** The blackboard has a *public space* that every agent reads and writes, plus *private spaces* used only by agents in a debate or verification. Agents never message each other directly ("agents communicate solely through the blackboard"), so no per-agent memory module is needed. — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- LbMAS arbitration: an LLM **control unit** chooses which agents act each round, from the query, the blackboard contents and the agents' declared abilities. Fixed roles: planner, decider (judges whether the blackboard is enough to answer), critic (flags errors and hallucinations), conflict-resolver (names contradicting agents and sends them to a private space), and **cleaner** (removes redundant messages to save tokens). Query-specific experts are generated per query. — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- LbMAS termination: a hard cap of **4 rounds**, or earlier if the decider produces a solution. The final answer is the decider's, or a similarity-weighted majority vote; the two performed about the same. — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- LbMAS results (Llama-3.1-70B + Qwen-2.5-72B, each agent randomly assigned one): average **81.68** over MMLU/ARC-C/GPQA-D/BBH/MATH/GSM8K, against 80.56 for ChatEval and 80.09 for CoT; +4.33% over CoT on average. On MATH it scores 72.60 with **~4.72M tokens**, against EoT ~8.33M, ChatEval ~5.45M and MaAS ~13.01M (70.77). **Removing the control unit pushed MATH tokens to ~13.9M at similar accuracy**, so the arbiter mostly saves cost. — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- **Google blackboard MAS for data discovery (Salemi et al., arXiv 2510.01285, Sep 2025, rev. Jan 2026).** A central agent *posts requests* on the blackboard. Subordinate agents (one per data-lake partition, plus web retrieval) **volunteer** according to their own capabilities, so the central agent does not need to know each agent's expertise. Reported: **13-57% relative improvement** in end-to-end success and up to 9% relative gain in discovery F1 over the best baseline (master-slave designs), on KramaBench and modified DSBench / DA-Code. — [arXiv 2510.01285](https://arxiv.org/abs/2510.01285); [Google Research](https://research.google/pubs/blackboard-multi-agent-systems-for-information-discovery-in-data-science/)
- **GWT-based proposals:** the Unified Mind Model (arXiv 2503.03459, Mar 2025) uses GWT as the macro structure with an LLM at the core **[snippet]** — [arXiv 2503.03459](https://arxiv.org/pdf/2503.03459). BIGMAS (arXiv 2603.15371, Mar 2026) uses specialist LLM agents as graph nodes, with a global orchestrator routing on shared workspace state **[snippet]** — [arXiv 2603.15371](https://arxiv.org/html/2603.15371v1).
- **"Theater of Mind" / Global Workspace Agents (Shang, arXiv 2604.08206, Apr 2026):** an event-driven central *broadcast hub* replaces passive blackboard polling. It adds an entropy-based "intrinsic drive" that measures semantic diversity and raises temperature to break reasoning deadlocks, plus dual-layer memory. **The abstract reports no benchmarks.** — [arXiv 2604.08206](https://arxiv.org/abs/2604.08206)
- [older] Goldstein & Kirk-Giannini (Oct 2024) argue that existing language agents nearly meet GWT's functional criteria. This is a philosophical paper, not an engineering one. — [arXiv 2410.11407](https://www.arxiv.org/pdf/2410.11407)
- **Anthropic's production research system is orchestrator-worker rather than blackboard.** Subagents have separate contexts and return condensed findings. Shared state is external memory, and subagents "write outputs to external storage and pass lightweight references back". The lead saves its plan to Memory because context beyond 200k tokens is truncated. — [Anthropic Engineering, Jun 2025](https://www.anthropic.com/engineering/multi-agent-research-system)
- Counter-position: Cognition (Jun 2025) says to share full agent traces, not single messages, because "actions carry implicit decisions". Parallel subagents with partial context produce incompatible parts (their Flappy Bird example). They recommend a single-threaded agent, plus a context-compression model (possibly a fine-tuned small one) for long tasks. — [Cognition blog](https://cognition.com/blog/dont-build-multi-agents)

### Inferences
- For Carlo, a **typed blackboard** looks like the best-supported shape: public entries plus private sub-threads for disputes, each entry stamped with author model, timestamp and kind (plan, claim, evidence, critique, draft). The arbiter should be the deterministic local host, with an optional LLM "decider". LbMAS's own ablation suggests an arbiter's main value is cutting tokens about 3x, not accuracy.
- Volunteer-style dispatch (Salemi) fits heterogeneous adapters (code, vision, memory retrieval) that declare capabilities. The host can broadcast a request and let capability manifests (not LLM calls) decide who answers, which keeps the arbitration deterministic.
- A "cleaner" or compaction role is not optional. Cognition and Anthropic both point to context loss and overflow as the main failure, and both lean on compression or external memory.
- The entries' authorship gives provenance almost for free (see section 5).

### Gaps
- I found no controlled comparison of blackboard against orchestrator-worker against a single agent on *conversational personal-assistant* tasks; all the measured results are on reasoning or data-science benchmarks.
- The GWT papers (UMM, BIGMAS, GWA) were seen only as abstracts or snippets. I found no measured evidence that "broadcast/attention competition" beats a plain blackboard.
- None of the sources specifies a concurrency model (locking or CRDT) for simultaneous writers to the shared workspace.

## 2. Mixture-of-Agents, debate, cross-family verification, self-consistency: gains, costs, failure modes

### Takeaway
Most measured gains from "collaboration" come from **sampling several answers and aggregating them** (voting or synthesis), not from agents talking to each other. Several 2025 papers show that debate does not beat majority vote in expectation. Debate often *lowers* accuracy as rounds go on, through conformity and correct-to-incorrect flips, and weak agents drag strong ones down. Mixing model families helps mainly when the models are comparably strong, and even then the gain is small. Model errors are converging as models improve, which weakens cross-model verification.

### Cited Findings
- [older] **Mixture-of-Agents (Wang et al., Together AI, Jun 2024):** layered proposers feed an aggregator. Open-source-only MoA reached **65.1%** on AlpacaEval 2.0, against **57.5%** for GPT-4 Omni. — [arXiv 2406.04692](https://arxiv.org/abs/2406.04692)
- **Self-MoA (Li, Lin, Xia, Jin; arXiv 2502.00674, Feb 2025; TMLR 2026):** aggregating several samples from *one* top model beats mixing different models. It scores +6.6% over MoA on AlpacaEval 2.0 and +3.8% on average across MMLU/CRUX/MATH, and set a new AlpacaEval SOTA. Mixing helps only in narrow cases where the models are of similar quality, with a gain of about 0.3% **[secondary summary]**. A *sequential* variant aggregates many outputs on the fly over rounds and is as effective as aggregating them all at once. — [arXiv 2502.00674](https://arxiv.org/pdf/2502.00674); [TMLR 2026](https://mlanthology.org/tmlr/2026/li2026tmlr-rethinking/)
- **Debate or Vote (Choi, Zhu, Li; NeurIPS 2025 Spotlight):** across 7 NLP benchmarks, "Majority Voting alone accounts for most of the performance gains" credited to multi-agent debate. The authors prove that debate induces a **martingale** over belief trajectories, so it does not improve expected correctness. Biasing belief updates *toward correction* helps. — [arXiv 2508.17536](https://arxiv.org/abs/2508.17536)
- **Talk Isn't Always Cheap (Wynn, Satija, Hadfield; arXiv 2509.05396, Oct 2025):** heterogeneous groups (GPT-4o-mini, Llama-3.1-8B, Mistral-7B), 2 rounds then a vote, 100 samples × 5 seeds.
  - On CommonSenseQA, **every configuration got worse** after debate.
  - 2×Llama + 1×Mistral lost 8.2 points on MMLU, and 1×Llama + 2×Mistral lost 12.0 points.
  - Debate helped only where a stronger agent was present: 1×GPT-4o-mini + 2×Llama gained +3.0 MMLU and +4.4 GSM8K, and a diverse trio gained +5.6 MMLU.
  - **Correct-to-incorrect flips outnumber incorrect-to-correct flips.** Isolated agents flip most often.
  - A "correctness payoff" prompt did *not* reduce harmful flips and often increased them, so sycophancy alone does not explain the failures.
  - Small sample size; treat small deltas cautiously. — [arXiv 2509.05396](https://arxiv.org/html/2509.05396v2)
- Further 2025-2026 reports **[snippet]**:
  - Yao et al.: agent disagreement shrinks as debate proceeds, and this correlates with degradation ("debate collapse").
  - Homogeneous-agent study (CAIS 2026): modal-answer adoption up to 85.5%, and peer rationales destabilize correct reasoning.
  - Zhu et al. (ACL 2026 Findings): vanilla debate often underperforms majority vote at higher cost, and low initial diversity drives conformity.
  - Sources: [CAIS 2026](https://caisconf.org/program/2026/papers/decomposing-sycophancy-fragility-consensus-collapse-and-cost-in-homogeneous-mult/); [ACL 2026 Findings](https://aclanthology.org/2026.findings-acl.1694.pdf); [Free-MAD summary](https://www.emergentmind.com/topics/free-mad)
- **Cross-family verification is weakened by correlated errors.** "Great Models Think Alike" (Goel et al., ICML 2025) defines CAPA, which measures error overlap. Error similarity rises with capability (stronger in instruction-tuned models). LLM judges favour models similar to themselves, and weak-to-strong gains are smaller when the models are similar. The authors warn of "common blind-spots" in AI oversight. — [arXiv 2502.04313](https://arxiv.org/html/2502.04313v1); [ICML 2025](https://proceedings.mlr.press/v267/goel25b.html)
- [older] Self-preference: LLM evaluators recognize and favour their own generations, and the bias correlates with self-recognition ability. — [Panickssery et al., arXiv 2404.13076](https://arxiv.org/abs/2404.13076)
- **Systemic failure rates:** MAST (Cemri et al., NeurIPS 2025) annotated 1600+ traces across 7 multi-agent frameworks into 14 failure modes in 3 categories: specification, inter-agent misalignment, and task verification. Human inter-annotator κ = 0.88. Failures stem "primarily from system design issues and inter-agent misalignment" rather than from model limits. It cites framework failure rates of **41%-86.7%**. Trace counts differ between versions (1642 / 1600+ / 1000+). — [arXiv 2503.13657](https://arxiv.org/html/2503.13657v3)
- **Cost:** Anthropic measured that agents use about 4× the tokens of chat, and multi-agent systems about **15×**. **Token usage alone explained 80% of the performance variance** on BrowseComp (95% together with tool-call count and model choice). Opus 4 lead + Sonnet 4 subagents beat single-agent Opus 4 by **90.2%** on their internal research eval. Parallelism cut research time by up to 90% on complex queries. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
- Anthropic's effort-scaling budget: simple fact-finding uses 1 agent with 3-10 tool calls, comparisons use 2-4 subagents with 10-15 calls each, and complex research uses more than 10 subagents. Early failures included spawning 50 subagents for simple queries and searching endlessly for nonexistent sources. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)

### Inferences
- Default ensemble for Carlo: **independent parallel drafts, then one aggregation pass** (voting for closed answers, synthesis for open ones). No free-form debate. If any exchange is allowed, cap it at **1 critique round**, keep the critique private, and have critiques target the evidence rather than the answer (Choi's "bias toward correction").
- Only add a weaker local model to a stronger cloud model's ensemble when it brings different evidence (local memory, private files). It should not vote on reasoning, given Wynn et al.'s drag-down effect.
- Cross-family review still has value for *independence of process*, matching the repo's DEC-005 rule. Its value for catching errors falls as models converge (CAPA), so it is better to verify with tools (tests, retrieval, execution) than with "another LLM agrees".
- Because tokens explain most of the variance, budgets should be explicit per request class (Anthropic's 1 / 2-4 / 10+ tiers). Spending should be justified by measured value on a Carlo eval set.

### Gaps
- I found no measured study of mixed local-small + cloud-large ensembles on personal-assistant dialogue.
- The 2026 "debate collapse" papers were seen only as snippets, so their exact numbers are unverified.
- The fetched pages did not give MoA's latency cost (time-to-first-token grows with the number of layers). It is plausible, since the aggregator cannot start until the proposers finish, but unmeasured here.

## 3. Orchestrator patterns: deterministic local orchestrator vs LLM-as-orchestrator; heterogeneous scheduling

### Takeaway
Production systems mix a deterministic workflow skeleton with LLM decisions at chosen points. Microsoft Agent Framework (MAF) ships five orchestration patterns in both .NET and Python. Measured routing work (RouteLLM, speculative cascades) shows that cheap/strong model routing cuts cost without losing quality. The published evidence warns that LLM orchestrators over-spawn work unless budgets are hard-coded.

### Cited Findings
- **MAF built-in orchestrations:**
  - Sequential, Concurrent (parallel, results collected), Handoff (agents transfer control on context), Group Chat (shared conversation; a manager picks the next speaker), and **Magentic** (a manager agent dynamically coordinates specialists, with planning and task-state persistence).
  - Human-in-the-loop works through approval-required tools that pause the workflow.
  - Doc dated 2026-02-12, updated 2026-08-25. — [Microsoft Learn](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations)
- The orchestrations package reached 1.0.0 for Python, and the patterns are reported stable in both the Python and .NET SDKs (Aug 2026) **[secondary]**. — [baeke.info](https://news.baeke.info/articles/microsoft-s-agent-framework-details-five-orchestration-patterns-for-multi-agent-ai); [PyPI](https://pypi.org/project/agent-framework-orchestrations/)
- In group-chat patterns, a `max_rounds`-style setting bounds the turns **[secondary]**. — [techstrong.ai](https://techstrong.ai/?p=59482)
- Anthropic's lead agent *waits synchronously* for each batch of subagents. That simplifies coordination but means "one slow subagent can block the system", and the lead cannot steer subagents mid-run. Async execution would add parallelism at the cost of result coordination, state consistency and error propagation. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
- Better tool descriptions mattered: a tool-testing agent rewrote them, cutting later agents' task completion time by 40%. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
- [older] **RouteLLM (Ong et al., LMSYS, Jun 2024, rev. Feb 2025):** routers trained on preference data pick between a strong and a weak LLM per query. They cut costs "by over 2 times in certain cases" without losing quality, and generalize when the model pair is swapped at test time. — [arXiv 2406.18665](https://arxiv.org/abs/2406.18665)
- **Speculative cascades (Google, ICLR 2025; blog Sep 2025):**
  - The small model drafts while the large model scores the draft in parallel.
  - A token-level deferral rule decides whether to keep the small model's token or defer to the large one.
  - Better cost-quality trade-offs than either cascades or speculative decoding (Gemma, T5) across summarization, translation, reasoning, coding and QA. In some regions it matches or beats the large model alone. — [arXiv 2405.19261](https://arxiv.org/html/2405.19261v2); [Google Research blog](https://research.google/blog/speculative-cascades-a-hybrid-approach-for-smarter-faster-llm-inference/)
- LbMAS: the LLM control unit pays for itself in tokens (about 3× fewer on MATH). — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- The MAST failure categories (specification, misalignment, verification) are design-level, an argument for explicit contracts between agents. — [arXiv 2503.13657](https://arxiv.org/html/2503.13657v3)

### Inferences
- In .NET 10 with `IChatClient`, Carlo can use **deterministic host-side scheduling**:
  - A request classifier (rules first, then a small local model) sets a budget class.
  - Fan-out runs as `Task.WhenAll` over `IChatClient` instances, each with its own timeout and token cap.
  - Results land as typed blackboard entries.
  - An optional LLM "decider" runs only at defined checkpoints.

  MAF's Concurrent and Magentic patterns are available if the project adopts MAF, but an LLM manager should be gated by hard caps on rounds, agents and tokens (Anthropic's 50-subagent failure).
- Heterogeneous speed means **deadline-based, anytime aggregation**: the voice can start from the fastest adequate contribution and fold in slower ones before a deadline, or announce a follow-up. The synchronous barrier Anthropic describes is the anti-pattern for a conversational assistant.
- Route by capability manifest plus measured per-model latency, cost and accuracy on Carlo's own eval set (RouteLLM-style), not by static hard-coding.

### Gaps
- I found no published benchmark that directly compares a deterministic orchestrator with an LLM orchestrator on the same tasks.
- The C# API surface for MAF orchestrations was not fetched (only the conceptual index page loaded).
- I found no measured scheduling results for mixed local GPU/CPU and cloud models under RAM limits.

## 4. "One voice" synthesis: a small local model speaking from a large model's reasoning

### Takeaway
The pattern has names: Talker-Reasoner (2024), Thinker-Talker in Qwen2.5-Omni, and draft-then-defer cascades. The evidence for it is mostly architectural or qualitative. The documented risks are that the fast talker answers from stale beliefs ("snap judgement") and that a rephrasing pass introduces intrinsic hallucinations. Cheap checkers (NLI or MiniCheck-class) can verify a rewrite against its source at small-model cost.

### Cited Findings
- [older] **Talker-Reasoner (Christakopoulou, Mourad, Matarić; arXiv 2410.08328, NeurIPS 2024 workshop):**
  - The Reasoner writes a **belief state** to shared memory, and the Talker reads the latest belief when it responds.
  - The Talker normally does not wait. It *blocks* only when the belief marks a phase that needs planning or tool calls.
  - Named failure mode: the "**snap judgement Talker**", which answers prematurely before the belief has the right phase or resources. The Talker may use an outdated belief and may answer an easier question than the one asked.
  - The evaluation is qualitative only (one sleep-coaching case study), with no latency measurements. — [arXiv 2410.08328](https://arxiv.org/html/2410.08328v1)
- [older-2025] **Qwen2.5-Omni Thinker-Talker:** a "Thinker" LLM produces text, and a "Talker" generates streaming speech conditioned on the Thinker's hidden representations, end to end. It is a single-model analog of "one voice over a reasoner". — [arXiv 2503.20215](https://arxiv.org/abs/2503.20215)
- **Speculative cascades** give the closest measured analog of "the small model speaks, the large model vets": a per-token deferral rule lets the small model's draft stand when it is good, even if it differs from the large model's preferred output. — [Google Research blog](https://research.google/blog/speculative-cascades-a-hybrid-approach-for-smarter-faster-llm-inference/)
- [older] Classic speculative decoding (draft-then-verify) gives exactly the target model's distribution but needs a shared vocabulary. — [Leviathan et al., arXiv 2211.17192](https://arxiv.org/abs/2211.17192). Hugging Face's Universal Assisted Generation relaxes the same-tokenizer constraint by re-tokenizing. — [HF blog](https://huggingface.co/blog/universal_assisted_generation)
- Vendor framing (unvalidated): a small real-time voice model, with handoff to an offline large LLM for hard questions while the caller briefly holds. — [n8nlab on Smallest.ai](https://n8nlab.io/news/smallest-ai-raises-thirteen-million-voice-ai)
- **Fidelity checking of rewrites:**
  - GEM 2025 tested LLMs as detectors of *intrinsic* hallucinations in paraphrase and translation (faithfulness to the source) and found **NLI models perform comparably** to LLM detectors. — [ACL Anthology 2025.gem-1.13](https://aclanthology.org/2025.gem-1.13/)
  - [older] MiniCheck-FT5 (770M) reaches GPT-4-level grounding-check accuracy at about 400× lower cost. — [Tang et al., arXiv 2404.10774](https://arxiv.org/abs/2404.10774)
  - Chain-of-thought post-editing over factual error types is an effective faithfulness repair, and multiple rounds improve it gradually. — [arXiv 2501.11273](https://www.arxiv.org/abs/2501.11273)
- Cognition suggests a fine-tuned small model for *context compression*, a related small-model-rewrites-large-content role, and stresses that it "is difficult to get right". — [Cognition blog](https://cognition.com/blog/dont-build-multi-agents)

### Inferences
- The voice should not be a free rewriter. Recommended contract: the strong models deliver a **structured answer payload** (claims, each with a provenance id, confidence and "must-say" flags such as numbers, dates, warnings and refusals). The adapter-tuned local voice *verbalizes* that payload in Carlo's style.
- A deterministic post-check then confirms that every must-say claim appears (exact match for numbers and identifiers), and an NLI/MiniCheck-class entailment check runs both ways: answer ⊨ payload and payload ⊨ answer. On failure: one repair pass, then fall back to the strong model's text with light templating.
- Latency: stream a short Talker acknowledgement or partial answer immediately from the current belief. Mark it provisional if the Reasoner has not finished, and never state facts the payload does not contain (the guard against snap judgement). Let the Talker block on "planning"-class requests, as Talker-Reasoner does.
- Speculative decoding *across* families (cloud large → local small) is not practical, since there is no shared vocabulary or logit access through cloud APIs. Speculative cascades need logits from both models, so they apply only when both are local.

### Gaps
- I found no paper measuring how much a small fine-tuned "persona voice" distorts a large model's answer (fidelity rate) or how well entailment gating catches it in a dialogue setting.
- I found no human-latency study for "provisional then final" streaming in assistants. The Talker-Reasoner latency claims are unmeasured.

## 5. Provenance and attribution of contributions

### Takeaway
Practice in 2025-2026 is claim-level citation to *sources* done in a separate pass (Anthropic's CitationAgent). Per-*model* attribution in the final answer is rarely published. Blackboard designs give a natural audit trail, because every entry has an author. I found no standard for "which model said what" in user-facing answers.

### Cited Findings
- Anthropic: after research, a dedicated **CitationAgent** maps each claim in the report to specific locations in the sources. The post gives no further method details. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
- Anthropic's judge rubric scores *citation accuracy* alongside factual accuracy, completeness, source quality and tool efficiency. A single judge call outputting a 0-1 score plus pass/fail aligned best with human judgment, and human testing was still needed for edge cases. — [Anthropic Engineering](https://www.anthropic.com/engineering/multi-agent-research-system)
- LbMAS keeps every message on the blackboard with its agent, and has a conflict-resolver that *names* the conflicting agents, so attribution exists internally. — [arXiv 2507.01701](https://arxiv.org/html/2507.01701v1)
- MAST shows that trace annotation of multi-agent runs is feasible at scale: an LLM annotator reached 94% accuracy and κ = 0.77 against experts. Traces should be structured enough to classify failures afterwards. — [arXiv 2503.13657](https://arxiv.org/html/2503.13657v3)
- Judges favour similar models and their own outputs, so attribution-aware evaluation should not let a model grade its own contributions. — [Goel et al.](https://arxiv.org/html/2502.04313v1); [Panickssery et al.](https://arxiv.org/abs/2404.13076)

### Inferences
- Give every blackboard entry an immutable record: `{entryId, model (provider, model id, adapter version), role, inputs (entry ids read), timestamp, tokens, cost, kind}`. The final answer payload references `entryId`s per claim. The voice output keeps hidden claim → entry links so the panel can show "contributed by" on demand. This is a W3C-PROV-like derivation graph, though no source above prescribes it.
- User-facing attribution should be on demand ("why / who said this?"), not inline, so the single voice stays clean. Disagreements that were not resolved should be surfaced, not hidden, given conformity effects.

### Gaps
- I found no published scheme or evaluation for per-model attribution in final answers. OpenTelemetry GenAI conventions and W3C PROV are candidate standards but were not researched here.
- I found no data on whether users trust multi-model attribution more or less.
