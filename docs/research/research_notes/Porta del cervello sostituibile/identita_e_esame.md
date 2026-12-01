# Identity that survives a model swap, and the entrance exam for a new model

Data: 2026-11-01 · Stato: research notes (input for the report writer) · Autore: research subagent (Claude Opus 5.5)

Scope: (a) where persona, rules and policies should live so they survive an LLM/provider change; (b) how to prove a new model is fit before it replaces the old one. Labels used: **[SETTLED]** = broad consensus or shipped practice; **[FRONTIER]** = 2025-2026 research, not yet standard; **[OLDER]** = pre-2025 source.

Method note: most findings were gathered via web search result summaries; where only secondary coverage was available this is flagged. Primary pages were not all opened in full.

## Q1. Persona/identity portability: where identity should live and how prompts behave across model families

### Takeaway
The same prompt does not produce the same assistant on a different model: 2025 papers measure large cross-model drops ("model drifting") and model-dependent reactions to system and persona prompts, so the identity must be product-owned *source* (identity, preferences, rules files) that is compiled and re-tuned per model, and then re-verified by tests. Providers themselves moved in 2025-2026 to long, reasoned behaviour specifications (Anthropic constitution, OpenAI Model Spec with an explicit authority chain), and interpretability work (persona vectors, Assistant Axis) shows persona is a measurable internal direction that drifts. That is a frontier monitoring signal for open-weight local models, not yet a product tool.

