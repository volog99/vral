# Memory, context and continuity independent of the LLM and embedding model

Data: 2026-11-01 · Stato: research notes (input for CERVELLO-SPEC1, not evidence of implementation) · Autore: research subagent (Claude Opus 5.5)
Scope: local-first assistant on .NET 10 + SQLite (FTS5, optional sqlite-vec) + Ollama, under the rule "the model and provider can change, the assistant must not".
Labels used below: **[SETTLED]** = established practice with several converging sources; **[FRONTIER]** = 2025-2026 research or single-vendor claim, not yet standard; **[OLDER]** = source before 2025.

## 1. Embedding model migration (re-embedding, versioned indexes, adapters, Matryoshka, BM25 fallback, Italian models)

### Takeaway
Industry practice has converged on treating an embedding change as a database migration: a parallel versioned index, dual writes, insert-only backfill from the retained source text, an eval gate on your own queries, then an atomic alias switch with the old index kept for rollback **[SETTLED]**. Learned adapters (Procrustes/low-rank/MLP, Drift-Adapter EMNLP 2025; unsupervised vec2vec 2025) can bridge old and new spaces with 95-99% of re-embed recall, but are a bridge, not a replacement **[FRONTIER]**. A model-free lexical index (FTS5/BM25) and the verbatim text are what make any re-embed possible and must stay the source of truth.

