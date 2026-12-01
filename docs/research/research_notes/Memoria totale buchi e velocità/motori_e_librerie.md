# Search engines and .NET 10 libraries for a local personal archive (phase 2 engine choice)

Date: 2026-11-01. Author: research subagent (web research only). Scope: measured numbers and the 2025-2026 status of the engines and libraries a phase-2 design could use. Topics an earlier note already covered (FTS5 sizes and tokenizers, Lucene.NET 4.8 beta, embedding and reranker models, sqlite-vec brute force, LongMemEval, binary quantization quality) are left out on purpose.

Corpus assumed by the inferences: 5+ years at 35-80 GB/year of raw text, so about 175-400 GB. The machine is a Windows desktop with about 32 GB RAM and possibly a consumer GPU.

## Lexical engines: Tantivy, Meilisearch, Typesense, Quickwit, zoekt, ripgrep baseline

### Takeaway
Tantivy is the strongest lexical engine that is actively maintained and can be embedded (0.27.0 shipped on 2026-10-17, MIT license). It has no maintained .NET binding, so using it from C# means writing our own thin Rust cdylib with a C ABI. Meilisearch and Typesense are servers, not libraries. Typesense keeps its whole index in RAM, and that rules it out at hundreds of GB. Zoekt-style trigram indexes cost about 3.5x the corpus on disk. Ripgrep brute force is a fallback that takes minutes at this corpus size, not an interactive engine.