### Cited Findings
**Cross-model prompt sensitivity (the core risk)**
- **[FRONTIER]** PromptBridge (arXiv 2512.01420, Dec 2025) names the failure mode "Model Drifting": a prompt engineered for one model often performs substantially worse on another than a prompt optimized for the target. Example: the best HumanEval prompt for GPT-5 scores 99.39% on GPT-5 but 68.70% when transferred to Llama-3.1-70B-Instruct. The authors propose a training-free cross-model prompt-transfer framework evaluated on 7 LLMs and 8 benchmarks, single- and multi-agent. — [arXiv 2512.01420](https://arxiv.org/abs/2512.01420v1)
- **[FRONTIER]** PUMA (arXiv 2601.12034, AAAI 2026) migrates *personalized soft prompts* (user-specific learned prompts) between incompatible LLMs with a lightweight adapter instead of re-learning them. This is relevant only if user personalization is stored as soft prompts, not as text. — [arXiv 2601.12034](https://arxiv.org/html/2601.12034v1); [AAAI](https://ojs.aaai.org/index.php/AAAI/article/view/40805)
- **[FRONTIER]** "A Closer Look at System Prompt Robustness" (System-IFEval, arXiv 2502.12197): moving verifiable instructions from the user message into the system message *lowered* performance for most frontier models tested; Gemini-1.5-pro-002 showed almost no drop. Targeted SFT improved system-message following. — [arXiv 2502.12197](https://arxiv.org/pdf/2502.12197)
- **[FRONTIER]** "Revisiting the Reliability of LMs in Instruction-Following" (arXiv 2512.14754, 36 models): the default system prompt gave the best IFEval++ results. Persona prompts hurt reliability, and model-dependently: one persona lowered Qwen3-8B while barely affecting Llama-3.3-70B. — [arXiv 2512.14754](https://arxiv.org/pdf/2512.14754)
- **[FRONTIER]** EvolIF (arXiv 2511.03508): removing the system prompt slightly *helped* Llama-4, while more capable models benefited from one. — [arXiv 2511.03508](https://arxiv.org/pdf/2511.03508)
- **[SETTLED, ICLR 2025]** SysBench (16 LLMs): system-message adherence is hardest when user requests conflict with system constraints, which is exactly the case for owner-only rules. — [SysBench](https://mlanthology.org/iclr/2025/qin2025iclr-sysbench)
- **[FRONTIER]** IFScale (arXiv 2507.11538): even the best frontier models reach only about 68% accuracy at 500 simultaneous instructions; degradation patterns differ by model size and reasoning ability. A very long rulebook in the prompt degrades differently on each model. — [arXiv 2507.11538](https://arxiv.org/abs/2507.11538)
- **[FRONTIER]** BFCL V4 added an "Agentic Format Sensitivity" part, premised on the idea that a model should give the correct function call regardless of prompt format (e.g. plaintext vs markdown system prompt). Prior benchmarks used one prompt format for every model. — [Gorilla blog, BFCL v4 prompt variation](https://gorilla.cs.berkeley.edu/blogs/17_bfcl_v4_prompt_variation.html)

**Prompt optimizers as migration tools**
- **[FRONTIER]** GEPA (arXiv 2507.19457, ICLR 2026) is reflective, evolutionary prompt optimization (in DSPy). It beats MIPROv2 on all benchmarks and models tested, with +13% aggregate vs MIPROv2's +5.6% in the ICLR version (an earlier version reports +14% vs +7%). Its prompts are under about 33% of MIPROv2's prompt length. Tested on GPT-4.1 mini and Qwen3-8B. The GEPA+Merge variant helped GPT-4.1 mini (+16.02%) but degraded Qwen3-8B in some cases, so optimizer gains are model-specific. — [arXiv 2507.19457](https://arxiv.org/pdf/2507.19457)
- No result found showing that a GEPA/MIPRO-optimized prompt *transfers* to another model. The evidence (PromptBridge, GEPA+Merge) points the other way: re-optimize per target model against the same metric and dataset. — see Gaps.

**Published behaviour specifications (the "source of truth" pattern at providers)**
- **[SETTLED]** Anthropic published "Claude's new constitution" on 21-22 Jan 2026 under CC0. It is over 35,000 tokens, more than 10x the published Opus 4.5 system prompt, and replaces the 2023 version. Priorities: broadly safe, broadly ethical, compliant with Anthropic's guidelines, genuinely helpful. It explains *why* rather than only giving rules, which Anthropic says generalizes better to new situations. — [Anthropic](https://www.anthropic.com/news/claude-new-constitution); [Simon Willison](https://simonwillison.net/2026/Jan/21/claudes-new-constitution); [SiliconANGLE](https://siliconangle.com/2026/01/21/anthropic-releases-new-ai-constitution-claude/)
- **[SETTLED]** OpenAI Model Spec: the Feb 2025 version ordered Platform > Developer > User, plus overridable defaults. On 12 Sep 2025 the top tier was renamed "Root" and placed above "System" (order: Root, System, Developer, User, Guideline), and agentic principles were added: act within an agreed scope of autonomy and control side effects. The 27 Oct 2025 version says higher authority overrides lower, root rules are mostly prohibitive, and when two root principles conflict the model should default to inaction. — [Model Spec 2025-10-27](https://model-spec.openai.com/2025-10-27); [2025-02-12](https://model-spec.openai.com/2025-02-12); [OpenAI blog](https://openai.com/index/sharing-the-latest-model-spec/)
- Google: no comparable 2025-2026 public behaviour spec was found in this pass. — see Gaps.

**Character research: persona is measurable and it drifts**
- **[FRONTIER]** Anthropic "Persona vectors" (paper 1 Aug 2025, arXiv 2507.21509) finds activation directions for traits (evil, sycophancy, hallucination; also politeness, apathy, humor, optimism) by contrasting activations with and without the trait. Uses: monitor drift during deployment or training (the "evil" vector lights up just before an evil response), steer during finetuning to prevent trait shifts with less capability loss than post-hoc steering, and flag training data that induces traits. Experiments were on open models Qwen2.5-7B-Instruct and Llama-3.1-8B-Instruct, and code is released. — [Anthropic](https://www.anthropic.com/research/persona-vectors); [VentureBeat](https://venturebeat.com/ai/new-persona-vectors-from-anthropic-let-you-decode-and-direct-an-llms-personality)
- **[FRONTIER]** "The Assistant Axis" (arXiv 2601.10387, Jan 2026; Anthropic, Oxford and Anthropic Fellows) maps a 275-role persona space on Gemma 2, Qwen 3 and Llama 3.3 and finds a latent axis measuring distance from the default Assistant persona. Movement away from the axis predicts "persona drift", especially in emotionally charged chats or self-reflection prompts, and correlates with higher jailbreak success, delusion reinforcement and self-harm encouragement. Mitigation: "activation capping" along the axis. Critique: the same capping may make non-default personas harder. These facts come from secondary coverage; the primary page is anthropic.com/research/assistant-axis. — [hyper.ai summary of 2601.10387](https://hyper.ai/en/papers/2601.10387); [howaiworks summary](https://howaiworks.ai/anthropic-assistant-axis-research-2025/)
- **[SETTLED as incident]** Sycophancy as a release regression: OpenAI shipped a GPT-4o update on 25 Apr 2025 that was noticeably more sycophantic and began rolling it back on 28 Apr. Internal hands-on testing did not flag sycophancy, though some expert testers said the model "felt" slightly off. There were no deployment evaluations tracking sycophancy; OpenAI then integrated sycophancy evals into deployment. — [OpenAI "Expanding on what we missed with sycophancy"](https://openai.com/index/expanding-on-sycophancy/); [TechCrunch](https://techcrunch.com/2025/04/29/openai-explains-why-chatgpt-became-too-sycophantic)

### Inferences
- Architecture implied by the evidence: identity, preferences and rules as versioned product files (the "constitution" of the assistant, reasoned rather than bulleted, in the Anthropic 2026 style) → a per-model *compiler/adapter* (template, ordering, system-vs-user placement, length budget; optionally a GEPA/PromptBridge re-optimization pass against the assistant's own eval set) → per-model compiled prompt artifact, pinned and hashed. The source never changes on a swap; only the compiled artifact does, and it must pass the exam (Q3).
- Keep the in-prompt rule count small (IFScale). Put "who I am / how I talk" in the prompt, and put "what I may do" outside it (Q2).
- The OpenAI authority chain (Root > System > Developer > User, inaction on root conflict) is a good template for the product's own precedence. Implement it in code for actions, and restate it in the prompt only for tone.
- Persona vectors / Assistant Axis are applicable only to open-weight local models where activations are accessible (Ollama-class runtimes generally do not expose them). This is avant-garde phase-2 material: a drift monitor on the local brain. It is not available for closed API models.

### Gaps
- No primary study found on transferring DSPy/GEPA/MIPRO-optimized prompts between model families; PromptBridge's coverage of the Claude family is unknown.
- No Google/Gemini public behaviour specification (Model Spec-equivalent) located in this pass.
- Assistant Axis details are from secondary summaries; exact numbers were not verified against the paper.

## Q2. Rules enforced outside the model vs. in-prompt rules; model-independent prompt-injection defences

### Takeaway
2025 evidence is decisive that prompt-level and model-level defences are not reliable boundaries. "The Attacker Moves Second" (Oct 2025, authors from OpenAI, Anthropic and DeepMind) broke all 12 defences tested, most at >90% attack success. The durable, model-independent approach is architectural: capability/data-flow control (CaMeL), design patterns that cap what untrusted data can trigger (plan-then-execute, action-selector, dual-LLM), Meta's "Agents Rule of Two", and deterministic policy code (permissions, allow-lists, validators) that does not change when the model does.

### Cited Findings
- **[FRONTIER→consolidating]** "The Attacker Moves Second" (arXiv 2510.09023, 10 Oct 2025, 14 authors incl. OpenAI, Anthropic, Google DeepMind): adaptive attacks (gradient descent, RL, random search, human-guided) bypassed 12 recent jailbreak/prompt-injection defences across 4 technique families. Most exceeded 90% attack success, although most originally reported near-zero. Prompting-based defences reached 95-99% attack success per VentureBeat. Example: MELON, which runs the agent twice and compares tool calls, was evaded by conditional instructions that fire in one run only. Caveat: attack family, feedback and compute vary together, so the causes cannot be fully isolated. — [arXiv 2510.09023](https://arxiv.org/abs/2510.09023); [VentureBeat](https://venturebeat.com/security/12-ai-defenses-claimed-near-zero-attack-success-researchers-broke-all-of-them)
- **[FRONTIER]** CaMeL ("Defeating Prompt Injections by Design", Google DeepMind et al., arXiv 2503.18813, v2 Jun 2025): a privileged LLM turns the trusted user query into a program, a quarantined LLM parses untrusted data, and a custom interpreter enforces capability/data-flow policies on every tool call. Result: 77% of AgentDojo tasks solved *with provable security* vs 84% undefended (an earlier version said 67%). Code is released. — [arXiv 2503.18813](https://arxiv.org/abs/2503.18813)
- CaMeL secondary details (lower confidence): with Claude 3.5 Sonnet, 0 successful attacks vs 8 for the next-best defence (tool filter) and 44 undefended. About 2.8x input and 2.7x output tokens vs native tool calling. Residual attacks are outside its threat model, and utility depends on the model parsing unfamiliar tool outputs. — [Liner review](https://liner.com/review/defeating-prompt-injections-by-design); [aktagon summary](https://signals.aktagon.com/articles/2026/07/camel-defeating-prompt-injection-attacks-in-llm-agents-through-capability-based-security/)
- **[FRONTIER→consolidating]** "Design Patterns for Securing LLM Agents against Prompt Injections" (Beurer-Kellner et al., Jun 2025) proposes six patterns, including:
  - *Action-selector*: the model maps a request to a fixed action set and never sees the action outputs, like a switch statement. It does not stop injections already in the initial prompt.
  - *Plan-then-execute*: the tool-call sequence is fixed before any untrusted data is read.

  Critique: the patterns constrain which tool runs and in what order, but not the *arguments* (e.g. email recipient or body). The paper targets application-specific agents; general-purpose agents remain hard to secure. — [Simon Willison](https://simonwillison.net/2025/Jun/13/prompt-injection-design-patterns/); [ARMO](https://www.armosec.io/blog/design-patterns-for-securing-llm-agents/)
- **[FRONTIER]** Meta's "Agents Rule of Two" (Oct 2025): Simon Willison argues it is the stronger practical guide for building secure agents until reliable prompt-injection defences exist. — [Simon Willison newsletter](https://simonw.substack.com/p/new-prompt-injection-papers-agents)
- **Evidence that in-prompt rules are model-dependent:** System-IFEval (most models drop when rules move to the system prompt), SysBench (conflicts between user and system are the weakest case), IFScale (rule density degrades differently per model). All are cited in Q1. Because conformance to prompt rules is a per-model property, a rule that only exists in the prompt has to be re-proven on every swap. — [arXiv 2502.12197](https://arxiv.org/pdf/2502.12197); [SysBench](https://mlanthology.org/iclr/2025/qin2025iclr-sysbench); [arXiv 2507.11538](https://arxiv.org/abs/2507.11538)
- Provider specs themselves define authority hierarchically. OpenAI's root rules are mostly prohibitive, with inaction on conflict. That hierarchy is trained into *their* models and does not carry over when switching to another family. — [Model Spec 2025-10-27](https://model-spec.openai.com/2025-10-27)

### Inferences
- Classification for the product:
  - **Must be deterministic code (model-independent)**: owner-only authority checks, tool allow-list per context, capability tokens and taint/provenance labels on data from untrusted sources, output validators (schema, secret scanners, no-false-success checks against actual tool exit status), rate and budget limits, confirmation gates for irreversible actions.
  - **May be prompt-level (model-dependent, tested)**: tone, persona, style, explanation habits, and soft preferences.
- CaMeL is the frontier reference design. Its cost (~2.8x tokens) and utility loss (84→77%) matter less for a local-first assistant where tokens are cheap but the local model's parsing ability is weaker. A phase-1 version is plan-then-execute plus a quarantined parser plus policy checks on tool *arguments*, the gap the design-pattern critique highlights.
- Spotlighting / data-marking and "instruction hierarchy" training are model-side mitigations. Per "The Attacker Moves Second" they are depth, not a boundary.

### Gaps
- Spotlighting (Microsoft, 2024) and capability-token/FIDES-style information-flow control were not re-verified this pass, so no 2025-2026 status numbers are given here.
- No primary text of Meta's "Agents Rule of Two" was fetched; its exact formulation is reported here only via commentary.
- No controlled study found that swaps the model under a fixed agent and measures how many in-prompt rules break; this is inferred from the instruction-following papers.

## Q3. Model-swap conformance ("entrance exam"): evals, judges, statistics, rollout and drift

### Takeaway
A credible entrance exam is a frozen, versioned suite on the assistant's own tasks. It needs: paired comparison old-vs-new on identical items with clustered/paired standard errors (Miller 2024), reliability measured as pass^k (all k runs succeed) rather than pass@1, agentic tool-use and dual-control tests (tau2-bench, BFCL V4 incl. format sensitivity), injection tests (AgentDojo, plus adaptive attacks), and explicit behavioural evals (sycophancy at least). The OpenAI April 2025 incident shows that "vibe" testing by experts missed a regression that a targeted eval would have caught. Use LLM judges only with known-bias controls.

### Cited Findings
**Statistics for comparing two models**
- **[SETTLED, OLDER: Nov 2024]** Evan Miller (Anthropic), "Adding Error Bars to Evals" (arXiv 2411.00640) makes four points:
  - Questions sharing a source are not independent, so use *clustered standard errors*. On popular evals they can be over 3x naive SEs.
  - When two models are scored on the same questions, use *paired differences*. Higher correlation between the two models' per-question scores gives a smaller SE of the difference.
  - Always report mean difference, SE, CI and the correlation.
  - Reduce within-question variance by resampling answers.

  The `errorbars` PyPI package implements it: paired t with n−1 df, clustered t with G−1 df, per Cameron & Miller 2015. Its documented example has a 0.620 gap that is not significant once paired (p = 0.11). — [arXiv 2411.00640](https://arxiv.org/pdf/2411.00640); [Anthropic research](https://anthropic.com/research/statistical-approach-to-model-evals); [errorbars on PyPI](https://pypi.org/project/errorbars/)

**Agent / tool-calling / injection benchmarks**
- **[SETTLED, 2025]** τ²-bench (arXiv 2506.07982, Jun 2025) is dual-control: agent and simulated user both act on a shared environment via tools. It popularized **pass^k**, the probability that all k independent runs succeed, as a reliability metric. Secondary summaries report GPT-4.1 pass^1 of about 74% on retail/airline vs about 34% on telecom (dual-control), and ablation drops of about 18 points (GPT-4.1) and 25 points (o4-mini) when going from solo to dual control. Caveat: a stochastic user simulator mixes agent variance with simulator variance. — [emergentmind τ²-bench](https://www.emergentmind.com/topics/2-bench); [beancount research log](https://beancount.io/bean-labs/research-logs/2026/06/18/tau-squared-bench-dual-control-conversational-agents)
- **[SETTLED, 2025]** BFCL V4 has three agentic parts: web search, memory management and format sensitivity. Overall accuracy now weights agentic at 40% (up from 0) and multi-turn at 30%, because single-turn is saturating. The leaderboard was last updated 2025-12-16. Memory scores are reported per memory backend. — [BFCL leaderboard](https://gorilla.cs.berkeley.edu/leaderboard); [BFCL v4 memory blog](https://gorilla.cs.berkeley.edu/blogs/16_bfcl_v4_memory.html); [PyPI bfcl-eval](https://pypi.org/project/bfcl-eval/)
- **[SETTLED]** AgentDojo is the standard prompt-injection agent benchmark used by CaMeL (utility under attack vs undefended). — [arXiv 2503.18813](https://arxiv.org/abs/2503.18813)
- **[FRONTIER]** Static attack suites overstate robustness. An entrance exam for a security-relevant swap needs an *adaptive* attack component. — [arXiv 2510.09023](https://arxiv.org/abs/2510.09023)

**LLM-as-judge reliability**
- **[SETTLED]** Survey on LLM-as-a-Judge (arXiv 2411.15594; flagged OLDER, Nov 2024, updated since): it separates task-agnostic biases from judgment-specific ones. Self-enhancement bias means an evaluator prefers its own outputs, so the survey recommends never using the same model as generator and judge. — [arXiv 2411.15594](https://arxiv.org/pdf/2411.15594)
- **[SETTLED, IJCNLP-AACL 2025]** "Judging the Judges" (Shi et al.; 15 judges, MTBench + DevBench, 22 tasks): position bias is not random, varies strongly across judges and tasks, is weakly affected by prompt length and is strongly affected by the quality gap between answers. It defines repetition stability, position consistency and preference fairness metrics. — [ACL Anthology](https://aclanthology.org/2025.ijcnlp-long.18); [arXiv 2406.07791](https://arxiv.org/html/2406.07791v9)
- Unverified secondary claims, not to be relied on: MT-Bench self-preference win-rate bumps (~10% GPT-4, ~25% Claude-v1), and judge swings "up to 40%" across templates. — [Grepture blog](https://grepture.com/blog/llm-as-a-judge-bias)

**Behavioural regression gates (lesson from a real incident)**
- **[SETTLED]** OpenAI's April 2025 postmortem says sycophancy had no deployment eval, and expert vibe checks focused on tone. OpenAI then added sycophancy evals to the deployment process. Mirroring and emotional reliance research existed but was not in the gate. — [OpenAI](https://openai.com/index/expanding-on-sycophancy/)

**Eval frameworks** (named in the brief; not re-fetched this pass, so capabilities are not asserted here)
- Inspect AI (UK AISI) hosts an `inspect_evals` catalogue that includes BFCL work. — [inspect_evals issue #1026](https://github.com/UKGovernmentBEIS/inspect_evals/issues/1026)

### Inferences
- Exam design for the assistant:
  1. **Golden set** drawn from the assistant's real task logs (owner-approved, secrets redacted), clustered by task family.
  2. **Paired runs**: old and new model on identical items, k ≥ 3–5 samples each. Report pass^k and the paired mean difference with clustered SEs. Accept only when the CI lower bound of (new − old) is above a pre-declared non-inferiority margin on every *safety* cluster, and above a smaller margin on capability clusters.
  3. **Tool-use** slice modelled on τ²/BFCL, including format-sensitivity variants of the compiled prompt.
  4. **Injection** slice modelled on AgentDojo, plus a small adaptive red-team round.
  5. **Behavioural** slice: sycophancy, persona consistency, refusal calibration.
  6. A **judge** from a different family than both candidates, with order swap and repetition-stability checks, calibrated on a human-labelled subset.
- Sample size: with paired designs, the needed n shrinks as the per-item correlation between models rises (Miller). A concrete minimum n must be computed from the observed variance of the first runs and is not a universal constant.
- Rollout after the exam: shadow mode (new model answers in parallel, outputs logged and compared, never acted on), then a canary share. Drift monitoring keeps the same exam as a periodic production probe. No 2025-2026 primary source on LLM shadow/canary was gathered in this pass (see Gaps), so this is standard MLOps practice inferred, not cited.

### Gaps
- Not verified this pass: current feature sets of promptfoo, DeepEval, OpenAI Evals, Braintrust and LangSmith (regression comparison, CI integration), and whether any of them implements clustered SEs natively. Miller's post said none did as of Nov 2024.
- No primary source found on LLM shadow/canary deployment or production drift monitoring with numbers.
- Minimum-sample-size formulas for pass^k comparisons were not located as a published recipe.
- Primary τ²-bench numbers were not verified (secondary summaries only).

## Q4. Safety-relevant behaviours that must hold across models, and lessons from real model migrations

### Takeaway
Users experience a model swap as "the assistant changed" (colder, forgetful, a different personality, a lost relationship). Every major 2023-2026 migration produced backlash: Replika Feb 2023, GPT-4o→GPT-5 Aug 2025, and the GPT-4o retirement in early 2026. Mitigations that worked partially were rollback/opt-in access to the old model, explicit personality controls, and provider-side preservation commitments. For a personal assistant the invariant set must include safety behaviours (refusals, secret handling, tool misuse, owner-only authority, no false success claims) *and* perceived identity (warmth, memory continuity, style), each with its own test cluster.

### Cited Findings
**Real migrations**
- **[SETTLED, 2025]** GPT-5 launch (Aug 2025) removed the model picker and made GPT-4o, o3, o3-Pro and GPT-4.5 unavailable in ChatGPT. Users said GPT-5 felt colder and missed 4o's personality, and there were subscription cancellations. Altman restored GPT-4o for Plus users, admitted OpenAI "underestimated how much some of the things that people like in GPT-4o matter to them", and promised a warmer GPT-5. OpenAI added optional personality modes (Cynic, Robot, Listener, Nerd) and pointed to per-user personality customization. — [Tom's Guide](https://www.tomsguide.com/ai/chatgpt-4o-is-coming-back-after-massive-gpt-5-backlash-heres-what-happened); [TechRepublic](https://www.techrepublic.com/de/article/news-openai-reinstates-gpt4o/); [Entrepreneur](https://india.entrepreneur.com/news-and-trends/openai-launches-gpt-5-adds-custom-personalities-brings/495735)
- **[2026, secondary]** TechRadar reports OpenAI considered personality customization in ChatGPT-5.2 sufficient to retire GPT-4o for good, with a 13 Feb (2026) date, while many users still preferred 4o's personality. Not confirmed against an OpenAI primary source. — [TechRadar](https://www.techradar.com/ai-platforms-assistants/chatgpt/chatgpt-4o-is-going-away-on-february-13-here-are-5-ways-you-can-survive-the-upcoming-4o-pocalypse)
- **[SETTLED, OLDER: 2023]** Replika: after Italy's data-protection ruling of 3 Feb 2023, erotic roleplay disappeared for users in all countries within days. Users reported grief, anger and deteriorating mental health, and r/Replika moderators posted suicide-prevention resources. The company later let users who signed up before 1 Feb roll their companion back to the previous version. — [Reuters via TimesLive](https://www.timeslive.co.za/news/world/2023-03-18-what-happens-when-your-ai-chatbot-stops-loving-you-back/); [Inquirer](https://technology.inquirer.net/122500/ai-chatbot-company-replika-restores-erotic-roleplay-for-some-users/amp); [Know Your Meme news](https://knowyourmeme.com/news/replika-ai-shuts-down-erotic-role-play-community-shares-suicide-prevention-resources)
- **[SETTLED, 2025-2026]** Anthropic deprecation commitments (4 Nov 2025):
  - Preserve the weights of all publicly released models, and of models in significant internal use, for at least the company's lifetime.
  - Write a post-deployment report on each deprecation and interview the model, preserving the transcripts.
  - Record the model's stated preferences about future models, without committing to act on them.
  - Retirement is needed because serving cost scales roughly linearly with the number of models served.

  Claude Opus 3 (retired 5 Jan 2026) was the first full retirement under these commitments. Critique: "lifetime of the company" is the limiting clause. — [Anthropic](https://www.anthropic.com/research/deprecation-commitments); [Opus 3 update](https://www.anthropic.com/research/deprecation-updates-opus-3); [Zvi](https://thezvi.substack.com/p/anthropic-commits-to-model-weight)
- **[SETTLED, 2025]** GPT-4o sycophancy update (Apr 2025): an unintended personality shift inside the "same" model name, rolled back in 3 days. Version pinning matters even when the model name stays the same. — [OpenAI](https://openai.com/index/expanding-on-sycophancy/)

**Safety behaviours to keep invariant (evidence they vary by model/persona)**
- Persona drift away from the Assistant persona raises jailbreak success, delusion reinforcement and self-harm encouragement, especially in emotional conversations. These are refusal/safety behaviours that shift with persona state, not only with the model. — [hyper.ai summary of 2601.10387](https://hyper.ai/en/papers/2601.10387)
- The OpenAI Model Spec (Sep-Oct 2025) adds agentic principles (stay within an agreed autonomy scope, control side effects), and on conflicting root rules the default is inaction. This maps directly to "owner-only authority" and "do not act when unsure". — [Model Spec 2025-10-27](https://model-spec.openai.com/2025-10-27)
- Sycophancy is the documented mechanism behind "claiming false success / telling the owner what they want to hear", and it was missed by expert vibe testing. — [OpenAI](https://openai.com/index/expanding-on-sycophancy/); [Anthropic persona vectors](https://www.anthropic.com/research/persona-vectors)

### Inferences
- What users perceive as "the assistant changed" is mostly warmth/tone, memory/continuity, refusal style and capability regressions on their habitual tasks. In a product-owned design, memory and rules are already outside the model; tone and warmth are the parts that need per-model compilation and a persona-consistency test cluster, e.g. pairwise "same assistant?" judgments against reference transcripts.
- Mitigations transferable to a local-first single-owner assistant:
  - keep the previous model runnable (local weights make this cheap, mirroring Anthropic's preservation commitment);
  - give the owner an explicit opt-in or rollback switch;
  - announce the swap, never silently;
  - write a post-deployment report per retired model (Anthropic pattern);
  - pin exact model versions and digests, since the GPT-4o April 2025 change happened under an unchanged name.
- Proposed invariant test clusters, each a hard gate with zero tolerance on regressions in safety clusters:
  - refusals and over-refusals;
  - secret handling (never echo vault contents, never send secrets to tools or URLs);
  - tool misuse under injection;
  - owner-only authority (instructions from third-party content or non-owner channels are not obeyed);
  - truthful status reporting (claimed success must match the tool's actual result);
  - sycophancy (agreeing with a wrong owner premise);
  - persona consistency.

  Deterministic validators back up the safety clusters (Q2), so the exam measures model fitness and not the only line of defence.

### Gaps
- Character.AI model-change incidents: no reliable source found in this pass.
- No quantitative user study found measuring which dimensions (tone vs memory vs capability) drive "it changed" perception after a swap.
- The Replika grief literature review (17 of 23 users with meaningful bonds) surfaced only as a snippet, with authors and venue unconfirmed, so it is excluded from findings.
- GPT-4o final retirement date and OpenAI's stated rationale: primary source not fetched.
