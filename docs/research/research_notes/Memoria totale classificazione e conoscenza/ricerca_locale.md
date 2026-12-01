# Local search over a huge personal archive (Ryzhuk.Assistant, one Windows PC, ~6 GB free RAM)

Research date: 2026-10-31. Scope: engines usable from .NET 10 on Windows, multilingual (Italian) embeddings, local rerankers and late interaction, faceted/temporal tiering, incremental indexing, structured-event queries with a small LLM, evaluation. Every fact has a URL. "Inferences" are my own reasoning or arithmetic, not sourced claims. Scale assumed in the inferences: about 30M searchable chunks or events.

## 1. Engines usable from .NET 10 on Windows (FTS5, sqlite-vec, DuckDB, Tantivy vs Lucene.NET, LanceDB, Qdrant, USearch, FAISS/HNSW)

### Takeaway
SQLite FTS5 is still the right lexical core. Size it with `detail=` and use contentless or external-content tables. The vector side has no mature in-SQLite ANN index yet. sqlite-vec is pre-v1, and its ANN indexes (DiskANN, IVF) exist only in 0.1.10 alpha builds. DuckDB VSS is experimental and its index must fit in RAM. The sound .NET options for vectors at tens of millions are an external ANN library (USearch, with a NuGet package and a memory-mapped view-from-disk) or LanceDB (disk-native, but its C# SDK is a community package). Use either alongside SQLite as the system of record.

### Cited Findings
**SQLite FTS5**
- `detail` option sizes, measured on about 1636 MiB of email: `full` 743 MiB, `column` 340 MiB, `none` 134 MiB. `column` loses phrase and NEAR queries. `none` also loses column filters. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- Trigram tokenizer options:
  - `case_sensitive` defaults to 0. `remove_diacritics` can be 1 only if `case_sensitive=0`.
  - "Substrings consisting of fewer than 3 unicode characters do not match any rows."
  - Trigram tables give indexed LIKE/GLOB "unless the remove_diacritics option is set". A pattern with no 3-character literal run falls back to a full table scan.
  - With `detail=none` or `column`, "full-text queries may not contain any tokens longer than 3 unicode characters". In practice, substring search needs `detail=full`.
  — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- `unicode61 remove_diacritics 2` correctly strips diacritics from all Latin characters. The default `1` has a known backward-compatibility bug for multi-diacritic codepoints. This matters for Italian accents. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- Contentless and external-content tables:
  - External content: "It is still the responsibility of the user to ensure that the contents of an external content FTS5 table are kept up to date". On UPDATE or DELETE, "the FTS5 table must be updated first."
  - Contentless (`content=''`) stores only the index.
  - `contentless_delete=1` (since 3.43.0) supports DELETE and INSERT OR REPLACE.
  - `contentless_unindexed=1` persists UNINDEXED columns.
  — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- Merge controls for incremental work:
  - `automerge` defaults to 4 (max 16). `crisismerge` defaults to 16. `usermerge` defaults to 4.
  - `INSERT INTO ft(ft, rank) VALUES('merge', N)` does bounded work, about N pages, so it can run in small background slices.
  - `optimize` merges everything into one b-tree and "can take a long time".
  - `deletemerge` (contentless-delete) defaults to 10.
  - `pgsz` defaults to 4050.
  - `secure-delete` physically removes deleted entries, is slower, and makes the table unreadable by FTS5 versions before 3.42.0.
  — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- bm25 constants are hard-coded at k1=1.2 and b=0.75. Column weights are set with `bm25(ft, w1, w2, …)` or a persistent `'rank'` config. Tokens over 32768 bytes are silently truncated. The docs give no maximum row or segment count. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)

