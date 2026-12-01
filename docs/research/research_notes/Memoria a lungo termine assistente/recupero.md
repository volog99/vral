# Cross-conversation retrieval for a local-first assistant memory (recupero)

Scope: recall over years of verbatim transcripts (Italian + English, code, logs) on Windows, .NET 10 + SQLite, optional Ollama, Claude in cloud. State as of 2025-2026. Research date 2026-10-31.

## 1. Hybrid search: FTS5 + vector + RRF + reranking

### Takeaway
SQLite alone can do the lexical half well (FTS5 with unicode61 `remove_diacritics 2` for Italian, plus a trigram table for code and identifiers), sqlite-vec can do the vector half in the same file, and RRF (k=60) is the standard fusion with no tuning needed. Adding a cross-encoder reranker gave the largest single measured gain in Anthropic's tests. Qwen3-Reranker beats bge-reranker-v2-m3 by a wide margin on multilingual and code reranking.

### Cited Findings
- FTS5 unicode61 `remove_diacritics`: 0, 1 (default) or 2. At 1, diacritics are not removed in a rare case where one codepoint carries several diacritics, a known bug kept for compatibility. At 2, diacritics are removed correctly from all Latin characters. Other options: `categories`, `tokenchars`, `separators` — [SQLite FTS5](https://sqlite.org/fts5.html)
- FTS5 trigram tokenizer: `case_sensitive` 0 (default) or 1; `remove_diacritics` 0/1, allowed only when case-insensitive. Queries need at least 3 Unicode characters; shorter substrings match no rows. When `remove_diacritics` is off, it also gives indexed LIKE and GLOB (a case-sensitive table indexes GLOB only) — [SQLite FTS5](https://sqlite.org/fts5.html)
- The Porter stemmer wraps unicode61 and "is designed for English", so it should not be used on Italian text — [SQLite FTS5](https://sqlite.org/fts5.html)
- `bm25()` returns lower-is-better scores, with k1=1.2 and b=0.75 fixed. Per-column weights are passed as arguments, e.g. `bm25(t, 10.0, 5.0)`. `snippet()` returns at most 64 tokens; `highlight()` is also available — [SQLite FTS5](https://sqlite.org/fts5.html)
- Index size with the `detail` option, measured on about 1636 MiB of email: 743 MiB with `full`, 340 MiB with `column` (no phrase or NEAR queries), 134 MiB with `none` (no column filters either) — [SQLite FTS5](https://sqlite.org/fts5.html)
- External content tables (`content=tablename`, `content_rowid`) avoid storing the text twice; the app keeps them in sync, usually with triggers, and `'rebuild'` regenerates the index. Contentless-delete tables (`contentless_delete=1`) exist since 3.43.0 — [SQLite FTS5](https://sqlite.org/fts5.html)
- sqlite-vec stores float, int8 and binary vectors in `vec0` virtual tables, with metadata, auxiliary and partition-key columns. It is pure C with no dependencies, runs on Windows/Linux/macOS/WASM, is "pre-v1, so expect breaking changes", is MIT/Apache-2.0, and is sponsored by Mozilla Builders (plus Fly.io, Turso, SQLite Cloud). The repo calls itself the successor to sqlite-vss; there is no formal deprecation notice. The repo has files for ANN work (`sqlite-vec-diskann.c`, `sqlite-vec-ivf.c`, `sqlite-vec-rescore.c`) but the README does not document them — [sqlite-vec GitHub](https://github.com/asg017/sqlite-vec)
- Hybrid FTS5 + sqlite-vec recipes from the author: (a) keyword-first with `UNION ALL`, for "what you search is what you get" cases such as email; (b) RRF with score = `w_fts/(rrf_k + fts_rank) + w_vec/(rrf_k + vec_rank)`, using rrf_k = 60, weights 1.0/1.0, k = 10 per method; (c) FTS5 then re-rank by vector distance. That 2024 post said metadata filtering and partitioning were not yet supported; the current README lists metadata and partition-key columns, so this is now superseded — [Alex Garcia, hybrid search](https://alexgarcia.xyz/blog/2024/sqlite-vec-hybrid-search/index.html); [sqlite-vec GitHub](https://github.com/asg017/sqlite-vec)
- Anthropic Contextual Retrieval, failure rate (1 − recall@20, baseline 5.7%): contextual embeddings −35% (to 3.7%); plus contextual BM25 −49% (to 2.9%); plus reranking −67% (to 1.9%). Setup: retrieve top 150, rerank to top 20 (5, 10 and 20 were tested). Cohere was the reranker tested — [Anthropic, Contextual Retrieval](https://www.anthropic.com/news/contextual-retrieval)
- Reranker scores on top-100 candidates from Qwen3-Embedding-0.6B (MMTEB-R / MTEB-Code / MLDR):

  | Reranker | Params | MMTEB-R | MTEB-Code | MLDR |
  |---|---|---|---|---|
  | Qwen3-Reranker-0.6B | 0.6B | 66.36 | 73.42 | 67.28 |
  | Qwen3-Reranker-4B | 4B | 72.74 | 81.20 | 69.97 |
  | Qwen3-Reranker-8B | 8B | 72.94 | 81.22 | 70.19 |
  | bge-reranker-v2-m3 | 0.6B | 58.36 | 41.38 | 59.51 |
  | jina-multilingual-reranker-v2-base | 0.3B | 63.73 | 58.98 | 39.66 |
  | gte-multilingual-reranker-base | 0.3B | 59.44 | 54.18 | 66.33 |

  For reference, the embedder alone scores MMTEB-R 64.64 and MTEB-Code 75.41. Qwen3-Reranker has 32K context and an Apache-2.0 license — [Qwen3-Reranker-0.6B model card](https://huggingface.co/Qwen/Qwen3-Reranker-0.6B)
- Zep/Graphiti combines cosine search, BM25 and breadth-first graph search, then reranks with RRF, MMR, a cross-encoder (the most expensive), episode-mention frequency and node distance — [Zep paper, arXiv 2501.13956](https://arxiv.org/html/2501.13956)

### Inferences
- Recommended lexical layout: two FTS5 tables over the same message table as external content. One uses `unicode61 remove_diacritics 2` for natural language (no Porter, because the text is mixed IT/EN). One uses `trigram` for identifiers, paths, hashes, error codes and partial words; it needs queries of 3+ characters. Fuse both with the vector list in a three-way RRF.
- On these scores, bge-reranker-v2-m3 is weak on code (41.38). Qwen3-Reranker-0.6B is the better local default; 4B is worth it only on a GPU.
- On MTEB-Code, Qwen3-Reranker-0.6B (73.42) scores below the embedder alone (75.41). So reranking is not always a gain on code, and it must be measured on our own data.

### Gaps
- There is no published measurement of FTS5 trigram index size relative to text size; only the email figures for unicode61/`detail` exist.
- No source gives reranker latency on CPU for Qwen3-Reranker-0.6B; this must be measured locally.
- sqlite-vss status: the only statement found is "successor" in the sqlite-vec README. DuckDB VSS and LanceDB were not researched in depth: no primary-source numbers were gathered, so this is a gap.

## 2. Local embedding models for Italian and code (2025-2026)

### Takeaway
Qwen3-Embedding-0.6B (Apache-2.0, 32K context, MRL down to 32 dims, on Ollama at 639 MB) is the strongest small open multilingual model on MMTEB. EmbeddingGemma-300m is the lightest good option and degrades little under Matryoshka truncation and int4/int8 QAT. bge-m3 (MIT, 8192 tokens, dense + sparse + ColBERT) still leads MIRACL among the older models. jina v4 is not suitable for unrestricted use because of its license.

### Cited Findings
- Qwen3-Embedding: 0.6B / 4B / 8B with dims 1024 / 2560 / 4096. MRL lets the output dims be set from 32 upward. Context is 32K, 100+ languages including programming languages, license Apache-2.0, paper of June 2025. It is instruction-aware: queries use `Instruct: {task}\nQuery:{query}` and documents have no instruction. Instructions give "1% to 5%", and English instructions are recommended — [Qwen3-Embedding-0.6B model card](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B)
- MTEB Multilingual mean (task): Qwen3-Emb-0.6B 64.33, 4B 69.45, 8B 70.58; multilingual-e5-large-instruct 63.22; BGE-M3 59.56; Gemini Embedding 68.37. MTEB Eng v2: 0.6B 70.70, 4B 74.60, 8B 75.22 — [Qwen3-Embedding-0.6B model card](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B)
- Ollama `qwen3-embedding` tags: 0.6b = 639 MB (32K), 4b = 2.5 GB, 8b = 4.7 GB (`latest`); REST `POST http://localhost:11434/api/embed` with `model` and `input`. The page does not state the quantization of each tag. The README says 32K context for 8B while the tag table says 40K, an unexplained inconsistency — [Ollama qwen3-embedding](https://ollama.com/library/qwen3-embedding)
- EmbeddingGemma-300m: 768 dims, MRL to 512/256/128, 2048-token context, 100+ languages, Gemma license (gated), paper of September 2025. It does not support float16 activations (use fp32 or bf16) — [EmbeddingGemma model card](https://huggingface.co/google/embeddinggemma-300m)
- EmbeddingGemma scores by dims (768 / 512 / 256 / 128). MTEB Multilingual v2: 61.15 / 60.71 / 59.68 / 58.23. MTEB Code v1: 68.76 / 68.48 / 66.74 / 62.96. With QAT at 768d, Q4_0 scores 60.62 multilingual and 67.99 code; Q8_0 scores 60.93 and 68.70 — [EmbeddingGemma model card](https://huggingface.co/google/embeddinggemma-300m)
- bge-m3: 1024 dims, 8192 tokens, three modes (dense, sparse lexical weights, multi-vector ColBERT). The example hybrid weights are [0.4, 0.2, 0.4], shown in code but not as an official recommendation. License MIT; ONNX is listed among its formats — [bge-m3 model card](https://huggingface.co/BAAI/bge-m3)
- nomic-embed-text-v2-moe: 475M total / 305M active parameters (MoE), about 100 languages, 768 dims reducible to 256. The card's MIRACL table: Nomic v2 65.80, Arctic Embed v2 L 66.00, mE5 Large 66.50, BGE-M3 69.20; BEIR 52.86 — [nomic-embed-text-v2-moe model card](https://huggingface.co/nomic-ai/nomic-embed-text-v2-moe). The Apache-2.0 license comes from an aggregator page, not the card — [promptlayer](https://www.promptlayer.com/models/nomic-embed-text-v2-moe)
- jina-embeddings-v4: 4B parameters, based on Qwen2.5-VL-3B. It was first released as cc-by-nc-4.0 "due to an error"; the stated correct license is the Qwen Research License. Dense 2048 dims (MRL 128 to 2048), multi-vector at 128 dims, 32K context, task adapters for retrieval, text-matching and code, 30+ languages — [jina-embeddings-v4 model card](https://huggingface.co/jinaai/jina-embeddings-v4)
- Quantization, measured on mxbai-embed-large-v1. Binary keeps about 92.5% of retrieval performance without rescoring and 96.45% with fp32 rescoring; it is 32x smaller and about 25x faster. Int8 keeps 97% without rescoring and about 99% with rescoring; it is 4x smaller and about 3.7x faster. A 41M-text demo used a 5.2 GB binary index plus 47.5 GB of int8 on disk (rescore top 40 to top 10), against about 200 GB in fp32 — [Hugging Face, Embedding Quantization](https://huggingface.co/blog/embedding-quantization)

### Inferences
- Default pick: Qwen3-Embedding-0.6B through Ollama (already in the stack), with MRL to 512 or 256 dims and int8 or binary in sqlite-vec plus rescoring. Fallback for low RAM or CPU: EmbeddingGemma-300m at 256d, which costs about 1.5 points of multilingual score according to its card. bge-m3 is interesting when one model should give dense and sparse output together, but its MMTEB mean is lower.
- The embedding model has to be versioned per vector (model id + dims) so that re-embedding can run as a background migration.

### Gaps
- No official MMTEB Italian-only subset scores were collected; the scores above are multilingual means.
- No primary source on CPU throughput (tokens/s) for these models on a consumer Windows PC; it must be measured.
- ONNX Runtime from .NET: bge-m3 lists ONNX, but no official .NET end-to-end sample for Qwen3-Embedding ONNX was found. multilingual-e5 and jina v3 model cards were not fetched.

## 3. Chunking conversations, contextual retrieval, late chunking, exact citation

### Takeaway
Anthropic's contextual retrieval (a 50-100 token LLM-written context prepended to each chunk before embedding and BM25) is the best-documented gain, at about $1.02 per million document tokens with prompt caching. Late chunking gives smaller, uneven gains and needs a long-context embedder. For conversations, the natural unit is the message or turn, keyed by a stable message id so that citations stay exact.

### Cited Findings
- Contextual Retrieval: an LLM generates 50-100 tokens of chunk-specific context, which is prepended before both embedding and BM25 indexing. With prompt caching the one-time cost is $1.02 per million document tokens (assuming 800-token chunks, 8k-token documents and 50-token instructions). Advice: chunks of a few hundred tokens; consider custom contextualizer prompts (e.g. with a glossary); knowledge bases under 200k tokens can skip RAG and go in the prompt with caching. Gemini and Voyage embeddings did best — [Anthropic, Contextual Retrieval](https://www.anthropic.com/news/contextual-retrieval)
- Late chunking embeds the whole long text with a long-context model and splits just before mean pooling; it needs no training — [arXiv 2409.04701](https://arxiv.org/abs/2409.04701)
- Late chunking gains, nDCG@10 naive to late, fixed 256-token chunks:

  | Dataset | jina-v3 | jina-v2-small | nomic-v1 |
  |---|---|---|---|
  | SciFact | 71.8 to 73.2 | — | 70.7 to 70.6 (flat) |
  | NFCorpus | 35.6 to 36.7 | 23.5 to 30.0 | — |
  | TREC-COVID | 73.0 to 77.2 | — | — |
  | FiQA | 46.3 to 47.6 | — | — |

  Gains are largest with small chunks. There is no gain on needle-style tasks, overlap showed no clear benefit, and bge-m3 was not tested — [arXiv 2409.04701v3](https://arxiv.org/html/2409.04701v3)
- LongMemEval: fact-augmented key expansion (indexing extracted facts alongside the session or round) improves recall@k by 9.4% and QA accuracy by 5.4%. Commercial systems and long-context LLMs lose 30-60% accuracy compared with oracle retrieval. The benchmark has 500 questions in 5 abilities: information extraction, multi-session reasoning, temporal reasoning, knowledge updates, abstention — [LongMemEval, arXiv 2410.10813](https://arxiv.org/pdf/2410.10813)

### Inferences
- Index unit: one row per message, with id, conversation_id, turn_index, role, timestamp and source path. The vector unit is a turn or a short window (user + assistant, split at a few hundred tokens), and each window stores the message ids it spans. Search hits always resolve to message ids, which gives exact citations and the ability to "open the source".
- Contextual prefixes are cheap enough to generate locally with Ollama or with Claude using caching. The prefix should state the date, project or task and topic, so that BM25 can match "decision about X" even when the message text only says "ok, go with option 2".
- Fact or decision extraction (LongMemEval's key expansion) belongs as a second index layer that points back to message ids.

### Gaps
- No primary measurement of contextual retrieval specifically on chat transcripts, nor with local embedders; Anthropic's numbers are on codebases, fiction, ArXiv and similar.
- No head-to-head of per-message vs per-turn vs sliding window on conversational data was found.

## 4. Temporal and structured queries, knowledge graphs, agentic search, MCP

### Takeaway
Time is the hardest kind of question. LongMemEval shows that timestamping memories and letting a strong LLM turn "last Tuesday" into a date range raises temporal recall by 6.8-11.3%, but an 8B model does this poorly. Zep's bi-temporal graph beat full context with 115k tokens using only 1.6k tokens and about 90% less latency. Coding agents (Claude Code) found iterative agentic grep and read better than one-shot vector RAG, though that evidence is secondary.

### Cited Findings
- LongMemEval time-aware indexing: each value is tagged with event dates, and an LLM infers a time range from the query to filter candidates. This raises recall on temporal questions by 6.8% to 11.3% with a strong LLM; Llama 3.1 8B often hallucinated or missed temporal cues — [LongMemEval, arXiv 2410.10813](https://arxiv.org/pdf/2410.10813)
- Zep/Graphiti bi-temporal model: timeline T (when facts held, `t_valid` and `t_invalid`) and timeline T′ (ingestion, `t'_created` and `t'_expired`). An LLM detects contradictions with semantically related edges and sets the older edge's `t_invalid` to the new edge's `t_valid` — [Zep paper](https://arxiv.org/html/2501.13956)
- Zep on LongMemEval:

  | Model | Full context | Zep | Latency | Context tokens |
  |---|---|---|---|---|
  | gpt-4o | 60.2% | 71.2% | 28.9 s to 2.58 s | 115k to 1.6k |
  | gpt-4o-mini | 55.4% | 63.8% | 31.3 s to 3.20 s | 115k to 1.6k |

  Temporal reasoning (gpt-4o) went from 45.1% to 62.4% and multi-session from 44.3% to 57.9%. Knowledge-update with gpt-4o-mini dropped from 76.9% to 74.4%. On DMR, Zep scored 94.8% against 93.4% for MemGPT — [Zep paper](https://arxiv.org/html/2501.13956); [arXiv abstract](https://arxiv.org/abs/2501.13956)
- Secondary reports say Boris Cherny stated that early Claude Code used RAG with a local vector DB and that agentic search (grep, glob, read in a loop) "generally performed better", citing accuracy, simplicity and security (the index is "a liability"). These are blog summaries, not Anthropic docs, and the dates and figures in them are unverified — [smartscope.blog](https://smartscope.blog/en/ai-development/practices/rag-debate-agentic-search-code-exploration/); [yage.ai](https://yage.ai/share/why-coding-agents-still-use-grep-en-20260327.html); [AI Engineer Europe 2026 talk](https://www.ai.engineer/talks/UM6sFg_jdlE-rag-is-dead-right-kuba-rogut)

### Inferences
- Design proposal: hybrid search should be exposed as tools (e.g. MCP) for agentic use, not as one-shot RAG: `search(query, from, to, conversation?, role?, kind?)`, `open(message_id, ±n context)`, `list_decisions(topic, from, to)`. Claude in the cloud, or a strong local model, issues several searches, reads the sources and cites message ids. One-shot RAG stays as the fast path for a small local model.
- Relative dates ("last Tuesday") should be resolved deterministically in code (an Italian and English date parser, with the conversation's own timestamp as the anchor) rather than by an 8B model, given the LongMemEval finding about small-model time ranges. The result is then a SQL `WHERE ts BETWEEN` filter that FTS5 and sqlite-vec both respect (vec0 metadata or partition columns).
- Decisions and facts: a bi-temporal `facts` table (`valid_from`, `valid_to`, `recorded_at`, `superseded_by`, `source_message_ids`) gives most of Zep's benefit without a graph DB. Entity links can be a simple `entity` ↔ `message` join table.

### Gaps
- No primary Anthropic source on the Claude Code agentic search decision was fetched; it stays secondary.
- No benchmark directly compares agentic multi-search with one-shot hybrid RAG on long-term chat memory.
- MCP memory-server designs (e.g. the reference "memory" server) were not researched.

## 5. .NET ecosystem

### Takeaway
Microsoft.Extensions.VectorData (MEVD) is the abstraction to use; its SQLite connector wraps sqlite-vec but is preview and does not support hybrid or full-text search. A custom FTS5 + vec0 SQL layer over Microsoft.Data.Sqlite (`LoadExtension`) is therefore needed for hybrid search. Kernel Memory is archived.

### Cited Findings
- MEVD (`Microsoft.Extensions.VectorData.Abstractions`) is a unified vector-store API for .NET 9+; providers come as packages, e.g. `CommunityToolkit.VectorData.InMemory` — [Microsoft Learn, Use vector stores](https://learn.microsoft.com/dotnet/ai/vector-stores/how-to/use-vector-stores)
- SQLite Vector Store connector:
  - Status: package `CommunityToolkit.VectorData.SqliteVec` (prerelease), in preview.
  - Loading: sqlite-vec loads automatically, and an `IEmbeddingGenerator` in DI is used automatically.
  - Distances: cosine (default), Manhattan, Euclidean.
  - Filters: LINQ comparisons, `&&` / `||` / `!`, `Contains` over a captured array.
  - Limits: `IsFullTextIndexed` No, `HybridSearch` No, index types N/A.
  - Storage: vectors live in a `vec_<collection>` vec0 table.
  - Older docs list `Microsoft.SemanticKernel.Connectors.Sqlite` v1.45.0-preview.

  — [Microsoft Learn, SQLite connector](https://learn.microsoft.com/semantic-kernel/concepts/vector-store-connectors/out-of-the-box-connectors/sqlite-connector); [SqliteVectorStore API](https://learn.microsoft.com/dotnet/api/microsoft.semantickernel.connectors.sqlite.sqlitevectorstore?view=semantic-kernel-dotnet)
- Microsoft.Data.Sqlite (Core v10.0.0) has `EnableExtensions(bool)` and `LoadExtension(file, proc)`, and the extension stays loaded across close and reopen. SQLite calls the OS loader directly, so on Windows the DLL must be on `PATH`, or found as in Microsoft's sample that locates the runtime binary inside a NuGet package. Async methods run synchronously; WAL is recommended; connection objects are not thread-safe (open one per operation; pooling makes this cheap) — [Microsoft Learn, SQLite extensions](https://learn.microsoft.com/dotnet/standard/data/sqlite/extensions); [LoadExtension API](https://learn.microsoft.com/dotnet/api/microsoft.data.sqlite.sqliteconnection.loadextension?view=msdata-sqlite-10.0.0); [Async limitations](https://learn.microsoft.com/dotnet/standard/data/sqlite/async); [Database errors](https://learn.microsoft.com/dotnet/standard/data/sqlite/database-errors)
- Kernel Memory: the GitHub repo is labeled an archived research project with no support, and NuGet packages are marked deprecated / no longer maintained — [microsoft/kernel-memory](https://github.com/microsoft/kernel-memory); [NuGet](https://nuget.org/packages/Microsoft.KernelMemory.AI.AzureOpenAI/0.95.241216.2)
- sqlite-vec has no official .NET binding (it lists Python, Node, Ruby, Go and Rust) — [sqlite-vec GitHub](https://github.com/asg017/sqlite-vec)

### Inferences
- Use `IEmbeddingGenerator<string, Embedding<float>>` (Microsoft.Extensions.AI) as the seam: Ollama or an ONNX embedder behind it. Write the hybrid query (FTS5 + vec0 + RRF in one SQL statement or in C#) directly on Microsoft.Data.Sqlite, because the MEVD SQLite connector cannot do hybrid or full-text search. Ship `vec0.dll` with the app and load it by absolute path.

### Gaps
- No source confirms that Microsoft named a successor to Kernel Memory.
- The exact current version of `CommunityToolkit.VectorData.SqliteVec` and of sqlite-vec was not found; the sqlite-vec README shows no version.

## 6. Scale: index size and latency for about 1-10 GB of transcripts

### Takeaway
Brute-force sqlite-vec takes roughly 0.1-0.7 s per query at 1M vectors (third-party numbers that vary), so 10 GB of text (millions of chunks) needs smaller vectors (MRL + binary/int8 with rescoring), date/partition prefiltering, or FTS-first candidate generation. FTS5 is compact: about 45% of the source text with `detail=full` on email.

### Cited Findings
- sqlite-vec exact scan: about 2.5 QPS (395 ms/query) at 1M×512 and about 10 QPS at 1M×128; called a good baseline below about 50k vectors — [Go forum benchmark, 2026](https://forum.golangbridge.org/t/benchmarking-a-pure-go-vector-index-against-hnswlib-and-sqlite-vec-every-number-i-got-wrong-first/42173)
- 100k×384 fp32, full scan 67.84 ms on an Apple M1 Pro — [Marco Bambini, State of Vector Search in SQLite](https://marcobambini.substack.com/p/the-state-of-vector-search-in-sqlite)
- Conflicting anecdotal figure: "~50 ms at 1M vectors" (768d), with no method given; treat as unreliable — [DEV Community](https://dev.to/hypernexus/sqlite-vector-search-the-dependency-free-ai-memory-stack-that-outperforms-pinecone-5d27)
- FTS5: 1636 MiB of email gave 743 / 340 / 134 MiB indexes with detail full / column / none — [SQLite FTS5](https://sqlite.org/fts5.html)
- Binary quantization is 32x smaller and about 25x faster with about 96% of performance after rescoring; int8 is 4x smaller with about 99% — [Hugging Face, Embedding Quantization](https://huggingface.co/blog/embedding-quantization)

### Inferences
- Order-of-magnitude estimate (my arithmetic, not from a source; about 4 characters per token assumed):
  - Volume: 10 GB of text is about 2.5B tokens, or about 10M chunks of 256 tokens.
  - fp32 at 1024 dims: about 40 GB. int8 at 512 dims: about 5 GB. Binary at 1024 dims: about 1.3 GB.
  - FTS5 unicode61 full: about 4.5 GB (scaled from the email ratio). The trigram index will be larger: no number found.
  - So at 10 GB: binary vectors + int8 rescore, partition by year or month (vec0 partition key), and hard date filters. At 1 GB (about 1M chunks), plain int8 brute force is likely acceptable (hundreds of ms).
- Not everything needs embedding: logs and tool output can be FTS/trigram-only, with only human and assistant prose embedded, which cuts vector volume a lot.

### Gaps
- No primary benchmark of sqlite-vec ANN (DiskANN/IVF files in the repo) or of its binary-vector scan speed at 1-10M rows.
- No measured local embedding throughput for backfilling 1-10 GB on the target PC; backfill time is unknown and must be measured.
- DuckDB VSS (HNSW) and LanceDB were not benchmarked here; no primary numbers were collected.
