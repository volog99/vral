# Long-term memory architectures for LLM assistants and agents (2025-2026)

Scope: state-of-the-art memory systems, taxonomy, benchmarks and measured results, and which design best supports "remembers everything precisely" for a local-first, single-owner assistant (.NET 10, SQLite, Ollama + Claude cloud) that keeps raw conversations forever with derived memory on top.

Reliability legend used below: **[VENDOR]** = numbers self-reported by the system's authors/vendor; **[3RD]** = number produced by a party other than the system's authors (often itself a competitor, so still not neutral); **[ACAD]** = academic benchmark paper evaluating many systems under one protocol.

## 1. Systems and their designs (what they store, how they write/update/forget, cost)

### Takeaway
The field has converged on two layers: an immutable or append-only episode store (raw messages or dense dated "observations") plus a derived layer (facts, entity graph, profile blocks) that is updated by an LLM. The systems differ mainly in (a) whether contradicted facts are deleted (Mem0 base, Letta block edits, Claude memory tool) or invalidated with timestamps (Zep/Graphiti, Mem0g), and (b) whether retrieval is per-query (Zep, Mem0, RAG) or a stable always-in-context compressed log (Mastra Observational Memory, Letta core blocks).

### Cited Findings

**Letta / MemGPT (core / recall / archival + sleep-time compute)**
- Core memory = in-context, persistent "memory blocks" (persona, user info, working state) the agent edits via tools such as `core_memory_append` / `core_memory_replace` — [Letta docs, MemGPT architecture](https://docs.letta.com/guides/agents/architectures/memgpt)
- Recall memory = stored conversation history; when the context fills, older messages move to recall storage, searchable via `conversation_search`; archival memory = long-term semantic store via `archival_memory_insert` / `archival_memory_search` — [Letta docs](https://docs.letta.com/guides/agents/architectures/memgpt); [summary walkthrough](https://medium.com/@piyush.jhamb4u/stateful-ai-agents-a-deep-dive-into-letta-memgpt-memory-models-a2ffc01a7ea1)
- Sleep-time compute: a second background agent, off the critical path, reviews conversation history every few turns (configurable) and reorganizes/summarizes into the primary agent's memory — [Letta sleep-time summary](https://learn.traeai.com/t/ai-engineering/phases/14-agent-engineering/08-memory-blocks-sleep-time-compute.html); [Letta leaderboard blog](https://www.letta.com/blog/letta-leaderboard) (sources differ on 2 vs 3 tiers)
- Letta's own experiment: a plain filesystem agent (LoCoMo conversations dumped in one file, tools `grep`, `search_files`, `open`, `close`, auto-embedded for semantic search, GPT-4o-mini) scored **74.0%** on LoCoMo vs **68.5%** that Mem0 reported for its best graph variant. Letta concludes memory is "more about how agents manage context than the exact retrieval mechanism used" and that LoCoMo measures retrieval, not agentic memory **[3RD, competitor of Mem0]** — [Letta: Benchmarking AI agent memory](https://www.letta.com/blog/benchmarking-ai-agent-memory)

**Mem0 / Mem0g (paper, April 2025)**
- Extraction: per new message pair, an LLM gets a conversation summary + recent window + the new pair and extracts candidate facts; summary refreshed asynchronously — [Mem0 paper, arXiv 2504.19413](https://arxiv.org/html/2504.19413v1)
- Update: for each candidate fact, retrieve top-s similar memories from a vector DB; an LLM tool-call chooses **ADD / UPDATE / DELETE / NOOP**; DELETE removes contradicted memories (destructive) — [Mem0 paper](https://arxiv.org/html/2504.19413v1)
- Mem0g (graph variant): conflict detector + LLM resolver; obsolete relationships are **marked invalid, not physically deleted**, "enabling temporal reasoning" — [Mem0 paper](https://arxiv.org/html/2504.19413v1)
- All Mem0 LLM operations in the paper used GPT-4o-mini — [Mem0 paper](https://arxiv.org/html/2504.19413v1)
- 2026 algorithm change (per Mem0 research page dated 2026-10-26): **single-pass ADD-only extraction** ("no overwrite or delete step"), captures agent's own facts too, hierarchical fact extraction, entity linking, multi-signal retrieval (semantic + keyword + entity fused), write-time temporal classification with reranking toward current facts, fire-and-forget recency decay **[VENDOR]** — [Mem0 Research](https://mem0.ai/research)

**Zep + Graphiti (bi-temporal knowledge graph)**
- Three subgraphs: **episode** (raw messages/text/JSON as episodic nodes, linked to referenced entities), **semantic entity** (resolved entities + fact edges), **community** (label-propagation clusters with summaries) — [Zep paper, arXiv 2501.13956](https://arxiv.org/html/2501.13956v1)
- Bi-temporal fields: transactional timeline T' (`t'_created`, `t'_expired`) and real-world validity timeline T (`t_valid`, `t_invalid`) — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Invalidation: an LLM compares a new edge with semantically related edges; on a temporally overlapping contradiction it sets the old edge's `t_invalid` to the new edge's `t_valid` (no deletion) — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Retrieval: cosine + BM25 (Lucene) + BFS over n hops; rerankers RRF, MMR, episode-mention frequency, node distance, cross-encoder; LongMemEval run used top-20 edges + entity nodes — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Graphiti OSS: Apache-2.0; backends Neo4j 5.26, FalkorDB 1.1.2, Amazon Neptune; **Kuzu (embedded) deprecated**; any OpenAI-compatible endpoint incl. Ollama; "every entity and relationship traces back to the episodes (raw data) that produced it"; reference MCP server has no auth — [Graphiti GitHub](https://github.com/getzep/graphiti)
- Graphiti warns that providers without structured output "may result in incorrect output schemas and ingestion failures", "particularly problematic when using smaller models" — [Graphiti GitHub](https://github.com/getzep/graphiti)

**Mastra Observational Memory (2026)**
- Two background agents, **Observer** and **Reflector**; the Observer turns messages into a dense, text (not structured) observation log at ~6x compression on LongMemEval (3-6x text, 5-40x tool-heavy); Reflector merges/drops superseded content when a second token threshold is hit; triggers are token counts — [Mastra research: Observational Memory](https://mastra.ai/research/observational-memory)
- Each observation carries up to three dates (observation date, referenced date, relative date); priority markers; dated sections — [Mastra](https://mastra.ai/research/observational-memory)
- No per-turn dynamic retrieval: memory section is a stable prefix, so prompt caching hits often; average context ~30k tokens on the benchmark — [Mastra](https://mastra.ai/research/observational-memory)

**A-MEM, MemoryOS, MIRIX, MemOS, HippoRAG 2, Cognee, LangMem (lighter coverage)**
- A-MEM: Zettelkasten-style dynamic organization, linking and evolution of notes; reported LoCoMo F1 45.85 vs MemGPT 25.52 (GPT-4o-mini) **[VENDOR via review]** — [A-MEM, arXiv 2502.12110](https://alphaxiv.org/overview/2502.12110v10)
- MemoryOS: OS-style hierarchical memory; authors claim it beats MemGPT and A-Mem with fewer LLM calls than A-Mem* (4.9 vs 13) **[VENDOR]** — [Memory OS of AI Agent, arXiv 2506.06326](https://arxiv.org/pdf/2506.06326)
- MIRIX: multi-agent memory system; review reports LoCoMo 85.38% vs Mem0 66.88% and Zep 75.14% **[VENDOR via review]** — [MIRIX review](https://liner.com/review/mirix-multiagent-memory-system-for-llmbased-agents)
- MemOS: secondary blog cites ~60.95% token reduction vs full-load on LoCoMo **[VENDOR via blog, low reliability]** — [MemOS blog](https://youmind.com/ar/blog/memos-ai-agent-long-term-memory-system)
- HippoRAG 2: builds on Personalized PageRank (original HippoRAG), adds deeper passage integration and online LLM use; ~7% improvement over SOTA embedding model on associative memory, aims to fix factual-memory decline of earlier structured RAG — [HippoRAG 2, arXiv 2502.14802](https://arxiv.org/abs/2502.14802)
- LangMem in Mem0's LoCoMo run: overall J 58.10%, but p95 search latency **59.82 s** — [Mem0 paper](https://arxiv.org/html/2504.19413v1)

**Product memory (Anthropic, OpenAI, Google)**
- Claude memory tool (`memory_20250818`): **client-side**; Claude issues `view/create/str_replace/insert/delete/rename` on a `/memories` path that the application maps to its own storage (files, DB, encrypted files); ZDR-eligible; API auto-injects "ALWAYS VIEW YOUR MEMORY DIRECTORY BEFORE DOING ANYTHING ELSE"; C# SDK has `BetaAbstractMemoryTool` to subclass — [Claude memory tool docs](https://platform.claude.com/docs/en/agents-and-tools/tool-use/memory-tool)
- Claude memory tool security notes: must validate every path (traversal `../`, URL-encoded `%2e%2e%2f`), cap file sizes, consider expiring unaccessed files; pairs with context editing and server-side compaction ("memory preserves the information that must survive summarization") — [Claude memory tool docs](https://platform.claude.com/docs/en/agents-and-tools/tool-use/memory-tool)
- Claude app: past-chat search on paid plans, **on demand** when the user asks, with **citations linking back to the original chats**; memory saved as individual topics, separate from search; project chats searched only within the project — [Claude help: memory](https://support.claude.com/en/articles/11817273-how-does-claude-s-memory-work); [Engadget](https://engadget.com/ai/claude-can-now-reference-past-chats-if-you-want-it-to-211806343.html)
- Claude Code auto-memory (observed locally, not a web source): a `MEMORY.md` index of one-line pointers to topic files under `~/.claude/projects/<project>/memory/`, loaded each session; plus checked-in `CLAUDE.md` project instructions — local file `C:\Users\volob\.claude\projects\C--Users-volob-Desktop-Ryzhuk-Assistant\memory\MEMORY.md`
- ChatGPT: two mechanisms, **saved memories** (explicit, stored apart from chats; deleting a chat does not delete the memory) and **reference chat history** (derived, "can change as ChatGPT updates what is most useful to remember"); turning off chat-history reference schedules deletion within 30 days; OpenAI notes the old saved-memories system "often became stale and relied on users to manually manage updates" — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq); [Reference saved memories](https://help.openai.com/en/articles/11146739-how-does-reference-saved-memories-work)
- OpenAI memory in Mem0's LoCoMo run: overall J 52.90%, temporal 21.71% (lowest among tested) **[3RD, competitor]** — [Mem0 paper](https://arxiv.org/html/2504.19413v1)
- Gemini: "Your past chats" under personal context, on by default; reportedly summarizes past chats into a profile rather than verbatim recall (vendor-blog claim) — [MemoryPlugin blog](https://blog.memoryplugin.com/how-gemini-memory-works/); [TechRadar](https://www.techradar.com/ai-platforms-assistants/gemini/gemini-is-about-to-remember-everything-unless-you-tell-it-not-to)

**Costs (Mem0 paper LoCoMo table, GPT-4o-mini) [3RD for competitors, VENDOR for Mem0]** — [Mem0 paper](https://arxiv.org/html/2504.19413v1)

| Method | Memory tokens/query | Search p95 | Total p95 | Overall J |
|---|---|---|---|---|
| Full-context | 26,031 | – | 17.117 s | 72.90 |
| RAG best (256 chunk, k=2) | ~512 | 0.699 s | 1.907 s | 60.97 |
| A-Mem | 2,520 | 1.485 s | 4.374 s | 48.38 |
| LangMem | 127 | 59.82 s | 60.40 s | 58.10 |
| Zep | 3,911 | 0.778 s | 2.926 s | 65.99 |
| OpenAI | 4,437 | – | 0.889 s | 52.90 |
| Mem0 | 1,764 | 0.200 s | 1.440 s | 66.88 |
| Mem0g | 3,616 | 0.657 s | 2.590 s | 68.44 |

### Inferences
- Note that in Mem0's own paper, **full-context (72.90) beats every memory system including Mem0g (68.44)** on LoCoMo; memory systems win on latency/tokens, not accuracy.
- Mem0's 2026 shift to ADD-only extraction is a vendor moving away from destructive UPDATE/DELETE, consistent with the "never delete, supersede" direction of Zep and Mem0g.
- Graphiti is the closest off-the-shelf match to a bi-temporal design, but it needs a server graph DB (Neo4j/FalkorDB) now that embedded Kuzu is deprecated, and it is fragile with small local models; for a single-PC .NET/SQLite stack, reimplementing its data model (episodes + fact edges with four timestamps + provenance links) in SQLite is likely simpler than running it.
- The Claude memory tool is a thin protocol (file CRUD) whose storage is fully local; it can be backed by SQLite rows in .NET via `BetaAbstractMemoryTool`, but it has no notion of time validity or provenance by itself.

### Gaps
- Memobase and Cognee design details were not researched (Cognee appears only as a MemoryAgentBench participant).
- MemOS, MIRIX, MemoryOS, A-MEM numbers come from the authors or secondary reviews; no fetch of primary tables.
- Letta's sleep-time compute measured benefits (paper numbers) not retrieved.
- Gemini's design is described only by third-party blogs; no official Google engineering doc was found.
- Claude Code auto-memory has no fetched official doc in these notes; description is from the local install.

## 2. Taxonomy: working, episodic, semantic, procedural, profile; raw episodes vs extracted facts; never-delete/supersede

### Takeaway
Working memory = the context window (plus always-in-context blocks); episodic = raw timestamped interactions; semantic = extracted facts/entities; procedural = instructions/skills/lessons; profile = a compact user model. The strongest designs keep episodic as ground truth and treat semantic/profile as re-derivable views with provenance back to episodes; bi-temporal validity (valid time + transaction time) is the established way to "never delete, only supersede".

### Cited Findings
- Zep explicitly mirrors the episodic/semantic split: episode subgraph (raw input) vs semantic entity subgraph (facts), plus community summaries — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Letta maps working memory to in-context core blocks, episodic to recall memory (conversation history), semantic to archival memory — [Letta docs](https://docs.letta.com/guides/agents/architectures/memgpt)
- Procedural memory in practice: Claude memory tool use cases include "apply lessons from past interactions, decisions, and feedback to new tasks"; the multisession pattern keeps a progress log and feature checklist — [Claude memory tool docs](https://platform.claude.com/docs/en/agents-and-tools/tool-use/memory-tool)
- Profile memory: ChatGPT saved memories and Gemini's past-chat profile are profile-style summaries; OpenAI admits saved memories "often became stale" — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq); [MemoryPlugin blog](https://blog.memoryplugin.com/how-gemini-memory-works/)
- Bi-temporal supersession: Zep sets `t_invalid` on contradicted edges and records `t'_expired`; Graphiti: "superseded facts are invalidated rather than deleted" — [Zep paper](https://arxiv.org/html/2501.13956v1); [Graphiti GitHub](https://github.com/getzep/graphiti)
- Mem0 base deletes on contradiction, Mem0g invalidates; Mem0 2026 moves to ADD-only — [Mem0 paper](https://arxiv.org/html/2504.19413v1); [Mem0 Research](https://mem0.ai/research)
- StateMemBench (2026) frames "state tracking" (current vs superseded state) as a distinct memory capability; grading classifies each answer as current state, superseded state, or other failure; a state-first method that tracks supersession and relational dependencies raised current-state accuracy from 0.205 to 0.363 (DeepSeek-V4-Flash) and 0.149 to 0.233 (Qwen-3.5-9B); as a wrapper it added +32 to +67 points over six backends, +15 to +32 attributable to state structure in a cost-matched control — [Can Agent Memory Systems Track Evolving State?, arXiv 2608.19652](https://arxiv.org/abs/2608.19652)
- Input source matters: a paper rerunning MemoryOS and A-MEM with raw conversations vs distilled memory as input found the input choice changes both accuracy and storage size — [What Deserves Memory, arXiv 2508.03341](https://arxiv.org/pdf/2508.03341)

### Inferences
- For the owner's design, a clean mapping is: `episodes` (immutable raw messages, ground truth) → `observations/facts` (derived, each with `source_episode_ids`, `valid_from`, `valid_to`, `recorded_at`, `superseded_by`) → `profile/core blocks` (small, always in context, regenerated from facts) → `procedures/lessons` (owner rules). Every derived row is re-derivable from episodes, so extraction bugs are recoverable by re-running the pipeline.
- Absolute current-state accuracy in StateMemBench is low even for the best method (0.363), so supersession tracking should be an explicit data structure, not left to the LLM at read time.

### Gaps
- No single authoritative 2025-2026 taxonomy paper was fetched; the 2026 survey [Memory for Autonomous LLM Agents, arXiv 2603.07670](https://arxiv.org/pdf/2603.07670) was located but not read.

## 3. Benchmarks and numbers; what scores best; baselines; failure modes

### Takeaway
Numbers on LoCoMo and LongMemEval are dominated by vendor self-reports that do not replicate (Mem0: 93.4% published vs 57.5-73.8% observed by a third party). Under independent protocols, plain long-context and plain retrieval (BM25, HippoRAG 2, filesystem grep) match or beat commercial extraction-based memory systems; the top reproducible LongMemEval scores (~85-95%) come from designs that keep dense dated observations or raw sessions in context with strong reader models. Selective forgetting / multi-hop conflict resolution is unsolved (max 28%).

### Cited Findings

**LongMemEval (ICLR 2025)**
- 500 questions in scalable user-assistant histories; five abilities: information extraction, multi-session reasoning, temporal reasoning, knowledge updates, abstention; commercial assistants and long-context LLMs show ~30% accuracy drop over sustained interactions — [LongMemEval, arXiv 2410.10813](https://arxiv.org/abs/2410.10813)
- Design findings: memory as indexing → retrieval → reading; optimizations = **session decomposition** (value granularity), **fact-augmented key expansion** (index raw values under extracted-fact keys), **time-aware query expansion** — [LongMemEval](https://arxiv.org/abs/2410.10813)
- Zep on LongMemEval_s (~115k-token histories): full-context gpt-4o-mini 55.4% vs Zep 63.8%; full-context gpt-4o 60.2% vs Zep 71.2%; latency 28.9 s vs 2.58 s; context 115k vs 1.6k tokens **[VENDOR]** — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Zep **lost to full-context** on single-session-assistant (gpt-4o 94.6% → 80.4%) and on knowledge-update with gpt-4o-mini (76.9% → 74.4%); biggest gains on preference, temporal (45.1 → 62.4) and multi-session (44.3 → 57.9) — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Mastra table (LongMemEval_s, binary gpt-4o judge): Mastra OM gpt-5-mini **94.87%**, gemini-3-pro 93.27%, gpt-4o 84.23%; Oracle gpt-4o 82.40%; Supermemory gpt-4o 81.60%; Mastra RAG topK 20 gpt-4o **80.05%**; Zep gpt-4o 71.20%; full-context gpt-4o 60.20%; Hindsight best 91.40% (gemini-3-pro); EmergenceMem 86.00% (internal config) **[VENDOR, reproducible harness claimed]** — [Mastra](https://mastra.ai/research/observational-memory)
- Mastra OM gpt-5-mini per category: knowledge-update 96.2, multi-session 87.2, single-session-assistant 94.6, preference 100.0, single-session-user 95.7, temporal 95.5 — [Mastra](https://mastra.ai/research/observational-memory)
- Other claimed tops: Agent Zero Memory 95.60% (preprint; lists Mastra 94.87, EmergenceMem 86.00, Supermemory 85.20, Zep 71.20) **[VENDOR/preprint]** — [Agent Zero Memory, arXiv 2608.29606](https://arxiv.org/pdf/2608.29606); agentmemory README claims 96.2% (481/500) and lists Hindsight as using a non-standard judge (GPT-OSS-120B) **[self-published, unverified]** — [agentmemory GitHub](https://github.com/JordanMcCann/agentmemory)
- Mem0 claims LongMemEval 94.4 and LoCoMo 92.5 at ~6,956 mean tokens per retrieval call (vs 25,000+ full-context); page names no answer/judge model **[VENDOR]** — [Mem0 Research](https://mem0.ai/research)
- Third-party replication: Maximem's harness (answer model gpt-5, binary judge, 5 seeds) observed Mem0 at **57.5%** (before 2026-04-14) and **73.8%** (after product update) on LongMemEval vs 93.4% published; audit of Mem0's benchmark repo found 14 dataset-specific equivalence rules, hidden CoT not shown to judge, a "lean toward yes" judge instruction, and a one-directional gold-override clause **[3RD, but Maximem is a competing vendor whose own product scored 95.6% on its own harness]** — [Maximem: claimed vs observed](https://www.maximem.ai/blog/state-of-ai-memory-2026-claimed-vs-observed)
- Zep's LoCoMo claim ~94.7% vs third-party ByteRover test 75.1%; aggregator also notes full context 80.6 vs Mem0 66.3 vs Zep 61.6 with GPT-4.1-mini in an independent academic table — [Mem0 benchmarks guide (aggregator)](https://mem0.ai/library/agent-memory/ai-memory-benchmarks-in-2026); [Membox, arXiv 2601.03785](https://arxiv.org/pdf/2601.03785) (table source not individually verified)

**LoCoMo**
- Mem0 paper (GPT-4o-mini): full-context 72.90 > Mem0g 68.44 > Mem0 66.88 > Zep 65.99 > RAG 60.97 > LangMem 58.10 > OpenAI 52.90 > A-Mem 48.38; temporal: Mem0g 58.13, Zep 49.31, LangMem 23.43, OpenAI 21.71 — [Mem0 paper](https://arxiv.org/html/2504.19413v1)
- Letta filesystem agent 74.0% (GPT-4o-mini), above Mem0's reported best and above Mem0's own full-context figure — [Letta](https://www.letta.com/blog/benchmarking-ai-agent-memory)
- LoCoMo convention: report categories 1-4 and exclude adversarial — [Maximem](https://www.maximem.ai/blog/state-of-ai-memory-2026-claimed-vs-observed)

**MemoryAgentBench (ICLR 2026) [ACAD, single protocol]** — [MemoryAgentBench, arXiv 2507.05257v4](https://arxiv.org/html/2507.05257v4)
- Four competencies: accurate retrieval, test-time learning, long-range understanding, selective forgetting (conflict resolution); built by turning long-context datasets into incremental multi-turn input.
- Overall: GPT-5-mini long-context **60.6**, HippoRAG-v2 41.6, **BM25 41.5**, MIRIX (4.1-mini) 37.7, MemGPT 28.3, MIRIX 26.2, Zep 24.0, Mem0 21.1, Cognee 20.6.
- Accurate retrieval: long-context 74.4, HippoRAG-v2 65.1, best memory agent MIRIX 63.0.
- Long-range understanding: long-context 66.2 vs best RAG 37.0, best memory agent 40.5 (RAG/memory agents retrieve only partial context).
- Selective forgetting avg: long-context 53.0, HippoRAG-v2 29.5, best memory agents 15.5; **multi-hop conflict resolution: "all methods fail ... at most 28%"**, Mem0/MIRIX 2.0, Cognee/Zep/MemGPT 3.0.
- Reasoning models help on FactConsolidation: o4-mini 80.0 at 6K multi-hop but 14.0 at 32K.
- Stronger backbones help agentic memory systems much more than RAG (MIRIX 15.9 → 25.6 from GPT-4o-mini to GPT-4.1-mini).

**BEAM and newer**
- BEAM ("beyond a million tokens", Tavakoli et al., arXiv 2510.27246): synthetic, 100K-10M tokens, ten abilities including event ordering, abstention, contradiction resolution; LLM judge with public rubric — [Cognee benchmark guide](https://www.cognee.ai/agent-memory-evaluation-datasets-benchmarks); citation in [DolphinBench, arXiv 2609.24971](https://arxiv.org/pdf/2609.24971)
- StateMemBench (234 scenarios) for current-vs-superseded state — [arXiv 2608.19652](https://arxiv.org/abs/2608.19652)
- Multi-session is the lowest LongMemEval category for almost every vendor (aggregator claim) — [Mem0 State of AI Agent Memory 2026](https://mem0.ai/blog/state-of-ai-agent-memory-2026)

**Known failure modes (with evidence)**
- Lost/stale updates & contradictions: multi-hop conflict resolution ≤28% for all systems, 2-3% for commercial memory agents — [MemoryAgentBench](https://arxiv.org/html/2507.05257v4); state tracking hard for all baselines — [StateMemBench](https://arxiv.org/abs/2608.19652); ChatGPT saved memories "often became stale" — [OpenAI FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Temporal reasoning: OpenAI memory 21.71 and LangMem 23.43 temporal J on LoCoMo — [Mem0 paper](https://arxiv.org/html/2504.19413v1); full-context gpt-4o only 45.1% temporal on LongMemEval — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Loss of verbatim detail from extraction: Zep drops 14 points on single-session-assistant (what the assistant itself said) vs full-context — [Zep paper](https://arxiv.org/html/2501.13956v1); Mem0's 2026 change to also capture agent facts addresses this — [Mem0 Research](https://mem0.ai/research)
- Partial-context retrieval hurts holistic questions (long-range understanding 37-40 vs 66) — [MemoryAgentBench](https://arxiv.org/html/2507.05257v4)
- Benchmark gaming via judge prompts — [Maximem](https://www.maximem.ai/blog/state-of-ai-memory-2026-claimed-vs-observed)
- Small local models break structured extraction (schema failures) — [Graphiti GitHub](https://github.com/getzep/graphiti)

### Inferences
- The only single-protocol academic comparison (MemoryAgentBench) ranks BM25 (41.5) above every commercial memory agent (Mem0 21.1, Zep 24.0); combined with Letta's grep result and Mastra's RAG-topK20 at 80% on LongMemEval, a well-built "raw store + hybrid search + strong reader" baseline is a very high bar that extraction-only systems often fail to clear.
- Full-context loses on LongMemEval_s (60.2% gpt-4o) mostly through dilution; dense, dated, compressed observations in context (Mastra OM 84.2% with the same gpt-4o) beat both full raw context and per-query retrieval, so the derived layer's value is compression + temporal annotation, not replacing the raw store.
- Reader-model strength dominates: Mastra OM goes 84.2 → 94.9 from gpt-4o to gpt-5-mini with the same memory; for this owner, the cloud Claude reader matters more than the memory engine choice, and local small models are best limited to background tasks (tagging, embedding, candidate extraction) with validation.
- Treat any LoCoMo/LongMemEval number in a spec as "vendor, judge-dependent"; build a private eval from the owner's own history (questions with gold episode IDs) instead.

### Gaps
- No neutral, standardized LongMemEval leaderboard exists; all top numbers (Mastra, Mem0, Agent Zero, agentmemory, Synap) are self-reported.
- BEAM per-system scores were not retrieved from the primary paper.
- LongMemEval-V2 (reported as arXiv 2605.12493, May 2026, agentic extension) appeared only in a search snippet; not opened or verified.
- Independent numbers for Letta (as a full system), Supermemory, and the Claude/ChatGPT product memories on LongMemEval were not found.
- Exact abstention results per system were not extracted.

## 4. Which design gives "remembers everything precisely" (verbatim episodes as ground truth, cited answers)

### Takeaway
Evidence favors a hybrid: keep every raw episode immutable and indexed (BM25 + embeddings, session- and turn-level), index them additionally under extracted fact keys and timestamps (LongMemEval's fact-augmented keys + time-aware queries), maintain a derived bi-temporal fact/observation layer with provenance back to episode IDs, and answer by retrieving the cited episodes themselves when precision matters. No benchmark directly scores citation faithfulness, so this is an inference from the components that measurably work.

### Cited Findings
- Fact-augmented key expansion: index raw values under extracted-fact keys, plus session decomposition and time-aware query expansion, were the effective LongMemEval optimizations — [LongMemEval](https://arxiv.org/abs/2410.10813)
- Graphiti keeps raw episodes and links every entity/relationship back to the episodes that produced it (provenance) — [Graphiti GitHub](https://github.com/getzep/graphiti); episode subgraph stores raw messages — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Extraction-only answering loses verbatim detail (Zep single-session-assistant 94.6 → 80.4 vs full context) — [Zep paper](https://arxiv.org/html/2501.13956v1)
- Raw-store + tool search is competitive: Letta filesystem 74.0% LoCoMo — [Letta](https://www.letta.com/blog/benchmarking-ai-agent-memory); BM25 41.5 vs Mem0 21.1 overall in MemoryAgentBench — [MemoryAgentBench](https://arxiv.org/html/2507.05257v4); Mastra RAG topK 20 at 80.05% LongMemEval — [Mastra](https://mastra.ai/research/observational-memory)
- Claude's product search over past chats returns citations linking back to the original chats — [Claude help](https://support.claude.com/en/articles/11817273-how-does-claude-s-memory-work)
- ChatGPT's split illustrates the risk of derived-only memory: deleting a saved memory does not remove mentions in past chats, and derived chat-history memory "can change" — [OpenAI FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Dated observations (observation/referenced/relative dates) drive Mastra's 95.5% temporal score — [Mastra](https://mastra.ai/research/observational-memory)
- Explicit supersession structure improves current-state answers by 1.6-1.8x — [StateMemBench](https://arxiv.org/abs/2608.19652)
- Mem0 itself moved to ADD-only writes with recency reranking toward current facts — [Mem0 Research](https://mem0.ai/research)

### Inferences
- Recommended layering for the owner's .NET 10 + SQLite stack (inference, not a measured system):
  1. **Episodes (ground truth, never deleted):** every message with `episode_id`, session, speaker, UTC timestamp, content hash; FTS5 + vector index (e.g. sqlite-vec) at turn and session granularity.
  2. **Observations / facts (derived, append-only):** text statement, `source_episode_ids[]`, `valid_from`, `valid_to`, `recorded_at`, `invalidated_at`, `superseded_by`, confidence, extractor model+version; contradictions close the old row's validity instead of deleting (Zep pattern). Re-derivable from episodes.
  3. **Core/profile block (always in context, small, cache-friendly stable prefix):** regenerated in a sleep-time job from current-valid facts (Letta sleep-time + Mastra stable-prefix caching).
  4. **Read path:** hybrid search (BM25 + vector + time filter + entity) over both facts and episodes; facts used as keys to fetch the underlying episode text; answer cites `episode_id` + timestamp; abstain when no supporting episode is found.
  5. **Write path:** local Ollama model for cheap candidate extraction/tagging off the critical path, with schema validation and retry (Graphiti small-model warning); cloud Claude for consolidation/conflict resolution batches and for answering.
- "Remembers everything precisely" is best guaranteed by the property that every answer-bearing statement can be traced to an immutable episode, not by the sophistication of the extracted layer; derived layers improve recall, compression and temporal reasoning, but precision comes from re-reading the verbatim source.
- A private eval set built from the owner's own conversations (with gold episode IDs, update and abstention cases) is the only trustworthy measure given the replication problems above.

### Gaps
- No benchmark found that measures citation correctness or verbatim-quote fidelity for memory systems.
- No measured comparison of SQLite FTS5/sqlite-vec vs graph DBs for personal-scale memory was found.
- Long-horizon (years) single-user growth costs (index size, re-extraction time on local hardware) were not measured in any source found.
