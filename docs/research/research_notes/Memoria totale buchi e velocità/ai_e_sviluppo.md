# Total memory, AI-agent and software-development metadata: gap inventory

Data: 2026-11-01 · Stato: research notes (input for the report writer) · Autore: research subagent (Claude Opus 5.5)

Scope: metadata beyond plain transcripts that a "record everything, never delete" memory should capture. Already planned and NOT re-proposed here: raw transcripts (Claude Code incl. subagents/tool results, Codex, Cursor, ChatGPT/claude.ai exports), Ollama/DeepSeek byte-exact loopback proxy, phase-2 Claude Code capture proxy (system prompt, tools, params, tokens, cost), permission prompts and outcomes, git bundles+reflog, bot state versions, gate durations, supplier invoices.

Legend for each inventory item: **What** · **Why** · **Capture** · **Retention risk** (how soon it is lost if not captured) · **Volume** · **Secrets?**

## 1. Per-request provenance (model id, headers, usage, stop reasons, retries, latency, streaming) and OpenTelemetry

### Takeaway
Claude Code already emits a very rich, documented OTel stream (metrics, ~25 event types, beta traces) that carries per-request `request_id`, `client_request_id`, cost, 5m/1h cache-write split, retries, refusals, subagent model swaps, hook/plugin/MCP inventory and even a `retention_sweep` event; enabling it locally (OTLP to a local collector writing files) closes most per-request gaps cheaply. Provider response headers (rate-limit, `request-id`, `anthropic-workspace-id`) are not in the transcript and must come from the phase-2 proxy; the OTel GenAI conventions are still "Development" and moved to their own repo, so store raw provider fields and map to `gen_ai.*` at read time.

### Cited Findings
**Claude Code OTel export (state as of late 2026; many attributes are version-gated v2.1.2xx-v2.1.3xx, i.e. added during 2026):**
- Enable with `CLAUDE_CODE_ENABLE_TELEMETRY=1` plus `OTEL_METRICS_EXPORTER` / `OTEL_LOGS_EXPORTER` (`console`, `otlp`, `prometheus`, `none`), `OTEL_EXPORTER_OTLP_PROTOCOL` (no default), `OTEL_EXPORTER_OTLP_ENDPOINT`; metric interval default 60000 ms, logs 5000 ms; `OTEL_RESOURCE_ATTRIBUTES` for custom keys — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Content gates, all off by default: `OTEL_LOG_USER_PROMPTS`, `OTEL_LOG_ASSISTANT_RESPONSES`, `OTEL_LOG_TOOL_DETAILS` (tool params, Bash commands, MCP/skill names), `OTEL_LOG_TOOL_CONTENT` (needs tracing), `OTEL_LOG_MANAGED_SETTINGS` (v2.1.274+), `OTEL_LOG_RAW_API_BODIES=1` or `file:<dir>` (full API request/response JSON incl. entire history; extended thinking still redacted); content cap `CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH` default 61440 — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- With `OTEL_LOG_RAW_API_BODIES=file:<dir>` Claude Code writes untruncated `.request.json` / `.response.json` files and events carry a `body_ref` path — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage). (This is effectively a built-in alternative/complement to the planned phase-2 capture proxy for request bodies, but not for HTTP headers.)
- Metrics: `claude_code.session.count` (`start_type` fresh/resume/continue/agents_view), `lines_of_code.count`, `pull_request.count`, `commit.count`, `cost.usage` (USD, by `model`, `query_source` main/subagent/auxiliary, `speed`, `effort`, `agent.name`, `skill.name`, `plugin.name`, `mcp_server.name`, `mcp_tool.name`), `token.usage` (`input`, `output`, `cacheRead`, `cacheCreation`), `code_edit_tool.decision` (accept/reject by tool and `language`), `active_time.total` (user vs cli) — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Events: `user_prompt`, `assistant_response` (has `request_id`), `tool_result` (`duration_ms`, `success`, `error_type`, input/result sizes, `vcs.ref.head.revision` with tool details, v2.1.269+), `tool_decision` (`source` config/hook/user_permanent/user_temporary/user_abort/user_reject, `classifier_verdict`, `permission_mode`), `api_request` (`cost_usd`, `cost_usd_micros`, `duration_ms`, input/output/cache_read/cache_creation tokens, `cache_creation_5m_tokens`/`cache_creation_1h_tokens` v2.1.300+, `request_id`, `client_request_id`, `speed`, `effort`), `api_error` (`status_code`, `attempt`), `api_refusal`, `api_request_body`/`api_response_body`, `safety_event` (v2.1.307+) — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Further events: `permission_mode_changed` (`from_mode`, `to_mode`, `trigger`), `mcp_server_connection` (status, transport, `duration_ms`, error), `internal_error`, `plugin_loaded` (`plugin.version`, `plugin.scope`, `enabled_via`, `plugin_id_hash`, `has_hooks`, `has_mcp`), `skill_activated`, `at_mention`, `api_retries_exhausted` (`total_attempts`, `total_retry_duration_ms`), `hook_registered` (per hook at session start, `hook_source`, `hook_type`), `hook_execution_start`/`complete` (`num_blocking`), `compaction` (`pre_tokens`, `post_tokens`, `duration_ms`, trigger), `subagent_completed` (`model`, `final_model`, `model_swapped`, `total_tool_uses`, `duration_ms`), `feedback_survey`, `retention_sweep` (`period_days`, `used_default`, `files_past_cutoff`) — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Retries: intermediate retry attempts are NOT logged as separate events; only a terminal `api_error` with `attempt`; `CLAUDE_CODE_MAX_RETRIES` default 10, cap 15 — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Correlation attributes on events: `session.id` (changes on `/clear`), `prompt.id`, `event.sequence`, `agent_id`, `parent_agent_id`, `workflow.run_id`; `app.version` is OFF by default on metrics (`OTEL_METRICS_INCLUDE_VERSION=false`) and repository attributes OFF (`OTEL_METRICS_INCLUDE_REPOSITORY`, v2.1.269+) — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Traces are beta: need `CLAUDE_CODE_ENHANCED_TELEMETRY_BETA=1` + `OTEL_TRACES_EXPORTER`; spans `claude_code.interaction` > `llm_request`, `hook` (detailed beta only), `tool` > `tool.blocked_on_user`, `tool.execution`, subagent spans; Bash/PowerShell subprocesses inherit `TRACEPARENT`; `CLAUDE_CODE_PROPAGATE_TRACEPARENT=1` propagates through a custom `ANTHROPIC_BASE_URL` proxy — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Claude Code does not set `gen_ai.usage.*`; docs give the mapping `cache_read_tokens` -> `gen_ai.usage.cache_read.input_tokens`, `cache_creation_tokens` -> `gen_ai.usage.cache_write.input_tokens` (older conventions: `gen_ai.usage.cache_creation.input_tokens`) and note semconv `input_tokens` should include cache tokens — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)