**sqlite-vec / sqlite-vss / sqlite.org Vec1**
- sqlite-vec is "a pre-v1, so expect breaking changes!"
  - It supports float, int8 and binary vectors in `vec0` virtual tables, plus metadata, auxiliary and partition-key columns.
  - It "runs anywhere SQLite runs (Linux/MacOS/Windows…)". The README calls it "a successor to sqlite-vss".
  - It is a Mozilla Builders project with 8.2k stars.
  — [GitHub asg017/sqlite-vec](https://github.com/asg017/sqlite-vec)
- v0.1.7 added real DELETE space reclamation and distance-column constraints for KNN pagination. ANN was "coming soon". — [newreleases v0.1.7](https://newreleases.io/project/github/asg017/sqlite-vec/release/v0.1.7)
- ANN indexes landed only in the v0.1.10 alpha line: rescore, IVF (experimental, not enabled) and DiskANN, with "full docs… coming". — [v0.1.10-alpha.1](https://github.com/asg017/sqlite-vec/releases/tag/v0.1.10-alpha.1)
- A third-party tracking issue dated August 2026 says the stable release is v0.1.9 with no ANN, and ANN is still alpha-only up to 0.1.10-alpha.4. This is a secondary source. — [sample-brain issue #74](https://github.com/jannekbuengener/sample-brain/issues/74); [PyPI sqlite-vec](https://pypi.org/project/sqlite-vec/)
- The stable path in sqlite-vec is therefore brute-force KNN. That is fine for partitions of up to a few million vectors, especially binary or int8 (see section 2). It is not fine for 30M float vectors.
- sqlite-vss (the Faiss-based predecessor) is superseded by sqlite-vec. Treat it as stale.
- New in 2026: sqlite.org publishes **Vec1**, a separate ANN extension in portable C. It uses IVFADC with OPQ, supports L2 and cosine, uses AVX2/NEON, and builds on Windows with `nmake /F Makefile.msc vec1.dll`.
  - Its current version is 0.8, page updated 2026-10-01.
  - Its roadmap lists graph indexes (HNSW or DiskANN), partition keys, multithreaded queries, and types beyond float32.
  - Do not confuse it with sqlite-vec. Its maturity is unknown.
  — [sqlite.org Vec1](https://sqlite.org/vec1.html)

**DuckDB VSS**
- DuckDB VSS is "an experimental extension". HNSW is in-memory unless `SET hnsw_enable_experimental_persistence = true`, which the docs advise against for production.
  - "WAL recovery is not yet properly implemented for custom indexes", and a crash risks "data loss or corruption of the index".
  - "The index itself is not buffer managed and must be able to fit into RAM memory", and its size is not counted in `memory_limit`.
  - Only FLOAT32 vectors are supported. Deletes are only "marked" until `PRAGMA hnsw_compact_index`.
  — [DuckDB VSS docs](https://duckdb.org/docs/2.0/core_extensions/vss.html)

**Lucene.NET and Tantivy**
- Lucene.NET's latest release is 4.8.0-beta00018 (2026-06-22), still "Beta". It is a port of Java Lucene 4.8 and targets .NET 8/6, netstandard 2.0/2.1 and net462. The release page gives no stable date and no Lucene 9/10 port. — [lucenenet.apache.org beta00018](https://lucenenet.apache.org/download/version-4.8.0-beta00018.html)
- Because it is a 4.8 port, Lucene.NET lacks Lucene 9+ HNSW vector search. That is an inference from the version; the page does not say so.
- Datadog acquired Quickwit (the Tantivy maintainers) in January 2025. Quickwit said it would release major updates of Quickwit (relicensed to Apache 2.0) and Tantivy. — [Quickwit blog](https://quickwit.io/blog/quickwit-joins-datadog); [HN thread](https://news.ycombinator.com/item?id=42648043)
- I found no maintained Tantivy C#/.NET binding. A search turned up only generic binding generators (CppSharp, Bindgen.NET, uniffi-bindgen-cs). — [search result: Bindgen.NET](https://feed.nuget.org/packages/Bindgen.NET)

**LanceDB**
- The NuGet package `LanceDB` 2.5.0 (updated 2026-07-05) is published by the individual `lennylxx`, so it is community, not LanceDB Inc.
  - It wraps the official Rust crate via P/Invoke and ships native Windows x64 binaries for net8.0 and netstandard2.0.
  - Indexes: IVF-PQ/Flat/SQ/RQ, HNSW-PQ/SQ, plus BTree/Bitmap/LabelList scalar indexes.
  - It also offers FTS with stemming and stop words, hybrid search with RRF, SQL `Where` filters, and versioning and tags.
  — [nuget.org/packages/LanceDB](https://www.nuget.org/packages/LanceDB); [github lennylxx/lancedb-csharp](https://github.com/lennylxx/lancedb-csharp)
- The package claims about 100% of native Rust throughput under concurrency through the lancedb crate. This is a vendor-of-the-package claim. — [nuget.org LanceDB 2.4.1](https://www.nuget.org/packages/lancedb)
- In an informal 50k-vector RAG test, LanceDB was the on-disk outlier: p95 about 22 ms and peak RAM 1,574 MB. Treat this as informal. — [aimultiple benchmark](https://aimultiple.com/open-source-vector-databases)

**Qdrant (local)**
- Qdrant's memory experiment used 1M vectors from glove-100-angular:
  - Everything in RAM needs about 1.2 GB (~775–795 RPS).
  - With vectors on disk (mmap), 1100 MB gives 687 RPS, but 1000 MB drops to 10–25 RPS.
  - With vectors and the HNSW graph both on disk, 600 MB gives 5 RPS and 135 MB gives 0.33 RPS (3 s per query).
  - Disk IOPS dominate: at 600 MB, 63.2k IOPS gave 5 RPS and 183k IOPS gave 50 RPS, "up to 10x" with a local SSD.
  — [Qdrant: memory consumption](https://qdrant.tech/articles/memory-consumption/index.md)
- Third-party guides report Qdrant at 50M vectors reaching 41.47 QPS at 99% recall, and also "degradation beyond 10 million". These are secondary and unverified. — [firecrawl guide](https://www.firecrawl.dev/blog/best-vector-databases); [encore guide](https://encore.dev/articles/best-vector-databases)

**USearch**
- USearch version 2.26.6 has the NuGet package `Cloud.Unum.USearch`.
  - It supports f32, f16, bf16, i8 (cosine-like metrics, scaled to [-127,127]) and b1 (Hamming/Jaccard).
  - It can "view large indexes from disk without loading into RAM" (memory-mapped).
  - Add, search and remove are supported in every binding. Filter predicates during traversal exist in C/C++/Rust/Swift. The README has no C# column, so C# parity is unknown.
  — [GitHub unum-cloud/usearch](https://github.com/unum-cloud/usearch)
- USearch's own build-time benchmark (vs FAISS, Sapphire Rapids):
  - 100M 96-dim: FAISS 2.6 h vs USearch 0.2–0.3 h.
  - 100M 1536-dim: FAISS 5.0/4.1/3.8 h vs USearch 2.1/1.1/0.8 h (f32/f16/i8).
  - Exact search: 55.3 ms (FAISS IndexFlatL2) vs 2.54 ms.
  These are vendor numbers. — [GitHub unum-cloud/usearch](https://github.com/unum-cloud/usearch); [usearch-benchmarks](https://www.github.com/unum-cloud/usearch-benchmarks)

### Inferences
- Recommended stack for .NET 10 on Windows:
  - SQLite as the system of record, with FTS5 `unicode61 remove_diacritics 2` on prose (`detail=full` for hot, `column` or `none` for cold).
  - A separate trigram FTS5 table only for code, log, identifier and path fields, where substring search matters.
  - An external memory-mapped ANN index (USearch) keyed by SQLite rowid, rebuilt per partition.
  - This avoids depending on pre-v1 alpha ANN inside SQLite while keeping one transactional store.
- Trigram tables must use `detail=full` to query tokens longer than 3 characters. This makes them the most expensive index. I found no published ratio, but trigram postings are typically several times the text size. Restrict trigram to short fields (identifiers, paths, error codes) rather than whole messages.
- Use the FTS5 `merge` command with a small positive N as the background "incremental merge" primitive, run in idle slices. Avoid `optimize` on large hot tables. Reserve it for closing a sealed monthly or yearly partition.
- DuckDB is good as a facet and analytics engine over Parquet or SQLite exports. It is not good as the vector index here, because HNSW must fit in RAM and persistence is experimental.
- Lucene.NET is usable for BM25 and facets (it has faceting modules), but it is a 2014-era Lucene with a perpetual beta and no vector ANN. It adds little over FTS5 plus DuckDB. Tantivy is the strongest lexical engine technically, but from .NET it would need a self-made Rust FFI, which is a maintenance cost.
- Qdrant's numbers show the warning sign for this PC: when the HNSW graph does not fit in RAM, throughput collapses by about 100x. Compressed (binary or int8) vectors plus an in-RAM graph per hot partition matter more than the engine choice.

### Gaps
- No primary benchmark of FTS5 at 10M–100M rows (query latency, index size per GB, merge time) was found. It must be measured locally.
- No published trigram-index size ratio.
- The sqlite-vec DiskANN alpha has no published recall or latency numbers. Vec1 benchmark numbers are on vec1bench.html, which I did not read.
- No head-to-head of LanceDB, Qdrant and USearch at 10M vectors on the same hardware.
- I could not confirm a Tantivy 0.25 release or changelog.
- The C# feature parity of USearch (filter predicates, view mode) is not documented on the README.

## 2. Multilingual embeddings for Italian on CPU or a modest GPU

### Takeaway
On MTEB Multilingual, Qwen3-Embedding-0.6B (64.33, 32–1024 MRL dims, 32K context) beats bge-m3 (59.56) and multilingual-e5-large-instruct (63.22) at the same 0.6B size. EmbeddingGemma-300M is half the size, at 61.15 (768d) and 59.68 (256d), and its QAT int4/int8 checkpoints lose only about 0.2–0.5 points. Combining MRL truncation with binary or int8 quantization plus rescoring is what makes tens of millions of vectors fit on one PC. No authoritative Italian-only leaderboard exists yet, so a personal test set must decide.

### Cited Findings
- **Qwen3-Embedding** (paper June 5, 2025): 0.6B/4B/8B, up to 1024 dims for 0.6B, user-defined output dims 32–1024 (MRL), 32K context, 100+ languages, instruction-aware.
  - MTEB Multilingual mean (task): 0.6B 64.33, 4B 69.45, 8B 70.58.
  - Comparisons: bge-m3 59.56, multilingual-e5-large-instruct 63.22, gte-Qwen2-7B 62.51, Gemini Embedding 68.37.
  - MTEB Eng v2: 0.6B 70.70.
  — [HF Qwen3-Embedding-0.6B](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B); [arXiv 2506.05176](https://arxiv.org/pdf/2506.05176)
- **EmbeddingGemma-300M** (paper Sept 24, 2025): 0.3B, 2048-token context, 100+ languages, Gemma license.
  - MRL dims 768/512/256/128 (truncate, then re-normalize).
  - MTEB Multilingual v2 mean (task): 61.15 at 768d, 60.71 at 512d, 59.68 at 256d, 58.23 at 128d.
  - QAT checkpoints at 768d: Q4_0 60.62, Q8_0 60.93, mixed 60.69.
  - Activations do not support float16; use fp32 or bf16.
  - Task prompts are required, e.g. `task: search result | query: …` and `title: … | text: …`.
  — [HF embeddinggemma-300m](https://huggingface.co/google/embeddinggemma-300m)
- **bge-m3**: 1024 dims, 8192 tokens, 100+ languages.
  - One model gives dense, sparse (lexical weights, "no extra cost") and multi-vector (ColBERT) outputs.
  - Its example uses hybrid weights `[0.4, 0.2, 0.4]` (dense/sparse/colbert), as an example rather than a tuned value.
  - The model card has no Italian-specific notes.
  — [HF BAAI/bge-m3](https://huggingface.co/BAAI/bge-m3)
- MIRACL dev average nDCG@10 (16 languages): bge-m3 71.5, multilingual-e5-large 66.5 (1024d, 512 tokens), LaBSE not reported. The article gives no Italian-only figures. — [Sease, Understanding Embeddings in the Italian Language part 2 (2026-09)](https://sease.io/2026/09/understanding-embeddings-in-the-italian-language-part-2.html)
- multilingual-e5-large-instruct scores 65.7 MIRACL dev average nDCG@10, vs 66.5 for mE5-large. This comes from a summary of the E5 tech report (secondary). — [liner summary of mE5 report](https://liner.com/review/multilingual-e5-text-embeddings-technical-report)
- **nomic-embed-text-v2-moe**: 475M total and 305M active parameters (MoE), 768 dims with Matryoshka to 256, MIRACL 65.80. It is available in the Ollama registry. — [HF nomic-embed-text-v2-moe](https://huggingface.co/nomic-ai/nomic-embed-text-v2-moe); [Ollama registry](https://registry.ollama.ai/library/nomic-embed-text-v2-moe)
- **jina-embeddings-v3**: only the size (572M) was found in search. I found no primary MIRACL or dimension data in this pass (see Gaps). Its sibling jina-colbert-v2 is CC-BY-NC-4.0, and Jina models often carry non-commercial licenses. — [jina-colbert-v2 model page](https://jina.ai/models/jina-colbert-v2/)
- **Italian-specific evidence (weak but relevant):**
  - An MTEB(ita, v1) benchmark of 23 tasks over 7 types is proposed in mteb PR #5479. Its retrieval tasks are Belebele, JuriFindIT, Mintaka, WebFAQ, WikipediaRetrievalMultilingual and XPQA. I could not confirm it was merged. — [mteb PR #5479](https://github.com/embeddings-benchmark/mteb/pull/5479)
  - A 2026 ESG paper (English plus Italian) reports qwen3-embedding-0.6b at NDCG 0.972 on Italian, "competitive" among open models. This is from a search snippet; I did not read it in full. — [arXiv 2609.15434](https://arxiv.org/pdf/2609.15434)
  - A synthetic Italian RAG benchmark found mE5-L about equal to Google Embeddings 2. In its setting, BGE-M3 (nDCG 0.238) trailed even English E5-large (0.262), and the authors caution against generalizing. This is also from a snippet. — [arXiv 2605.23618](https://arxiv.org/html/2605.23618v1)
- **Quantization** (HF, mxbai-embed-large-v1, MTEB retrieval):
  - Binary cuts memory 32x and keeps about 92.5% of retrieval performance without rescoring, about 96% with rescoring.
  - Int8 keeps 97% without rescoring and about 99% with a rescore multiplier of 4–5.
  - Exact-search speedup is about 3.66x for int8 and 24.76x for binary (range 15–45.8x).
  - 250M×1024d embeddings take 953.67 GB in fp32, 238.41 GB in int8 and 29.80 GB in binary.
  - A 41M-document Wikipedia demo used a 5.2 GB binary index in RAM plus a 47.5 GB int8 index on disk for rescoring.
  — [HF blog: embedding quantization](https://huggingface.co/blog/embedding-quantization)

### Inferences
- Storage arithmetic for 30M chunks:
  | Precision | 1024d | 256d |
  |---|---|---|
  | fp32 | ≈123 GB | — |
  | int8 | ≈30.7 GB | ≈7.7 GB |
  | binary | ≈3.8 GB | ≈0.96 GB |

  The 6 GB RAM budget therefore points to the HF pattern: a binary index in RAM (or memory-mapped) for candidate generation, then int8 vectors on disk for rescoring the top 4–5× k.
- Candidate default: Qwen3-Embedding-0.6B (best multilingual score in the 0.6B class, long context for logs, instruction prompts for "query vs document"), stored at 512 or 256 MRL dims.
- Fallback for CPU-only throughput: EmbeddingGemma-300M Q8 at 256d. It is roughly half the compute, but its 2048-token limit means chunking long logs.
- bge-m3 remains attractive only if its sparse and ColBERT heads are actually used. Its dense score is the weakest of the three on MMTEB.
- The model choice must be validated on the owner's own Italian queries (section 7). The public Italian evidence is thin and partly contradictory.
- Note that Ollama is the local runtime in this project. I did not verify which of these embedding models Ollama serves officially; nomic-v2-moe is confirmed in its registry.

### Gaps
- No primary CPU throughput numbers (chunks/s on a laptop CPU) for Qwen3-Embedding-0.6B, EmbeddingGemma or bge-m3 were found. They must be measured.
- No official per-language (Italian) MMTEB breakdown was extracted.
- I did not obtain jina-embeddings-v3 dims, MRL and MIRACL data from a primary source, nor multilingual-e5 throughput.
- Ollama availability and quantization of qwen3-embedding and embeddinggemma are unverified.

## 3. Local rerankers and late interaction

### Takeaway
Qwen3-Reranker-0.6B is the best small multilingual cross-encoder on published numbers (MMTEB-R 66.36 vs bge-reranker-v2-m3 58.36, MLDR 67.28 vs 59.51). Reranker cost is linear in candidates × length, so rerank only the top 20–50 fused results. Late interaction is a strong middle tier: answerai-colbert-small has 33M parameters and 96 dims per token but is English-only; jina-colbert-v2 is multilingual but non-commercial. It is best used as a reranker over fused candidates, not as a full PLAID index over 30M chunks.

### Cited Findings
- **Qwen3-Reranker** (0.6B/4B/8B, 32K context): scores come from "yes"/"no" next-token logits, yes/(yes+no). The benchmarks rerank the top-100 from Qwen3-Embedding-0.6B.

  | Model | MTEB-R | MMTEB-R | MLDR | MTEB-Code |
  |---|---|---|---|---|
  | Qwen3-Reranker-0.6B | 65.80 | 66.36 | 67.28 | 73.42 |
  | BGE-reranker-v2-m3 | 57.03 | 58.36 | 59.51 | 41.38 |
  | jina-multilingual-reranker-v2-base (0.3B) | 58.22 | 63.73 | 39.66 | — |
  | gte-multilingual-reranker-base | 59.51 | 59.44 | — | — |
  | Qwen3-Reranker-4B | 69.76 | 72.74 | — | — |
  | Qwen3-Reranker-8B | 69.02 | 72.94 | — | — |

  BGE-reranker-v2-m3 scored *below* the first-stage Qwen3-Embedding-0.6B on MMTEB-R (58.36 vs 64.64). — [HF Qwen3-Reranker-0.6B](https://huggingface.co/Qwen/Qwen3-Reranker-0.6B)
- bge-reranker-v2-m3 latency:
  - An int8 ONNX build of bge-reranker-v2-m3 is 569 MB vs 2.27 GB fp32. Its author gives only a ≤500 ms P50 *target*, not a measurement.
  - A bge-m3 ONNX export found dynamic int8 degraded quality (cosine 0.985, reranker top-1 overlap 0.625), so its author shipped fp32 only.
  - bge-m3 fp32 ONNX embedding took about 857 ms vs 1091 ms for FlagEmbedding (hardware unstated).
  — [HF Sophia-AI/bge-m3-onnx](https://huggingface.co/Sophia-AI/bge-m3-onnx); [HF onebrain-rerank-v1](https://huggingface.co/onebrain-ai/onebrain-rerank-v1)
- **answerai-colbert-small-v1**: 33M parameters, 96 dims per token, English only.
  - BEIR average 53.79 vs bge-small-en 51.68, bge-base-en 53.25 (3.3x larger) and ColBERTv2.0 50.02.
  - It works as a reranker ("vastly outperforms cross-encoders its size") or as a first-stage retriever with RAGatouille or Stanford ColBERT (`nbits=2`).
  — [HF answerai-colbert-small-v1](https://huggingface.co/answerdotai/answerai-colbert-small-v1)
- **jina-colbert-v2**: 560M parameters (XLM-RoBERTa), 8K input, trained on 89 languages.
  - 128/96/64 dims per token; 64 costs about 1.5% and halves storage.
  - BEIR (14 English tasks) 0.521 vs ColBERTv2 0.489. It beats BM25 on every MIRACL language.
  - License is CC-BY-NC-4.0.
  — [Jina news](https://jina.ai/news/jina-colbert-v2-multilingual-late-interaction-retriever-for-embedding-and-reranking/); [Jina model page](https://jina.ai/models/jina-colbert-v2/)
- bge-m3 also emits ColBERT multi-vectors from the same forward pass as dense and sparse. — [HF BAAI/bge-m3](https://huggingface.co/BAAI/bge-m3)

### Inferences
- Pipeline suggestion:
  1. BM25 (FTS5) top-200 plus a binary ANN top-200 rescored with int8.
  2. RRF fusion (k=60, as already designed).
  3. Rerank the top-30–50 with Qwen3-Reranker-0.6B, done lazily and only for panel or "deep" tool queries.
  4. Use a fast mode with no reranker for interactive typing.
- Qwen3-Reranker is a causal LM, so it can run under Ollama or llama.cpp with logit access. Check that the runtime exposes yes/no logits.
- Late interaction over 30M chunks would multiply storage by tokens per chunk: about 100–300 vectors × 64–128 dims each, even at 2-bit PLAID. Use ColBERT as a reranker (bge-m3's own multi-vector output) rather than as a full index. I found no Italian-capable, permissive, small ColBERT model.

### Gaps
- No measured CPU latency per query-document pair was found for Qwen3-Reranker-0.6B or bge-reranker-v2-m3. Benchmark locally (warm session, fixed threads, 30/50/100 candidates, 256/512 tokens).
- No PLAID index-size or latency numbers were collected in this pass.
- No Italian-only reranker evaluation was found.

## 4. Faceted and temporal search UX plus backend (facet counts, date indexes, monthly partitions, hot/warm/cold tiers)

### Takeaway
Little primary 2025–2026 material is specific to personal archives. The design follows from the engine limits above: partition by time (monthly files or tables), keep the hot months at full fidelity, and seal older partitions into compact indexes. Compact means FTS5 `detail=column` or `none` (2.2–5.5x smaller) plus binary or low-dimension vectors, rescored from disk. Precompute facet counts per sealed partition.

### Cited Findings
- FTS5 `detail` sizes are 743 MiB (full), 340 MiB (column) and 134 MiB (none) for 1636 MiB of text. `none` gives up phrase, NEAR and column-filter queries. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- `optimize` merges an index into a single b-tree and is slow. `merge` with -N, then N, can split the work. Both suit a one-time "seal partition" step. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- sqlite-vec `vec0` supports partition-key columns, which limit KNN to one partition (for example a month), plus metadata columns for filtering. — [GitHub asg017/sqlite-vec](https://github.com/asg017/sqlite-vec)
- MRL lets old data keep shorter vectors: EmbeddingGemma 128d keeps 58.23 vs 61.15 at 768d. Binary keeps about 92.5–96% of retrieval quality at 1/32 the size. — [HF embeddinggemma-300m](https://huggingface.co/google/embeddinggemma-300m); [HF blog: embedding quantization](https://huggingface.co/blog/embedding-quantization)
- Memory-mapped indexes trade RAM for disk IOPS. Qdrant at 1M vectors falls from about 760 to 5–50 RPS when the graph leaves RAM, depending on SSD IOPS. USearch can "view" an index from disk without loading it. — [Qdrant memory article](https://qdrant.tech/articles/memory-consumption/index.md); [USearch](https://github.com/unum-cloud/usearch)
- LanceDB C# offers BTree, Bitmap and LabelList scalar indexes for filter and facet fields, plus versioning. — [nuget LanceDB](https://www.nuget.org/packages/LanceDB)

### Inferences
- Tiers:
  - **Hot** (current and previous month): FTS5 `detail=full`, plus a trigram table on short fields, plus an in-RAM HNSW at int8 or 512d.
  - **Warm** (this year): FTS5 `detail=column`, plus a binary-in-RAM and int8-on-disk vector index per month.
  - **Cold** (older years): FTS5 `detail=none` (or `column`), plus 256d binary vectors only, memory-mapped. Rescore lazily from int8 or re-embed on demand.
  - Old years should be searched with compact indexes, because a year-filtered or "all time" query fans out to many cold partitions. Each must cost little RAM.
- Query planner: parse the date filter first and route only to matching partitions. "All time" queries run hot to cold and stop early when enough high-scoring hits exist (the panel can show "searching older years…").
- Facets: store per-partition aggregate tables (source, type, person, tool, project, day) written when a partition is sealed. Maintain the hot partition incrementally with triggers or in the indexer. Use DuckDB for ad-hoc facet analytics over sealed partitions, with no vectors needed.
- Date-range index: a plain B-tree on `(ts)` or `(partition, ts)` in SQLite is enough. Monthly partitions also make re-indexing, backup and model migration resumable unit by unit.

### Gaps
- No primary benchmark of multi-partition fan-out latency in SQLite (ATTACH limits, many small FTS tables vs one big one).
- No published UX study of faceted search in personal archives was found in this pass. The SQLite default `SQLITE_MAX_ATTACHED` (10, up to 125 when compiled in) was not verified here.

## 5. Incremental, always-up-to-date indexing (CDC, idempotent re-index, versioned rebuilds, background scheduling under RAM limits)

### Takeaway
Treat the append-only event log as the source of truth and every index as a derived, rebuildable projection. Each projection keeps a high-water mark (last indexed rowid or sequence), writes idempotently keyed by event id plus content hash, and is versioned by `(index_kind, model_id, dims, quantization)` so a model change builds a new index side by side. FTS5 and the vector libraries give the needed primitives: bounded `merge`, contentless-delete, and sqlite-vec DELETE reclamation.

### Cited Findings
- External-content FTS5 is kept in sync by the application; on update or delete, update the FTS table first. `rebuild` regenerates the full index from the content table, but is not available for contentless tables. `integrity-check` compares against external content when rank=1. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- `contentless_delete=1` supports DELETE and INSERT OR REPLACE, which fits idempotent upserts keyed by rowid. `deletemerge` controls when tombstones trigger merges. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- `'merge', N` does about N pages of work per call, so it can be throttled. `automerge` and `crisismerge` bound the segment count. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- sqlite-vec v0.1.7 made DELETE reclaim space. — [newreleases v0.1.7](https://newreleases.io/project/github/asg017/sqlite-vec/release/v0.1.7)
- DuckDB HNSW deletes are only marked until `hnsw_compact_index`, and there is no WAL recovery for the index. — [DuckDB VSS](https://duckdb.org/docs/2.0/core_extensions/vss.html)
- USearch supports add, remove and on-the-fly deletions in all bindings. — [USearch](https://github.com/unum-cloud/usearch)
- LanceDB supports table versioning and tags, which help atomic swaps of rebuilt indexes. — [nuget LanceDB](https://www.nuget.org/packages/LanceDB)

### Inferences
- CDC design: `index_cursor(projection, partition, last_seq)` tables. The indexer reads `WHERE seq > last_seq ORDER BY seq LIMIT batch`, writes FTS and vectors in one transaction with the cursor update for SQLite projections, and stays at-least-once plus idempotent for external ANN files. On restart, reconcile with a cheap count or max(seq) check per partition.
- Model change: create a `vec_index_v{n}` per partition, backfill newest-first during idle time, and serve queries from v{n-1} until v{n} covers a partition (a per-partition flag). Then retire the old index. Keep the int8 or float vectors of the active model only, re-derivable from the text.
- Scheduling under 6 GB:
  - Run one embedding worker at a time with a fixed batch size and a RAM gate (pause when free RAM is under the threshold; the project already has a RAM-wait gate).
  - Run FTS merges in short slices.
  - Seal and optimize a partition once at month close.
  - Run model backfill at low priority with resumable cursors.
- Do not use DuckDB HNSW as a live index, because a crash may corrupt it.

### Gaps
- No primary source measured embedding backfill time for tens of millions of chunks on consumer CPU or GPU. It must be estimated from local throughput tests.

## 6. Structured events (logs, tool calls) vs prose; query languages; safe structured queries from a small local LLM

### Takeaway
Structured events should be searched by typed fields (time, source, tool, status, exit code, project, person) with exact filters, plus FTS on message bodies and trigram on identifiers and paths. Prose should go through hybrid semantic search. A small KQL/Lucene-like syntax for the panel, compiled to a validated AST and parameterized SQL, serves both humans and the LLM. For the LLM, Ollama's `format` JSON-schema constrained decoding guarantees the query AST's shape. Validation and allow-lists, never raw SQL, guarantee safety.

### Cited Findings
- Ollama structured outputs: pass a JSON schema to `format` to constrain output. This works from the Python and JS libraries (Pydantic or Zod) and from the REST API (December 2024 blog). — [Ollama blog: structured outputs](https://registry.ollama.ai/blog/structured-outputs)
- Practitioners still see conversational preamble and recommend parsing plus validation and temperature 0. This is a secondary blog. — [dev.to Ollama structured outputs in practice](https://dev.to/jangwook_kim_e31e7291ad98/ollama-structured-outputs-in-practice-getting-type-safe-json-from-local-llms-with-pydantic-m38); [glukhov.org](https://www.glukhov.org/post/2025/09/llm-structured-output-with-ollama-in-python-and-go/)
- FTS5's query syntax already provides column filters, phrases, NEAR, prefix and boolean operators (with `detail=full`). Trigram adds indexed LIKE/GLOB substring matching. — [sqlite.org FTS5](https://www.sqlite.org/fts5.html)
- Qwen3-Reranker is instruction-aware and scores well on MTEB-Code (73.42 for 0.6B), and Qwen3-Embedding supports instructions. This is relevant for code and log text. — [HF Qwen3-Reranker-0.6B](https://huggingface.co/Qwen/Qwen3-Reranker-0.6B); [HF Qwen3-Embedding-0.6B](https://huggingface.co/Qwen/Qwen3-Embedding-0.6B)

### Inferences
- Query language: a small grammar such as `tool:git status:fail after:2026-09-01 "merge conflict" -test`.
  - Fields come from a fixed registry with types and operators. Free text goes to hybrid search.
  - Parse it to an AST, then compile to parameterized SQL (`?` binds only) plus FTS5 MATCH strings escaped by the compiler.
  - The same AST JSON schema is the LLM tool contract.
- LLM safety:
  - Constrained decoding with a JSON schema whose enums are the field names, operators and value types.
  - Server-side validation (date bounds, max result count, allowed partitions or privacy scopes).
  - The LLM never writes SQL or FTS syntax directly.
  - Show the compiled query as chips in the panel so the human can edit it.
  - Fall back to plain free-text search if validation fails.
- FTS5 MATCH strings need escaping (wrap user terms in double quotes and double any embedded quotes) to avoid syntax errors or injection of operators. This follows from FTS5 query syntax.
- Logs and tool calls should be chunked per event, not per document, with a short "rendered" text (tool + args + status + first error line) for embeddings. Raw payloads go to FTS and trigram only.

### Gaps
- I did not verify whether Ollama's `format` uses GBNF grammars internally or whether arbitrary grammars (beyond JSON schema) are exposed. Its current API docs were not fetched.
- No benchmark was found of small local LLMs (3–8B) producing correct structured search queries (text-to-query accuracy).

## 7. Evaluation: a personal relevance test set; recall@k, nDCG and latency over time

### Takeaway
I found no single authoritative source specific to personal-archive evaluation in this pass. The established pattern (as in MTEB and the mteb Italian PR) is a fixed query set with graded judgments, scored with nDCG@10 and recall@k, rerun on every model or index change, with latency percentiles logged per tier.

### Cited Findings
- MTEB-style evaluation uses nDCG@10 as the headline retrieval metric. That metric is used in the Sease Italian study, the MIRACL averages and the HF quantization study. — [Sease part 2](https://sease.io/2026/09/understanding-embeddings-in-the-italian-language-part-2.html); [HF blog: embedding quantization](https://huggingface.co/blog/embedding-quantization)
- The proposed MTEB(ita, v1) gives an Italian public benchmark (23 tasks, 6 retrieval datasets). A full run of multilingual-e5-large took 41 minutes on one A100, so it is a feasible periodic sanity check, though not on a 6 GB CPU box. — [mteb PR #5479](https://github.com/embeddings-benchmark/mteb/pull/5479)
- Qwen3-Reranker benchmarks rerank the top-100 from a fixed first stage. This is a reproducible protocol worth copying, measuring first stage and reranker separately. — [HF Qwen3-Reranker-0.6B](https://huggingface.co/Qwen/Qwen3-Reranker-0.6B)

### Inferences
- Personal test set, about 150–300 queries:
  - Mined from real panel and assistant queries, plus clicked or used results (implicit positives).
  - Stratified into prose recall, exact identifier or log lookup, temporal ("last October…"), person or project facets, Italian/English mix, and typo or accent variants.
  - Judgments are graded 0–2 by the owner once; a local LLM proposes candidates, and the human confirms.
  - Freeze the set with versioning.
- Metrics per run:
  - recall@50 for the first stage (BM25, vector, fused), which shows what reranking can recover.
  - nDCG@10 and MRR@10 after reranking.
  - p50/p95 latency per tier and mode (fast, deep).
  - Index size and RAM.
  - Store results by date and config (model, dims, quantization, k) to chart drift as the archive grows.
- Use the test set as the gate for each change, including a model migration, binary vs int8, `detail=` per tier, and reranker on or off.

### Gaps
- No primary sources were collected on evaluation libraries (ranx, ir_measures, pytrec_eval) or on personal-search evaluation methodology in this pass.
