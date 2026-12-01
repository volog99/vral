# Fast local search and retrieval over a large personal archive (state of the art 2024-2026)

Data: 2026-11-01 · Stato: note di ricerca (input per il report, non decisione) · Autore: subagente di ricerca (Claude)

Scope: 5+ years of material, 35-80 GB/year of raw text, one Windows desktop (~32 GB RAM, maybe a consumer GPU), .NET 10, local only.
Current design under critique: phase 1 SQLite FTS5 (porter/unicode61 + trigram), phase 2 hybrid (vectors + RRF + reranker + natural-language date filters), gate recall@10 >= 0.85 and >= FTS + 0.05 on a 150-300 question owner exam.

Method note: 19 tool calls of web research. Primary sources were read for SQLite FTS5 docs, the LongMemEval paper, the EmbeddingGemma paper and the Qwen3-Embedding paper. Everything else comes from search snippets of blogs, forum posts or vendor pages and is marked as lower confidence. Several engines the brief asked about (Meilisearch, Typesense, Quickwit, zoekt, usearch, LanceDB, DiskANN, ColBERT/PLAID, SPLADE) were **not** researched in this pass: see the Gaps sections.

## 1. Lexical engines at 100 GB+ (SQLite FTS5, Tantivy, Lucene.NET, others)

### Takeaway
SQLite FTS5 has the features the design needs: substring/LIKE through the trigram tokenizer, accent folding, external-content and contentless-delete tables, and tunable merging. The `detail=` option changes index size a lot, about 5x between `full` and `none`. No source gave query latency at 100 GB, so the design has to measure it. In .NET the options are poor. Lucene.NET is still in beta, and no maintained Tantivy NuGet binding was found, so Tantivy would need a custom Rust FFI layer.

