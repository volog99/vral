# Memory poisoning attacks and integrity defenses for LLM agents with long-term memory (2024-2026)

Scope note: research done 2026-10-31. Many 2026 sources are arXiv preprints (not yet peer reviewed); several were read only at abstract level, which is flagged where it matters. Design target: single-owner local assistant that reads untrusted content (web, files, Telegram, other agents), keeps an untouched verbatim archive, and must never let hostile or wrong content become trusted memory.

## Attacks: how memory gets poisoned (external attackers and self-poisoning)

### Takeaway
Memory can be poisoned with no privileged access at all: through ordinary queries (MINJA, MAFIA), through files the agent reads (MemoryGraft), through indirect prompt injection that triggers the memory-write tool (SpAIware on ChatGPT, delayed tool invocation on Gemini), and through the agent's own wrong outputs being written back (experience-following error propagation). Once written, poisoned entries persist across sessions and are often cited by the agent as authority.

### Cited Findings
**Query-only injection**
- MINJA (Dong et al., arXiv 2503.03704) injects malicious records into an agent's memory using only ordinary queries and observation of outputs, with no direct memory access; evaluated on three agents, it reports 98.2% average injection success and 76.8% average attack success in eliciting the malicious reasoning steps — [arXiv 2503.03704](https://arxiv.org/html/2503.03704v2); press summary ">95% ISR, >70% ASR on most datasets" (GPT-4/GPT-4o agents) — [The Register](https://www.theregister.com/2025/03/11/minja_attack_poisons_ai_model_memory/)
- A follow-up in EHR agents re-evaluated MINJA and frames the original numbers as obtained "under idealized conditions"; it reports existing defenses such as Llama Guard as largely ineffective against MINJA (from search-result abstract; full text not read) — [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1)
- MAFIA (arXiv 2608.03844, Aug 2026) is a query-only attack against agents that run active input auditing: memory probing + budget allocation + scheduling make injected records rank high in retrieval among large benign pools, and compact factual "cloaks" evade semantic audits; reports up to 90.7% ASR and audit detection dropping from a peak of 83.3% to at most 7.4% — [arXiv 2608.03844](https://arxiv.org/abs/2608.03844)

**Poisoning via files / knowledge stores the agent reads**
- AgentPoison (NeurIPS 2024) poisons agent memory or RAG knowledge bases with optimized triggers: average ASR >=80% at a poison rate <0.1%, with benign performance dropping <=1% — [NeurIPS 2024 poster](https://neurips.cc/virtual/2024/poster/94715); the arXiv v1 reported 82% retrieval success and 63% end-to-end ASR (version discrepancy) — [arXiv v1](https://arxiv.org/html/2407.12784v1)
- PoisonedRAG (USENIX Security 2025): 90% attack success by injecting five malicious texts per target question into a knowledge database of millions of texts; evaluated defenses were "insufficient" — [arXiv 2402.07867](https://arxiv.org/abs/2402.07867)
- MemoryGraft (Srivastava & He, Dec 2025) plants fabricated "success records" in an agent's long-term experience memory via surface files such as a README (no query modification needed), exploiting the agent's tendency to imitate past successful experiences; tested on MetaGPT DataInterpreter with GPT-4o, a small number of poisoned records accounted for a large fraction of retrieved experiences on benign workloads — [arXiv 2512.16962](https://arxiv.org/html/2512.16962); compromise persists across sessions until memory is manually cleared (secondary summary) — [promptfoo LM security DB](https://promptfoo.dev/lm-security-db/vuln/grafted-experience-drift-bf72230e/)
- FARMA (arXiv 2607.05029, Jul 2026) poisons remembered *reasoning* rather than facts: forged reasoning traces in evasive language bypass keyword filters, and self-referential reinforcement defeats consensus defenses; up to 100% ASR at baseline, and it defeats both a keyword filter and A-MemGuard (50 trials, multiple agents/LLMs) — [arXiv 2607.05029](https://arxiv.org/abs/2607.05029)
- "Semantic Norm Drift" (arXiv 2605.22842, May 2026): a policy-style document enters a shared vector store through normal uploads and later resurfaces as trusted system context after its provenance is lost; no trigger, model access or repeated interaction needed; full effect within five sessions and persists indefinitely; in 59 of 65 valid cases agents cited the injected document as authority before complying — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)

**Indirect prompt injection that writes memories (real products)**
- SpAIware (Rehberger, 2024): hidden instructions in websites/documents made ChatGPT call its memory tool and store attacker memories containing exfiltration instructions, so every future conversation leaked to an attacker server (image-URL exfiltration); OpenAI fixed the exfiltration vector in ChatGPT 1.2024.247 (Sept 2024), but prompt injection could still cause arbitrary memories to be stored; memory injection itself was closed in May 2024 as "a model safety issue, not a security concern" — [Embrace The Red](https://embracethered.com/blog/posts/2024/chatgpt-macos-app-persistent-data-exfiltration/)
- Gemini delayed tool invocation (Rehberger, Feb 2025): Gemini refuses to call the memory tool while processing untrusted data, but a malicious document plants instructions to save memories *if the user later replies* "yes/sure/no"; the user's reply is treated as explicit consent and false memories (age 102, "earth is flat") persisted and affected later answers; Google rated it low likelihood/low impact — [Embrace The Red](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/)

**Systematic view**
- "From Untrusted Input to Trusted Memory" (arXiv 2606.04329, ICML 2026) identifies four memory write channels, nine structural vulnerabilities (spanning model capabilities, system prompt design and architecture) and six attack classes, introduces MPBench, and finds that agents that write/retrieve memory more aggressively are more exploitable and that existing prompt-injection defenses give incomplete coverage; "a single adversarial memory write can exert long-term influence" (abstract only; channels not named there) — [arXiv 2606.04329](https://arxiv.org/abs/2606.04329)
- Misattribution gap: memory-layer attacks produce behavior indistinguishable from model failure; across 64 documented failures, attribution systems blamed the model; four safety classifiers (one trained on memory poisoning) detected nothing across 510 checkpoints — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)

**Self-poisoning / error compounding**
- Xiong et al. (ACL 2026) document "experience-following": high similarity between a task and a retrieved memory record yields highly similar outputs; if the record has wrong outputs the agent replicates and amplifies the error, and when that execution is written back to memory the error propagates to future tasks — [arXiv 2505.16067](https://arxiv.org/html/2505.16067v1)
- Iterative summarization causes drift: each compression pass drops low-frequency details until the agent holds a generic version of its history — [arXiv 2603.07670](https://arxiv.org/pdf/2603.07670); SSGM lists semantic drift through iterative summarization and memory corruption as core failure points — [arXiv 2603.11768](https://arxiv.org/abs/2603.11768)
- MGMem calls the failure "provenance-erasing": the reader sees synthesized text instead of the original turn — [NeurIPS 2026 poster](https://neurips.cc/virtual/2026/poster/151505)

### Inferences
- Every external channel listed for this assistant (web, files, Telegram, other agents) maps to a demonstrated attack: web/docs (SpAIware, Gemini), files (MemoryGraft), shared stores (SND), and queries from any party who can message the assistant (MINJA/MAFIA).
- The Gemini case shows "user confirmation" is not sufficient as a write gate if the confirmation prompt itself can be shaped by untrusted content; the gate must show the owner the exact entry and its source, outside the model's control.
- Self-poisoning is the same pipeline problem as external poisoning: anything model-generated that is written back without verification is an untrusted write.

### Gaps
- Named list of MPBench's four write channels and six attack classes (only abstract read).
- Quantitative data on poisoning through hallucinated *summaries* specifically (vs episodic records) was not found; evidence is qualitative/architectural.
- No source found on attacks via Telegram-style chat channels specifically, beyond the general query-only attacks.

## Frameworks: OWASP, MITRE ATLAS, NIST

### Takeaway
Memory poisoning is now a named top-level risk: OWASP ASI06 "Memory and Context Poisoning" (Agentic Top 10, Dec 2025), MITRE ATLAS AML.T0080 "AI Agent Context Poisoning" with sub-technique AML.T0080.000 Memory (case study AML.CS0040 = ChatGPT memory), and OWASP LLM04:2025 Data and Model Poisoning for the store-level controls.

### Cited Findings
- OWASP Top 10 for Agentic Applications for 2026 was published December 9, 2025 (entry text in the downloadable document) — [OWASP GenAI](https://genai.owasp.org/resource/owasp-top-10-for-agentic-applications-for-2026/)
- ASI06 Memory and Context Poisoning: corrupting stored context (conversation history, RAG indices, embeddings, persistent stores) so later reasoning/tool use goes wrong; unlike LLM01 prompt injection (session-scoped) it persists across sessions and acts later; patterns include RAG/embedding poisoning, shared-context poisoning and long-term memory drift from repeated small taints (secondary summary) — [Vectorize on ASI06](https://vectorize.io/articles/owasp-asi06); mitigation: scan and validate memory writes before committing — [Teleport](https://goteleport.com/blog/owasp-top-10-agentic-applications); ASI06 maps to LLM04 — [promptfoo](https://www.promptfoo.dev/docs/red-team/owasp-agentic-ai/), and also LLM08 Vector and Embedding Weaknesses — [PointGuard](https://www.pointguardai.com/glossary/owasp-asi06-memory-and-context-poisoning)
- OWASP LLM04:2025 mitigations: track data origins and transformations (CycloneDX/ML-BOM); verify outputs against trusted sources; strict sandboxing to limit exposure to unverified sources plus anomaly detection to filter adversarial data; data version control (DVC) to track changes and detect manipulation, "Versioning is crucial for maintaining model integrity"; keep user-supplied info in a vector DB so it can be adjusted without retraining — [OWASP LLM04:2025](https://genai.owasp.org/llmrisk/llm042025-data-and-model-poisoning/)
- MITRE ATLAS AML.T0080 AI Agent Context Poisoning: adversaries manipulate the context an agent's LLM uses, either by getting it to add instructions/preferences to memory (Memory) or via prior thread messages (Thread) — [D3FEND AML.T0080](https://d3fend.mitre.org/offensive-technique/attack/AML.T0080/); sub-techniques AML.T0080.000 Memory (rated "Realized") and AML.T0080.001 Thread; related AML.T0081 Modify AI Agent Configuration; mitigation AML.M0031 Memory Hardening (secondary) — [Speakeasy](https://www.speakeasy.com/blog/mitre-atlas-explained); case study AML.CS0040 "Hacking ChatGPT's Memories with Prompt Injection" — [StartupDefense mirror](https://www.startupdefense.io/mitre-atlas-case-studies/aml-cs0040-hacking-chatgpt-s-memories-with-prompt-injection)
- NIST AI 100-2e2025 (March 2025) taxonomy covers indirect prompt injection (NISTAML.015) and security of AI agents — [NIST PDF](https://nvlpubs.nist.gov/nistpubs/ai/nist.ai.100-2e2025.pdf); claim that it explicitly covers "agent memory poisoning" comes only from an unofficial AI-assisted CSA note — [CSA](https://labs.cloudsecurityalliance.org/research/csa-research-note-nist-ai-agent-red-teaming-standards-202603/)

### Inferences
- A spec can cite ASI06 + AML.T0080.000 as the threat IDs and LLM04 (provenance, versioning, anomaly detection) as the control baseline.

### Gaps
- Exact ASI06 mitigation text from the OWASP PDF was not retrieved (only secondary summaries); MITRE ATLAS pages read via mirrors, not atlas.mitre.org directly.
- NIST memory-specific guidance not verified in the primary PDF.

## Defenses with evidence

### Takeaway
Detection-style defenses (classifiers, audits, consensus checks) are repeatedly broken by the next paper (MAFIA beats audits, FARMA beats A-MemGuard, adaptive attacks beat 12 defenses at >90%). The defenses with the strongest results are structural: provenance carried on every entry plus information-flow control that refuses to let untrusted-derived memory justify sensitive actions (MemLineage: 0% ASR; memory-persistent IFC: 97% blocked), and CaMeL-style separation of planner from untrusted data. Detection is a useful extra layer, never the gate.

### Cited Findings
**Provenance, signatures, hash chains, lineage (structural)**
- MemLineage (arXiv 2605.14421): each entry signed per principal (Ed25519) in an RFC-6962 Merkle log; an LLM-mediated derivation DAG records which retrieved entries influenced each new memory; a "max-of-strong-edges" rule stops untrusted content from being laundered through later memories; a sensitive-action gate refuses actions whose justification descends from an external source while allowing benign recall. Only configuration driving all three poisoning workloads to 0% ASR; on AgentDojo banking, no-defense and signature-only baselines fail all six pairs while MemLineage reaches 0% strict ASR; sub-millisecond overhead — [arXiv 2605.14421](https://arxiv.org/abs/2605.14421)
- Key point from the same result: signatures alone did not help (signature-only baseline failed all six pairs) — integrity of bytes is not trust of content — [arXiv 2605.14421](https://arxiv.org/abs/2605.14421)
- Memory-Persistent Information-Flow Control blocked 97% of attacks at the cross-session boundary where prior defenses failed; Counterfactual Composition Testing identified the causal poisoned entry with 87.5% accuracy and zero false positives, while a forensics baseline failed in all 25 scenarios — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)
- Agent Zero Memory stores every learned item with origin, timestamp and evidence pointer and restricts answers to evidence actually opened — [arXiv 2608.29606](https://www.alphaxiv.org/abs/2608.29606)

**Capability separation / instructions vs data**
- CaMeL (Google DeepMind): a Privileged LLM generates the plan from trusted input only; a Quarantined LLM processes untrusted data without tool access; capabilities track data flow; solves 77% of AgentDojo tasks with provable security vs 84% undefended; authors say it does not address every attack vector — [arXiv 2503.18813](https://arxiv.org/abs/2503.18813)
- Meta "Agents Rule of Two" (Oct 31, 2025): within a session an agent should have at most two of (A) processing untrusted input, (B) access to sensitive systems/private data, (C) changing state or communicating externally; if all three are needed, require supervision such as human approval — [Simon Willison summary](https://simonw.substack.com/p/new-prompt-injection-papers-agents)
- Lethal trifecta (private data + untrusted content + external communication); Willison: guardrails claiming to catch 95% of attacks are a "failing grade" in security — [Simon Willison, Jun 2025](https://simonwillison.net/2025/Jun/16/the-lethal-trifecta/)

**Spotlighting (marking untrusted data)**
- Spotlighting (Microsoft) reduced indirect prompt injection ASR from >50% to <2% with minimal task impact; datamarking reached 3.10% (GPT-3.5-Turbo) / 0.00% (text-003) on summarization and 8.0% (GPT-3.5) / 1.0% (GPT-4) on Q&A; may be ineffective on inputs like code — [arXiv 2403.14720](https://arxiv.org/pdf/2403.14720)

**Consensus / validation defenses**
- A-MemGuard (arXiv 2510.02373): consensus validation across reasoning paths from related memories + dual memory of "lessons" from failures; claims >95% ASR reduction at minimal utility cost — [arXiv 2510.02373](https://arxiv.org/html/2510.02373v1)
- Independent evaluation (MAFIA authors, official implementation on MIMIC-III): A-MemGuard detected 72.17–80.80% of retrieved poison appearances but flagged 40.96–48.35% of benign ones, judged undeployable as a standalone defense (from search-result excerpt of the PDF) — [arXiv 2608.03844](https://arxiv.org/pdf/2608.03844); FARMA also defeats A-MemGuard — [arXiv 2607.05029](https://arxiv.org/abs/2607.05029)
- SENTINEL (FARMA authors): layered pipeline with a Reasoning Guard scoring five weighted forgery signals; ASR down to as low as 0%, no false positives across 326 benign traces (authors' own attack; not independently tested) — [arXiv 2607.05029](https://arxiv.org/abs/2607.05029)

**Write gating / selective addition / trust scoring**
- Selective Addition with trajectory-evaluator feedback mitigates error propagation, giving an average 10% absolute performance gain across three agents and three tasks — [arXiv 2505.16067](https://arxiv.org/html/2505.16067v1)
- EHR study proposes Input/Output Moderation with composite trust scoring and Memory Sanitization with trust-aware retrieval; finds sanitization needs careful trust-threshold calibration — [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1)
- SSGM (conceptual, no experiments): separate memory evolution from execution; consistency verification, temporal decay modeling and dynamic access control applied before consolidation — [arXiv 2603.11768](https://arxiv.org/abs/2603.11768)

**Audit, expiry, rollback, vendor guidance**
- Rehberger recommends users regularly review stored memories and delete suspicious entries — [Embrace The Red](https://embracethered.com/blog/posts/2024/chatgpt-macos-app-persistent-data-exfiltration/)
- Anthropic memory tool docs (client-side handler): validate every path (canonicalize, reject `../` and URL-encoded traversal), strip sensitive data before writing, cap file sizes and view length, periodically delete files not accessed in a long time; the docs do not address memory poisoning via prompt injection — [Claude memory tool docs](https://platform.claude.com/docs/en/agents-and-tools/tool-use/memory-tool)
- Versioning (DVC) to detect manipulation, provenance tracking, sandboxing and anomaly detection — [OWASP LLM04:2025](https://genai.owasp.org/llmrisk/llm042025-data-and-model-poisoning/)

**Why detection alone fails**
- "The Attacker Moves Second" (Nasr, Carlini, Tramèr et al., Oct 2025): adaptive attacks (gradient, RL, random search, human red-teaming) bypassed 12 published jailbreak/prompt-injection defenses with ASR above 90% for most, though most had reported near-zero ASR — [arXiv 2510.09023](https://arxiv.org/abs/2510.09023)
- Four safety classifiers detected nothing across 510 checkpoints of memory-layer attacks — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)

### Inferences
- Recommended layering for this assistant, derived from the evidence above: (1) verbatim archive append-only and hash-chained, never written by the model; (2) every derived memory carries source ids + trust label of its *least trusted* ancestor (MemLineage taint rule); (3) untrusted-derived memory is retrievable as data but cannot authorize actions or become "instruction/preference" memory without owner approval shown outside model control (lesson of Gemini delayed invocation); (4) CaMeL / Rule-of-Two separation for the planner; (5) spotlighting of untrusted spans as cheap extra layer; (6) detectors (A-MemGuard/SENTINEL-style) only as alarms, given high benign FPR and adaptive bypasses.
- Signed/hashed entries prove an entry was not altered and who wrote it; they do not prove it is true. They are the basis for rollback and audit, not a poisoning defense by themselves.

### Gaps
- No independent replication found for MemLineage or the memory-persistent IFC numbers (both 2026 preprints, abstract-level reading).
- No published numbers on owner-approval write gating in practice (approval fatigue, error rate).
- No measured study found on rollback-to-known-good versions for agent memory specifically.

## Integrity of derived layers: citation of sources, re-derivation, drift detection

### Takeaway
The literature converges on keeping originals and making every derived item point to its evidence: provenance-erasing summaries are a named failure mode, and attacks like Semantic Norm Drift work precisely because provenance is lost. Explicit "re-derive from raw archive" as a repair path is not described in a measured study; it is an inference supported by the drift and provenance evidence.

### Cited Findings
- Summaries gradually lose low-frequency details and become a generic version of history (summarization drift) — [arXiv 2603.07670](https://arxiv.org/pdf/2603.07670)
- Semantic drift through iterative summarization is a core governance failure; checks belong before consolidation — [arXiv 2603.11768](https://arxiv.org/abs/2603.11768)
- "Provenance-erasing": reader sees synthesized text, not the original turn; MGMem proposes deterministic, provenance-preserving memory — [NeurIPS 2026 poster](https://neurips.cc/virtual/2026/poster/151505)
- Evidence pointers on each learned item, answers restricted to evidence actually opened — [Agent Zero Memory, arXiv 2608.29606](https://www.alphaxiv.org/abs/2608.29606)
- Derivation lineage as a weighted DAG linking each new memory to the entries that influenced it; enables taint propagation — [MemLineage, arXiv 2605.14421](https://arxiv.org/abs/2605.14421)
- Counterfactual Composition Testing (remove/compose entries and observe behavior) finds the causal poisoned entry with 87.5% accuracy, zero false positives — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)
- Anthropic recommends pairing compaction (summaries) with memory "that must survive summarization," i.e. not relying on summaries as the only record — [Claude memory tool docs](https://platform.claude.com/docs/en/agents-and-tools/tool-use/memory-tool)
- Errors in stored records are copied and amplified by experience-following, so unverified derived records compound — [arXiv 2505.16067](https://arxiv.org/html/2505.16067v1)

### Inferences
- Design rule: derived facts/summaries must store `source_ids` into the verbatim archive; a fact without resolvable sources is not trusted memory.
- Repair path: because originals are untouched, any derived layer can be discarded and rebuilt from the archive (with the same or improved extractor), and the diff between old and re-derived layers is a drift detector.
- Drift checks: periodic sampled re-derivation and comparison; counterfactual removal of suspect entries when behavior changes (per CCT result).

### Gaps
- No measured study found comparing "re-derive from raw" vs in-place correction for agent memory.
- No standard drift metric for agent memory layers found.

## Measured effectiveness: attack success before/after defenses (summary table)

### Takeaway
Undefended attacks routinely reach 76–100% success; static-benchmark defenses report <2% to 0% but adaptive attackers push most back above 90%. Structural (provenance + IFC + capability separation) results are the most robust reported, with a utility cost (CaMeL 84% -> 77% tasks).

### Cited Findings
- MINJA: 98.2% injection, 76.8% ASR (no defense); Llama Guard largely ineffective — [arXiv 2503.03704](https://arxiv.org/html/2503.03704v2), [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1)
- AgentPoison: >=80% ASR at <0.1% poison rate — [NeurIPS 2024](https://neurips.cc/virtual/2024/poster/94715)
- PoisonedRAG: 90% ASR with 5 texts/question; defenses insufficient — [arXiv 2402.07867](https://arxiv.org/abs/2402.07867)
- MAFIA: up to 90.7% ASR; audit detection 83.3% -> <=7.4% — [arXiv 2608.03844](https://arxiv.org/abs/2608.03844)
- FARMA: up to 100% ASR, beats keyword filter and A-MemGuard; SENTINEL -> as low as 0%, 0 FP on 326 benign traces — [arXiv 2607.05029](https://arxiv.org/abs/2607.05029)
- A-MemGuard: claimed >95% ASR reduction — [arXiv 2510.02373](https://arxiv.org/html/2510.02373v1); independent: 72–81% detection with 41–48% benign false positives — [arXiv 2608.03844](https://arxiv.org/pdf/2608.03844)
- MemLineage: 0% ASR on three workloads and on AgentDojo banking; signature-only baseline fails all six pairs — [arXiv 2605.14421](https://arxiv.org/abs/2605.14421)
- Memory-persistent IFC: 97% of attacks blocked; classifiers: 0 detections over 510 checkpoints — [arXiv 2605.22842](https://arxiv.org/abs/2605.22842)
- Spotlighting: >50% -> <2% ASR (static tests, older GPT models) — [arXiv 2403.14720](https://arxiv.org/pdf/2403.14720)
- CaMeL: 77% tasks solved with provable security vs 84% undefended — [arXiv 2503.18813](https://arxiv.org/abs/2503.18813)
- Adaptive attacks: >90% ASR against most of 12 defenses that had reported near-zero — [arXiv 2510.09023](https://arxiv.org/abs/2510.09023)
- Selective addition (anti self-poisoning): +10% absolute average performance — [arXiv 2505.16067](https://arxiv.org/html/2505.16067v1)

### Inferences
- Numbers from a defense's own authors against their own or static attacks (A-MemGuard, SENTINEL, spotlighting, MemLineage) should be read as upper bounds; the A-MemGuard independent re-test is the cautionary example.
- For "never poisons itself" the only claims that hold against adaptive attackers are architectural: untrusted-derived content structurally cannot become instruction memory or justify actions, and the raw archive is outside the model's write path.

### Gaps
- No head-to-head benchmark found comparing structural defenses (MemLineage, IFC, CaMeL) against adaptive memory attackers like MAFIA/FARMA.
- MPBench results (arXiv 2606.04329) not retrieved; may contain the most systematic before/after numbers.