### Cited Findings
**Tantivy**
- Latest stable is 0.27.0 (2026-10-17). Earlier releases: 0.26.2 (2026-09-08), 0.26.1 (2026-04-21), 0.26.0 (2026-03-31) and 0.25.0 (2025-08-20). Total downloads: about 21.3M. The release cadence shows active maintenance after the Datadog deal. — [crates.io API](https://crates.io/api/v1/crates/tantivy)
- License is MIT. Listed features: BM25 ("the same as Lucene"), phrase queries, mmap directory, incremental indexing, range and faceted search, JSON fields, aggregations, configurable tokenizers, and stemming for 17 Latin-script languages. It runs on Linux, macOS and Windows. Startup time is "<10ms". — [tantivy README](https://github.com/quickwit-oss/tantivy)
- Throughput claims are informal. The README says "indexing English Wikipedia takes < 3 minutes on my desktop" (an anecdote on unspecified hardware) and "Tantivy is approximately 2x faster than Lucene" on search latency, with the caveat "Your mileage WILL vary". Both are claims made by the project itself. — [tantivy README](https://github.com/quickwit-oss/tantivy)
- Official bindings named in the README: Python (tantivy-py) and Ruby (tantiny). It says other bindings "may be less maintained". It names no C or C# binding. — [tantivy README](https://github.com/quickwit-oss/tantivy)
- A NuGet search found no Tantivy .NET package. — [web search, NuGet results](https://www.nuget.org/packages/Bindary) (only unrelated packages were returned)
- The search-benchmark-game currently compares tantivy-0.26, lucene-10.4.0 (plus a "-bp" variant), pisa-0.8.2 and iresearch-26.03.1. The corpus is English Wikipedia without stemming, with AOL queries of two or more terms. The environment is an AMD Ryzen 7 9800X3D with Rust 1.96 and OpenJDK 21. — [search-benchmark-game](https://github.com/quickwit-oss/search-benchmark-game)
- Sample tantivy-0.26 TOP_10 mean durations (units not labeled in the JSON; the README says the analysis tool prints µs): "the" 696, "+griffith +observatory" 68.5, "\"griffith observatory\"" 77.9, "griffith observatory" (union) 107.8, "+bowel +obstruction" 31.8, "\"bowel obstruction\"" 46.2. — [results.json](https://raw.githubusercontent.com/quickwit-oss/search-benchmark-game/master/results.json)

**Quickwit (Datadog acquisition)**
- Datadog announced the acquisition of Quickwit on 2025-01-09. Quickwit said it would "soon" release a new version under Apache 2.0 that would include "a relicense to Apache License 2.0 and tantivy". The team's own focus moved to building a new product with Datadog. — [Quickwit blog](https://quickwit.io/blog/quickwit-joins-datadog); [Datadog blog](https://www.datadoghq.com/blog/datadog-acquires-quickwit.md)
- The Quickwit README now states the project is Apache-2.0. The newest version named on the page is 0.8, and no current release date was visible. — [Quickwit GitHub](https://github.com/quickwit-oss/quickwit)
- Quickwit 0.9 is dated July 2024 by a third-party roadmap listing. Which release carried the relicense is unconfirmed. — [v0.9.0 release](https://github.com/quickwit-oss/quickwit/releases/tag/v0.9.0); [HN thread](https://news.ycombinator.com/item?id=42648043)

**Meilisearch**
- The Community Edition is MIT. The Enterprise Edition (sharding, S3-streaming snapshots and more) is under BUSL-1.1 or a commercial license and is "Not allowed in production without a commercial agreement". The README supports hybrid (semantic plus full-text) search and claims results in "<50 ms" (vendor claim). Install paths are Docker, cURL, Homebrew and APT; the README does not mention Windows. — [Meilisearch GitHub](https://github.com/meilisearch/meilisearch)
- Disk footprint, from a benchmark by a competitor (Manticore) that is marketing and dated: on 1.1M Hacker News documents Meilisearch used 69 GB of disk against 4.4 GB for Manticore, and took 31 min to load against 65 s. A 116M-document load did not complete. — [Manticore blog](https://manticoresearch.com/blog/manticoresearch-vs-meilisearch/)
- LMDB storage does not give disk space back to the OS after deletes. — [Meilisearch storage docs](https://www.meilisearch.com/docs/resources/internals/storage.md)

**Typesense**
- "stores the entire search index in-memory". RAM guidance is 2-3x the size of the searchable fields. Vectors take 7 bytes per dimension per record. Built-in embedding models need another 2-6 GB of RAM. GPU support is Nvidia only. Measured throughput: 4 vCPU with 2.2M records gave 104 concurrent QPS, and 4 vCPU with 28M records gave 46 QPS. The page does not mention Windows. — [Typesense system requirements](https://typesense.org/docs/guide/system-requirements.html)

**Zoekt (trigram code search)**
- Sourcegraph has maintained it since 2017 (forked from google/zoekt). License is Apache-2.0. — [zoekt GitHub](https://github.com/sourcegraph/zoekt)
- From the design doc: the positional trigram index is about 3x the corpus (2x offsets plus 1x content), and a shard is about 3.5x the corpus. Search needs about 1.2x the corpus in RAM because posting lists can stay on SSD. Offsets are uint32, which caps content at 1 GB per shard. The latency goal is "sub-50ms" on about 2 GB of text (Android); this is a target, not a measurement. — [zoekt design.md](https://github.com/sourcegraph/zoekt/blob/main/doc/design.md)

**ripgrep baseline**
- Linux kernel tree, i9-12900K: `rg -n -w '[A-Z]+_SUSPEND'` took 0.082 s, against 0.273 s for git grep -P and 2.67 s for git grep with a Unicode locale. A single file of about 13 GB (OpenSubtitles, decompressed, in page cache) with `rg -w 'Sherlock [A-Z]\w+'` took 1.042 s, against 6.577 s for GNU grep. That is about 12.5 GB/s from RAM (our arithmetic). — [ripgrep README](https://github.com/BurntSushi/ripgrep)
- Third-party blogs report about 4-8 GB/s on other hardware, and their numbers conflict with each other. — [codeant.ai blog](https://codeant.ai/blogs/ripgrep-vs-grep-performance)

### Inferences
- **Corpus size changes the picture.** At 175-400 GB the corpus does not fit in the page cache of a 32 GB machine, so a ripgrep scan is limited by NVMe speed (about 3-7 GB/s for consumer PCIe 4). That puts a full scan at roughly 1-2+ minutes, or longer if the data is stored zstd-compressed. It is useful only as an exhaustive fallback ("find literally everything").
- **Typesense is out:** keeping the whole index in RAM at hundreds of GB is impossible on 32 GB. Meilisearch's disk blow-up (even if the competitor's number is exaggerated) and its server-only model make it a poor fit for an embedded .NET host.
- **Zoekt-style trigrams for all text** would cost about 0.6-1.4 TB of disk. That is reasonable only for a code or log subset, or as FTS5 trigram limited to recent or hot data.
- **Using Tantivy from .NET** means a small Rust cdylib (index, search and commit functions) called through `[LibraryImport]`. There is no off-the-shelf binding, so the project would own that maintenance.

### Gaps
- No primary-source measurements of Tantivy indexing throughput (GB/h) or index size against corpus size. I also could not pull matched Lucene numbers out of the 3.9 MB results.json.
- No current (2025-2026) Meilisearch benchmark from Meilisearch itself, and no confirmed Windows binary.
- The Quickwit release that carried the Apache relicense, and the current maintenance cadence, are unconfirmed.

## Vector engines: usearch, FAISS on Windows, LanceDB, DiskANN, sqlite-vec ANN, vec1; memory per million vectors

### Takeaway
usearch has an official C# NuGet package (`Cloud.Unum.USearch`), int8 and binary vectors, and memory-mapped "view from disk". That makes it the most direct fit for an in-process ANN index in .NET. sqlite-vec gained DiskANN, IVF and rescore indexes in alpha (v0.1.10-alpha.x, March to May 2026), and SQLite itself is incubating an official `vec1` (IVFADC with OPQ). Neither is stable yet. FAISS on Windows is CPU only. LanceDB has a community C# SDK. DiskANN (Microsoft) is now a Rust rearchitecture.

### Cited Findings
**usearch**
- NuGet package: `Cloud.Unum.USearch`. Version 2.26.6 (2026). Supported on Windows, Linux, macOS, iOS, Android and WASM. — [usearch GitHub](https://github.com/unum-cloud/usearch)
- Element types include f64, f32, bf16, f16, e5m2/e4m3/e3m2/e2m3, i8, u8 and b1. i8 is "only valid for cosine-like metrics" (vectors are normalized and scaled to [-127, 127]). b1 works only with Hamming and Jaccard. — [usearch GitHub](https://github.com/unum-cloud/usearch)
- "View large indexes from disk without loading into RAM" (memory-mapped). Neighbor IDs can be `uint40_t`, which is "37.5% more space-efficient" than 8-byte IDs. — [usearch GitHub](https://github.com/unum-cloud/usearch)
- Build times measured by the vendor on Sapphire Rapids:
  - 100M vectors at 96 dimensions: FAISS 2.6 h against usearch 0.3/0.2/0.2 h (f32/f16/i8).
  - 100M vectors at 1536 dimensions: FAISS 5.0/4.1/3.8 h against usearch 2.1/1.1/0.8 h.
  - Exact search in Colab: FAISS IndexFlatL2 55.3 ms against usearch 2.54 ms.
  - These are vendor numbers. — [usearch GitHub](https://github.com/unum-cloud/usearch)

**FAISS**
- Version 1.15.1. `faiss-cpu` is available through conda for Windows x86-64. `faiss-gpu` and `faiss-gpu-cuvs` are Linux only. A C API exists (`-DFAISS_ENABLE_C_API=ON`), and P/Invoke could use it. — [FAISS INSTALL.md](https://github.com/facebookresearch/faiss/blob/main/INSTALL.md)
- HNSW memory formula: (d·4 + M·2·4) bytes per vector, attributed to the FAISS wiki by a third-party guide. OpenSearch documents 1.1·(d·bits/8 + 8·M) for Faiss HNSW. — [OpenSearch Faiss SQ docs](https://docs.opensearch.org/latest/vector-search/optimizing-storage/faiss-scalar-quantization/); [third-party guide](https://bestllmfor.com/guide/faiss-recherche-vectorielle-guide/)

**LanceDB**
- A community `LanceDB` NuGet package (2.4.1 to 2.5.0) wraps the official Rust lancedb crate through P/Invoke. It bundles native libraries for Windows x64, Linux x64 and macOS arm64, and targets .NET 8+ and netstandard2.0. Features: table CRUD, vector search, full-text search, hybrid search with reranking, index types, versioning. It claims about 100% of native Rust throughput under concurrency (its author's claim). — [NuGet LanceDB](https://packages.nuget.org/packages/LanceDB)
- There is also an official C library, lancedb-c (`lancedb.h`). A FreeBSD port was added in July 2026. — [lancedb-c docs](https://lancedb.github.io/lancedb-c/_sources/api/index.rst.txt); [FreshPorts](https://freshports.org/databases/lancedb-c/)

**DiskANN (for indexes larger than RAM)**
- The main branch of microsoft/DiskANN is now a Rust rearchitecture, and the legacy C++ code is on `cpp_main`. Release v0.56.0 has breaking API changes, a new concurrent in-memory provider, and the Rust 1.97.1 toolchain. — [DiskANN wiki](https://github.com/microsoft/DiskANN/wiki/Home/b3b157be9f284f8177c05c4450eafc60849b4150); [v0.56.0 release](https://github.com/microsoft/diskann/releases/tag/v0.56.0)
- DiskANN also ships inside SQL Server 2025 and Azure SQL as their vector index. — [Azure SQL devblog](https://devblogs.microsoft.com/azure-sql/?p=5292)

**sqlite-vec ANN status**
- v0.1.7 (2026-03-17) revived the project. v0.1.10-alpha.1 (2026-03-31) was the "initial alpha" of new ANN indexes: rescore, IVF (experimental, not enabled by default) and DiskANN. alpha.2 (2026-04-01) added an FTS5-style insert command for parameters and fixed DiskANN compressed neighbors leaking data; "DELETEs on DiskANN are expensive". alpha.4 (2026-05-18) fixed ALTER TABLE RENAME and DiskANN statement caching. There is no stable release with ANN, and no published performance numbers. — [sqlite-vec releases](https://github.com/asg017/sqlite-vec/releases)
- vec0 features:
  - Metadata columns (TEXT, INTEGER, FLOAT, BOOLEAN; at most 16) can be filtered in KNN WHERE with = != > >= < <=. LIKE, GLOB and IS NULL are unsupported.
  - Partition keys (at most 4, ideally hundreds of vectors per partition) shard the index.
  - Auxiliary `+` columns (at most 16) can be selected but not filtered.
  - — [vec0 docs](https://alexgarcia.xyz/sqlite-vec/features/vec0.html)

**SQLite vec1 (official, experimental)**
- vec1 is an ANN virtual table that uses IVFADC with OPQ, L2 and cosine distance, a single C file with AVX2 and NEON. Its roadmap says "testing is insufficient". Planned: non-float32 types, partition keys, a graph-based index, dot product, multithreaded queries. — [sqlite.org vec1 doc](https://sqlite.org/vec1/doc/trunk/doc/vec1.md) (the page returned a parse error to the fetcher; content is from search snippets)
- A Japanese blog (Oct 2026) reports an `ext/vec1/` commit to the SQLite tree on 2026-09-30. Unverified. — [st-hakky](https://book.st-hakky.com/news/sqlite-vec1-vector-search-extension)

### Inferences
- **Raw vector storage per 1M vectors** (arithmetic):

  | Dimensions | f32 | f16 | int8 | binary |
  |---|---|---|---|---|
  | 256 | 1.0 GB | 0.5 GB | 0.26 GB | 32 MB |
  | 512 | 2.0 GB | 1.0 GB | 0.51 GB | 64 MB |
  | 768 | 3.1 GB | 1.5 GB | 0.77 GB | 96 MB |

  HNSW at M=16 adds about 128 B per vector (about 0.13 GB per 1M, with the FAISS formula). Typesense-style storage at 7 B/dim would be 5.4 GB per 1M at 768 dimensions.
- **Vector count for the archive.** At about 1-2 KB of text per chunk, 175-400 GB is roughly 100-400M chunks. That is far beyond in-RAM f32 HNSW on 32 GB. Feasible options:
  - binary or int8 vectors in a memory-mapped usearch index plus an f16/f32 rescore from disk;
  - a DiskANN-style SSD index;
  - embedding only a selected or summarized subset.
- **Index granularity.** sqlite-vec partition keys (for example by year or source) plus metadata filters fit a "per-period shard" design, but the ANN parts are alpha. Treat sqlite-vec as phase-1 brute force on small partitions and usearch as the phase-2 ANN.

### Gaps
- No independent ann-benchmarks numbers for usearch (recall/QPS) or for usearch's C# overhead.
- No published performance numbers for sqlite-vec DiskANN or IVF, or for vec1.
- DiskANN Rust: Windows support and SSD-index status are unconfirmed, and there is no .NET binding.
- LanceDB official .NET status: only the community SDK was found.

## Late interaction and learned sparse: ColBERT/PLAID, SPLADE (multilingual and Italian), versus BM25 + dense hybrid

### Takeaway
PLAID makes ColBERTv2 practical: about 16-25 GiB of index for MS MARCO's 8.8M passages, and about 100 ms on 8 CPU cores. Scaled to hundreds of millions of chunks, the index would take several hundred GB to TB, so it fits a reranking stage better than first-stage retrieval over the whole archive. Multilingual learned sparse models exist (MILCO, opensearch multilingual-v1, bge-m3 sparse), but I found no Italian-specific evaluation. MIRACL, the usual benchmark, does not include Italian.

### Cited Findings
- ColBERTv2 index for MS MARCO: about 16 GiB with 1-bit residuals and 25 GiB with 2-bit, against 154 GiB for the original ColBERT. — [ColBERTv2 paper](https://arxiv.org/pdf/2112.01488)
- PLAID at k=1000 on MS MARCO v1: 38.4 ms on GPU and 101.3 ms on 8 CPU cores, against 259.6 ms and 4568.5 ms for vanilla ColBERTv2. That is up to 6.8x faster on GPU and 45x on CPU at comparable quality. — [PLAID paper](https://arxiv.org/pdf/2205.09707)
- The model card states "tens or just few hundreds of milliseconds on a CPU" at 140M passages. — [ColBERT-v2 model card](https://huggingface.co/LinWeizheDragon/ColBERT-v2)
- jina-colbert-v2 (multilingual):
  - BEIR average nDCG@10 is 0.531, against 0.496 for ColBERTv2 and 0.440 for BM25.
  - BM25 still wins on some datasets.
  - MIRACL average is 0.627, against 0.427 for zero-shot mDPR.
  - Licensed CC-BY-NC-4.0 per a third-party listing (to verify).
  - No dense or hybrid baseline is reported.
  - — [jina-colbert-v2 paper](https://arxiv.org/pdf/2408.16672); [HF card](https://huggingface.co/jinaai/jina-colbert-v2-64)
- MILCO (ICLR 2026), a 560M learned sparse model, reports state of the art for learned sparse retrieval across 39 languages, multilingual and cross-lingual, on MIRACL among others. Baselines include BM25, M3-Sparse and mSplade. — [MILCO paper](https://arxiv.org/pdf/2510.00671)
- A Naver Labs report (2026) says SPLADE-type models "have struggled to remain competitive" on MMTEB, and that SPLARE does better than SPLADE on multilingual benchmarks such as MIRACL. — [arXiv 2602.20986](https://arxiv.org/pdf/2602.20986)
- SAE-SPLADE (2026) reports slightly better effectiveness than SPLADE with much better efficiency on mMARCO and MIRACL. — [arXiv 2604.21511](https://arxiv.org/pdf/2604.21511)
- opensearch-neural-sparse-encoding-multilingual-v1 covers 15 languages (MIRACL) and is reported to beat BM25 in all of them. The per-language table could not be mapped. — [HF model](https://huggingface.co/opensearch-project/opensearch-neural-sparse-encoding-multilingual-v1/tree/main/document_1_SpladePooling)
- MIRACL language list. — [MIRACL paper](https://arxiv.org/pdf/2210.09984)

### Inferences
- **Italian coverage.** MIRACL's 18 languages do not include Italian (from background knowledge, consistent with the MIRACL paper; not checked line by line). Italian learned-sparse quality is therefore unmeasured in these sources. mMARCO does include Italian, so SAE-SPLADE's or mSplade's mMARCO results are the closest proxy.
- **Scaling ColBERT.** Linear scaling from about 2-3 GB per 1M passages puts 100-400M chunks at about 0.2-1+ TB, which argues for ColBERT (or Qwen3-Reranker) only as a stage-2 reranker over the top hundreds of candidates.

### Gaps
- No 2025-2026 head-to-head of ColBERT against a BM25+dense hybrid on conversational or personal data.
- No Italian per-language numbers for any SPLADE-family model.

## Fusion: RRF, convex combination, learned fusion

### Takeaway
The main measured study (Bruch, Gai and Ingber, ACM TOIS, arXiv v2 May 2023) finds that a convex combination (CC) of normalized scores beats RRF both in-domain and out-of-domain. CC's single weight can be tuned with a small set of labeled queries, and RRF is more sensitive to its k parameter than commonly assumed.

### Cited Findings
- "CC outperforms RRF in in-domain and out-of-domain settings." "RRF is sensitive to its parameters", contrary to earlier studies. Learning CC is "generally agnostic to the choice of score normalization". CC "is sample efficient, requiring only a small set of training examples to tune its only parameter". — [arXiv 2210.11934](https://arxiv.org/abs/2210.11934)

### Inferences
- **Default and upgrade path.** RRF needs no labels, which makes it the sensible phase-1 default. Once a few dozen to a hundred judged queries exist (from the owner's own search logs or clicks), switch to tuned CC.
- **Learned fusion.** Fusion learned with LTR on features is only worth it with substantially more labels.

### Gaps
- The full paper's numeric nDCG tables could not be fetched (the PDF exceeded the size limit), so exact deltas and k-sensitivity numbers are missing.
- No source was found that measures fusion on conversational or chat data.

## .NET specifics: Microsoft.Data.Sqlite native SQLite, ONNX Runtime, ZstdSharp, DuckDB.NET, Parquet.Net

### Takeaway
The e_sqlite3 build behind Microsoft.Data.Sqlite enables FTS5 (so the trigram tokenizer is included) and does not omit extension loading, so `LoadExtension` can load sqlite-vec. It does **not** enable the session extension, which would need a custom native build or a different provider. ZstdSharp (pure C#) is within about ±13% of native zstd. DuckDB.NET and Parquet.Net are mature and both ship net10.0 builds. For the GPU, DirectML still works but new feature work has moved to Windows ML. I found no measured C# embedding-throughput benchmark for CPU against DirectML.

### Cited Findings
**SQLite native build**
- The SQLitePCLRaw build script `add_basic_sqlite3_defines` sets the following for all e_sqlite3 builds: SQLITE_ENABLE_COLUMN_METADATA, FTS3_PARENTHESIS, FTS4, FTS5, JSON1, MATH_FUNCTIONS, RTREE, SNAPSHOT, and DEFAULT_FOREIGN_KEYS=1. Windows builds add SQLITE_OS_WIN and SQLITE_WIN32_FILEMAPPING_API=1. SQLITE_ENABLE_SESSION, SQLITE_ENABLE_PREUPDATE_HOOK and SQLITE_OMIT_LOAD_EXTENSION are **not** present. — [ericsink/cb bld/cb.cs](https://raw.githubusercontent.com/ericsink/cb/master/bld/cb.cs)
- SQLitePCLRaw 3.0:
  - The native package is now `SourceGear.sqlite3`, versioned by SQLite version (3.50.3 in the upgrade example).
  - `bundle_e_sqlite3` remains for backward compatibility.
  - New `SQLitePCLRaw.config.e_sqlite3` allows bringing your own native SQLite.
  - Several bundles were removed (winsqlite3, sqlite3, e_sqlite3mc, zetetic).
  - "The build configuration is the same for every platform, and includes full-text-search."
  - — [SQLitePCL.raw v3.md](https://github.com/ericsink/SQLitePCL.raw/blob/main/v3.md); [SQLitePCL.raw README](https://github.com/ericsink/SQLitePCL.raw)
- The upstream session extension is enabled only with `--enable-session` or `SESSION=1`. — [sqlite.org check-in](https://www.sqlite.org/src/info/bcaa650e8796984b)
- `SqliteConnection.LoadExtension` (added in Microsoft.Data.Sqlite 3.0) keeps an extension loaded across reopen. Native extension DLLs may need PATH adjustments, because SQLite calls the OS loader directly. — [MS Learn: Extensions](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/extensions)
- A custom native build can be used with `Microsoft.Data.Sqlite.Core` plus another bundle or provider. — [MS Learn: custom versions](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/custom-versions)

**ONNX Runtime and DirectML**
- A 2026 Plovdiv study (C#, .NET 10, Windows 11, Microsoft.ML.OnnxRuntime 1.24.3, CPU) measured these latencies:
  - all-MiniLM-L6-v2: 5.24 ms, down to 3.36 ms with INT8 (-36%, negligible accuracy loss);
  - e5-small-v2: 10.72 ms.
  - Single-inference latency only, no batch throughput. — [CTA 2026 abstracts](https://cta.fmi-plovdiv.org/wp-content/uploads/2026/03/4.-CTA-2026-Book-of-Abstracts_Regular_Kyurkchiev_Iliev_Rahnev_Matanski_19.pdf)
- "DirectML continues to be supported, but new feature development has moved to Windows ML". Windows ML exposes the same ONNX Runtime APIs and picks the execution provider dynamically (Windows 11 24H2+). — [MS Learn DirectML](https://learn.microsoft.com/windows/ai/directml); [NuGet Microsoft.WindowsAppSDK.ML](https://packages.nuget.org/packages/Microsoft.WindowsAppSDK.ML)
- The ONNX Runtime DirectML EP docs cite DirectML 1.15.2 and opset ≤20. — [ORT DirectML EP](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html)
- The `onnxruntime_perf_test` tool reports latency, throughput and memory per execution provider and can benchmark our own models. — [DirectML tools](https://learn.microsoft.com/en-us/windows/ai/directml/dml-tools)

**ZstdSharp**
- Based on zstd 1.5.7. BenchmarkDotNet on an i7-12700 with .NET 9, ZstdSharp/native time ratios:
  - compression: L1 0.96, L5 1.13, L15 0.90;
  - decompression: 1.07-1.12.
  - It uses System.Runtime.Intrinsics on .NET; netstandard and .NET Framework fall back to a software path.
  - — [ZstdSharp GitHub](https://github.com/oleg-st/ZstdSharp)

**DuckDB.NET**
- DuckDB.NET.Data.Full 1.5.6.1 (2026-10-15) bundles DuckDB 1.5.6. Builds: net8.0 and net10.0. About 4.8M downloads. — [NuGet DuckDB.NET.Data.Full](https://www.nuget.org/packages/DuckDB.NET.Data.Full)
- ADO.NET provider, MIT, about 720 stars. Known issue: AccessViolationException can appear under the debugger. — [DuckDB.NET GitHub](https://github.com/Giorgi/DuckDB.NET)

**Parquet.Net**
- Parquet.Net 6.1.0 (2026-08-11) ships net8.0 and net10.0 builds, has about 34.4M downloads, and is fully managed. Its claim of being faster than other implementations (including C++) is unbenchmarked marketing. Its dependencies include ZstdSharp.Port, K4os LZ4 and Snappier. — [NuGet Parquet.Net](https://www.nuget.org/packages/Parquet.Net)

### Inferences
- **FTS5 trigram works out of the box.** The trigram tokenizer is part of FTS5 itself (SQLite ≥3.34), and FTS5 is enabled, so it is available in the stock bundle. This holds as long as the bundled SQLite is ≥3.34, which 3.50.x is. Verify at runtime with `SELECT sqlite_compileoption_used('ENABLE_FTS5')` and a `CREATE VIRTUAL TABLE ... tokenize='trigram'` smoke test.
- **The session extension needs work.** Changesets for sync or replication need a custom-built SQLite (SESSION=1 plus PREUPDATE_HOOK) through `config.e_sqlite3` or `SourceGear.sqlite3`'s paid build service. The cb.cs defines are from the 2.x build script. Confirm that the 3.x `SourceGear.sqlite3` uses the same set at runtime.
- **ZstdSharp is fast enough.** For archive blocks it avoids shipping a native zstd DLL; decompression is about 10% slower than native.
- **GPU path.** For embedding throughput, plan to measure our own batched numbers with onnxruntime_perf_test or BenchmarkDotNet. Target Windows ML or DirectML for the GPU, and the CPU EP with INT8 as the baseline.

### Gaps
- No measured batched sentences/s for ONNX Runtime in C# on CPU against DirectML for bge-m3, Qwen3-Embedding or EmbeddingGemma.
- ONNX Runtime GenAI embedding support and its throughput were not researched (no sources found within the call budget).
- The session-extension and load-extension defines are confirmed only for the 2.x cb build script, not for the 3.x SourceGear.sqlite3 binary.
- No independent Parquet.Net benchmark numbers.