**OpenTelemetry GenAI semantic conventions (changed 2025-2026):**
- The GenAI conventions moved out of the main semantic-conventions repo into `open-telemetry/semantic-conventions-genai`; the old opentelemetry.io page now says it is no longer maintained there — [OTel semconv GenAI page](https://opentelemetry.io/docs/specs/semconv/gen-ai/); [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai)
- The repo covers spans, metrics, events for GenAI clients, MCP, and provider-specific conventions (OpenAI, etc.); schema URL still "TODO"; no releases listed at capture time — [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai)
- Spans page status: **Development**; agent spans include `execute_tool {gen_ai.tool.name}` (kind INTERNAL) and operation `invoke_agent`; Retrievals, Memory and Execute tool spans also Development — [gen-ai-spans.md](https://raw.githubusercontent.com/open-telemetry/semantic-conventions-genai/main/docs/gen-ai/gen-ai-spans.md)

**Anthropic API response metadata:**
- Response headers: `request-id` (e.g. `req_018E...`), `anthropic-organization-id`, `anthropic-workspace-id` (absent when credential does not resolve to a workspace); on Claude Platform on AWS also `x-amzn-requestid` — [Claude API overview](https://platform.claude.com/docs/en/api/overview)
- Rate-limit headers: `retry-after`, `anthropic-ratelimit-{requests,tokens,input-tokens,output-tokens}-{limit,remaining,reset}` (reset in RFC 3339; token remaining rounded to nearest thousand), `anthropic-priority-{input,output}-tokens-*` (Priority Tier only), `anthropic-fast-*` for fast mode — [Rate limits](https://platform.claude.com/docs/en/api/rate-limits)
- `anthropic-ratelimit-tokens-*` reports the most restrictive limit currently in effect (e.g. workspace limit) — [Rate limits](https://platform.claude.com/docs/en/api/rate-limits)
- Spend-cap 429 carries `error.details.error_code = enforced_spend_limit_reached` and no `retry-after`; a self-set spend limit returns HTTP 400 `invalid_request_error`; Claude Code workspace limit can return 429 with `retry-after` — [Rate limits](https://platform.claude.com/docs/en/api/rate-limits)
- Total input = `cache_read_input_tokens + cache_creation_input_tokens + input_tokens`; cached reads do not count toward ITPM for most models — [Rate limits](https://platform.claude.com/docs/en/api/rate-limits)
- `anthropic-version` example value `2026-10-21` (new dated API versions in 2026) — [Claude API overview](https://platform.claude.com/docs/en/api/overview)
- Usage and Cost Admin API (`/v1/organizations/usage_report/messages`, `/v1/organizations/cost_report`) is now **legacy**; new integrations should use the Usage and Cost Analytics API; dimensions include api key, workspace, model, service tier, context window, `inference_geo` (global/us/not_available), `speed` (standard/fast); buckets `1m` (max 1440), `1h` (max 168), `1d` (max 31); cost is daily only; data appears within ~5 min; Priority Tier costs not in cost endpoint; **Admin API is unavailable for individual accounts**; per-user Claude Code cost via `products[]=claude_code&group_by[]=actor` and a Claude Code Analytics API — [Usage and Cost API](https://platform.claude.com/docs/en/manage-claude/usage-cost-api)

**OpenAI API response metadata:**
- Rate-limit headers: `x-ratelimit-{limit,remaining,reset}-{requests,tokens}`, project-scoped `x-ratelimit-*-project-tokens`, `Retry-After` (also on 503 overload) — [OpenAI rate limits](https://developers.openai.com/api/docs/guides/rate-limits)

### Inferences
- Inventory items (per-request):
  - **Provider HTTP response headers** (request-id, org/workspace id, all rate-limit and priority/fast headers, retry-after). Why: support tickets, proof of which workspace/key billed, rate-limit forensics. Capture: phase-2 proxy must persist headers, not just bodies (OTel `OTEL_LOG_RAW_API_BODIES` captures bodies only). Retention risk: lost immediately (not in transcript). Volume: ~1-2 KB/request. Secrets: no (but `x-api-key`/`Authorization` in REQUEST headers are secrets: redact at capture).
  - **`request_id` + `client_request_id` join keys** linking transcript message uuid, OTel event, proxy record, provider usage report. Capture: OTel `api_request` events. Risk: immediate. Volume: tiny. Secrets: no.
  - **Retry/attempt chain and per-attempt errors.** OTel only logs terminal error + attempt count, so per-attempt status codes, backoff timing and `retry-after` values exist only at the proxy. Risk: immediate. Volume: tiny. Secrets: no.
  - **Streaming event timeline** (SSE `message_start`, deltas, `message_delta` with final usage/stop_reason, ping, error events) with wall-clock timestamps per event, from which TTFT, inter-token latency and stall detection are computed. Capture: proxy writes raw SSE bytes + receive timestamps. Risk: immediate. Volume: equal to response size x ~1.5. Secrets: same as content.
  - **Stop reason / refusal category / model swap/fallback** (`api_refusal`, `subagent_completed.final_model`, `model_swapped`). Capture: OTel. Risk: immediate. Volume: tiny. Secrets: no.
  - **Cache economics split** (5m vs 1h cache writes) — needed to recompute cost exactly. Capture: OTel v2.1.300+ or proxy usage block.
  - **Compaction events** (pre/post tokens, trigger) — explain "why the agent forgot X" regressions. Capture: OTel `compaction`. Risk: immediate.
  - **Context/configuration snapshot events** (`hook_registered`, `plugin_loaded` with versions, `mcp_server_connection`, `permission_mode_changed`, `managed_settings_resolved`, `retention_sweep`). Capture: OTel logs with `OTEL_LOG_TOOL_DETAILS=1` (otherwise names redacted to `custom`/`third-party`). Secrets: hook definitions/MCP configs may embed tokens: scan.
  - **Provider-side usage/cost reports** (Analytics API) as an independent reconciliation source; for an individual account the Admin API is unavailable, so the local OTel + proxy record is the only per-request cost truth.
- Practical recommendation: run a local OTLP collector (file exporter, append-only) with all content gates on, `OTEL_METRICS_INCLUDE_VERSION=true`, `OTEL_METRICS_INCLUDE_REPOSITORY=true`, `CLAUDE_CODE_ENHANCED_TELEMETRY_BETA=1`; store raw names and map to `gen_ai.*` later because the GenAI semconv is still Development and renamed cache attributes in 2025-2026.
- Turning on content gates means the OTel stream duplicates the transcript content and secrets; it must live under the same encrypted/secret-scanned storage as transcripts.

### Gaps
- Exact current `gen_ai.*` inference-span attribute list, requirement levels, TTFT attribute name (`gen_ai.server.time_to_first_token` metric is known from earlier versions but not re-verified here) and `OTEL_SEMCONV_STABILITY_OPT_IN=gen_ai_latest_experimental` behaviour: client-inference.md was not fetched.
- OpenAI `x-request-id`, `openai-processing-ms`, `openai-version`, `X-Client-Request-Id` are not described on the rate-limits page fetched; not verified in this pass.
- Whether Codex CLI and Cursor emit OTel equivalents was not researched.
- Exact SSE event schema for the 2026 Messages API (e.g. new event types) not re-verified.

## 2. Tooling versions and environment per session

### Takeaway
The transcript holds the system prompt, tool definitions and loaded instruction files, but versions/hashes of the surrounding toolchain (Claude Code build, plugins, skills, hooks, MCP server binaries and schemas, effective merged settings, OS/SDK, lockfiles) are not snapshotted per session and several of these files rotate (only 5 `.claude.json` backups kept; synced skills/plugins go to `.trash` and are swept). A per-session "environment manifest" (content-addressed) is needed.

### Cited Findings
- Transcripts can hold the system prompt, tool definitions, request parameters and the instruction files loaded (e.g. CLAUDE.md) — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- `backups/` keeps only the five newest earlier versions of `~/.claude.json` (app state, account, personal MCP servers) — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Plugins live in `~/.claude/plugins` with `installed_plugins.json` install record; synced plugins in `plugins/synced/`; skills/plugins removed by claude.ai sync go to `skills/.trash/`, `plugins/.trash/` and are deleted by the retention sweep; set-aside install records also swept — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- `shell-snapshots/` (aliases, functions, shell options applied to every Bash command) are removed on clean exit; `session-env/` per-session environment metadata is swept after `cleanupPeriodDays` — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- `remote-settings.json` and `policy-limits.json` are caches refreshed automatically and deleted on logout; `cache/changelog.md` is a cached changelog — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Settings precedence: managed settings > CLI flags > env vars (varies) > settings files, so the effective config is not any single file — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- OTel `plugin_loaded` carries `plugin.version`, `plugin.scope`, `enabled_via`; `hook_registered` lists each configured hook at session start; `app.version` attribute exists but is off by default on metrics; `OTEL_LOG_MANAGED_SETTINGS=1` emits redacted managed settings — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)

### Inferences
- Inventory items:
  - **Claude Code version + entrypoint per session** (`app.version`, `app.entrypoint`). Why: regression attribution ("worse after upgrade"). Capture: OTel with `OTEL_METRICS_INCLUDE_VERSION=true`, or a SessionStart hook writing `claude --version`. Risk: lost on upgrade. Volume: bytes. Secrets: no.
  - **Effective merged settings snapshot** (all sources + hash) and the permission allow/deny list in effect. Why: security audit ("why was this allowed"), reproducibility. Capture: SessionStart hook hashing and copying `~/.claude/settings.json`, project `.claude/settings*.json`, managed settings, CLI flags/env. Risk: overwritten on edit. Volume: KB/session (dedupe by hash -> near zero). Secrets: YES possible (`env` blocks, `otelHeadersHelper`, MCP env): redact or encrypt.
  - **Instruction-file content hashes** (CLAUDE.md, AGENTS.md, `.claude/rules/*`, agent `.md`, skills `SKILL.md`, output styles, workflows `*.js`) as content-addressed blobs. Even though transcripts contain the text, hashes make "which brief version produced this" a join. Capture: hook + git blob ids for repo files; copy for files outside git (personal skills, `~/.claude/agents`). Risk: overwritten; synced skills swept from `.trash`. Volume: small, dedupe. Secrets: rarely.
  - **Plugin/skill/hook versions and hashes**, `installed_plugins.json` history, marketplace commit. Risk: sweep of `.trash`/set-aside files. Secrets: no.
  - **MCP server identity**: server binary/package version, transport, and the exact `tools/list` schema returned at connect. Why: tool-schema drift changes model behaviour; security (tool poisoning). Capture: proxy on MCP stdio/HTTP or a periodic `tools/list` dump; OTel `mcp_server_connection` gives only connect status. Risk: immediate. Volume: KB per server per change. Secrets: MCP configs often hold API tokens.
  - **OS / runtime / SDK fingerprint**: Windows build, .NET SDK + workloads (`dotnet --info`), Node, Git, PowerShell, GPU driver (for Ollama), locale/timezone. Capture: daily or SessionStart hook, dedupe by hash. Volume: KB. Secrets: no (hostname/user paths are PII-ish).
  - **Lockfiles and resolved dependency graph** (`packages.lock.json`, `global.json`, Directory.Packages.props, NuGet cache hashes, gradle lock, npm lock). Mostly in git already; the gap is the *resolved* graph actually restored (e.g. floating versions). Capture: `dotnet list package --include-transitive --format json` per gate run. Secrets: private feed URLs may embed tokens.
  - **Shell snapshot** (functions/aliases applied to every Bash call). Risk: deleted on clean exit. Volume: KB. Secrets: possible (exported tokens in profile).
  - **`~/.claude.json` full history** (beyond 5 backups): MCP personal servers, trust decisions, project entries. Secrets: YES (OAuth/account details): encrypt.

### Gaps
- No primary source found for Codex CLI / Cursor config and version locations; not researched in this pass.
- No official doc found on whether Claude Code records its own version inside each transcript line (community knowledge says JSONL lines carry a `version` field, not verified here).

## 3. Development artifacts usually thrown away

### Takeaway
CI logs/artifacts default to 90 days on GitHub (private max 400, public max 90); local test/build outputs (TRX, binlogs, coverage, crash dumps) are typically overwritten each run; supply-chain provenance (SLSA v1 / in-toto) is the standard format for linking artifacts to builds. Since the project runs Actions only by hand (DEC-033), most evidence is local and must be harvested from the gate itself.

### Cited Findings
- GitHub Actions artifacts and logs: default retention 90 days for public and private; configurable 1-90 days (public) and 1-400 days (private) — [GitHub docs: retention](https://docs.github.com/en/organizations/managing-organization-settings/configuring-the-retention-period-for-github-actions-artifacts-and-logs-in-your-organization)
- SLSA provenance predicate type `https://slsa.dev/provenance/v1`, wrapped in in-toto `Statement/v1`; required `buildDefinition` (buildType, external/internal parameters, resolved dependencies) and `runDetails` (builder id, metadata) — [SLSA provenance v1](https://slsa.dev/provenance/v1); [GitLab SLSA provenance](https://docs.gitlab.com/ci/pipeline_security/slsa/provenance_v1)
- Older draft predicate `https://slsa.dev/provenance/v1-rc2` exists, so verifiers must check version — [SLSA v1.0-rc2 spec](https://github.com/slsa-framework/slsa/blob/ab92814d6e48f086474b05610310a30f75509944/docs/spec/v1.0-rc2/provenance.md?plain=1)
- Claude Code `/heapdump` writes `.heapsnapshot` files containing the full conversation and any credentials the process held; neither the retention sweep nor `claude purge` touches them — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- `debug/` per-session debug logs and `plans/` (plan-mode files) are swept after `cleanupPeriodDays` — [.claude directory](https://code.claude.com/docs/en/claude-directory)

### Inferences
- Inventory items:
  - **Test results per gate run** (TRX/JUnit XML, per-test duration, outcome, flaky retries, stdout of failures). Why: regression bisection, flaky-test statistics, training signal (which edits broke which tests). Capture: `dotnet test --logger trx` into an archive dir keyed by commit+run id. Risk: overwritten next run. Volume: 0.1-5 MB/run (compresses well). Secrets: test output can echo tokens/connection strings: scan.
  - **MSBuild binary logs** (`-bl`) and compiler warnings set. Why: reproducibility ("same commit, different build"), root-cause of build breaks. Risk: overwritten. Volume: 1-50 MB/build (zstd ~10x). Secrets: YES, binlogs capture environment variables and properties.
  - **Coverage reports** (Cobertura) per commit: trend + which code an agent change left untested. Volume: MB. Secrets: no.
  - **Benchmarks/perf outputs** (BenchmarkDotNet JSON, gate timing breakdown, RAM samples). Volume: KB-MB. Secrets: no.
  - **Crash dumps / heap snapshots / testhost hang dumps** (`--blame-hang-dump`, `/heapdump`). Why: post-mortem. Volume: 100 MB-GBs. Secrets: YES (full memory): encrypt, short-list access; "never delete" here conflicts with security — store encrypted, not indexed.
  - **CI logs and artifacts** when Actions are run by hand: download via `gh run view --log` / `gh run download` before day 90. Risk: 90 days default. Volume: MB/run. Secrets: masked secrets usually, but not guaranteed.
  - **PR metadata**: review comments, review states, suggested changes, check-run results, timeline (force-push events, dismissed reviews). Why: audit trail of DEC-005 independent review; training pairs (comment -> fix). Capture: `gh api` GraphQL export per PR at close-task time. Risk: survives on GitHub but disappears if repo/branch deleted; local copy needed for "never delete". Volume: KB/PR. Secrets: rarely.
  - **Local code-review findings** from reviewer subagents (structured: severity, file:line, accepted/rejected, fix commit). Mostly in transcripts but unstructured; extracting them to a table is cheap and high value.
  - **Deleted branches / worktrees / stashes**: git bundles+reflog are planned; note that Claude Code also removes orphaned worktrees after `cleanupPeriodDays` ([.claude directory](https://code.claude.com/docs/en/claude-directory)), so uncommitted worktree state should be snapshotted before the sweep.
  - **Release artifacts + SBOM + provenance**: built binaries/APKs with SHA-256, CycloneDX/SPDX SBOM, SLSA v1 provenance statement generated locally (in-toto Statement: subject digest, buildDefinition with commit + lockfile digests, runDetails with builder = local gate script version). Signing: Android keystore signing certificate fingerprint (never the key). Volume: MB per release. Secrets: signing keys YES (exclude; store only fingerprints).
  - **Android build outputs** (Gradle build scans/reports, lint reports, test XML) analogous to .NET.

### Gaps
- GitHub Actions cache retention (commonly 7 days unused) and GitHub PR/review data durability were not verified in this pass.
- GitHub artifact attestations (`actions/attest-build-provenance`) mapping to SLSA fields not verified.
- reproducible-builds.org guidance (SOURCE_DATE_EPOCH, buildinfo) not fetched.

## 4. Agent behaviour data for future learning (accept/reject, corrections, interruptions, approvals) and trace/dataset formats

### Takeaway
Claude Code already emits the core behavioural signals as OTel events (edit accept/reject by tool and language, tool decisions with source user_permanent/user_temporary/user_abort/user_reject, `tool.blocked_on_user` span = time-to-approve, active user vs CLI time, session feedback surveys). What is missing is the *outcome* link (was the change kept, reverted, reworked later?) which needs a join between transcript edits and git history, and an export into a standard trace format (OpenInference/OTel GenAI) for tools like Phoenix/Langfuse.

### Cited Findings
- `claude_code.code_edit_tool.decision` metric: `tool_name` (Edit/Write/NotebookEdit), `decision` (accept/reject), `source`, `language` — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- `tool_decision` event `source` values: `config`, `hook`, `user_permanent`, `user_temporary`, `user_abort`, `user_reject`; `classifier_verdict` allow/block for auto mode; `safety_event` carries `reason_code` (e.g. `rule:policySettings`, `hook:PreToolUse`, `classifier:auto-mode`), `grant_scope` once/session, `circuit_breaker` (e.g. `dangerousRemoval`, `outsideReadsBlocked`) — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Trace span `claude_code.tool.blocked_on_user` separates waiting-for-approval time from `tool.execution` — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- `claude_code.active_time.total` split `user` vs `cli`; `feedback_survey` event records session rating responses — [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- `file-history/<session>/` holds pre-edit snapshots for checkpoint restore, limited to the 100 most recent checkpoints and swept after `cleanupPeriodDays` — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- OpenInference span kinds include LLM, TOOL, AGENT, CHAIN, RETRIEVER (sources disagree whether 10 or 11 kinds); LLM spans carry `llm.token_count.prompt`/`completion`/`total` and `*_details.*` (e.g. cached tokens); TOOL spans `tool.name`, `input.value`, `output.value`; AGENT `agent.name`; canonical names in the OpenInference Python/TS semconv files — [Arize OpenInference span kinds](https://www.arize.com/docs/ax/concepts/otel-openinference/span-kinds); [Arize semantic conventions](https://arize.com/docs/ax/concepts/otel-openinference/semantic-conventions)

### Inferences
- Inventory items:
  - **Edit outcome ledger**: for every Edit/Write: decision (accept/reject), then survival (still present at merge? reverted? rewritten within N commits?), and test outcome after edit. Why: the best fine-tuning/preference signal (DPO-style chosen/rejected pairs) and regression-cause analysis. Capture: join transcript `tool_use` (old/new strings) + `file-history` snapshots + git blame/diff at close-task. Risk: `file-history` swept and capped at 100 checkpoints. Volume: small (derived). Secrets: same as code.
  - **Owner corrections and interruptions**: user messages that follow an assistant turn and contradict it, Esc/abort events (`user_abort`), `/rewind` usage, re-prompts. Capture: OTel `tool_decision` + transcript heuristics; tag manually-flagged "lessons". Risk: transcript-bound. Volume: tiny.
  - **Approval latency and scope** (`tool.blocked_on_user` duration, `grant_scope`, permanent vs temporary). Why: friction metrics, security audit. Capture: OTel traces beta. Risk: immediate.
  - **Rework and review loops**: number of review rounds per task, finding severity, time from DONE to merge, gate failures per task. Capture: derived from PR + reviewer reports + gate archive.
  - **Brief/prompt lineage**: brief file version (hash) -> subagent run -> result -> verdict. Enables "which brief template yields fewer rounds" and eval of prompt changes.
  - **Session rating / owner satisfaction** labels (`feedback_survey`, explicit owner "ok/no").
  - **Export formats**: keep raw JSONL as master; generate derived views on demand: OTel GenAI / OpenInference spans (for Phoenix/Langfuse), SWE-bench-like trajectories (issue, steps with thought/action/observation, final patch, test result), and chat fine-tuning JSONL (messages arrays; preference pairs). Do not lock storage into one vendor schema because all of them are still evolving.

### Gaps
- SWE-bench / SWE-agent trajectory (`.traj`) schema, OpenAI fine-tuning JSONL and preference (DPO) format, Anthropic fine-tuning availability, Langfuse and LangSmith data models were not fetched in this pass (tool budget); the format list above is from general knowledge and must be verified before being specified.
- Whether Claude Code transcripts record rejected-edit content (the proposed diff) in full was not verified from docs.

## 5. Model artifacts (local weights digests, embedding model versions, prompts, eval sets)

### Takeaway
Ollama stores models content-addressed (manifests + `sha256-<digest>` blobs), so recording the manifest digest per request is enough to pin "which weights answered"; the embedding model id + digest + parameters must be stored with every vector index or it cannot be rebuilt or compared. Official Ollama documentation of the storage layout was not found; only community sources.

### Cited Findings
- Ollama model store (default `~/.ollama/models`, or `OLLAMA_MODELS`) has `blobs/` and `manifests/` (registry/namespace/model/tag); blobs named by digest with `sha256-` prefix; manifest JSON lists layers by media type (weights `application/vnd.ollama.image.model`, plus template, license, params); copying a model needs both folders — [Medium: Inside Ollama's model storage](https://medium.com/@dewasheesh.rana/inside-ollamas-model-storage-understanding-blobs-and-manifests-06f1620dd0b2); [docs.rs modelshelf ollama.rs](https://docs.rs/crate/modelshelf/latest/source/src/scan/ollama.rs); [localaimaster offline transfer](https://localaimaster.com/blog/transfer-ollama-models-offline) (community sources, not official)
- A third-party client reports newer Ollama writing a `manifests-v2` path while keeping v1 — unconfirmed single source — [docs.rs kwaainet ollama.rs](https://docs.rs/crate/kwaainet/0.3.37/source/src/ollama.rs)

### Inferences
- Inventory items:
  - **Local model pin per request**: model tag + manifest digest + quantization + template/params layer digests + Ollama server version + runtime options (num_ctx, temperature, seed, GPU layers). Why: a retagged `qwen:latest` silently changes behaviour; reproducibility. Capture: loopback proxy enriches each record with the digest from `/api/tags` or `/api/show` (cache by tag, refresh on pull). Risk: `ollama pull` overwrites the tag immediately; old blobs pruned. Volume: bytes per request; weights themselves GBs (keep manifests always, keep weights only for models actually used in recorded decisions). Secrets: no.
  - **Remote model snapshot ids**: the exact model string returned in the response (`model` field) vs requested alias; record both. Deprecations: models get retired (e.g. Haiku 3.5 retired except on Google-managed — [Rate limits](https://platform.claude.com/docs/en/api/rate-limits)), so a recorded request cannot be replayed later: keep outputs, not only inputs.
  - **Embedding provenance per index**: embedding model id + digest, dimension, normalization, chunker version and parameters, tokenizer, source document hashes, build date. Why: without it vector indexes cannot be rebuilt, merged or compared after an embedding model change. Capture: a manifest file next to every index (`local_index` in this repo's local-llm MCP is a candidate). Risk: overwritten on reindex. Volume: KB. Secrets: indexes of private docs inherit their sensitivity.
  - **Prompt/brief/system-prompt versions** as content-addressed blobs with IDs referenced by runs (also Claude Code's own system prompt per version, available via `OTEL_LOG_RAW_API_BODIES` or the transcript).
  - **Evaluation sets and scores**: fixed task sets (e.g. past tasks with known-good patches), per-model/per-prompt scores over time, judge prompts and judge model versions. Why: before fine-tuning or switching to a personal model, a stable eval is required. Volume: small. Secrets: depends on content.
  - **Fine-tune lineage** (future): base model digest, dataset snapshot hash, hyperparameters, resulting adapter digest, eval scores.

### Gaps
- No official Ollama documentation found for the manifest layout or whether Ollama keeps any request history/logs (server log only, per general knowledge; unverified).
- DeepSeek API response metadata (headers, usage fields incl. cache hit tokens) not researched.

## 6. What is lost today if not captured (provider and tool retention)

### Takeaway
Most of the valuable metadata is lost quickly: Claude Code sweeps transcripts and much application data after 30 days by default (owner already set 36500), shell snapshots die on clean exit, file-history is capped at 100 checkpoints, only 5 `.claude.json` backups survive; Anthropic does not retain API prompts/outputs by default (except 30-day "Covered Models" and up to 2 years for flagged content), OpenAI keeps abuse logs 30 days and stored Responses 30 days; GitHub Actions logs 90 days. Provider-side storage must never be counted on as the archive.

### Cited Findings
- Claude Code `cleanupPeriodDays` default 30, minimum 1 (0 is a validation error); sweep deletes transcripts, `subagents/`, `tool-results/`, `mcp-tasks/`, `file-history/`, `plans/`, `debug/`, `paste-cache/`, `uploads/`, `session-env/`, `tasks/`, `usage-data/`, `.trash`, orphaned worktrees — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Sweep pauses (does not run) when settings cannot be read/parsed or are invalid with `cleanupPeriodDays` set; skipped in `--bare` mode; emits `retention_sweep` event; Desktop/Cowork transcripts are exempt unless `desktopSessionCleanupPeriodDays` (v2.1.248+) is set; auto memory not swept (bug before v2.1.228 could delete subfolders) — [.claude directory](https://code.claude.com/docs/en/claude-directory); [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage)
- Kept until deleted: `history.jsonl` (typed prompts with timestamp and project), `stats-cache.json` (aggregated token/cost for `/usage`) — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Transcripts and history are plaintext, not encrypted at rest; any `.env` read or printed credential lands in the session JSONL — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Session scratchpad lives under `%TEMP%\claude\<project>\<session-id>\scratchpad\` (Windows), can be cleared by the OS (e.g. on restart) and is deleted with the transcript; pasted/attached images (v2.1.275+) also live under the temp dir — [.claude directory](https://code.claude.com/docs/en/claude-directory)
- Anthropic API: conversation content not retained by default; Covered Models (Claude Fable 5/5.1, Mythos 5/5.1) require 30-day retention; code execution container data up to 30 days; flagged content may be kept up to 2 years even under ZDR — [Anthropic API and data retention](https://platform.claude.com/docs/en/build-with-claude/api-and-data-retention); search summary for batch 29-day retention — [Anthropic API and data retention](https://platform.claude.com/docs/en/manage-claude/api-and-data-retention)
- OpenAI: abuse monitoring logs up to 30 days; Responses API application state 30 days by default (`store`); background mode ~10 minutes if not stored; Files, vector stores, Conversations, evals, batches kept until deleted; ZDR/Modified Abuse Monitoring require approval — [OpenAI your data](https://developers.openai.com/api/docs/guides/your-data)
- GitHub Actions logs/artifacts 90 days default — [GitHub docs: retention](https://docs.github.com/en/organizations/managing-organization-settings/configuring-the-retention-period-for-github-actions-artifacts-and-logs-in-your-organization)

### Inferences
- Owner memory notes `cleanupPeriodDays 36500` is already set; residual risks: (a) a settings parse error pauses rather than deletes (safe), but a future managed setting would pin a lower value; (b) items NOT governed by cleanupPeriodDays still vanish: shell snapshots (clean exit), file-history beyond 100 checkpoints, `.claude.json` beyond 5 backups, scratchpad/temp images (OS temp cleanup), `.heapsnapshot` (never swept but also never archived); (c) `history.jsonl` and `stats-cache.json` are kept but are mutable (stats-cache overwritten): snapshot them.
- Provider-side logs are not an archive: for Anthropic standard API there is nothing to export later; for OpenAI, stored Responses expire in 30 days; consumer exports (ChatGPT/claude.ai) are the only provider-side history and are already planned.
- Combined "retention-risk ladder" for the writer: immediate (HTTP headers, SSE timings, per-attempt retries, MCP tool schemas, shell snapshots, Ollama tag->digest) > days (temp scratchpad, OS temp) > 30 days (default Claude Code sweep, OpenAI stored responses/abuse logs, Anthropic Covered Models) > 90 days (Actions logs) > 400 days (Actions private max).
- Secrets summary: highest-risk captured classes are raw API bodies, tool results, binlogs, crash/heap dumps, shell snapshots, settings `env`, `.claude.json`, MCP configs. Recommend: secret-scan at ingest, encrypt at rest, store secrets-bearing classes in a separate vault tier; never "redact by deletion" of the original (supersede with a redacted copy + encrypted original) to respect never-delete.

### Gaps
- Anthropic consumer (claude.ai) retention changes of 2025 (training opt-in with extended retention) were not re-verified in this pass.
- OpenAI 2025 NYT preservation order (and its end) is not mentioned in the current OpenAI data page; not verified elsewhere.
- Codex CLI, Cursor local history retention and DeepSeek API retention were not researched.
- Ollama: no evidence found on built-in request history (believed none beyond server logs; unverified).
