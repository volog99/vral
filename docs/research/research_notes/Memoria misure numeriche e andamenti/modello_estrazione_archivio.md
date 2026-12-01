# Metrics memory: data model, extraction and storage (state of the art 2025-2026)

Researched 2026-10-31. 20 tool calls. Sources fetched in this session unless marked "(not re-fetched)": those are well-known documentation pages cited from prior knowledge, and the writer should treat them as lower-confidence.

## 1. Which data model fits (OTel metrics, GenAI/process/system semconv, OpenMetrics, registry, UCUM)

### Takeaway
The OpenTelemetry metrics data model is the right backbone: four point kinds (Sum, Gauge, Histogram, ExponentialHistogram), metric identity = resource + scope + name + type + unit, and exemplars that link a point to a trace/span plus filtered attributes. That last part maps directly onto the owner's "every derived value links back to its original event" rule. Units should be case-sensitive UCUM codes (`s`, `By`, `1`, `{token}`). GenAI and agent metrics already have named conventions, but they are still at "Development" stability, so the local registry must pin a semconv version.

### Cited Findings
- OTel point kinds are Sum, Gauge, Histogram and ExponentialHistogram. Summary is legacy and "is not recommended for new applications". — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- Sum, Histogram and ExponentialHistogram carry an aggregation temporality, delta or cumulative. A Sum has a monotonic flag: monotonic Sums map to Counters and non-monotonic Sums map to Gauges. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- A metric stream is identified by resource attributes, instrumentation scope, name, data point type, `unit` and intrinsic properties (temporality, monotonic). `description` is NOT identifying. So a changed unit or type means a new stream. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- Exemplar fields: optional `trace_id` and `span_id`, `time_unix_nano`, `value` and `filtered_attributes`. Exemplars "link metrics to traces". — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- Exponential histogram: `base = 2**(2**(-scale))`. Bucket i covers (base^i, base^(i+1)]. Indexes should stay within signed 32-bit range. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- `start_time_unix_nano` is "strongly recommended" for Sum and Histogram. It marks the start of an unbroken sequence and lets consumers interpret rates across restarts. Every stream must have a single logical writer. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- Stability: Metric Points, Exemplars, Temporality and Single-Writer are Stable. Resets/Gaps, Overlap and Stream Manipulations are still Development. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)
- Units "should follow the Unified Code for Units of Measure", in the case-sensitive ("c/s") variant. Durations use `s`. Dimensionless utilization uses `1`. Counts use curly-brace annotations in singular form (`{request}`, not `{requests}`). Units are non-prefixed (`By`, not `MiBy`), and units SHOULD NOT appear in metric names. — [OTel semconv metrics guidelines](https://opentelemetry.io/docs/specs/semconv/general/metrics/)
- The GenAI semantic conventions moved out of the main semconv site to the separate repo `open-telemetry/semantic-conventions-genai`. The old page "is no longer maintained". — [opentelemetry.io gen-ai-metrics (moved notice)](https://opentelemetry.io/docs/specs/semconv/gen-ai/gen-ai-metrics/); [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai)
- GenAI histograms in the current document, all at Development stability:

  | Metric | Unit | Explicit buckets |
  |---|---|---|
  | `gen_ai.client.operation.duration` | `s` | 0.01, 0.02, 0.04 … 81.92 (doubling) |
  | `gen_ai.server.request.duration` | `s` | same as above |
  | `gen_ai.server.time_to_first_token` | `s` | 0.001, 0.005, 0.01, 0.02, 0.04, 0.06, 0.08, 0.1, 0.25, 0.5, 0.75, 1.0, 2.5, 5.0, 7.5, 10.0 |
  | `gen_ai.server.time_per_output_token` | `s` | 0.01, 0.025, 0.05, 0.075, 0.1, 0.15, 0.2, 0.3, 0.4, 0.5, 0.75, 1.0, 2.5 |

  Required attributes include `gen_ai.operation.name` and `gen_ai.provider.name`. Conditional attributes include `gen_ai.request.model` and `error.type`. Recommended: `gen_ai.response.model`. Inference token usage moved to a separate "Inference Token Metrics" document (`gen_ai.client.inference.usage.*`). — [semconv-genai gen-ai-metrics.md](https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-metrics.md)
- Agent-level metrics now exist, all histograms at Development stability:
  - `gen_ai.invoke_workflow.duration` (`s`)
  - `gen_ai.invoke_agent.duration` (`s`, attributes `gen_ai.agent.name`, `gen_ai.request.model`)
  - `gen_ai.invoke_agent.inference_calls` (`{inference_call}`)
  - `gen_ai.invoke_agent.tool_calls` (`{tool_call}`)
  - `gen_ai.execute_tool.duration` (`s`, required `gen_ai.tool.name`, plus `gen_ai.tool.type`)

  — [semconv-genai gen-ai-metrics.md](https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-metrics.md)
- Telemetry schemas (Stable, OTEP0152):
  - A `schema_url` whose last path segment is the version.
  - Schema files record *changes* (renames) between versions, are immutable once published, and use SemVer ordering.
  - OTel schema versions match semconv releases.
  - Consumers convert data between versions by applying the transformations. If no conversion exists, the change is breaking.

  — [OTel Telemetry Schemas](https://opentelemetry.io/docs/specs/otel/schemas/)
- OpenMetrics 1.0 has eight types: counter, gauge, histogram, gaugehistogram, stateset, info, summary and unknown. The unit, if given, MUST be a suffix of the family name (`foo_seconds`). Counters and histograms should expose `_created`. Exemplars are limited to 128 UTF-8 code points of labels, at most one per bucket, and ingestors may discard them. Base units SHOULD be used (seconds, bytes, ratios rather than percent). OpenMetrics 2.0 is "in progress". — [OpenMetrics spec](https://prometheus.io/docs/specs/om/open_metrics_spec/)
- UCUM is the code system for units, maintained by Regenstrief. (not re-fetched) — [ucum.org](https://ucum.org/)

### Inferences
- Store points in an OTel-shaped schema without running OTLP: `metric(name, type, unit_ucum, temporality, monotonic, semconv_version)`, plus `point(metric_id, series_id, t_start, t_end, value | histogram, exemplar_event_id, exemplar_offset)`. OTel exemplars carry trace/span ids. The local equivalent is the archive event id plus a byte span, for example `bag_date/file_path#byte_start-byte_end` and the event's SHA-256.
- Prefer OTel over Prometheus/OpenMetrics as the internal model. OpenMetrics puts units in names and caps exemplars at 128 chars, so it is a lossy export format. Use it only if a /metrics endpoint is ever wanted.
- GenAI semconv is still Development and moved repos during 2025-2026. Pin the version in the registry (`semconv_version`, `schema_url`) and keep an alias table modeled on OTel schema-file renames. Never rewrite stored points: map old names to new ones at query time.
- Explicit-bucket histograms lose individual values. Under the "nothing lost" rule, keep each raw value as its own point and treat histograms (exponential, scale ~ 3-5) only as derived rollups.
- Registry fields: `name`, `unit` (UCUM), `type`, `description`, `owner`, `version`, `semconv_ref`, `method` (how measured), `direction` (lower/higher is better, as in Bencher boundaries), `introduced_at`, `superseded_by`.

### Gaps
- I did not fetch the OTel process/system semconv pages (`process.cpu.time`, `system.memory.usage` etc.) or the Inference Token Metrics document. Exact names and units for token usage counters are not confirmed here.
- I did not verify the ucum.org content or UCUM version in this session.

## 2. Comparability over time (method/machine/tool changes, context per point)

### Takeaway
Mature benchmark systems all make the measurement context part of the series identity:
- Bencher: Branch + Testbed + Measure, with the hardware Spec frozen on each Report.
- Perfherder: framework/suite/test/platform/extra-options signatures, where any option change gives a separate series.
- conbench: context + machine_info + commit on every result.

A changed method or machine never "edits" a series. It starts a new series, and the old one is kept.

### Cited Findings
- Bencher concepts:
  - A **Branch** is the git ref.
  - A **Testbed** is "the name of the testing environment".
  - A **Benchmark** is a named regression test whose name is its identity, so renaming creates a new Benchmark.
  - A **Metric** is "a single, point-in-time" result with `value` and optional `lower_value`/`upper_value`.
  - A **Measure** is the unit (Latency ns, Throughput ops/s by default).
  - A **Threshold** is scoped to a unique Branch + Testbed + Measure, with a statistical Test/Model and lower/upper boundaries depending on which direction is worse.

  — [Bencher benchmarking explanation](https://bencher.dev/docs/explanation/benchmarking/)
- Bencher records the Testbed's Spec (hardware specification) on each Report. Only results from the same Testbed and Spec are used for Thresholds, so history stays interpretable when hardware changes. — [Bencher Testbeds & Specs (via search summary)](https://bencher.dev/docs/explanation/testbeds/); [Bencher Bare Metal](https://bencher.dev/docs/explanation/bare-metal/)
- conbench's `BenchmarkResult` payload:
  - Fills `machine_info` automatically with CPU, cache, memory and OS details. Cluster runs use `cluster_info` instead.
  - The machine name defaults to the host name and can be pinned with `CONBENCH_MACHINE_INFO_NAME` for consistency.
  - Results carry a `context` block (e.g. language).

  — [benchadapt on PyPI](https://pypi.org/project/benchadapt); [arrow-rs conbench README](https://apache.googlesource.com/arrow-rs/+/refs/tags/19.0.0/conbench/)
- Perfherder artifacts require a framework and suites (name, unit, value). Mozilla made sure all `extraOptions` are present on every suite "so that data sets with different build configurations don't get mixed". Signatures are looked up by platform + suite + framework. — [Firefox performance-artifact-schema.json](https://searchfox.org/firefox-main/source/testing/performance/common/performance-artifact-schema.json); [Bug 1364196](https://reviewboard.mozilla.org/r/138552/diff/); [perf_ci_machine_analysis](https://github.com/92kns/perf_ci_machine_analysis)
- OTel identity includes `unit` and point type. A unit or type change produces a distinct stream by definition. — [OTel Metrics Data Model](https://opentelemetry.io/docs/specs/otel/metrics/data-model/)

### Inferences
- Define `series_key = hash(metric_name, metric_version, method_version, testbed_id, canonical(attrs))`. A `testbed` row is an immutable snapshot: machine name, CPU model, cores, RAM total, OS build, .NET runtime, disk. Every point stores `testbed_snapshot_id` plus a per-point context: free RAM at start, CPU load, power plan, model id, app version, git commit, gate stage, concurrency (how many cloud/local runs were active).
- Treat "machine changed" (e.g. a future Mac Studio) like Bencher's Spec change: new testbed, old series untouched. Charts overlay series and draw a vertical "context change" marker.
- Version the *method*, not just the name. For example, `gate.duration` v1 = verify.ps1 wall clock with build, v2 = without build. That follows Perfherder's practice of separating series when options differ.
- Store `lower_value`/`upper_value` (or n, stddev) like Bencher where a point is itself an aggregate.

### Gaps
- I could not fetch the Bencher Testbeds/Specs page directly (404 at one URL). The exact Spec fields (CPU/RAM/disk) are unconfirmed.
- I could not reach the Perfherder signature-hash docs or Chromium perf dashboard docs (no primary source found in budget). CodSpeed was not researched.
- No primary conbench doc on how `context` vs `info` decides comparability (the docs URL returned 404).

## 3. Extraction from logs, transcripts and free text (with provenance)

### Takeaway
Use three layers, in order:
1. Deterministic parsers for known formats: gate summary lines, JSON transcripts, token usage fields.
2. Drain-style template mining with numeric masking for semi-structured log lines.
3. Rule-based quantity recognizers (Microsoft Recognizers-Text supports Italian numbers and units in .NET) for free text, with an optional local LLM pass grounded to character offsets (LangExtract pattern).

Every extracted value stores its source event id and character/byte span.

### Cited Findings
- Drain3 is an online/streaming log template miner with a fixed-depth parse tree. It outputs a cluster id, size and template. Regex masking replaces IPs, numbers etc. before mining. `extract_parameters()` returns the variable values in order, tagged with mask names. State persists to file, Redis, Kafka or memory. It is a Python library, latest changelog v0.9.11, not archived, maintained under logpai and asking for maintainers. — [Drain3](https://github.com/logpai/Drain3)
- Microsoft Recognizers-Text (.NET) supports Italian (IT) for cardinal/ordinal numbers, percentages, number ranges, NumberWithUnit (Age, Currency, Dimension, Temperature) and DateTime. English is fully supported. The repository is not archived (2,062 commits, footer © 2026), and no release version was shown on the page. Umbrella NuGet: `Microsoft.Recognizers.Text`. — [Recognizers-Text GitHub](https://github.com/microsoft/Recognizers-Text)
- LangExtract maps "every extraction to its exact location in the source text". Ungrounded extractions get a null `char_interval` and can be filtered out. It enforces a schema from few-shot examples and supports local inference via Ollama. Apache-2.0, v1.6.0, Python, "not an officially supported Google product". — [LangExtract](https://github.com/google/langextract)

### Inferences
- Concrete pipeline for Ryzhuk. These are design suggestions, not sourced facts:
  - **Tier A, exact parsers.** For example, a regex for `(\d+) passed / (\d+) failed / (\d+) skipped` that emits 3 points with unit `{test}`. Also: Claude/agent JSON usage fields → `{token}`, cost → `[USD]` (UCUM-style annotation), and durations → `s`. Highest confidence; `extractor_id` + `extractor_version` are stored.
  - **Tier B, Drain-style templates.** For recurring log lines, the template id becomes part of the metric name candidate. New templates are queued for registry review, never auto-registered.
  - **Tier C, Recognizers-Text** (in-process .NET, IT+EN) on Telegram/transcript prose. These are stored as "mentioned quantities" with `confidence`, `culture` (it-IT / en-US) and raw surface text. Italian decimal comma ("10.912" vs "10,9") is the key ambiguity, so keep the surface string.
  - **Tier D, optional local-LLM extraction** (Ollama) with a LangExtract-style offset check. Reject any value whose span does not literally contain the number.
- Provenance columns on every extracted point:
  - `event_id`, `bag_date`, `file_relpath`, `byte_start`, `byte_end`, `sha256_of_span`
  - `extractor_id`, `extractor_version`, `extracted_at`

  Re-running a newer extractor creates new rows (never updates), so results are reproducible from the immutable archive.
- Drain3 is Python-only. In .NET, either port the Drain algorithm (small, fixed-depth tree) or run it offline as a batch tool. No mature .NET Drain port was verified.

### Gaps
- Quantulum3 (Python unit extraction) was not researched. Its Italian support is unknown.
- I found no benchmark of Recognizers-Text accuracy on Italian technical text. Its latest NuGet version and date are not confirmed.
- No verified .NET port of Drain.

## 4. Embedded storage for .NET on one PC (SQLite, DuckDB, Parquet, Gorilla/zstd)

### Takeaway
Keep SQLite (already in the stack) with STRICT tables as the system of record for the registry, series and points. Write monthly, immutable Parquet (zstd) exports as additional lossless copies, and use DuckDB (via DuckDB.NET) for analytical queries over them. Columnar lightweight compression gets 3-8x on real datasets, and Gorilla-style encoding reaches ~1.37 bytes/point for regular time series.

### Cited Findings
- SQLite STRICT tables:
  - Introduced in 3.37.0 (2021-11-27).
  - Allowed types: INT, INTEGER, REAL, TEXT, BLOB, ANY.
  - A value that cannot be losslessly coerced raises SQLITE_CONSTRAINT_DATATYPE.
  - `PRAGMA integrity_check` verifies types.
  - STRICT and WITHOUT ROWID can be combined, comma-separated after the closing parenthesis.

  — [SQLite STRICT tables](https://sqlite.org/stricttables.html)
- WITHOUT ROWID tables store rows in a clustered B-tree on the primary key. That is beneficial for tables with non-integer or composite primary keys and smallish rows. (not re-fetched) — [SQLite WITHOUT ROWID](https://sqlite.org/withoutrowid.html)
- DuckDB lightweight compression (2022 post): Constant, RLE, Bitpacking, Frame-of-Reference, Dictionary, FSST, and for floats Chimp and Patas (both Gorilla-derived). — [DuckDB lightweight compression](https://duckdb.org/2022/10/28/lightweight-compression.html)
- Measured DuckDB file sizes went from uncompressed to the 2022 dev build with FSST and Chimp: Taxi 15.3 GB → 4.8 GB, On Time 1.73 → 0.21 GB, lineitem 0.85 → 0.17 GB. Parquet+zstd on the same data: 2.6 GB / 0.08 GB / 0.15 GB. Generic zstd block compression ratio is 2.54 at 256 kB and 2.73 at 1 MB blocks. — [DuckDB lightweight compression](https://duckdb.org/2022/10/28/lightweight-compression.html)
- Later DuckDB versions replaced Chimp/Patas with ALP for floats; the 2022 post does not mention this. (not re-fetched) — [DuckDB ALP paper / docs](https://duckdb.org/docs/stable/internals/storage)
- Gorilla (Pelkonen et al., VLDB 2015) uses delta-of-delta timestamps plus XOR-encoded floats, "an average of 1.37 bytes per point, a 12x reduction in size", compared with 16 bytes per uncompressed (timestamp, float64) sample. — [Gorilla paper PDF](https://www.vldb.org/pvldb/vol8/p1816-teller.pdf); [Redis blog on RedisTimeSeries 1.2](https://redis.io/blog/redistimeseries-version-1-2-is-here/); [keisku/gorilla](https://github.com/keisku/gorilla)
- The 1.37 B/pt figure is for ~2-hour blocks, with diminishing returns for longer blocks (secondary source). — [keisku/gorilla](https://github.com/keisku/gorilla)
- DuckDB.NET is "Bindings and ADO.NET Provider for DuckDB", maintained by Giorgi Dalakishvili and sponsored by DuckLabs and the AWS OSS Fund. NuGet packages: `DuckDB.NET.Data`, `DuckDB.NET.Data.Full`, `DuckDB.NET.Bindings`, `DuckDB.NET.Bindings.Full`. Docs include an Appender map usage file. — [DuckDB.NET](https://github.com/Giorgi/DuckDB.NET)

### Inferences
- **Sizing.** This is an estimate built on the cited numbers, not a measurement. Suppose 100 PC gauges every 10 s plus ~50k extracted points/day: about 0.9M PC points/day + 0.05M ≈ 1M points/day ≈ 365M points/year.
  - SQLite row with integer series_id, int64 timestamp, REAL value and an event-ref integer: roughly 30-40 B/row with index. That is ~11-15 GB/year, which is too big if PC metrics are sampled at 10 s.
  - Parquet/zstd or Gorilla-like encoding at 1.4-3 B/pt gives ~0.5-1.1 GB/year.
  - Recommendations:
    - Keep high-rate PC samples raw in monthly Parquet only. That copy is lossless, since Parquet encodings and zstd are lossless.
    - Keep low-rate dev-process and assistant points raw in SQLite.
    - Store rollups (minute/hour/day: count, sum, min, max, last, plus an exponential-histogram blob) as extra tables, never replacing the raw data.
    - Measure on real data before fixing the sampling rate.
- Suggested SQLite table: `point(series_id INTEGER, t_ns INTEGER, value REAL, value_int INTEGER, event_ref INTEGER, PRIMARY KEY(series_id, t_ns, event_ref)) STRICT, WITHOUT ROWID`. Keep `value_int` separate so integer counts (10912 passed) never round-trip through float. Keep `event_ref` → `provenance(event_id, bag, path, byte_start, byte_end, sha256)`.
- Monthly Parquet files: write once and never modify. Record their SHA-256 in the daily BagIt manifest of the closing month so they become part of the immutable archive. DuckDB queries them in place (`read_parquet('metrics/2026-10/*.parquet')`).
- Never use lossy downsampling as the only copy. The Gorilla XOR float encoding is lossless, so it is compatible with the owner rule.

### Gaps
- No real-number query-speed benchmark for SQLite vs DuckDB on ~10^8-10^9 points on a desktop was found within budget. Measure locally.
- The current DuckDB float compression (ALP) and the current DuckDB.NET version/.NET 10 support were not confirmed in this session.
- SQLite per-row byte overhead above is an estimate, not sourced.

## 5. Metrics to collect for AI-agent development and assistant fluidity

### Takeaway
Use DORA's current five software-delivery metrics, grouped into throughput (change lead time, deployment frequency, failed-deployment recovery time) and instability (change fail rate, deployment rework rate), adapted to task/PR/gate granularity. Add the OTel GenAI latency metrics (TTFT, time per output token, operation, agent and tool durations, inference/tool call counts) and token, cost and review-round counts. The 2025 DORA report found that AI raises throughput but instability remains elevated, so instability metrics must be tracked alongside speed.

### Cited Findings
- DORA's current metrics:
  - **Throughput:** change lead time (commit → production), deployment frequency, failed deployment recovery time.
  - **Instability:** change fail rate (deployments needing immediate intervention), deployment rework rate (unplanned deployments resulting from a production incident).

  Page last updated 2026-01-05. — [DORA metrics guide](https://dora.dev/guides/dora-metrics/)
- The 2025 DORA report was renamed "State of AI-assisted Software Development". It drew on ~5,000 respondents, and 90% use AI at work. AI adoption now positively correlates with throughput, a reversal from 2024, while instability remains elevated. AI is framed as an "amplifier". These claims come from secondary summaries; verify figures in the report. — [Google Cloud announcement](https://cloud.google.com/blog/products/ai-machine-learning/announcing-the-2025-dora-report); [InfoQ](https://www.infoq.com/news/2025/09/dora-state-of-ai-in-dev-2025); [DORA 2025 year in review](https://dora.dev/insights/dora-2025-year-in-review/); [RedMonk](https://redmonk.com/rstephens/2025/12/18/dora2025/)
- GenAI fluidity metrics are listed in section 1: `gen_ai.server.time_to_first_token`, `gen_ai.server.time_per_output_token`, `gen_ai.client.operation.duration`, `gen_ai.invoke_agent.duration`, `gen_ai.invoke_agent.tool_calls`, `gen_ai.execute_tool.duration`. — [semconv-genai gen-ai-metrics.md](https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-metrics.md)
- SPACE framework (Forsgren, Storey, Maddila, Zimmermann, Houck, Butler; ACM Queue 2021): Satisfaction and well-being, Performance, Activity, Communication and collaboration, Efficiency and flow. Use metrics from at least three dimensions. (not re-fetched) — [The SPACE of Developer Productivity, ACM Queue](https://queue.acm.org/detail.cfm?id=3454124)

### Inferences
- Candidate registry for Ryzhuk. These are mappings, not sourced facts:
  - **Throughput:**
    - `task.lead_time` (`s`, task created → merged to main, the DORA change-lead-time analogue)
    - `task.merged` (`{task}`/day, the deployment-frequency analogue)
    - `gate.duration` (`s`, per stage)
    - `gate.queue_wait` (`s`, lock/RAM wait)
  - **Instability:**
    - `gate.red_rate` (`1`)
    - `task.review_rounds` (`{round}`)
    - `review.findings` (`{finding}` by severity)
    - `task.rework` (`{task}` reopened or fix-up after merge, the rework-rate analogue)
    - `agent.errors` (`{error}` with cost)
    - `test.flaky_retry` (`{retry}`)
  - **Tests:** `test.passed`, `test.failed`, `test.skipped` (`{test}`, integer).
  - **AI cost and usage:**
    - `gen_ai.usage` (`{token}` with token.type input/output/cache_read/cache_write)
    - `ai.cost` (`[USD]`)
    - `cache.hit_ratio` (`1`)
    - `agent.turns` (`{turn}`)
    - `gen_ai.invoke_agent.tool_calls`
  - **Assistant fluidity:** TTFT (`s`), output tokens/s (derived from time_per_output_token), panel response latency (`s`), Telegram reply latency (`s`).
  - **PC:** RAM free (`By`), CPU utilization (`1`), disk free (`By`), process count, all with testbed context.
  - **SPACE coverage:** add one owner-satisfaction signal, e.g. a 1-5 rating per day or task, so the set spans at least three SPACE dimensions.
- Speed metrics without instability metrics would mislead, as DORA 2025 shows. Every speed chart should pair with gate red rate and rework.

### Gaps
- I did not fetch the primary DORA 2025 report PDF. Figures are from secondary commentary.
- No source was found that defines standard metrics specifically for AI coding-agent processes (review rounds, agent turns) beyond the OTel GenAI agent metrics. Those mappings are inferences.
- The SPACE article was not re-fetched this session.
