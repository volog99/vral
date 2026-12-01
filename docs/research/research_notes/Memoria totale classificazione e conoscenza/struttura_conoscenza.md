# Structuring a total personal memory into knowledge and competence (agent memory SOTA 2025-2026)

Scope note: research date 2026-10-31. "Verified this session" means the figure was read from the arXiv abstract page or primary page during this research run. Figures marked "(not re-verified this session)" come from the cited primary paper but were not re-read in this run, and the report writer should treat them as approximate. Pre-2025 work is marked FOUNDATIONAL.

## 1. Memory types and architectures: what each system stores, how it consolidates, what it reports

### Takeaway
The field has converged on a functional split of factual/semantic, experiential (episodic + procedural) and working memory, implemented mostly as token-level (text) stores plus an offline consolidation ("sleep-time") pass. Reported gains are real but measured on weak, contested benchmarks (LoCoMo above all), and a plain filesystem agent with grep matches or beats several dedicated memory layers, so architecture choice should be driven by the abilities you need (updates, temporal reasoning, procedures), not by headline scores.

### Cited Findings
Taxonomies
- FOUNDATIONAL: CoALA (Sumers, Yao, Narasimhan, Griffiths, 2023) defines agent memory as working memory plus three long-term modules: episodic (past experiences), semantic (facts about the world/self) and procedural (code, LLM weights, and prompt/skill text), with explicit "retrieval", "reasoning", "learning" (writing to long-term memory) and "grounding" actions — [CoALA arXiv 2309.02427](https://arxiv.org/abs/2309.02427)
- "Memory in the Age of AI Agents" (Hu et al., 47 authors, v1 15 Dec 2025, v2 13 Jan 2026) argues long/short-term taxonomies are insufficient and uses three lenses: Forms ("token-level, parametric, and latent memory"), Functions ("factual, experiential, and working memory") and Dynamics ("how memory is formed, evolved, and retrieved over time"); it separates agent memory from LLM memory, RAG and context engineering, and lists memory automation, RL integration, multimodal, multi-agent memory and trustworthiness as open directions (verified this session) — [arXiv 2512.13564](https://arxiv.org/abs/2512.13564)
- A 2025 survey frames memory by operations (consolidation, indexing, updating, forgetting, retrieval, compression) rather than by store type (not re-verified this session) — [Rethinking Memory in AI, arXiv 2505.00675](https://arxiv.org/abs/2505.00675)

MemGPT / Letta and sleep-time compute
- FOUNDATIONAL: MemGPT treats the context window like RAM in an OS: a fixed "main context" (system prompt, editable core memory blocks, FIFO message queue) and "external context" (recall storage = full message history searchable by text/date; archival storage = vector store), with the LLM paging data in and out through function calls and recursive summarization of evicted messages — [MemGPT arXiv 2310.08560](https://arxiv.org/abs/2310.08560)
- Sleep-time compute (Lin et al., Letta/UC Berkeley, 17 Apr 2025): letting the model "think" offline about a context before queries arrive cuts test-time compute needed for equal accuracy by ~5x on Stateful GSM-Symbolic and Stateful AIME; scaling sleep-time compute raises accuracy by up to 13% (GSM-Symbolic) and 18% (AIME); amortizing across related queries cuts average cost per query by 2.5x (verified this session) — [arXiv 2504.13171](https://arxiv.org/abs/2504.13171)
- Letta productizes this as a "sleep-time agent" that shares memory blocks with the primary agent and rewrites/reorganizes them asynchronously, so the user-facing agent does not spend latency on memory management — [Letta docs, sleep-time agents](https://docs.letta.com/guides/agents/sleep-time-agents)
- Letta reports that a plain agent with GPT-4o-mini that has the conversation history in files and only file tools (grep, search_files, open, close) scored 74.0% on LoCoMo, above Mem0's self-reported 68.5% for its best graph variant; critics note it is vendor-run and compares against Mem0's own number — [Letta blog: Benchmarking AI Agent Memory](https://www.letta.com/blog/benchmarking-ai-agent-memory); critique summarized in [Towards AI](https://pub.towardsai.net/mem0-vs-zep-vs-letta-a-folder-of-text-files-shouldnt-beat-the-61k-star-memory-layer-9d7e65c5799c)

Mem0 (Apr 2025)
- Mem0 extracts candidate facts from each new exchange (using a rolling summary + recent messages as context), retrieves similar existing memories, and has the LLM choose one of ADD / UPDATE / DELETE / NOOP per fact; Mem0g adds an entity-relation graph with a conflict detector that marks relations obsolete (mechanism not re-verified this session) — [Mem0 arXiv 2504.19413](https://arxiv.org/abs/2504.19413)
- Reported on LoCoMo: 26% relative improvement over OpenAI's memory on LLM-as-judge, graph variant ~2% higher overall than base Mem0, 91% lower p95 latency and >90% token-cost savings vs full-context (verified this session) — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)
- In the paper's own table Mem0 is listed at 66.88 vs Zep 65.99 on LoCoMo (J score); the full-context baseline in that table scores higher than Mem0 (~72.9, not re-verified) — i.e. memory layers win on cost/latency, not on accuracy vs full context — [secondary summary, braindetox](https://braindetox.kr/en/posts/memory_benchmark_scores_reliability_2026.html); [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)

Zep / Graphiti (Jan 2025)
- Zep's core is Graphiti, "a temporally-aware knowledge graph engine" combining unstructured conversation data with structured business data while keeping history of how relations change; DMR 94.8% vs MemGPT 93.4%; on LongMemEval up to 18.5% accuracy gain and 90% lower response latency vs baselines (verified this session) — [Zep arXiv 2501.13956](https://arxiv.org/abs/2501.13956)
- Graphiti's graph has three tiers: episode subgraph (raw messages, non-lossy), semantic entity subgraph (entities + fact edges), community subgraph (clusters with summaries); each fact edge is bitemporal with valid-time (t_valid, t_invalid) and transaction-time (t'_created, t'_expired), and new contradicting edges invalidate old ones instead of deleting them (not re-verified this session) — [Zep arXiv 2501.13956](https://arxiv.org/abs/2501.13956); [Graphiti GitHub](https://github.com/getzep/graphiti)

A-MEM (Feb 2025, NeurIPS 2025)
- Zettelkasten-style: each memory is a note with content, timestamp, LLM-generated keywords, tags, context description and embedding; on insert the LLM links it to related notes and may "evolve" (rewrite attributes of) existing neighbours; reports gains on LoCoMo across six foundation models and large token reductions vs full context (not re-verified this session) — [A-MEM arXiv 2502.12110](https://arxiv.org/abs/2502.12110)

MemoryOS (Jun 2025)
- OS-style three tiers (short-term pages, mid-term segments, long-term personal memory incl. user profile and knowledge), with heat-based promotion (visit frequency, recency, length) and FIFO/segmented paging; reports on LoCoMo with GPT-4o-mini an average +49.11% F1 and +46.18% BLEU-1 over baselines (not re-verified this session) — [MemoryOS arXiv 2506.06326](https://arxiv.org/abs/2506.06326)

MIRIX (Jul 2025)
- Six memory types — Core, Episodic, Semantic, Procedural, Resource Memory, Knowledge Vault — each managed by its own agent under a meta memory manager; multimodal (screenshots); ScreenshotVQA (~20,000 high-res screenshots per sequence) 35% higher accuracy than RAG with 99.9% lower storage; LoCoMo 85.4% (self-reported SOTA) (verified this session) — [MIRIX arXiv 2507.07957](https://arxiv.org/abs/2507.07957)

MemOS (May/Jul 2025)
- Treats memory as a schedulable OS resource unified across plaintext, activation (KV-cache) and parametric (LoRA/weights) memory via a "MemCube" unit carrying content plus metadata (provenance, versioning, lifecycle), with migration between forms (e.g. hot plaintext promoted to KV cache) (not re-verified this session) — [MemOS arXiv 2507.03724](https://arxiv.org/abs/2507.03724)

LightMem (Oct 2025, v4 Feb 2026)
- Atkinson-Shiffrin pipeline: sensory memory (lightweight compression filters irrelevant tokens, groups by topic) → topic-aware short-term memory (consolidates and summarizes) → long-term memory updated by an offline "sleep-time update" decoupled from inference; vs strong baselines on LongMemEval / LoCoMo with GPT and Qwen backbones: QA accuracy up to +7.7% / +29.3%, total tokens down up to 38x / 20.9x, API calls down up to 30x / 55.5x; online-only costs down up to 106x / 117x tokens and 159x / 310x API calls (verified this session) — [LightMem arXiv 2510.18866](https://arxiv.org/abs/2510.18866)

Commercial products
- ChatGPT memory has two parts: "saved memories" (explicit, user-viewable/deletable facts) and "reference chat history" (implicit use of past conversations) — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Anthropic's memory tool is client-side and file-based: Claude issues view/create/str_replace/insert/delete/rename commands on a /memories directory that the application stores, so the developer controls storage and retention — [Claude docs: memory tool](https://docs.claude.com/en/docs/agents-and-tools/tool-use/memory-tool)

### Inferences
- Common pattern across all 2025 systems: (a) keep raw episodes immutable, (b) extract atomic facts/notes with metadata, (c) consolidate offline, (d) retrieve hybrid (vector + keyword + time + graph). Ryzhuk already has (a); the gap is (b)-(d) as explicit, typed layers.
- Two moves give the best evidence-to-cost ratio for a 6 GB-RAM local box: sleep-time consolidation (shifts LLM cost to idle time, matches a local model that is slow but free at night) and LightMem-style pre-compression/topic segmentation (cuts tokens 20-100x before any LLM call).
- MIRIX's six-type split maps well to Ryzhuk: Core = owner profile block; Episodic = archive + cited summaries; Semantic = approved facts; Procedural = lessons/rules/workflows; Resource = files/docs; Knowledge Vault = secrets/credentials (must stay outside LLM context by default).
- The Letta filesystem result implies a strong baseline to beat: "archive on disk + grep/FTS5 + agent loop". Any knowledge layer Ryzhuk adds should be evaluated against that baseline on the private eval set.

### Gaps
- No independent, same-harness comparison of Mem0, Zep, A-MEM, MemoryOS, MIRIX, MemOS, LightMem on the same model was found; all numbers are self-reported with different judges/prompts.
- Results with 7B-30B local models are scarce; LightMem reports Qwen backbones but abstract does not give model size breakdown.
- MemOS and MemoryOS quantitative claims not re-verified this session.

## 2. Knowledge graphs versus documents: GraphRAG, LightRAG, HippoRAG 2, RAPTOR, temporal KGs

### Takeaway
Graphs pay off for (1) global "sense-making" questions across a whole corpus, (2) multi-hop/associative questions, and (3) facts that change over time (temporal KG with validity intervals). For a single user, a full GraphRAG community-summary index is not worth its LLM indexing cost on a local 7B-30B model; a lightweight entity/fact graph stored in SQLite (HippoRAG-style entity links + bitemporal fact edges) on top of documents captures most of the benefit.

### Cited Findings
- FOUNDATIONAL: Microsoft GraphRAG builds an LLM-extracted entity graph, clusters it into hierarchical communities (Leiden), pre-summarizes each community, and answers global questions by map-reduce over community summaries; on ~1M-token corpora it beat naive RAG on comprehensiveness and diversity in LLM-judged pairwise tests (win rates roughly 70-80%, not re-verified this session) — [GraphRAG arXiv 2404.16130](https://arxiv.org/abs/2404.16130)
- Microsoft's LazyGraphRAG defers LLM summarization to query time; Microsoft reports indexing cost equal to vector RAG and ~0.1% of full GraphRAG, with comparable answer quality on global queries (not re-verified this session) — [Microsoft Research blog: LazyGraphRAG](https://www.microsoft.com/en-us/research/blog/lazygraphrag-setting-a-new-standard-for-quality-and-cost/)
- FOUNDATIONAL: LightRAG uses dual-level (low-level entity, high-level theme keyword) retrieval over a graph+vector index and supports incremental updates without rebuilding communities, targeting lower cost than GraphRAG — [LightRAG arXiv 2410.05779](https://arxiv.org/abs/2410.05779)
- HippoRAG 2 (Feb 2025, rev. Jun 2025) frames RAG as non-parametric continual learning: open-IE triples + passage nodes in one graph, Personalized PageRank seeded from query-matched entities and passages; it beats standard RAG on factual, sense-making and associative tasks, with a 7% gain on associative memory tasks over the SOTA embedding model (verified this session) — [HippoRAG 2 arXiv 2502.14802](https://arxiv.org/abs/2502.14802)
- FOUNDATIONAL: RAPTOR recursively clusters chunks and summarizes clusters into a tree; retrieving across levels gave a 20% absolute accuracy gain on QuALITY with GPT-4 (not re-verified this session) — [RAPTOR arXiv 2401.18059](https://arxiv.org/abs/2401.18059)
- Temporal KG with validity intervals: Graphiti keeps both "when it was true" and "when we learned it", invalidating rather than deleting edges, and Zep reports up to 18.5% LongMemEval gain mostly in temporal/multi-session categories — [Zep arXiv 2501.13956](https://arxiv.org/abs/2501.13956)
- Counter-evidence: a file-and-grep agent reached 74.0% on LoCoMo vs 68.5% for Mem0's graph variant — [Letta blog](https://www.letta.com/blog/benchmarking-ai-agent-memory); Mem0's graph variant itself adds only ~2% over its non-graph version — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)

### Inferences
- For one person over years (order of 10^4-10^5 conversations), the entity set is small and highly reused (owner, family, projects, tools, places). An entity table + alias table + fact-edge table (subject, predicate, object, valid_from, valid_to, recorded_at, superseded_at, source_ids) in SQLite is cheap and gives temporal and multi-hop queries without a graph DB.
- Graph construction by a local 7B model is the weak point (extraction errors compound); run extraction in the sleep job with the cloud model for high-value sessions, or local model with owner approval for promotion into the approved memory.
- RAPTOR-like hierarchical summaries map directly onto day → week → month → year summaries (time is the natural cluster key for a life log), which is cheaper and more interpretable than semantic clustering.
- PPR over the entity graph (HippoRAG) is computable in-process in .NET on a graph of this size; no external service needed.

### Gaps
- No study found that measures GraphRAG/LightRAG on a single-user personal corpus; all evaluations are on news, podcasts, Wikipedia-style multi-hop QA or synthetic chats.
- No published RAM/latency figures for running GraphRAG indexing with 7B local models on consumer hardware were found.

## 3. Consolidation and reflection: from raw logs to hierarchical, consistent summaries

### Takeaway
Consolidation works best as an offline, scheduled job that (1) segments raw logs into topic episodes, (2) extracts atomic facts and lessons with source pointers, (3) writes time-hierarchical summaries, and (4) reconciles new items against existing memory (add/update/invalidate). Every 2025 system that reports large efficiency gains (LightMem, Letta sleep-time, Zep) does consolidation outside the request path; consistency with sources is maintained only by keeping the raw layer immutable and linking every derived item back to it.

### Cited Findings
- FOUNDATIONAL: Generative Agents store an append-only memory stream, retrieve by a weighted sum of recency (exponential decay), importance (LLM-rated 1-10) and relevance (embedding similarity), and trigger "reflection" when the summed importance of recent events exceeds a threshold (150 in the paper), producing higher-level insights that cite the memories they came from; ablations showed reflection, planning and observation each contributed to believability — [Generative Agents arXiv 2304.03442](https://arxiv.org/abs/2304.03442)
- LightMem's long-term memory is updated by an offline sleep-time step, and most of its 20-310x cost reductions come from moving consolidation off the online path (verified this session) — [arXiv 2510.18866](https://arxiv.org/abs/2510.18866)
- Sleep-time compute: pre-computing over context before queries reduces test-time compute ~5x and raises accuracy up to 13-18% (verified this session) — [arXiv 2504.13171](https://arxiv.org/abs/2504.13171)
- MemGPT-style recursive summarization of evicted messages is a known source of information loss; ACE names the failure modes "brevity bias" (summaries drop domain detail) and "context collapse" (iterative rewriting erodes accumulated detail) and avoids them with incremental, itemized "delta" updates to a playbook instead of whole rewrites; it reports +10.6% on agent benchmarks and +8.6% on finance (verified this session) — [ACE arXiv 2510.04618](https://arxiv.org/abs/2510.04618)
- Graphiti keeps an episode subgraph of raw messages and links every extracted fact back to the episodes it came from, so facts can be re-derived and audited — [Zep arXiv 2501.13956](https://arxiv.org/abs/2501.13956)
- HaluMem (Nov 2025) evaluates memory systems at the operation level (extraction, updating, QA) and reports that hallucinations and omissions accumulate in extraction and update stages and propagate to QA (not re-verified this session) — [HaluMem arXiv 2511.03506](https://arxiv.org/abs/2511.03506)

### Inferences
- Concrete schedule for Ryzhuk: nightly job (local model, idle RAM window) segments the day's archive into episodes and drafts a day summary with per-sentence citations; weekly job (cloud with citations) builds the week summary from day summaries + spot-checked raw episodes; monthly/yearly from weeks/months. Each level cites the level below and, transitively, raw message IDs.
- Use ACE-style delta updates (append/modify single bullet items with IDs) for profile, lessons and summaries rather than full regeneration, to avoid context collapse over years.
- Re-verification: for each summary sentence, a cheap entailment check (local model or NLI) against the cited spans; failed sentences are dropped or flagged. Periodic re-summarization from raw (e.g. when the model improves) is possible because raw is immutable — store summarizer model/version in provenance.
- Importance scoring (Generative Agents) is useful as a promotion signal: only high-importance episodes go to fact extraction, which keeps the local-model workload bounded.

### Gaps
- No 2025 paper found that quantitatively evaluates day/week/month/year hierarchical summaries of a personal log against raw retrieval.
- No standard metric found for "summary faithfulness drift" across multi-level re-summarization over years.

## 4. Competence from experience: procedural memory, lessons and "never do Y again"

### Takeaway
The strongest 2025 evidence is that storing distilled strategies from both successes and failures (ReasoningBank, ACE, Dynamic Cheatsheet, AWM) beats storing raw trajectories or only successes. Procedural memory should be stored as small, retrievable, itemized units (workflow, rule, anti-pattern) with trigger conditions, source episodes and usage/outcome counters, and retrieved by task similarity before acting.

### Cited Findings
- FOUNDATIONAL: Reflexion stores verbal self-reflections after failed trials in an episodic buffer and conditions the next attempt on them; it reported 91% pass@1 on HumanEval vs 80% for the GPT-4 baseline at the time (not re-verified this session) — [Reflexion arXiv 2303.11366](https://arxiv.org/abs/2303.11366)
- FOUNDATIONAL: ExpeL gathers trajectories across training tasks, extracts natural-language insights by comparing successes and failures, and at inference retrieves both insights and similar successful trajectories, without weight updates — [ExpeL arXiv 2308.10144](https://arxiv.org/abs/2308.10144)
- FOUNDATIONAL: Voyager keeps an ever-growing library of verified executable skills (code) indexed by description embeddings; it reported 3.3x more unique items and up to 15.3x faster tech-tree milestones than prior SOTA in Minecraft (not re-verified this session) — [Voyager arXiv 2305.16291](https://arxiv.org/abs/2305.16291)
- FOUNDATIONAL (2024): Agent Workflow Memory induces reusable sub-routines (workflows) from past trajectories and injects them into later tasks; reported relative success gains of 24.6% on Mind2Web and 51.1% on WebArena (not re-verified this session) — [AWM arXiv 2409.07429](https://arxiv.org/abs/2409.07429)
- ReasoningBank (Google, ICLR 2026) extracts generalizable reasoning strategies from the agent's own self-judged successes and failures, retrieves them at test time and writes new lessons back; it outperforms memories of raw trajectories or only successful routines on web-browsing and SWE benchmarks, and memory-aware test-time scaling (MaTTS) adds further gains by producing contrastive experiences (verified this session; numeric gains not in abstract) — [ReasoningBank arXiv 2509.25140](https://arxiv.org/abs/2509.25140)
- ACE treats context as an evolving playbook built by a generator-reflector-curator loop from natural execution feedback, without labels; +10.6% on agents, +8.6% on finance, matching the top AppWorld production agent with a smaller open-source model (verified this session) — [ACE arXiv 2510.04618](https://arxiv.org/abs/2510.04618)
- Dynamic Cheatsheet keeps a persistent, self-curated memory of strategies and code snippets across test queries (test-time learning without weight updates) (not re-verified this session) — [Dynamic Cheatsheet arXiv 2504.07952](https://arxiv.org/abs/2504.07952)
- Mem^p studies procedural memory explicitly (build, retrieve, update strategies; trajectories vs abstract scripts) and reports that procedural memory built by a stronger model transfers to weaker models (not re-verified this session) — [Mem^p arXiv 2508.06433](https://arxiv.org/abs/2508.06433)
- MIRIX keeps a dedicated Procedural memory (step-by-step how-tos) separate from Semantic and Episodic — [arXiv 2507.07957](https://arxiv.org/abs/2507.07957)

### Inferences
- Procedural item schema for Ryzhuk: {id, kind: workflow|rule|anti-pattern|preference, trigger (when it applies, as text + keywords + embedding), body (steps or "never X because Y"), scope (project/tool), evidence (episode IDs of success/failure), counters (applied, succeeded, violated), status (proposed/approved/retired), version}. Anti-patterns ("never do Y") come from error-register entries with a cost.
- Retrieval: before planning a task, retrieve top-k procedures by trigger similarity + scope filter; always include approved hard rules for the scope regardless of similarity (they are cheap and must not be missed).
- Mem^p transfer result supports Ryzhuk's split: let the cloud model distill lessons from logs, then serve them to the local 7B-30B model at run time.
- Store failures and successes together (ReasoningBank/ExpeL contrastive extraction); a lesson extracted only from successes misses the boundary conditions.

### Gaps
- No 2025 study found on procedural memory for a personal assistant (most use web, SWE, ALFWorld, AppWorld). Numeric ReasoningBank gains need reading the full paper.
- No evidence found on how to retire stale procedures at scale (decay vs explicit invalidation).

## 5. Coherence: contradictions, belief revision, bitemporal facts, changing preferences

### Takeaway
Current systems resolve conflicts with an LLM update step (Mem0 UPDATE/DELETE, Graphiti edge invalidation, A-MEM evolution), but benchmarks show conflict resolution remains the weakest ability, especially multi-hop (single digits). The robust design is bitemporal facts that are never deleted, only closed (valid_to / superseded_at), with explicit "current belief" views and owner confirmation for high-impact changes.

### Cited Findings
- Graphiti stores valid time and transaction time on every edge; contradicting new information sets t_invalid on the old edge rather than deleting it, enabling "what did I believe on date X" queries (not re-verified this session) — [Zep arXiv 2501.13956](https://arxiv.org/abs/2501.13956); [Graphiti GitHub](https://github.com/getzep/graphiti)
- Mem0 resolves conflicts with LLM-chosen ADD/UPDATE/DELETE/NOOP per extracted fact against retrieved similar memories — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)
- MemoryAgentBench (Jul 2025) tests accurate retrieval, test-time learning, long-range understanding and conflict resolution (renamed selective forgetting in a later version); secondary summaries report GPT-4o-based memory agents at ~60% on single-hop conflict resolution and all methods at most 7% on multi-hop (figures from secondary summaries, check tables) — [MemoryAgentBench arXiv 2507.05257](https://arxiv.org/html/2507.05257v3); [HF dataset README](https://huggingface.co/datasets/Robin076/MemoryAgentBench/blob/main/README.md)
- LongMemEval's "knowledge updates" category tests whether the assistant uses the latest value of a changed user fact — [LongMemEval arXiv 2410.10813](https://arxiv.org/abs/2410.10813)
- PersonaMem (Apr 2025) evaluates whether models track evolving user preferences/profiles across sessions and finds frontier models struggle to adapt responses to changed preferences (not re-verified this session) — [PersonaMem arXiv 2504.14225](https://arxiv.org/abs/2504.14225)
- HaluMem reports that memory update operations are a major source of errors (stale or wrongly overwritten facts) (not re-verified this session) — [arXiv 2511.03506](https://arxiv.org/abs/2511.03506)

### Inferences
- Fact table columns: valid_from, valid_to (world time), recorded_at, superseded_at (system time), confidence, source_ids, approved_by. "Current view" = rows with valid_to null and superseded_at null.
- Contradiction detection in the sleep job: for each new candidate fact, retrieve facts on the same (subject, predicate) via the entity table (exact key match, not just embeddings), then classify {same, refines, contradicts, independent}. Contradictions on approved facts become owner proposals, never silent overwrites — consistent with Ryzhuk's existing proposal/approval and anti-poisoning design.
- Preferences need scope and time: "prefers X for Y since date D", so a change in one context does not erase another; keep the history to answer "why did you do X last year".
- Because multi-hop conflict resolution is near zero for current systems, propagate invalidation explicitly via dependency links (summary/lesson -> facts it relies on) instead of hoping the LLM notices.

### Gaps
- No primary source found with a validated algorithm for propagating belief revision through derived summaries; MemoryAgentBench exact numbers need the tables.

## 6. Evaluation: LongMemEval, LoCoMo and newer benchmarks; building a private eval set

### Takeaway
LongMemEval (5 abilities, 500 questions) is the most informative public benchmark; LoCoMo is widely quoted but has answer-key errors, does not score knowledge updates, and vendor scores on it range widely depending on judge and setup. A personal private eval set should be built from the owner's own archive, cover the LongMemEval ability categories plus procedural competence and conflict cases, include abstention questions, and be scored with a fixed judge against cited ground truth.

### Cited Findings
- LongMemEval (ICLR 2025): 500 curated questions embedded in scalable chat histories, testing information extraction, multi-session reasoning, temporal reasoning, knowledge updates and abstention; commercial assistants and long-context LLMs show ~30% accuracy drop across sustained interactions; proposed optimizations: session decomposition (value granularity), fact-augmented key expansion (indexing), time-aware query expansion (narrow search by time) (verified this session) — [arXiv 2410.10813](https://arxiv.org/abs/2410.10813)
- FOUNDATIONAL: LoCoMo (ACL 2024): very long synthetic two-agent conversations (~300 turns, ~9K tokens on average, up to 35 sessions) with QA categories single-hop, multi-hop, temporal, open-domain and adversarial, plus event summarization (not re-verified this session) — [LoCoMo arXiv 2402.17753](https://arxiv.org/abs/2402.17753)
- An independent audit claims 99 score-corrupting errors in 1,540 LoCoMo questions (6.4%) and that the LLM judge accepts many intentionally wrong answers; Zep's own LoCoMo claim was corrected from ~84% to 75.14 after a denominator error; 2026 vendor scores (Mem0 92.5, Zep 94.7) are self-reported with different judge models (secondary sources, treat as unverified) — [Penfield Labs audit](https://dev.to/penfieldlabs/we-audited-locomo-64-of-the-answer-key-is-wrong-and-the-judge-accepts-up-to-63-of-intentionally-33lg); [braindetox analysis](https://braindetox.kr/en/posts/memory_benchmark_scores_reliability_2026.html)
- Zep published a rebuttal disputing how Mem0 evaluated Zep on LoCoMo (not re-verified this session) — [Zep blog](https://blog.getzep.com/lies-damn-lies-statistics-is-mem0-really-sota-in-agent-memory/)
- A critique notes LoCoMo never scores knowledge updates — [Letta blog / Towards AI summary](https://pub.towardsai.net/mem0-vs-zep-vs-letta-a-folder-of-text-files-shouldnt-beat-the-61k-star-memory-layer-9d7e65c5799c)
- MemoryAgentBench: four competencies (accurate retrieval, test-time learning, long-range understanding, conflict resolution/selective forgetting); no method masters all four — [arXiv 2507.05257](https://arxiv.org/html/2507.05257v3)
- MIRIX's ScreenshotVQA shows multimodal/activity-log memory is a distinct ability not covered by chat benchmarks — [arXiv 2507.07957](https://arxiv.org/abs/2507.07957)
- HaluMem evaluates per-operation (extraction, update, QA) rather than end-to-end, exposing where errors originate (not re-verified this session) — [arXiv 2511.03506](https://arxiv.org/abs/2511.03506)

Typical failure modes reported across these sources
- Temporal: wrong date arithmetic, confusing session time with event time (LongMemEval motivates time-aware query expansion) — [arXiv 2410.10813](https://arxiv.org/abs/2410.10813)
- Stale facts after updates; multi-hop conflict resolution near zero — [arXiv 2507.05257](https://arxiv.org/html/2507.05257v3)
- Hallucinated or omitted memories at extraction time — [arXiv 2511.03506](https://arxiv.org/abs/2511.03506)
- Failure to abstain when the answer was never said — [arXiv 2410.10813](https://arxiv.org/abs/2410.10813)

### Inferences
- Private eval set ("golden questions"), built semi-automatically: sample real episodes from the archive, have the cloud model draft Q/A pairs with cited message IDs, owner approves a subset. Target ~200-500 items, stratified: extraction, multi-session, temporal (incl. relative dates "two weeks after X"), knowledge update (deliberately pick facts that changed), abstention (questions about plausible but never-mentioned facts), preference change, procedural ("how do we do release X", "what must never be done in Y"), and contradiction.
- Score each item at three levels: retrieval recall (were cited IDs retrieved?), answer correctness (fixed judge model + fixed prompt, versioned), citation faithfulness. Track per category; regressions in update/abstention matter more than average score.
- Always run baselines: (1) FTS5/grep filesystem agent, (2) full-context on a truncated window, (3) the layered memory. This mirrors the Letta finding and prevents over-engineering.
- Keep the eval set out of the memory store (or time-gate it) to avoid leakage; refresh quarterly with new episodes.

### Gaps
- BEAM and other late-2025 million-token memory benchmarks were not verified this session.
- No published methodology found specifically for personal private memory eval sets; the above is inferred from public benchmark design.

## 7. Context assembly: what goes into the prompt each turn; long context versus RAG

### Takeaway
Long context does not replace memory retrieval: accuracy degrades with input length and distractors even on frontier models, and memory layers trade small accuracy differences for large cost/latency savings. Per turn, assemble a small fixed core (profile + active rules), task-scoped procedures, and a few retrieved, time-filtered, cited episodes/facts, within a strict token budget sized for local 7B-30B models.

### Cited Findings
- FOUNDATIONAL: "Lost in the Middle" showed models use information at the start and end of long contexts better than in the middle — [arXiv 2307.03172](https://arxiv.org/abs/2307.03172)
- NoLiMa (Feb 2025): when the needle has low lexical overlap with the question, performance drops sharply with length; at 32K tokens most tested models fell below 50% of their short-context baseline (not re-verified this session) — [NoLiMa arXiv 2502.05167](https://arxiv.org/abs/2502.05167)
- Chroma's "Context Rot" (Jul 2025) evaluated 18 models and found performance degrades non-uniformly as input length grows, even on simple tasks, and distractors amplify degradation (not re-verified this session) — [Chroma Research: Context Rot](https://research.trychroma.com/context-rot)
- LongMemEval: long-context LLMs show ~30% accuracy drop across sustained interactions — [arXiv 2410.10813](https://arxiv.org/abs/2410.10813)
- Mem0: >90% token savings and 91% lower p95 latency vs full context, at a modest accuracy cost relative to full context on LoCoMo — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)
- MemGPT/Letta keep a small always-in-context core memory (persona + human blocks) and page everything else via tools — [arXiv 2310.08560](https://arxiv.org/abs/2310.08560); [Letta docs](https://docs.letta.com/guides/agents/sleep-time-agents)
- Anthropic's memory tool is paired with context editing (clearing stale tool results) so long-running agents keep a lean window and persist what matters to files — [Claude docs: memory tool](https://docs.claude.com/en/docs/agents-and-tools/tool-use/memory-tool)
- MIRIX routes retrieval through a meta memory manager that queries each memory type and composes results, rather than a single vector search — [arXiv 2507.07957](https://arxiv.org/abs/2507.07957)

### Inferences
- Suggested budget for an 8K-16K-token local context (7B-30B on ~6 GB free RAM limits KV-cache size): core profile + approved hard rules ~500-1,000 tokens (cache-stable prefix); task procedures 500-1,500; retrieved facts (current view) 500-1,000; retrieved episodes/summaries with citations 2,000-4,000; working memory (current conversation) the rest. Put the most important retrieved items at the start or end, not the middle.
- Retrieval pipeline per turn: query rewrite with explicit time range (time-aware expansion) → hybrid search (SQLite FTS5 + local embeddings + entity filter) → rerank → select by budget → include citation IDs so the answer can be verified.
- Keep the core block small and stable so it benefits from prompt/KV caching; push everything else to tool-based retrieval (MemGPT pattern), which also lets the model ask for more when the budget is insufficient.
- Use the cloud model with long context only for offline consolidation and audits, where its cost is amortized; online turns stay RAG-based on the local model.

### Gaps
- No source found that gives optimal token budgets per memory type; the numbers above are design inferences.
- Context-rot and NoLiMa figures were not re-verified this session; results for specific local models (Qwen, Llama class) at 8K-32K were not collected.