### Cited Findings
- **Index size by `detail` mode (official):** on about 1636 MiB of emails, the FTS5 index was 743 MiB with `detail=full`, 340 MiB with `detail=column` and 134 MiB with `detail=none`. That is about 45%, 21% and 8% of the raw text. `column` drops NEAR and phrase queries. `none` also drops column filters. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- A forum user measured FTS data at about 32% of the database with default settings, falling to about 7.6% with `detail=none`. Another user reported about 70x growth, which turned out to be a data problem: binary content ingested as text. — [SQLite Forum](https://sqlite.org/forum/info/3baccecae55769ff) (search snippet)
- **Trigram tokenizer (official):** it does substring matching and supports indexed `LIKE` and `GLOB`. Options are `case_sensitive` 0/1 and `remove_diacritics` 0/1. **With `remove_diacritics` set, indexed LIKE/GLOB is no longer supported.** A `case_sensitive 1` table indexes GLOB but not LIKE. Substrings shorter than 3 characters match no rows. A pattern with no run of non-wildcard characters falls back to a linear scan of the whole table. LIKE with ESCAPE cannot use the index. With `detail=none|column`, full-text tokens longer than 3 characters are not allowed, but LIKE/GLOB still work, which makes a substring-only index smaller. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- **unicode61 `remove_diacritics` (official):** the default is 1, which has a documented bug: Latin characters with more than one diacritic are not folded. Value **2** folds all Latin diacritics correctly. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- **Porter (official):** the stemmer is "designed for use with English language terms only". For other languages it "may or may not improve search utility". — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- **Merge behaviour (official):** `automerge` defaults to 4 (max 16); lower values give faster queries and slower writes. `crisismerge` defaults to 16; when it fires, the INSERT that triggered it "may take a long time to complete". `optimize` merges everything into one b-tree and "can take a long time". It can be split into steps with `merge` -N followed by `merge` N, looping until `total_changes` grows by less than 2. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- **Table types (official):** external-content tables (`content=tbl`) must be kept consistent by triggers, and the FTS row must be updated before the content row; `rebuild` repairs drift. Contentless-delete tables (`content='', contentless_delete=1`, SQLite 3.43+) support DELETE and INSERT OR REPLACE and are preferred for new code. They leave tombstones until a merge, governed by `deletemerge` (default 10%). `secure-delete=1` physically removes old entries but is slower and creates a format that SQLite before 3.42 cannot read. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- Prefix indexes speed up prefix queries but cost database size and ingest time. — [Mozilla ADR 0008](https://searchfox.org/mozilla-mobile/source/application-services/docs/adr/0008-fts-prefix-config.md) (search snippet); also [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- **Tantivy:** the project claims it is about 2x faster than Lucene in its own search-latency benchmark (search-benchmark-game; results run on an AWS c7i.2xlarge with a Xeon 8488C; both engines use BM25). The benchmark repo itself warns against cherry-picking single results. I could not retrieve the per-query numbers: the results page rendered empty. — [quickwit-oss/search-benchmark-game](https://github.com/quickwit-oss/search-benchmark-game); [paradedb-tantivy README](https://docs.rs/crate/paradedb-tantivy/latest/source/README.md)
- **Tantivy in .NET:** a NuGet search found no Tantivy binding. The realistic route is a custom Rust `cdylib` C-ABI plus P/Invoke. — search result only, [nuget.org](https://www.nuget.org/packages/Bindgen.NET/0.0.4) (no hit is itself the finding; low confidence)
- **Lucene.NET:** the latest release is still **4.8.0-beta00017 (2024-10-29)**. A May 2026 ASF board report says breaking API changes are in progress for beta00018, with "moderate activity". The 4.8 GA planned for the end of 2024 did not ship. The download page lists beta00016 (2022) at the top, which conflicts with the board report and is probably stale. — [ASF board minutes, Lucene.Net](https://whimsy.apache.org/board/minutes/Lucene_Net.html); [Lucene.Net downloads](https://lucenenet.Apache.org/download/download.html)

### Inferences
- **Size at the brief's scale:** using the official ratios on 35-80 GB/year of raw text:
  - `detail=full` adds about 16-36 GB/year of index.
  - `detail=none` adds about 3-6.5 GB/year.
  - A trigram index is usually several times larger than a word index. No number was found, so it has to be measured.
  - Recommendation: do **not** put one `detail=full` trigram index over everything. Use a word index with `detail=full` on prose (chats, docs, mail) for phrase/NEAR. Use a trigram index with `detail=none` only on "identifier-like" fields (paths, commands, hashes, code snippets, tool-output heads), which keeps it small and still supports LIKE/GLOB.
- **Accent folding and substrings conflict on one table:** `remove_diacritics=1` turns off indexed LIKE/GLOB. Options:
  - two trigram tables, or
  - fold accents in the application (normalise to NFKD, strip marks, lower-case) before inserting into a `case_sensitive 0` trigram table, and apply the same function to the query. This keeps LIKE indexed.
- **Use `remove_diacritics 2`, not the default 1,** on unicode61 for Italian text.
- **Porter on Italian:** do not rely on it. Index Italian through unicode61 with no stemming, plus a separate stemmed column (for example an Italian Snowball stemmer applied in .NET before insert), or rely on the vector leg for morphology.
- **Shard by month or year:** one FTS5 database per period keeps each merge/`optimize` bounded. Closed months can be `optimize`d once and made read-only, and rebuilds become parallel and cheap. The cost is fan-out at query time, with a date-range planner that only opens the relevant shards. This lines up with the "sharding by month/year" question. Untested here.
- **Engine choice:** given the lack of .NET Tantivy bindings and Lucene.NET's beta status, SQLite FTS5 is the pragmatic phase-1 engine. Tantivy over FFI is the upgrade path if measured p95 at full scale misses the target.

### Gaps
- No measured FTS5 query latency (p50/p95) or merge times at 100 GB+ was found. A synthetic benchmark on the owner's hardware is needed: for example, load 1 year of data and measure top-10 BM25, phrase, trigram LIKE and prefix queries.
- I did not get Tantivy vs Lucene per-query microsecond numbers (results page not readable).
- **Not researched this pass:** Meilisearch, Typesense, Quickwit, ripgrep brute-force throughput, zoekt/sourcegraph trigram indexes. Background knowledge suggests zoekt is the reference design for code/substring search and ripgrep scans at multi-GB/s on SSD from page cache. Neither claim was verified in this session.
- No figure for trigram index size versus raw text.

## 2. Local vector search, quantization and multilingual embedding models

### Takeaway
For Italian plus English on one desktop, the strongest small open model by the papers' own MMTEB tables is **Qwen3-Embedding-0.6B** (64.3, 1024-d, 32K context, MRL). EmbeddingGemma-308M is the efficiency pick (61.2, 578 MB, MRL down to 128-d, int4/int8 nearly lossless). bge-m3 scores lower on MMTEB (59.6), but it is the only one of the three that also emits sparse and multi-vector (ColBERT-style) outputs. Brute-force sqlite-vec does not hold up at tens of millions of chunks. Binary quantization with rescoring keeps about 96% of quality at 32x less memory.

### Cited Findings
- **MTEB(Multi, v2) Mean(Task) / Mean(Type), from the EmbeddingGemma paper (Table 5):**

  | Model | Params | Mean (Task) | Mean (Type) | Memory |
  |---|---|---|---|---|
  | EmbeddingGemma | 308M | 61.15 | 54.31 | 578 MB |
  | Qwen3-Embedding-0.6B | 595M | 64.34 | 56.01 | 2272 MB |
  | multilingual-e5-large-instruct | 560M | 63.22 | 55.08 | 1068 MB |
  | BGE-M3 | 568M | 59.56 | 52.18 | 2167 MB |
  | GTE-multilingual-base | 305M | 58.24 | 51.44 | 582 MB |
  | Jina v3 | 572M | 58.37 | 50.66 | 1092 MB |
  | Gemini Embedding (cloud, reference) | – | 68.37 | 59.59 | – |

  — [EmbeddingGemma paper](https://arxiv.org/html/2509.20354v3)
- **EmbeddingGemma MRL truncation** (Mean Task): 768d 61.2, 512d 60.7, 256d 59.7, 128d 58.2. **Quantized weights:** bf16 61.15, int8 60.93, int4 60.62. Evaluation context was 512 tokens, with some long tasks run at 1024-2048. The paper reports no latency numbers. — [EmbeddingGemma paper](https://arxiv.org/html/2509.20354v3)
- **Qwen3-Embedding, MMTEB Mean(Task) / MMTEB retrieval:**
  - 0.6B: 64.33 / 64.64
  - 4B: 69.45 / 69.60
  - 8B: 70.58 / 70.88
  - bge-m3: 59.56 / **54.60**
  - mE5-large-instruct: 63.22 / 57.12

  Dimensions are 1024 / 2560 / 4096, all with 32K context and MRL support. — [Qwen3 Embedding paper](https://arxiv.org/html/2506.05176)
- One blog lists an "EmbeddingGemma 2" at 61.36, citing an October 2026 model card. This was not verified. — [regolo.ai](https://regolo.ai/?p=9111) (low confidence)
- **sqlite-vec brute force:**
  - A July 2026 forum benchmark measured about 2.5 QPS (~395 ms/query) at 1M x 512-d and about 10 QPS at 1M x 128-d, recall about 1.0. The author recommends it below about 50k vectors. — [Go forum benchmark](https://forum.golangbridge.org/t/benchmarking-a-pure-go-vector-index-against-hnswlib-and-sqlite-vec-every-number-i-got-wrong-first/42173)
  - Conflicting figure: about 50 ms at 1M x 768-d, with no hardware given. — [DEV Community](https://dev.to/hypernexus/sqlite-vector-search-the-dependency-free-ai-memory-stack-that-outperforms-pinecone-5d27)
  - About 68 ms for a full scan of 100k x 384-d float32 on an M1 Pro. — [Marco Bambini, State of Vector Search in SQLite](https://marcobambini.substack.com/p/the-state-of-vector-search-in-sqlite)
- **Binary quantization with rescoring** "preserve[s] up to ~96%" of retrieval performance, with 32x less memory/disk and up to 32x faster retrieval. Demo: 41M Wikipedia texts with a 5.2 GB binary index plus a 47.5 GB int8 index on disk, against about 200 GB for float32 (1024-d). Mechanism: fetch `rescore_multiplier x top_k` candidates by Hamming distance, then rescore. — [Sentence-Transformers embedding quantization](https://sbert.net/examples/applications/embedding-quantization/README.html)
- Blog consensus, not peer-reviewed: oversample 3-5x by Hamming distance and rescore with int8/float to recover most recall. int8 costs about 1-2 points of recall@10. Truncate with MRL **before** binarising. — [DEV Community](https://dev.to/ji_ai/binary-quantized-embeddings-32x-smaller-vectors-recall-intact-46lk); [Vespa blog, embedding trade-offs quantified](https://blog.vespa.ai/embedding-tradeoffs-quantified/) (snippets)

### Inferences
- **Chunk-count estimate:** 35-80 GB/year of raw text is about 9-20 billion tokens/year, assuming about 4 characters per token.
  - At 512-token chunks that is about 17-40M chunks per year, or **85-200M chunks over 5 years** if everything is embedded.
  - At 1024-d float32 that is 350-800 GB, impossible in 32 GB of RAM.
  - Binary 1024-d is 128 B/vector, about 11-26 GB for 5 years. That fits on disk, and in RAM only per shard.
  - **Conclusion:** embed selectively. Embed chat turns, documents, mails and summaries; do not embed raw tool outputs, PC events or metrics, which go to lexical/structured stores. Use MRL-256 with binary, and an int8 rescoring tier on SSD.
- **Embedding throughput:** at about 100M chunks, a 0.6B model on CPU is likely too slow for full backfills. A consumer GPU, or EmbeddingGemma-308M with int8/int4, makes the backfill tractable. **Throughput was not measured in any source found and must be benchmarked locally.**
- **Model trial:** Qwen3-Embedding-0.6B as the quality default and EmbeddingGemma as the fast default. Pick between them on the owner exam, not on MMTEB.
- **bge-m3's sparse output** is a cheap way to get a learned-sparse leg without a separate SPLADE model, but its dense retrieval quality is clearly behind (54.6 vs 64.6 MMTEB retrieval).
- **sqlite-vec brute force** is acceptable only per small shard (for example one month of embedded chat, under 1M vectors, with binary vectors via Hamming). Beyond that an ANN index (HNSW/DiskANN-style, e.g. usearch) is needed.

### Gaps
- No Italian-specific MTEB slice numbers were retrieved; the MMTEB means mix about 250 languages. The owner exam remains the real test.
- No measured CPU/GPU embedding throughput (chunks/s) for any of these models.
- **Not researched:** usearch, FAISS, LanceDB, DiskANN benchmarks; HNSW memory formulas; ColBERT/PLAID index-size and latency; SPLADE multilingual availability.

## 3. Local rerankers and fusion beyond RRF

### Takeaway
Qwen3-Reranker-0.6B is far better than bge-reranker-v2-m3 on multilingual retrieval: 66.4 vs 58.4 MMTEB-R on top-100 candidates, at the same 0.6B size. No trustworthy CPU latency numbers were found. Self-reported ONNX CPU figures put bge-reranker-v2-m3 at about 20-25 ms per pair, which makes reranking 100 candidates on CPU a multi-second operation. Use a GPU or a smaller candidate set.

### Cited Findings
- **Rerank of top-100 from Qwen3-Embedding-0.6B (MLDR / MTEB-R / CMTEB-R / MMTEB-R):**
  - Qwen3-Reranker-0.6B: 67.28 / 65.80 / 71.31 / **66.36**
  - Qwen3-Reranker-4B: 69.97 / 69.76 / 75.94 / 72.74
  - Qwen3-Reranker-8B: 70.19 / 69.02 / 77.45 / 72.94
  - bge-reranker-v2-m3: 59.51 / 57.03 / 72.16 / **58.36**
  - jina-reranker-v2-base-multilingual: 39.66 / 58.22 / 63.37 / 63.73

  — [Qwen3 Embedding paper](https://arxiv.org/html/2506.05176)
- **bge-reranker-v2-m3 latency:** a community ONNX export self-reports about 600-800 ms on CPU for a 30-pair batch, with no methodology. — [newtechstudio ONNX export](https://huggingface.co/newtechstudio/bge-reranker-v2-m3-onnx). A glossary page quotes about 200 ms for 100 candidates, but that is on GPU. — [Superlinked](https://superlinked.com/glossary/what-is-a-reranking-pipeline.md) (snippets, low confidence)
- **Memory-specific rerankers:** a 2026 preprint (MemReranker, 4B) claims the best results on agent-memory reranking, above dedicated rerankers and LLM-as-judge baselines. — [MemReranker, arXiv 2605.06132](https://arxiv.org/pdf/2605.06132) (abstract-level snippet only)

### Inferences
- **Pipeline:**
  1. Lexical top-50 plus vector top-50.
  2. Fuse with RRF, k=60 as the conventional default.
  3. Rerank the top 20-30 with Qwen3-Reranker-0.6B on GPU.
  4. CPU fallback: rerank only the top 10, or skip reranking for "exact lookup" queries that the planner routes to trigram/structured stores.
- **Beyond RRF:** weighted linear fusion of normalised scores, with weights tuned on the owner exam, is the usual next step. No benchmark comparing it to RRF was retrieved in this pass.

### Gaps
- No measured local CPU/GPU latency for Qwen3-Reranker-0.6B.
- No benchmark comparing RRF with convex or learned fusion was fetched.

## 4. Time-aware retrieval, Italian date parsing, facets and "what number on date Y"

### Takeaway
LongMemEval shows that an explicit time-range filter extracted from the query gives real recall gains on temporal questions: +6.8% to +11.3% on average, and +17 points R@10 in one setting. The gains need a strong extractor; a weak 8B LLM sometimes hurt. In .NET, Microsoft.Recognizers.Text.DateTime claims Italian support, which makes a deterministic first pass possible before any LLM.

### Cited Findings
- **Time-aware query expansion on the LongMemEval temporal-reasoning subset:** average recall gain of about **+11.3% (round-level values)** and **+6.8% (session-level)** with GPT-4o as the time-range extractor. Example: round, key = value + fact, R@10 rose from 0.550 to 0.722. With Llama 3.1 8B as the extractor, gains were smaller and round-level recall sometimes fell below the baseline. — [LongMemEval paper](https://arxiv.org/html/2410.10813v2)
- **Microsoft.Recognizers.Text.DateTime** (NuGet, latest seen 1.8.9) lists Italian among the languages it supports for date/time recognition and resolution. A GitHub issue reports missing Italian DateTime resources in the **JavaScript** package 1.3.0; whether it was fixed is unknown. — [Recognizers-Text repo](https://github.com/microsoft/Recognizers-Text); [issue #3098](https://github.com/microsoft/Recognizers-Text/issues/3098); [NuGet profile](https://www-1.nuget.org/profiles/Recognizers.Text)

### Inferences
- **Two-stage date handling:**
  1. A deterministic Recognizers.Text pass (IT + EN) resolves "ieri", "la settimana scorsa", "a marzo 2024" into absolute ranges relative to the query time.
  2. A local LLM is used only when the deterministic pass fails. Log both results into the exam to measure each one.
- **Exact numbers:** "what number did X have on date Y" should **not** go through text retrieval. Store metrics as a time-series table (series_id, ts, value, source) and answer with an as-of query (`WHERE ts <= Y ORDER BY ts DESC LIMIT 1`). The query planner routes to it when the parsed query has a metric entity and a date.
- **Facets:** facets (source, day, project) are cheapest as indexed columns on the content table plus the FTS rowid join. With month shards, the date facet is mostly shard pruning.

### Gaps
- No Italian-specific evaluation of Recognizers.Text or of alternatives (Duckling, dateparser) was found.
- No source on "time travel" (as-of-version) document retrieval benchmarks.

## 5. Incremental indexing, sharding, caching, query planning

### Takeaway
FTS5's own mechanics (automerge, `merge` -N/N stepping, contentless-delete tombstones) support second-level incremental inserts, provided crisismerge stalls are kept away from the ingest path. No source gave measured ingest or rebuild times at scale.

### Cited Findings
- `automerge` (default 4) controls the query/write trade-off. `crisismerge` (default 16) can make a single INSERT "take a long time". Incremental `merge` lets background work be bounded per call. `optimize` produces a minimal single b-tree but is slow. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)
- External-content tables need triggers and `rebuild` for repair. Contentless-delete tables avoid storing text twice and support deletes. — [SQLite FTS5 docs](https://www.sqlite.org/fts5.html)

### Inferences
- **Ingest pattern:**
  - Write to a small "hot" shard for the current day or week with `automerge` around 2-4.
  - Run a background `merge` (positive N) in idle time.
  - At month close, `optimize` the month shard once and freeze it.
  - Full rebuild = rebuild shards in parallel from the raw archive, so a bad tokenizer change costs hours, not days.
  - Untested; measure it.
- **Query planner** — classify the query, then route:
  - exact or identifier lookups (hash, path, code) go to the trigram shards;
  - metric plus date goes to the time-series store;
  - other natural-language questions go to lexical plus vector plus reranker;
  - a resolved date range prunes shards first.

  Cache embeddings of repeated queries and the per-shard top-k for hot shards.

### Gaps
- No measured numbers on FTS5 incremental ingest latency or rebuild throughput at multi-GB scale.
- No source on cross-store query-planning designs for personal archives.

## 6. Evaluation: personal test collection, metrics, memory benchmarks

### Takeaway
On LongMemEval, design choices at indexing time drove retrieval quality: session-level values and fact-augmented keys reached R@10 0.862 against 0.692 for the naive round level. Several reports show **BM25 can match or beat dense retrieval** on conversational memory, so the gate "hybrid >= FTS + 0.05" is the right kind of check. Vendor numbers on memory benchmarks often fail to reproduce.

### Cited Findings
- **LongMemEval_M** (500 sessions, about 1.5M tokens), Stella V5 retriever, R@5 / NDCG@5 / R@10:
  - round, K=V: 0.582 / 0.481 / 0.692
  - round, K=V+fact: 0.644 / 0.498 / 0.784
  - session, K=V: 0.706 / 0.617 / 0.783
  - session, K=V+fact: **0.732 / 0.620 / 0.862**

  Fact-augmented key expansion averages +9.4% recall@k and +5.4% QA accuracy. — [LongMemEval paper](https://arxiv.org/html/2410.10813v2)
- **Long-context models without retrieval:** LongMemEval_S is about 115k tokens and about 50 sessions per question. GPT-4o falls from 0.870 (oracle) to 0.606 on the full history, a 30% drop. Llama 3.1 70B falls from 0.744 to 0.334, a 55% drop. The reference ChatGPT product scored 0.577 against 0.918 for offline GPT-4o. — [LongMemEval paper](https://arxiv.org/html/2410.10813v2)
- **BM25 beat dense:** one benchmark report on LongMemEval found BM25 recall@10 = 0.982 against 0.933 for bge-m3 vectors (MRR 0.855). — [pgmnemo BENCHMARKS](https://pgxn.org/dist/pgmnemo/docs/BENCHMARKS.html) (vendor/project doc, snippet)
- **Hybrid reaches R@10 98.6% on LongMemEval-S** in one project's write-up (retrieval only, not QA). — [agentmemory LONGMEMEVAL.md](https://cdn.jsdelivr.net/gh/rohitg00/agentmemory@main/benchmark/LONGMEMEVAL.md) (project doc, low confidence)
- **Naive RAG baseline:** Emergence reports naive RAG at 52% QA with GPT-4o and claims SOTA with a RAG-style method. Their later post suggests heavy memory architectures may be overkill for LongMemEval. — [Emergence AI blog](https://www.emergence.ai/blog/sota-on-longmemeval-with-rag); [follow-up](https://www.emergence.ai/blog/emergence-is-the-new-new-state-of-the-art-in-agent-memory)
- **Verbatim beats extraction:** a 2026 preprint argues verbatim chunks beat lossy extracted artifacts in long-conversation memory. — [arXiv 2601.00821](https://arxiv.org/pdf/2601.00821) (title/snippet only)
- **Reproducibility:** Redis reports that published memory results often do not hold when rerun with the same judge, and that combining raw evidence with curated facts beats either alone. — [Redis agent memory benchmark report](https://redis.io/resources/agent-memory-benchmark-report/) (snippet)

### Inferences
- **The owner exam:**
  - Stratify it the way LongMemEval does: single-session fact, multi-session aggregation, knowledge update, temporal reasoning, abstention. Add archive-specific classes: exact substring/hash/path, metric-on-date, "which file/command".
  - Report recall@10 **per class**, not only overall. A hybrid that wins overall can still regress on exact lookups.
  - Track R@5, R@10, NDCG@10 and MRR, per class, on every index or model change, in a versioned results file.
- **Indexing-side wins:** fact-augmented keys and session-level units are as important as model choice. Add a "keys" column holding short LLM-extracted facts and dates per session or day, indexed both lexically and as vectors, while keeping the verbatim text as the value.
- **Gate check:** a recall@10 of 0.85 is in the range LongMemEval_M reaches with good indexing (0.78-0.86). Given BM25's strength on this data type, "FTS + 0.05" may be hard to meet on lexical-heavy classes. Apply the +0.05 gate on the semantic classes and a "no regression" gate on exact classes.

### Gaps
- LoCoMo results were not retrieved.
- The LongMemEval appendix retriever ablation (BM25 vs Contriever vs GTE) was cut off in the fetch.
- No source on building small personal test collections, such as how many questions are needed for statistically meaningful +0.05 differences. Background, unverified: at n=150-300, a 0.05 recall difference is near the noise floor without paired significance testing (bootstrap or McNemar). Verify before adopting.
