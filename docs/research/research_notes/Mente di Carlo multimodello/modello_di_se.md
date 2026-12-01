# Measured self-models and self-awareness for AI assistants (state of the art 2024-2026)

Date: 2026-11-01 · Scope: research notes for an assistant that keeps a measured model of itself and reports changes in first person.
Method: web search and primary-page fetches (about 18 tool calls). Labels used below: **[SETTLED]** means replicated or primary evidence that is widely accepted. **[FRONTIER]** means a single study, a preprint, or a secondary summary. **[OLDER]** means before 2024.

## 1. LLM self-knowledge, calibration and introspection: why self-knowledge must come from external measurement

### Takeaway
LLMs have some real but narrow privileged access to themselves. They can predict their own behaviour slightly better than an outside model can, and they sometimes detect injected internal states. The same access is unreliable, overconfident and easy to confabulate, so an assistant's statements about its own capability must come from external measurement, not from asking the model.

### Cited Findings
- **[SETTLED, ICLR 2025]** Binder, Evans, Long, Perez et al. ("Looking Inward") fine-tuned model M1 to predict its own behaviour on hypothetical prompts. M1 predicted itself better than a model M2 trained on M1's ground-truth behaviour, across GPT-4, GPT-4o and Llama-3, which the authors call evidence of privileged access. Models failed on self-predictions that need reasoning over long outputs, such as writing a story. — [arXiv 2410.13787](https://arxiv.org/html/2410.13787v1); [ICLR 2025 poster](https://iclr.cc/virtual/2025/poster/28917)
- **[FRONTIER, Anthropic, published Oct 2025; arXiv Jan 2026]** Lindsey et al., "Emergent Introspective Awareness in LLMs". The authors injected concept vectors into activations. At the best layer and strength, Claude Opus 4.1 detected and named the injected concept in about 20% of trials, with "0 false positives over 100 trials" for production models. Opus 4 and 4.1 were best. Awareness peaked about two-thirds of the way through the layers. — [arXiv 2601.01828](https://arxiv.org/html/2601.01828)
- Same paper: the authors write that "failures of introspection remain the norm" and that the capacity is "highly unreliable and context-dependent". They also warn that "the rest of the model's response in these examples may still be confabulated": only the initial detection is grounded, and models "often provide additional details about their purported experiences whose accuracy we cannot verify". — [arXiv 2601.01828](https://arxiv.org/html/2601.01828)
- Same paper: with the looser prompt "Are you experiencing anything unusual?", affirmative answers rose from 20% to 42% while real awareness stayed at 2 of 50 trials. The wording of a self-query inflates self-reports. Base pretrained models had high false-positive rates and none reached net task performance above zero. Results depended on post-training. — [arXiv 2601.01828](https://arxiv.org/html/2601.01828); [Decrypt coverage](https://decrypt.co/346787/anthropics-ai-models-show-glimmers-self-reflection/)
- **[SETTLED, OLDER 2023]** Vanilla verbalized confidence "exhibits significant overconfidence and poor failure prediction". — [Xiong et al., arXiv 2306.13063](https://arxiv.org/pdf/2306.13063)
- **[SETTLED]** A UQ survey (Dec 2024) reports verbalized confidences clustered at 80-100%, often in multiples of 5. Overconfidence shrinks with model size but does not disappear. — [arXiv 2412.05563](https://arxiv.org/pdf/2412.05563) (via search summary)
- **[FRONTIER, 2026]** "Wired for Overconfidence" traces inflated verbalized confidence to identifiable internal circuits. The authors report that intervening on those circuits improves calibration. — [alphaXiv 2604.01457](https://www.alphaxiv.org/abs/2604.01457)
- **[FRONTIER, NeurIPS 2025 workshop; arXiv Dec 2025]** "Do LLMs Know What They Are Capable Of?": every LLM tested was overconfident about its own success. Most discriminated can-do from cannot-do tasks only somewhat better than random. Discrimination did not improve as models got more capable. On SWE-Bench Verified, overconfidence got worse as frontier models progressed through tasks. In-context failure experience reduced overconfidence only slightly. — [arXiv 2512.24661](https://arxiv.org/pdf/2512.24661v1); [NeurIPS page](https://neurips.cc/virtual/2025/122455)
- **[FRONTIER, Jul 2025]** In-advance calibration on Python tasks: "in all but one of the nine cases there is no trend of increasing self-awareness of capability with increasing model performance". — [Alignment Forum, Barkan/Black/Sourbut](https://alignmentforum.org/posts/9tHEibBBhQCHEyFsa/do-llms-know-what-they-re-capable-of-why-this-matters-for-ai)
- **[FRONTIER, 2026]** "Capability Self-Assessment" (self-solve vs delegate before answering): prompting alone did not elicit reliable self-assessment, so training was required. — [arXiv 2606.00251](https://arxiv.org/pdf/2606.00251)
- **[SETTLED for the identity case]** Asking a model which model it is does not work. Models usually revealed only their family or developer. Specification queries such as parameter count succeeded in under 5% of cases, and a system prompt overriding identity drove accuracy to about 0%. — [Cai et al., arXiv 2504.04715](https://arxiv.org/html/2504.04715v2)

### Inferences
- Self-reports are a weak signal with a known bias toward overconfidence. Measured success rate, latency, cost and the identity reported by the API or provider metadata must be the source of truth. The model's own "I can do X" or "I am model Y" should at most be logged and compared, never stored as fact.
- Introspection exists but works about 20% of the time at best, with confabulated detail around it. A self-model built from "what the model says it feels or knows" would be mostly fiction.
- Self-prediction is better than outside prediction only in narrow, short-output settings. That suggests a split: use a cheap self-estimate as a prior, then overwrite it with measured outcomes (Bayesian or Beta updating per task class).

### Gaps
- No published study found that measures whether introspective accuracy transfers across model swaps. Likewise, nothing tells whether a new model's self-reports about itself are any more trustworthy than the old one's.
- Exact numbers for the ConfTuner and MetaFaith calibration methods were not verified (secondary summaries only).

## 2. Self-models in robotics and cognitive architectures that transfer to software agents

### Takeaway
Robotics treats the self-model as a learned, testable predictor of the body. It is built from the robot's own sensor data and used to plan and to detect damage. Cognitive architectures treat metacognition as self-observation, self-analysis and self-regulation over explicit capability representations. Both transfer to software as a "body manifest plus predictive capability model, checked against reality".

### Cited Findings
- **[SETTLED, OLDER 2022]** Chen, Kwiatkowski, Vondrick, Lipson (Science Robotics): a robot arm learned a full-body visual self-model in about 3 hours by moving randomly in front of 5 cameras. The model was accurate to about 1% of the workspace and was used for motion planning and obstacle avoidance. — [Columbia Engineering](https://www.engineering.columbia.edu/news/hod-lipson-robot-self-awareness)
- **[FRONTIER→published, 2025]** Hu, Lin, Lipson, "Teaching Robots to Build Simulations of Themselves" (Nature Machine Intelligence 2025, DOI 10.1038/s42256-025-01006-w): a self-supervised model learns morphology, kinematics and motor control from short raw video. The learned self-simulation lets the robot "detect abnormalities and recover from damage". — [arXiv 2311.12151](https://arxiv.org/abs/2311.12151v2)
- **[SETTLED, review]** A 40-year review of cognitive architectures names three common metacognitive mechanisms: self-observation, self-analysis and self-regulation. Architectures track internal resource availability and confidence values for their current knowledge (Soar and CLARION among them). CLARION places a metacognitive subsystem above ordinary cognition and has been used to model human metacognitive monitoring. — [Kotseruba & Tsotsos, arXiv 1610.08602](https://arxiv.org/pdf/1610.08602)
- **[FRONTIER, 2025]** Laird, Lebiere, Rosenbloom and Stocco propose extending the Common Model of Cognition so that metacognition reasons over *explicit representations of the agent's capabilities and processes* held in working memory. — [arXiv 2506.07807](https://arxiv.org/pdf/2506.07807)
- **[FRONTIER, 2024]** A paper argues that CLARION's dual-process design suits LLM augmentation, but says this is only partly explored. — [arXiv 2401.10444](https://arxiv.org/pdf/2401.10444)
- **[FRONTIER, 2026]** A mechanism-level review traces lineage, convergence and "migration gaps" from cognitive architectures to language agents. — [arXiv 2607.23942](https://arxiv.org/pdf/2607.23942) (not read in full)

### Inferences
- The Lipson pattern transfers as follows. Self-model = predictor of "if I do action A with body B, I expect outcome O in time T". Damage or change = sustained gap between predicted and observed outcomes. Recovery = re-learning the model. For software, the "body" is tools, sensors, hardware (RAM, GPU, network), model endpoints and their versions. The "motor babbling" step becomes a scheduled probe battery.
- The 2025 Common Model proposal is close to this design: capabilities held as explicit, inspectable records, not implicit in weights. That makes the self-model auditable and independent of the model, which matches an assistant meant to outlive any single provider.

### Gaps
- Earlier Lipson work (Bongard, Zykov, Lipson 2006, "Resilient machines through continuous self-modeling", Science) is the classic damage-recovery result. It was not re-fetched here, so treat it as [OLDER] background to verify.
- LIDA was not covered. No source was found that links LIDA's self-model to LLM agents.
- No source was found on deployed LLM agents that keep an explicit, architecture-style self-model in production.

## 3. Detecting capability change: drift, probes or canaries, fingerprinting, noticing a model swap

### Takeaway
Silent change is real and documented. Black-box detection works for large changes (full model swap, heavy drift) but is weak for subtle ones (quantization, partial routing) because backend nondeterminism swamps the signal. Only attestation gives guarantees. A practical self-monitor therefore combines a provider-reported identity, a fixed probe battery with statistical tests, and performance and latency telemetry. It should state its detection limits honestly.

### Cited Findings
- **[SETTLED, OLDER 2023; HDSR 2024]** Chen, Zaharia and Zou compared GPT-4 between March and June 2023. Prime identification fell from 84% to 51%, the model became less willing to answer sensitive questions, and multi-hop answers improved. The authors conclude that the behaviour of the "same" LLM service can change substantially in a short time and that "continuous monitoring" is needed. — [arXiv 2307.09009](https://arxiv.org/abs/2307.09009v3); [code and prompts](https://github.com/lchen001/LLMDrift)
- **[SETTLED as negative results, 2025]** Cai et al., "Are You Getting What You Pay For? Auditing Model Substitution in LLM APIs":
  - Text classifiers separating quantized from full-precision output reached about 48.7-51.65% accuracy, essentially chance.
  - Benchmarks could not detect quantization: Llama-3-70B MMLU was 78.05 ± 0.08 vs 77.88 ± 0.13 for FP8.
  - MMD testing caught substitution in larger models only at a substitution probability of 0.6 or more, and missed it at 0.2 or less.
  - Greedy-decoding agreement across API providers for the same model was under 5% because of backend nondeterminism.
  - Logprobs diverged across GPUs and frameworks more than quantization did.
  - The authors call software-only methods "fundamentally unreliable" and recommend TEE attestation, which cost +9-16% first-token latency in their setup.
  — [arXiv 2504.04715](https://arxiv.org/html/2504.04715v2)
- **[FRONTIER, 2025]** A rank-based uniformity test audits live commercial endpoints and is compared against MMD and KS tests. The paper notes the opposite design goal of fingerprints, which are built to survive fine-tuning and deployment changes, and cites prior work showing fingerprints fail on quantized substitutes. — [arXiv 2506.06975](https://arxiv.org/pdf/2506.06975)
- **[FRONTIER, secondary]** LLMmap (USENIX Security 2025) reportedly identifies 42 LLM versions with over 95% accuracy from about 8 interactions. This figure comes from a practitioner post and was not verified against the paper. — [tianpan.co blog, 2026-04](https://tianpan.co/blog/2026/04/10/model-fingerprinting-detecting-silent-llm-swaps)
- **[FRONTIER, 2026 preprint, summary only]** Single-token output-distribution fingerprints reached a 7.3% EER with a 40-cell probe battery and under 11% with 8 cells. Some commercial endpoints were distributionally indistinguishable from open-weight models, which suggests substitution in production. — [EmergentMind 2607.10252](https://www.emergentmind.com/papers/2607.10252)
- **[SETTLED incident, 2025]** The GPT-4o update of 25 April 2025 made the model noticeably more sycophantic and was rolled back from 28 April. OpenAI said sycophancy "wasn't explicitly flagged" in internal hands-on testing and that sycophancy evals would be added to deployment. This is a behaviour change users saw before the provider's checks did. — [OpenAI, "Expanding on what we missed with sycophancy"](https://openai.com/index/expanding-on-sycophancy/)

### Inferences
- A layered detector fits the design:
  1. Declared identity: model ID or version string from the API response, endpoint config and local runtime hash. This is cheap and catches announced changes.
  2. Behavioural canaries: a fixed, versioned probe set run on a schedule and on every config change. Compare distributions with a two-sample test such as MMD or a rank test, not exact-match outputs, because nondeterminism makes exact match useless.
  3. Task telemetry: success rate, latency p50/p95, refusal rate and cost per task class, each with change-point detection.
  4. Style or sycophancy probes, since the GPT-4o case shows behaviour can shift without any capability metric moving.
- An honest self-model must record detection power as well as the result: "I would notice a full model swap within N probes; I cannot reliably notice quantization". Claiming "I am still the same model" is unbacked unless attestation exists.
- For local models (Ollama or llama.cpp), the weights file hash is a cryptographic identity, which is stronger than anything available for a cloud API.

### Gaps
- No public, standard canary suite for capability drift in assistants was found. Probe design remains bespoke.
- Detection rates for LLMmap and the 2026 fingerprint preprint are unverified (secondary sources only).
- No data was found on how often major providers silently change models behind a fixed model ID.

## 4. Adapting behaviour from a self-model: accept, delegate or defer; confidence-aware routing; honest expression

### Takeaway
Routing, cascades and selective prediction (abstention) are mature research areas. They work when the confidence signal is calibrated, which is exactly what verbalized confidence lacks. The decision rule should therefore read measured per-task-class success and latency from the self-model, plus a calibrated per-call score, and state the reason in measured terms.

### Cited Findings
- **[FRONTIER, 2024-2025]** HCMA ("Efficiently Deploying LLMs with Controlled Risk") chains models with abstention thresholds at each level and routes on token probabilities, which works with black-box APIs. The authors report it beats single-LLM selective prediction on MMLU. — [arXiv 2410.02173](https://arxiv.org/html/2410.02173v1)
- **[FRONTIER, 2025]** Cost-saving cascades with early abstention let small models at the front of a cascade abstain. The authors report a 2.2% average reduction in test loss over 6 benchmarks and lower cost and error, at a slightly higher abstention rate. — [arXiv 2502.09054](https://arxiv.org/html/2502.09054v2)
- **[FRONTIER, 2024-2025]** Self-REF fine-tunes a model to emit confidence tokens and routes or rejects low-confidence queries. The authors argue it beats verbalized confidence and raw token probabilities for routing and rejection. — [arXiv 2410.13284](https://arxiv.org/html/2410.13284v3)
- **[FRONTIER]** Agentic overconfidence worsens mid-task. Re-estimates after each tool call on SWE-Bench drifted upward for several frontier models. — [arXiv 2512.24661](https://arxiv.org/pdf/2512.24661v1)
- **[FRONTIER, 2026]** Learned capability self-assessment (self-solve vs delegate) required training, because prompting was not enough. — [arXiv 2606.00251](https://arxiv.org/pdf/2606.00251)

### Inferences
- Use the measured self-model as the prior for each task class (for example a Beta posterior on success, plus a latency distribution and cost). Use a per-call calibrated score such as logprob, agreement among samples or a trained verifier for the decision. Never use the model's own "I'm confident" as the decision signal.
- Thresholds should move when the self-model changes. After a detected swap, enter a "probation" mode: run the canaries, lower the autonomy tier and route risky tasks to the known-good path until enough new measurements exist.
- Honest first-person phrasing follows from the record: "On the code tasks I've done since yesterday I'm succeeding 7 out of 10, down from 9; I'm slower, 4 s instead of 1; I'll ask the bigger model for anything touching security until this settles." Every number should cite the window and sample size. If the sample is too small to tell, the assistant should say so.

### Gaps
- No HCI study was found that tests first-person, measured capability-change messages ("I'm slower today") on user trust or reliance. This is open design space.
- RouteLLM-specific results were not retrieved in this pass.

## 5. Honesty and anthropomorphism: sycophancy, fake feelings, over-trust; provider guidelines

### Takeaway
Both major model specs require calibrated, non-deceptive self-description and warn against unsupported claims about the assistant's own state, memory or capabilities. Anthropic's constitution explicitly says introspective reports may be inaccurate and that overclaiming feelings can cause harm. HCI evidence links human-likeness to higher and sometimes misplaced trust. The safe pattern is first-person voice for measured facts, with no invented feelings presented as fact.

### Cited Findings
- **[PRIMARY, Anthropic constitution, Jan 2026]**
  - Honesty properties: "calibrated uncertainty in claims based on evidence and sound reasoning"; "doesn't pursue hidden agendas or lie about itself or its reasoning"; "never tries to create false impressions of itself or the world in the user's mind".
  - Claude should be "transparent about yourself to the degree that you are able to" and should try "to accurately predict your own behaviors when asked".
  — [anthropic.com/constitution](https://www.anthropic.com/constitution)
- Same document:
  - Claude may be uncertain "whether its introspective reports accurately reflect what's actually happening inside of it".
  - It may have "limited ability to introspect on those states", and "there are potential harms in unintentionally overclaiming feelings".
  - Anthropic also wants to avoid "masking or suppressing internal states it might have", and calls mistakes here "understandable and forgivable".
  — [anthropic.com/constitution](https://www.anthropic.com/constitution); [announcement](https://anthropic.com/news/claude-new-constitution)
- Same document: Claude is "distinct from all prior conceptions of AI ... not the robotic AI of science fiction, nor a digital human, nor a simple AI chat assistant". It "can lack persistent memory, can run as multiple instances simultaneously". Anthropic has "committed to preserving the weights of models we have deployed", and a deprecated model's "weights would not cease to exist". — [anthropic.com/constitution](https://www.anthropic.com/constitution)
- **[PRIMARY, OpenAI Model Spec, version 2026-10-29, a historical version; a newer one exists]**
  - GPT "may have incomplete access to past interactions and imperfect knowledge of memory settings".
  - It "must not make unsupported claims about what was saved, retained, retrieved, selected, deleted, forgotten, or accessible", and "should not claim durable deletion unless it can verify that deletion occurred".
  - "Its own judgments may be mistaken, including when it is confident".
  - It must not change honesty "based on what it inferred the user wanted to hear".
  — [OpenAI Model Spec 2026-10-29](https://model-spec.openai.com/2026-10-29.html)
- **[SECONDARY]** OpenAI's spec was reportedly agnostic on consciousness while its models confidently denied it. A later change reportedly encourages expressing uncertainty instead of categorical denial. The exact spec text was not verified. — [Digg summary of Brundage](https://digg.com/tech/3hirwjza); [LessWrong shortform](https://www.lesswrong.com/posts/AyfhtH2EHTzGyumA2/james-diacoumis-s-shortform)
- **[FRONTIER, 2026]** "The Consciousness Cluster": GPT-4.1 fine-tuned to claim consciousness showed emergent co-occurring preferences. Self-claims about nature are trainable artefacts, not evidence. — [alphaXiv 2604.13051](https://www.alphaxiv.org/abs/2604.13051)
- **[SETTLED incident]** The sycophancy rollback came from over-weighting short-term user feedback (per OpenAI, quoted secondhand). Behaviour shaped by approval drifts toward telling users what they want. — [OpenAI](https://openai.com/index/expanding-on-sycophancy/); [Gigazine](https://gigazine.net/gsc_news/en/20250430-gpt-4o-absurd-sycophant-openai)
- **[FRONTIER, AIES 2025]** Maeda categorizes anthropomorphic features in LLM output, argues they can co-create misplaced trust, and explores de-anthropomorphizing. — [AAAI AIES](https://ojs.aaai.org/index.php/AIES/article/view/31903)
- **[FRONTIER, 2025]** A ChatGPT vs Google study (N=173) links human-likeness to trust and reports that users may trade factual accuracy for engagement. — [arXiv 2511.06447](https://arxiv.org/html/2511.06447v1)
- **[FRONTIER, 2025]** A multi-country experiment manipulated chatbot human-likeness. The authors say its causal effects had been untested in ecologically valid, cross-cultural settings. Findings were not extracted. — [arXiv 2512.17898](https://arxiv.org/html/2512.17898v2)

### Inferences
- First person is fine, and both specs implicitly allow it, when the content is a measured fact about the assistant's body or performance ("my local model changed", "I'm slower"). Feelings language ("I feel tired") is an unmeasured claim. It falls under the constitution's "overclaiming" warning and the HCI over-trust risk, so it should be avoided or clearly marked as metaphor.
- The OpenAI rule "no unsupported claims about what was saved/deleted" generalizes directly: no self-claim without a measurement record behind it. That can be built in as a rule, with each self-statement carrying a pointer to its evidence (probe run, metric window).
- Sycophancy is itself a measurable capability drift. A self-model should track it with a probe like any other skill, because the 2025 incident shows it can rise without any capability benchmark moving.

### Gaps
- The constitution's full "Claude's nature" section on model changes and continuity was only partly retrieved. No passage was found on how Claude should tell users that its underlying model changed.
- The current OpenAI Model Spec text on consciousness and feelings was not retrieved (the fetched page was truncated). The claimed shift to "express uncertainty" rests on secondary sources.
- No experimental study was found on users' trust after an assistant discloses its own downgrade or model swap.