### Cited Findings
**Migration patterns**
- Qdrant's official zero-downtime guide gives two options: (1) blue-green with a new collection, dual writes, batched backfill re-embedding each point's text from its payload with insert-only upserts so the backfill never overwrites newer dual-written data, quality comparison, atomic alias switch, observation period, snapshot before deletion; (2) "named vectors" in one collection (v1.18+): add a new named vector, dual-write both, backfill only the new vector, verify completeness by counting points missing it (`has_vector` filter = 0), then switch the query's `using` field — [Qdrant tutorial](https://qdrant.tech/documentation/tutorials-operations/embedding-model-migration/)
- Qdrant recommends the named-vectors option when available (fewer resources, simpler rollback); progress via a persisted scroll offset (insert-only upserts make restarts safe); rollback after switch works only while the old vector still receives writes; failed dual writes go to a dead-letter queue — [Qdrant tutorial](https://qdrant.tech/documentation/tutorials-operations/embedding-model-migration/)
- Qdrant: decide the metric and the minimum gain before switching; compare Recall@10, MRR, nDCG@10 on a labeled set of real queries; "a model that wins on generic benchmarks may lose on your data"; review the biggest per-query regressions, not only averages — [Qdrant tutorial](https://qdrant.tech/documentation/tutorials-operations/embedding-model-migration/)
- A half-migrated index returns misleading results with no visible error, so queries must not use the new space until it is complete; dual writes are required or the new index goes stale during backfill — [Tianpan, Jul 2026](https://tianpan.co/blog/2026/07/05/retiring-an-embedding-model-reindex-without-downtime)
- Tianpan adds: shadow reads (mirror live queries to the new index, compare top-k without showing results), a golden set of a few hundred labeled queries as eval gate, query through an alias, keep the old index for days after cutover, decide hard-delete/partial-update handling before starting, and isolate backfill under a rate ceiling — [Tianpan](https://tianpan.co/blog/2026/07/05/retiring-an-embedding-model-reindex-without-downtime)
- Cost/time example (hosted API): 100M chunks × ~400 tokens ≈ 40B tokens ≈ $5,200 at $0.13/M (≈$2,600 batch); at ~5M tokens/min the pass takes ~8,000 min (>5 days); wall-clock and rate limits, not dollars, are the constraint — [Tianpan](https://tianpan.co/blog/2026/07/05/retiring-an-embedding-model-reindex-without-downtime)
- Dual-running roughly doubles storage during the migration window; storing model name + version in each record's metadata lets you find stale embeddings and re-embed selectively — [Twig guide](https://help.twig.so/rag-scenarios-and-solutions/vectors/embedding-drift)
- Re-embedding requires the original source text to be kept (vendor FAQ restating the blue-green pattern) — [Zilliz FAQ](https://zilliz.com/ai-faq/change-embedding-model-without-reindexing)

**SQLite / sqlite-vec specifics**
- sqlite-vec v0.1.6 (20 Nov 2024) added metadata columns (indexed, usable in the KNN WHERE clause), partition keys (internal sharding by column; an `=` constraint limits search to one shard; up to 4 partition columns; docs warn of oversharding and suggest several hundred vectors per partition value) and auxiliary `+` columns (stored, not filterable) **[OLDER, still current feature set]** — [sqlite-vec v0.1.6 release](https://https-github_com.proxy.bugsmash.io/asg017/sqlite-vec/releases/tag/v0.1.6); [vec0 docs](https://https-alexgarcia_xyz.proxy.bugsmash.io/sqlite-vec/features/vec0.html); [release blog](https://https-alexgarcia_xyz.proxy.bugsmash.io/blog/2024/sqlite-vec-metadata-release/index.html)
- A secondary listing gives v0.1.7 as the latest tag with no changes to these features (unverified against upstream) — [Skillshub listing](https://openskillindex.com/skills/comeonoliver-skillshub-sqlite-vec-skilld)

**Adapters / space alignment (avoid or defer re-embedding)**
- Drift-Adapter (Vejendla, EMNLP 2025 main, arXiv 2509.23471): maps *new-model query* embeddings into the *legacy* space so the existing ANN index keeps serving; three parameterizations (Orthogonal Procrustes, Low-Rank Affine, small Residual MLP) trained on a small sample of paired old/new embeddings; on MTEB text corpora and a 1M-item CLIP upgrade it recovers 95-99% of full re-embed Recall@10/MRR with <10 µs added query latency **[FRONTIER]** — [arXiv 2509.23471](https://arxiv.org/html/2509.23471v1)
- Tianpan reports linear adapters fit on a modest paired set recover ~85-95% of native re-embed accuracy at a fraction of the compute, and recommends them only as a bridge to cut over sooner, not a permanent substitute when retrieval quality is central — [Tianpan](https://tianpan.co/blog/2026/07/05/retiring-an-embedding-model-reindex-without-downtime)
- vec2vec (Jha, Zhang, Shmatikov, Morris, Cornell, arXiv 2505.12540, 2025): first method to translate between text-embedding spaces *without paired data*, via per-model adapters around a shared latent backbone (adversarial + cycle-consistency + distance-preservation losses); translations reach cosine up to 0.92 vs ground truth and perfect matching on >8,000 shuffled embeddings; framed as evidence for the Platonic Representation Hypothesis **[FRONTIER]** — [arXiv 2505.12540](https://arxiv.org/html/2505.12540v3)
- vec2vec's authors stress a security consequence: translated vectors enable zero-shot attribute inference and embedding inversion, i.e. vectors in a store leak information about the text — [arXiv 2505.12540](https://arxiv.org/pdf/2505.12540)
- Pretrained pairwise adapters exist commercially (Queryn: e.g. pplx-embed-1 → qwen3-emb-8b, ONNX, linear and MLP variants; best linear test cosine ≈ 0.80, card itself calls translation an approximation); it cites mini-vec2vec (arXiv 2510.02348, not checked) — [Queryn adapter card](https://huggingface.co/QuerynAi/queryn-adapter-pplx-embed-1_to_qwen3-emb-8b)
- LlamaIndex offers a query-only linear adapter (document vectors frozen) for modest gains, not as a re-embed substitute — [search summary of LlamaIndex/Drift-Adapter results](https://arxiv.org/html/2509.23471v1)

**Matryoshka / dimensions and current local multilingual models**
- Qwen3-Embedding (0.6B/4B/8B, Apache-2.0, arXiv 2506.05176, Jun 2025): >100 languages, 32k context, instruction-aware, MRL with custom output dims 32-1024 for 0.6B; MTEB multilingual mean-task 64.33 (0.6B), 69.45 (4B), 70.58 (8B) — [HF model card](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B); [arXiv 2506.05176](https://arxiv.org/abs/2506.05176)
- The 8B model was #1 on the MTEB multilingual leaderboard as of 5 Jun 2025 (third-party project page) — [SourcePulse](https://www.sourcepulse.org/projects/4413058)
- Qwen3-Embedding 0.6B is on Ollama (`qwen3-embedding:0.6b`, 639 MB download, ~400 MB VRAM at Q4_K_M per one listing); also runnable as GGUF via llama.cpp — [qwen3-embed PyPI](https://pypi.org/project/qwen3-embed/1.5.0/)
- EmbeddingGemma (Google, 308M params, 4 Sep 2025): ~100M model + ~200M embedding params, 2k-token context, trained on 100+ languages (~320B tokens), MRL truncation 768→512/256/128, quantization-aware training, <200 MB RAM quantized; claimed best open multilingual embedding model <500M params on MTEB; Google names "searching across personal files locally" as a target use — [Google Developers Blog](https://developers.googleblog.com/en/introducing-embeddinggemma/); [HF blog](https://huggingface.co/blog/embeddinggemma); [InfoQ](https://www.infoq.com/news/2025/09/embedding-gemma)
- MMTEB (arXiv 2502.13595, 2025): >500 tasks, 10 categories, >250 languages; leaderboard at HF `mteb/leaderboard` — [arXiv 2502.13595](https://arxiv.org/html/2502.13595v2)

### Inferences
- For SQLite the Qdrant "named vectors" pattern maps naturally onto **one vec0 table per (model_id, model_version, dims)** keyed by the same chunk rowid, plus an `embedding_spaces` registry row marking `active / building / retired`; the "alias" is the registry's active pointer read at query time. Completeness check = `COUNT(chunks) - COUNT(vec_new)` = 0. This is a direct transposition of settled practice, not a new idea.
- Insert-only backfill + dual write is trivial locally (single writer), so the real design question is *lazy vs eager* re-embed: eager background backfill at low priority with resumable offset, and queries keep using the old space until the gate passes. Lazy-only re-embed contradicts the "half-migrated index silently misleads" finding unless queries fall back to the old space for un-migrated chunks (dual-read with score fusion across spaces is not supported by any source found — treat as risky).
- Avant-garde option worth a declared phase: train a Drift-Adapter-style Procrustes/low-rank map on ~1-5% of the corpus embedded by both models, so a new model is usable **the same day** (new queries → old space) while the full re-embed runs in the background over days. Retire the adapter once the new space passes the gate.
- MRL models (Qwen3-Embedding, EmbeddingGemma) let one model serve a small fast index (e.g. 256 dims) for first-stage search and full dims for rerank; changing dims within the same MRL model is a truncation, not a re-embed, but must still be a separate vector space in the registry.
- BM25/FTS5 is the only retrieval path that survives every model change unchanged; hybrid (FTS5 + vector, reciprocal-rank fusion) keeps the assistant functional during migration and when no embedding model is loaded.
- Since vec2vec shows vectors are invertible-ish, embeddings of private data deserve the same protection class as the text (encrypt-at-rest scope must include vec tables).
- Back-of-envelope for 1-10M chunks locally: 1M × ~300 tokens = 0.3B tokens, 10M = 3B tokens; wall time = tokens ÷ local embedding throughput. No measured Ollama/llama.cpp throughput was found (see Gaps), so this must be benchmarked on the owner's hardware before committing to an "eager full re-embed" policy.

### Gaps
- No measured local throughput (tokens/s or chunks/s) for Qwen3-Embedding-0.6B or EmbeddingGemma on Ollama/llama.cpp CPU or consumer GPU was found; local re-embed time for 1-10M chunks is therefore unknown.
- No Italian-specific MMTEB breakdown for Qwen3-Embedding vs EmbeddingGemma vs bge-m3/multilingual-e5 was retrieved; the live leaderboard must be filtered by language.
- No source evaluated dual-read across two embedding spaces with score fusion during a partial migration.
- vec2vec v1-v3 differences and mini-vec2vec (arXiv 2510.02348) were not checked; no evaluation of adapters on Italian personal corpora found.
- Whether sqlite-vec has released features after v0.1.7 (e.g. ANN indexes beyond brute force) was not verified.

## 2. Model-agnostic memory layers and frameworks

### Takeaway
All major 2025 memory frameworks derive memory with an LLM (extraction, consolidation, linking, prompt rewriting), so their derived layer is model-dependent; the ones that keep the raw episodes (Zep/Graphiti episode subgraph, Letta message history) allow re-derivation, those that only keep distilled facts or rewritten prompts (Mem0-style facts, LangMem procedural prompts) do not. The model-independent design is: verbatim archive = source of truth, every derived artifact carries provenance (source span, producing model, prompt version, time) and is regenerable **[SETTLED as principle; the regeneration pipeline itself is FRONTIER]**.

### Cited Findings
- **Zep / Graphiti** (Rasmussen et al., arXiv 2501.13956, Jan 2025): memory layer on Graphiti, a temporally aware KG with three subgraphs — episodes (raw input), semantic entities, communities — mapped to episodic/semantic memory — [arXiv 2501.13956](https://arxiv.org/pdf/2501.13956.pdf)
- Graphiti is **bi-temporal**: one timeline for when an event happened, one for when data was ingested (for auditing); outdated facts are invalidated, not deleted, preserving history — [arXiv 2501.13956](https://arxiv.org/pdf/2501.13956.pdf); [Graphiti README](https://cdn.jsdelivr.net/gh/getzep/graphiti@main/README.md)
- Zep self-reports 94.8% on Deep Memory Retrieval vs 93.4% for MemGPT, and up to 18.5% accuracy gain with 90% lower latency on LongMemEval (vendor-authored, not independently replicated in sources found) — [arXiv 2501.13956](https://arxiv.org/pdf/2501.13956.pdf)
- **Mem0** (Chhikara et al., arXiv 2504.19413, ECAI 2025): "dynamically extracting, consolidating, and retrieving salient information" from conversations; graph variant adds relations (~2% better on LOCOMO); 26% relative LLM-judge improvement over OpenAI memory, 91% lower p95 latency and >90% token savings vs full context — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413)
- **MemOS** (Li et al., arXiv 2507.03724, v4 Dec 2025): the MemCube is the basic unit and wraps content **plus metadata such as provenance and versioning**; unifies plaintext, activation (KV-cache) and parameter-level memory; MemCubes can be composed, migrated, fused across types; open source at MemTensor/MemOS **[FRONTIER]** — [arXiv 2507.03724](https://arxiv.org/abs/2507.03724v4); [HF papers](https://huggingface.co/papers/2507.03724)
- MemOS LoCoMo claims differ across versions (v1 "MemOS-0630" first across categories; a later review reports "MemOS-1031" LLM-judge 75.80 vs MIRIX 64.33 and Mem0 59.22) — [arXiv v1](https://arxiv.org/html/2507.03724v1); [Liner review](https://liner.com/review/memos-memory-os-for-ai-system). Note the Mem0 numbers conflict across vendors' own papers; every memory benchmark here is self-reported.
- **A-MEM** (NeurIPS 2025): Zettelkasten-style; for each new memory an LLM writes a note with contextual description, keywords, tags, links it to related notes, and *revises older notes* when new ones arrive; evaluated mainly on conversational datasets — [NeurIPS 2025 proceedings](https://proceedings.neurips.cc/paper_files/paper/2025/hash/19909c36f51abc4856b4560aff3d36d6-Abstract-Conference.html); [arXiv 2502.12110](https://arxiv.org/pdf/2502.12110)
- **LangMem** (LangChain): semantic memory = facts and relationships; episodic = past interactions distilled into few-shot examples; procedural = "learned procedures as updated instructions in the agent's prompt" via prompt-optimization algorithms (e.g. metaprompt) — [LangMem launch blog](https://blog.langchain.com/langmem-sdk-launch); `create_prompt_optimizer` takes trajectories + current prompt and returns a new system prompt string — [Classmethod tutorial, 2026](https://dev.classmethod.jp/articles/python-litellm-online-learning/)
- **Letta Agent File (.af)**: open format serializing a stateful agent: model config (context-window limit, model name, embedding model name), in-context memory blocks, tool rules and tool definitions (source + schema), env vars, message history, system prompt; importable/exportable across Letta servers — [Letta docs](https://docs.letta.com/guides/core-concepts/agent-file); [agent-file repo](https://github.com/letta-ai/agent-file)
- .af limits: does not yet include archival "Passages" (vector memory); schema-migration support and cross-framework converters are roadmap items; other frameworks must map blocks to their own concepts — [agent-file repo](https://github.com/letta-ai/agent-file)

### Inferences
- Model coupling by layer: raw episodes (none) < bi-temporal facts with source pointers (re-derivable) < LLM-written notes that rewrite older notes (A-MEM: lossy, history-destroying unless versioned) < prompt-as-memory (LangMem procedural: tuned to one model's behaviour, may not transfer). For this assistant, procedural memory should be stored as explicit rules/tests in the product, not as an optimized prompt string.
- Graphiti's bi-temporal model (valid-time + ingestion-time, invalidate-don't-delete) is the strongest borrowable pattern and maps cleanly onto SQLite rows (`valid_from`, `valid_to`, `recorded_at`, `superseded_by`). Adding a third axis — `derived_by` (model, prompt version) — gives what none of the frameworks offer: selective re-derivation when a better model arrives.
- MemOS is the only framework that names provenance/versioning as first-class metadata, but it targets activation/parameter memory too, which is inherently model-bound (KV caches and LoRA weights do not survive a model change). Only the plaintext tier is portable.
- Letta .af stores `embedding model name` but not the vectors' space version and omits archival passages, so it is not by itself a model-change-safe export; a product-owned export (verbatim archive + derived tables + provenance) is needed.
- Avant-garde direction: "memory as a materialized view" — every summary/fact/link is a pure function of (source spans, model, prompt version); a regenerate job can rebuild any view with a new model and diff old vs new, with the owner approving the swap like an index cutover.

### Gaps
- Mem0's exact update operations (ADD/UPDATE/DELETE/NOOP) and which LLM it uses could not be confirmed from the abstract; full paper not read.
- No independent (non-vendor) benchmark comparing Zep, Mem0, MemOS, A-MEM, LangMem on the same setup was found; all numbers are self-reported.
- No framework found that implements automatic re-derivation of its memory when the extraction model changes.
- Letta's core/archival memory internals beyond .af were not researched.

## 3. Context engineering independent of window size; compaction; retrieval budgets; prompt caching

### Takeaway
Longer windows do not remove the need for curation: every model tested degrades as input grows ("context rot"), so context should be assembled per request from product state with an explicit token budget, just-in-time retrieval and compaction, regardless of whether the model has 8k or 1M tokens **[SETTLED in 2025]**. Prompt caching differs per provider, so the portable strategy is a stable, byte-identical prefix (system rules, tool definitions, durable profile) followed by volatile content.

### Cited Findings
- Chroma "Context Rot" (Hong, Troynikov, Huber, Jul 2025): 18 models incl. GPT-4.1, Claude 4, Gemini 2.5, Qwen3 all got worse as input length grew, even on simple tasks; lower query-answer semantic similarity degrades faster; a single distractor sentence caused measurable degradation, four compounded it; replication toolkit published (secondary summaries; primary report at research.trychroma.com/context-rot not opened) — [Cobus Greyling summary](https://cobusgreyling.substack.com/p/llm-context-rot); [chroma-core/context-rot](https://www.sourcepulse.org/projects/28620929)
- Anthropic "Effective context engineering for AI agents" (29 Sep 2025): context is a finite "attention budget"; techniques: just-in-time retrieval (keep lightweight references — paths, queries, links — and load at runtime), compaction (summarize near-full context, continue in a fresh window; tune for recall first, then precision; clearing old tool results is the lightest form), structured note-taking outside the window (to-do list / NOTES.md), sub-agents in clean windows returning ~1,000-2,000-token distilled summaries; hybrid up-front + on-demand retrieval; minimal, non-overlapping tool sets — [Anthropic Engineering](https://www.anthropic.com/engineering/effective-context-engineering-for-ai-agents)
- Prompt caching (secondary sources, numbers conflict — verify on provider docs): OpenAI automatic above ~1,024 tokens in 128-token increments, ~50% discount; Anthropic explicit `cache_control` breakpoints on system/tools/early conversation, ~1,024-token minimum cited, ~90% discount cited; Gemini configurable TTL (1 min-24 h cited) with billed storage and model-dependent minimums (2,048 to 32,768 cited) — [DEV comparison](https://dev.to/m_sea_bass/comparing-prompt-caching-openai-anthropic-and-gemini-2mfh); [alexcloudstar 2026 guide](https://www.alexcloudstar.com/blog/prompt-caching-production-guide-2026)

### Inferences
- A window-independent context assembler: fixed sections with priorities and per-section token budgets computed from `model.context_window × safety factor` (the safety factor exists because of context rot, not only the hard limit). Order: (1) stable prefix — identity, rules, tool schemas; (2) semi-stable — owner profile, active task state; (3) volatile — retrieved memory, recent turns, current input. Small models get the same sections with smaller budgets and fewer retrieved items, never a different schema.
- Because every provider caches on an exact prefix match, the cache-friendly rule is the same everywhere: never interpolate timestamps, counters or retrieval results into the prefix; keep tool definitions sorted and stable. Locally, llama.cpp/Ollama KV-cache reuse also benefits from a stable prefix (not verified in this research, see Gaps).
- Compaction output should be stored as a derived artifact with provenance (Q5) and the verbatim turns kept, so a later, better model can re-compact from source rather than from a lossy summary of a summary.

### Gaps
- Official current caching parameters (minimums, TTLs, discounts) for Anthropic, OpenAI, Gemini were not fetched from primary docs; the cited blogs disagree.
- Ollama/llama.cpp prompt (KV) cache reuse behaviour and `keep_alive`/`num_ctx` effects were not researched.
- No quantitative study found on optimal retrieval budget (k, tokens) per window size; Chroma's primary numbers were not verified.

## 4. Continuity across a model switch mid-session

### Takeaway
Provider-native conversation state is not portable: reasoning/thinking blocks are signed or encrypted and bound to a provider (Anthropic: readable only by the producing model or newer), so mixed-provider histories fail validation. Continuity must come from a product-owned neutral transcript (user/assistant text, tool calls and results as plain structured data) plus a handoff summary, with provider-specific blobs kept only as opaque optional metadata **[SETTLED as practice; tooling FRONTIER]**.

### Cited Findings
- Anthropic thinking blocks are readable only by the model that produced them or a newer one; the API drops blocks the target model cannot read (removed before the prompt, not billed) (blog citing Anthropic docs) — [Digital Applied, Sep 2026](https://www.digitalapplied.com/blog/reasoning-that-cannot-change-models-openai-google-anthropic)
- Signatures are authenticated (tampering invalidates them); clients must store the encrypted trace and pass it back; LiteLLM users report mixed-provider histories trigger validation errors and recommend keeping a conversation on one provider family — [LiteLLM discussion #31973](https://github.com/BerriAI/litellm/discussions/31973)
- Google tells developers to keep resending previous thought blocks when switching models, but whether reasoning survives a switch is not stated — [Digital Applied](https://www.digitalapplied.com/blog/reasoning-that-cannot-change-models-openai-google-anthropic)
- LLM-Rosetta (conversion library) keeps provider signatures in metadata and emits an unsigned reasoning block with empty signature when crossing providers; some Anthropic-compatible endpoints reject these — [LLM-Rosetta docs](https://llm-rosetta.readthedocs.io/en/latest/guide/provider-reasoning/)
- Security note: encrypted reasoning blocks were found interchangeable across sessions, users and models within one provider, and replay through weaker models can extract hidden traces; authors recommend binding blocks to user/session/model **[FRONTIER, Aug 2026]** — [arXiv 2608.09867](https://arxiv.org/pdf/2608.09867)
- Anthropic recommends compaction (summary + fresh window) and external structured notes for long-horizon continuity, which are model-independent by construction — [Anthropic Engineering](https://www.anthropic.com/engineering/effective-context-engineering-for-ai-agents)

### Inferences
- Neutral transcript schema (product-owned): `turn(id, role, text, tool_calls[{name, args_json, result_json, status}], model_id, provider, started_at, provider_blob?)`. On switch: drop `provider_blob` for a different provider family, replay text + tool calls/results as plain messages (or as a rendered "tool log" for models without native tool calling), and prepend a handoff summary (goal, decisions, open items, last tool state) generated by the outgoing model *and* stored, so the incoming model never depends on the outgoing one being reachable.
- Reasoning traces should be treated as non-durable: never store anything needed for continuity only inside a thinking block; decisions must be externalized into the transcript or task state.
- Tool-call history replay is safe only if tool results are stored verbatim and tools are idempotent or marked "already executed" — the incoming model must not re-trigger side effects.

### Gaps
- No primary Anthropic/OpenAI/Google doc was fetched; the reasoning-portability rules come from a blog and a GitHub discussion.
- No standard neutral transcript format was found (Letta .af is framework-specific; OpenAI/Anthropic message schemas differ); no published evaluation of handoff-summary quality across model switches.

## 5. Model provenance in data (W3C PROV, model cards, selective regeneration)

### Takeaway
W3C PROV's Entity/Activity/Agent model is the accepted way to record "which model version produced this artifact from which sources", and 2025-2026 work extends it for prompts and agent runs, but there is no adopted vocabulary for LLM-version lineage **[PROV SETTLED/OLDER 2013; LLM extensions FRONTIER]**.

### Cited Findings
- PROV-DM is the 2013 W3C Recommendation; sources agree its Entity/Activity/Agent model can record the producing model version, but needs AI-specific extensions — [AIWG REF-062 W3C PROV notes](https://cdn.jsdelivr.net/npm/aiwg@2026.7.12/docs/references/REF-062-w3c-prov.md)
- Prompt Provenance Model (Procko et al., SSRN Oct 2025): extends PROV-O so prompts are first-class entities linked to user intent, retrieval sources, system messages and outputs — [SSRN 5682942](https://papers.ssrn.com/abstract=5682942)
- NovaFabric (arXiv 2609.12582): tamper-evident, replayable evidence for agent runs, mapped onto PROV `wasDerivedFrom` / `wasGeneratedBy`; notes PROV-DM lacks agent-execution query interfaces and AI entity types — [arXiv 2609.12582](https://arxiv.org/pdf/2609.12582)
- LLMography (arXiv 2606.29437): general provenance models do not specify how to represent human-LLM interaction dynamics — [arXiv 2606.29437](https://arxiv.org/pdf/2606.29437)
- Curatability of derived open LLM artifacts (arXiv 2608.28819): PROV-style lineage to base models, fine-tune checkpoints, adapters, distillation teachers — [arXiv 2608.28819](https://arxiv.org/pdf/2608.28819)
- Practical rule set (AIWG, 2026): record the AI agent name + version as a PROV Agent linked to the Activity and generated Entity (example: a Claude model version) — [AIWG provenance rules](https://cdn.jsdelivr.net/npm/aiwg@2026.7.12/agentic/code/frameworks/sdlc-complete/rules/provenance-tracking.md)
- Vector-store practice: store model name + version on each embedding to find and re-embed stale ones — [Twig guide](https://help.twig.so/rag-scenarios-and-solutions/vectors/embedding-drift); MemOS MemCube carries provenance + versioning metadata — [arXiv 2507.03724](https://arxiv.org/abs/2507.03724v4)

### Inferences
- Minimal PROV-shaped schema in SQLite: `artifact(id, kind, content, created_at, superseded_by)`, `activity(id, kind[summarize|extract|embed|classify|compact], model_id, model_digest, provider, prompt_template_id, prompt_hash, params_json, started_at)`, `derivation(artifact_id, activity_id, source_artifact_id, source_span)`. Ollama model digests (content hashes) make `model_digest` exact for local models; for cloud models record the dated model ID.
- Selective regeneration becomes a query: "all artifacts of kind=summary whose activity.model_id = X or prompt_template_id < N", rebuilt in a background job with old/new kept until the owner (or an eval) approves — the same blue-green discipline as embeddings (Q1).
- Hash-chaining activities (NovaFabric-style tamper evidence) fits the project's audit orientation and is cheap in SQLite.

### Gaps
- No widely adopted LLM-specific PROV extension or model-card linkage standard was found; ML lineage tools (MLflow, OpenLineage) were not researched.
- Whether Ollama exposes a stable model digest via API for every model was not verified in this research.

## 6. Degraded/offline mode: what a 7-14B local model can reliably do (Italian)

### Takeaway
Evidence for small local models is thin and mostly pre-2026: on Italian, quality rises with size and few-shot prompting and generative tasks are much harder than multiple-choice (Evalita-LLM); on tool use, 3-8B models hallucinate tool calls at high rates unless trained for abstention (When2Call). Safe fallback scope is constrained tasks — classification/routing with fixed labels, retrieval + extractive short answers, embedding/search — while open-ended generation, multi-step tool use and memory re-derivation should wait for a strong model **[partly SETTLED, Italian specifics a GAP]**.

### Cited Findings
- Evalita-LLM (Magnini et al., arXiv 2502.02289, Feb 2025): ten native Italian tasks, multiple-choice and generative, multiple prompts per task, zero- and few-shot; leaderboard of 22-23 open models on HF; performance improves consistently with few-shot and larger size; generative tasks remain significantly harder than multiple-choice — [arXiv 2502.02289](https://arxiv.org/abs/2502.02289v1); [Domyn, Sep 2025](https://www.domyn.com/news/benchmarking-large-language-models-on-italian-language)
- When2Call (arXiv 2504.18851, 2025): tool-hallucination rate 67% for Llama 3.1 8B Instruct and 52% for Llama 3.2 3B, attributed to too little training on cases where calling a tool is wrong — [arXiv 2504.18851](https://arxiv.org/pdf/2504.18851)
- PyCon DE 2026 talk abstract: SLMs under 8B pass wrong tool arguments; distillation improves custom tool-calling accuracy (claim, not measured result) — [pretalx PyCon DE 2026](https://pretalx.com/pyconde-pydata-2026/talk/AZ7GD3.ics)
- Embedding models suitable for always-on local fallback exist at <1 GB: EmbeddingGemma <200 MB RAM quantized; Qwen3-Embedding-0.6B ~400 MB VRAM Q4 — [Google Developers Blog](https://developers.googleblog.com/en/introducing-embeddinggemma/); [qwen3-embed PyPI](https://pypi.org/project/qwen3-embed/1.5.0/)

### Inferences
- Degraded mode should be designed as capability tiers declared by the product, not inferred from the model name: T0 no model (FTS5 search, rules, scheduled jobs); T1 embedding model only (hybrid search, dedup, clustering); T2 small chat model (fixed-label classification with constrained/JSON output, extractive answers citing retrieved spans, short Italian replies with "draft" marking); T3 strong model (open generation, planning, multi-step tools, memory re-derivation and compaction that become durable).
- Anything a small model writes into durable memory in degraded mode should be flagged in provenance (Q5) and queued for re-derivation by a strong model — the regeneration pipeline turns offline mode from "lower quality forever" into "lower quality until reconnect".
- Tool use in degraded mode should be allow-listed and confirmation-gated given When2Call's hallucination rates.

### Gaps
- No 2026 measured Italian results for specific 7-14B models (Qwen3, Gemma 3, Mistral Small, Granite 4.x) were retrieved; the live Evalita-LLM leaderboard must be consulted.
- No BFCL v4 2026 numbers for 8B models were retrieved.
- No measured Italian quality for small models on classification/extraction specifically (vs. generic benchmarks).
