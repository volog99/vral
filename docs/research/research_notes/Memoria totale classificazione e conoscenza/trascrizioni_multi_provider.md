# Capturing and normalizing complete multi-provider AI transcripts into one lossless local format

Research notes, 2026-10-31. Scope: where each AI tool used by the owner stores transcripts on Windows, how complete they are, how to capture them, which canonical schema fits, normalization design, and terms of service.
Source labels: **[official]** = vendor docs/repo; **[community]** = third-party reverse engineering (format may drift); **[local]** = read-only structure inspection of this machine on 2026-10-31 (counts and key names only, no content read).

## 1. Per-tool storage, format, completeness and capture

### Takeaway
Claude Code and Codex CLI write rich, append-only JSONL locally, and these are the best sources. Claude Code also records the system prompt, tool definitions and request parameters. The main risk is Claude Code's 30-day default deletion. Cursor, Copilot, Cline, Continue and Gemini CLI keep usable but undocumented local stores that drift between versions. ChatGPT, claude.ai and Codex cloud only offer manual exports or partial CLI access, and those lose some detail. Ollama keeps no conversation log, so it has to be captured at the MCP/HTTP layer.

### Cited Findings

**Claude Code (CLI, VS Code, desktop) [official + local]**
- Transcripts are stored at `~/.claude/projects/<project>/<session>.jsonl`, which is `%USERPROFILE%\.claude` on Windows and can be moved with `CLAUDE_CONFIG_DIR`. Each transcript holds "messages, tool calls, and tool results, plus the system prompt, tool definitions, and parameters of the requests Claude Code sent the model". — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- Subagent transcripts are at `projects/<project>/<session>/subagents/`, "in the same format as the session transcript, removed with the parent session transcript when it ages out". Large tool outputs and full-size MCP images spill to `<session>/tool-results/`. Superseded or orphaned copies are kept as `<session>.orphaned-<ts>-<suffix>.jsonl` and `<session>.jsonl.superseded-<ts>`. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- **Retention:** `cleanupPeriodDays` defaults to **30 days**. The minimum is 1, and `0` fails validation. The sweep deletes transcripts, subagents, tool-results, file-history, plans, debug, paste-cache, uploads and more. Desktop/Cowork transcripts are kept at any age unless `desktopSessionCleanupPeriodDays` is set (v2.1.248+). `history.jsonl` (typed prompts) and `stats-cache.json` are kept until deleted. Since v2.1.274, images are saved under the temp directory (`CLAUDE_CODE_TMPDIR`), outside `~/.claude`. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- Transcripts are plaintext and unencrypted. "If a tool reads a `.env` file or a command prints a credential, that value is written to `projects/<project>/<session>.jsonl`". `CLAUDE_CODE_SKIP_PROMPT_HISTORY` and `--no-session-persistence` disable writing them. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- Cloud sessions (claude.ai/code) run on another machine, and their attachments are saved "in that session's own cloud environment instead, not on your machine". Their transcripts are not in local `~/.claude`. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md); [Settings in cloud sessions](https://code.claude.com/docs/en/settings)
- **Local entry-type census** (first 400 of 1,493 JSONL files, 1,323 of them subagent files, 1,453 MB in total): `assistant` 54,751; `attachment` 37,392; `user` 31,670; `queue-operation` 9,410; `atis-latch` 8,578; `last-prompt` 8,507; `api-request` 7,099; `mode`, `ai-title`, `permission-mode`, `system`, `agent-name`, `agent-setting`, `api-request-blob` 4,369; `relocated`, `worktree-state`, `bridge-session`, `file-history-snapshot`, `file-history-delta`, `pr-link`, `custom-title`, `api-request-shape`, `frame-link`, `cost-state`, plus artifact ledgers. Content-block types seen: `tool_use` 30,065, `tool_result` 29,470, `thinking` 19,269, `text` 12,605, `image` 8, `tool_addition`. `system` subtypes seen: `stop_hook_summary`, `turn_duration`, `compact_boundary`, `away_summary`, `bridge_status`, `scheduled_task_fire`, `local_command`, `model_refusal_fallback`, `permission_retry`, `agents_killed`. Top-level keys include `uuid`, `parentUuid`, `isSidechain`, `sessionId`, `requestId`, `promptId`, `timestamp`, `version`, `cwd`, `gitBranch`, `entrypoint`, `userType`, `message`. — [local] `%USERPROFILE%\.claude\projects`
- The `api-request` / `api-request-blob` / `api-request-shape` entries seen locally appear to be how the documented "system prompt, tool definitions, and parameters" are persisted. **Undocumented**: there is no official per-entry schema, so the names above are observed, not specified. — [local]; [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- Thinking on Claude 5-family models defaults to `display: "omitted"`, which returns an empty `thinking` field with an encrypted `signature`. Unless the client requests `summarized`, a transcript's `thinking` blocks may contain only signatures. No setting returns the raw chain of thought. — [Anthropic thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- Capture options: hooks receive common input fields such as `scratchpad_dir` (documented) and `transcript_path`. Retention can be raised, and the owner's memory notes it was already set to 36500. — [Hooks common input fields](https://code.claude.com/docs/en/hooks#common-input-fields) (the `transcript_path` field was not re-fetched in this pass; verify)

**OpenAI Codex CLI / app [community + local]**
- Each session is one JSONL file at `~/.codex/sessions/YYYY/MM/DD/rollout-<ts>-<uuid>.jsonl`. The first line is a session header (`cwd`, `id`, `cli_version`, `originator`). `response_item` records hold what the model saw (messages, `function_call`/`custom_tool_call` and the matching `*_output` joined by `call_id`, `web_search_call`). `event_msg` records are the UI/lifecycle log (`exec_command_end`, `token_count` with **cumulative** `info.total_token_usage`, `task_started`/`task_complete`). User prompts appear **twice** (event_msg and response_item), and the schema has shifted between versions. — [Daniel Vaughan, Codex rollout format (community)](https://codex.danielvaughan.com/2026/06/01/codex-cli-session-history-local-search-rollout-format-knowledge-mining/); [txcript codex format (community)](https://docs.rs/crate/txcript/latest/source/docs/formats/codex.md); [Codex forensics (community)](https://codex.danielvaughan.com/2026/06/05/codex-cli-session-forensics-jsonl-post-mortems-codex-trace-cass-ccusage/)
- On this machine, one rollout contains `session_meta`, `turn_context`, `world_state`, `response_item/{message, reasoning, function_call, function_call_output}`, `event_msg/{item_completed, token_count, task_started, task_complete, thread_settings_applied}` and a top-level `token_usage_record`. These are newer types than the community docs describe, which confirms the drift. `~/.codex` also holds `session_index.jsonl`, `state_5.sqlite`, `thread_history_1.sqlite`, `queue_1.sqlite`, `rollout-migrations/`, `attachments/`, `transcription-history.jsonl` and `auth.json` (credentials, must be excluded). There are 7 rollout files, and `archived_sessions/` is empty. — [local] `%USERPROFILE%\.codex`
- `response_item/reasoning` items exist, but OpenAI reasoning is normally summary or `encrypted_content` only. OpenInference provides an `encrypted_content` slot for it. — [local]; [OpenInference spec](https://github.com/Arize-ai/openinference/blob/main/spec/semantic_conventions.md)
- **Codex cloud:** `codex cloud list` (`--env`, `--json`, `--limit 1–20`, `--cursor`), `status`, `diff [--attempt N]` and `apply` are documented by third parties. **No log/transcript export command was found.** — [unified-agent-api-codex (community)](https://docs.rs/crate/unified-agent-api-codex/latest/source/examples/cloud_tasks.rs); [Codex cloud delegation (community)](https://codex.danielvaughan.com/2026/05/19/codex-cli-cloud-delegation-workflows-plan-locally-execute-remotely-apply-diffs/)

**Cursor [community + local]**
- Root: `%APPDATA%\Cursor\User`, with the main database at `globalStorage\state.vscdb` (SQLite, with `-wal`/`-shm` sidecars). It has a `composerHeaders` table (one row per session: `composerId`, `workspaceId`, `createdAt`, `lastUpdatedAt`, `isArchived`, `isSubagent`…). Bodies are in `cursorDiskKV`: `composerData:<cid>` (`_v` 17, `modelConfig`, `fullConversationHeadersOnly` which sets order) and `bubbleId:<cid>:<bubbleId>` (`_v` 3). Bubble fields: `type` 1=user/2=assistant, `text`, `richText`, `context`, `thinking{text,signature}`, `toolFormerData{tool,name,toolCallId,params(JSON string),status,result}`, `modelInfo.modelName`, `tokenCount{inputTokens,outputTokens}` (all zeros is the serializer default, not real usage) and `createdAt`. Missing: git branch, CLI version, stop_reason. Thinking is often signature-only. "Format is reverse-engineered and undocumented", observed on Cursor 3.16–3.17.8 (macOS). — [txcript cursor-desktop format (community)](https://docs.rs/crate/txcript/latest/source/docs/formats/cursor-desktop.md)
- Sources disagree on where the session list lives: workspace `ItemTable` `composer.composerData` versus global `cursorDiskKV`. Older per-workspace stores exist. — [cursor-history (community)](https://tomevault.io/tome/S2thend/cursor-history); [Medium guide](https://medium.com/@furry_ai_diary/how-to-find-my-old-cursor-chats-a-complete-guide-bea510218c23)
- The database can grow without bound (about 50 bubble rows per visible message, reports of 30–96 GB, startup failure near 51.7 GB). The in-app "Export Chat" command is the official way to keep a copy. Forum advice is to always copy `state.vscdb` together with its `-wal`. — [Cursor forum 170508](https://forum.cursor.com/t/agent-chat-db-state-vscdb-grows-without-bound-50-bubble-rows-per-visible-message-96-gb-and-climbing/170508); [Cursor forum 167641](https://forum.cursor.com/t/state-vscdb-grows-to-30gb-due-to-bubbleid-agentkv-entries/167641)
- This machine has `globalStorage\conversation-search.db` and `anysphere.cursor-agent-*` folders, plus `%USERPROFILE%\.cursor\{agents,projects,ai-tracking}`. These are newer stores that no source documents. — [local]
- Cursor also authored the **Agent Trace** spec (see §3), and the `ai-tracking` folder may relate to it (unverified).

**Gemini CLI (future) [official + community]**
- Manual `/chat save <tag>` checkpoints go to `~/.gemini/tmp/<project_hash>/` and are project-scoped (`/chat list|resume|delete`). — [Gemini CLI commands (official)](https://geminicli.com/docs/reference/commands)
- Automatic recording (per `@google/gemini-cli-core` 0.58.0): `~/.gemini/tmp/<project>/chats/session-<YYYY-MM-DDTHH-MM>-<id8>.jsonl`, with metadata on the first line and subagent transcripts in a folder named after the parent session ID. The legacy `session-*.json` was a single document rewritten on every update. — [agent-top-core gemini harness (community)](https://docs.rs/agent-top-core/0.9.2/src/agent_top_core/harness/gemini.rs.html)
- A claim that Gemini CLI is migrating to "Antigravity CLI" (announced 2026-05-19) is **unverified**. — [horadecodar (community, unverified)](https://horadecodar.com.br/limite-do-gemini-cli/). `~/.gemini` does not exist on this machine [local].

**GitHub Copilot Chat in VS Code (future) [community]**
- Sessions are in `%APPDATA%\Code\User\workspaceStorage\<hash>\chatSessions\`, plus `globalStorage\emptyWindowChatSessions\`. Older builds wrote one JSON object (v3) per session. Current builds write a `.jsonl` **delta log** (first line is a snapshot, later lines are patches), and metadata is in `state.vscdb`. "Chat: Export Session…" exists in the UI. — [remember-mcp-vscode wiki (community)](https://github.com/NiclasOlofsson/remember-mcp-vscode/wiki/VS-Code-Copilot-Chat-Session-Files-Technical-Guide); [claudex copilot provider (community)](https://docs.rs/crate/claudex/latest/source/src/providers/copilot_vscode.rs); [chasm-cli schema versions (community)](https://docs.rs/crate/chasm-cli/latest/source/src/schema/versions.rs)

**Cline / Roo Code (future) [official + community]**
- VS Code: `globalStorage\saoudrizwan.claude-dev\` holds `state/taskHistory.json` (index only) and `tasks/<taskId>/{api_conversation_history.json, ui_messages.json, task_metadata.json}`, plus `checkpoints/` (a shadow git repository). The newer CLI/home layout is `~/.cline/data/tasks/<taskId>/`. Every VS Code variant has its own tree. The "Cline: Reconstruct Task History" command rebuilds the index. Roo Code uses `globalStorage\rooveterinaryinc.roo-cline\tasks\`. — [Cline prompt storage (official)](https://docs.cline.bot/enterprise-solutions/monitoring/prompt-storage.md); [Cline task history recovery (official)](https://docs.cline.bot/troubleshooting/task-history-recovery.md); [codeburn cline provider (community)](https://raw.githubusercontent.com/getagentseal/codeburn/main/docs/providers/cline.md)
- `api_conversation_history.json` is the raw Anthropic-style message array (model-facing), and `ui_messages.json` is the display stream. This dual-log split is the same pattern as Codex. — [terraphim cline connector (community)](https://docs.rs/crate/terraphim_sessions/1.20.3/source/src/connector/cline.rs)

**Aider (future) [community]**
- `<project>/.aider.chat.history.md` is informal Markdown: `# aider chat started at YYYY-MM-DD HH:MM:SS` session headers, `####` user turns, plain assistant text, and `>` tool output. The location is set with `--chat-history-file` / `AIDER_CHAT_HISTORY_FILE`. It is lossy (no tool-call structure, no usage). — [terraphim aider connector (community)](https://docs.rs/crate/terraphim_sessions/latest/source/src/connector/aider.rs); [lore-cli aider watcher (community)](https://docs.rs/lore-cli/0.2.0/lore_cli/capture/watchers/aider/index.html)
- I found no source on the `.aider.llm.history` format.

**Continue (future) [community]**
- Sessions are at `~/.continue/sessions/<id>.json` (`sessionId`, `title`, `history[]` of `{message{role,content}, contextItems}`). Older releases used a single `sessions.json`. Timestamps are only in the index (`dateCreated`, epoch-ms string). Roles include `thinking` and `tool`. — [lore-cli continue watcher (community)](https://docs.rs/crate/lore-cli/latest/source/src/capture/watchers/continue_dev.rs); [sessionwiki continue adapter (community)](https://docs.rs/crate/sessionwiki/latest/source/src/adapters/continue_dev.rs)

**ChatGPT Plus export [community]**
- `conversations.json` is an array of conversations. Each has a `mapping` dict of nodes `{id, message, parent, children[]}`, and the root has `message: null`. Edits and regenerations create **sibling branches**, so the tree must be kept, not flattened. Skip empty system scaffolding and guard against cycles. Text sits in `content.parts`. — [khive mirror-parse (community)](https://docs.rs/crate/khive-pack-session/latest/source/docs/api/mirror-parse.md); [gist DFS parser (community)](https://gist.github.com/amane-katagiri/e68857257e144544b9cca4f3ab7fdabf); [microscope-memory chatgpt.rs (community)](https://docs.rs/crate/microscope-memory/1.2.0/source/src/chatgpt.rs); [AI Chat Export Normalizer](https://apify.com/z3n_m4nt1s/ai-chat-export-normalizer.md)

**claude.ai export [official + community]**
- The export link is emailed and "expires 24 hours after delivery", and you must be signed in to download. — [Anthropic support 9450526 (official)](https://support.claude.com/en/articles/9450526-how-can-i-export-my-claude-data)
- Third parties describe a ZIP containing `conversations.json` with `chat_messages[]` (`sender` human/assistant, content blocks). Deleted chats and memory are not included, and the format "has reportedly changed over time". The guides reportedly disagree on whether a model id is present. — [AI Chat Export Normalizer (community)](https://apify.com/z3n_m4nt1s/ai-chat-export-normalizer.md); [ai-chat-importer guide (community)](https://ai-chat-importer.com/blog/how-to-export-claude-conversations); [memorylake guide (community)](https://www.memorylake.ai/blogs/read-your-claude-data-export)

**Ollama [local]**
- `%USERPROFILE%\.ollama` holds only `history` (112 bytes, CLI prompt recall), `config.json`, `server.json`, `models/` and an `id_ed25519` keypair. There is **no conversation store**. Calls made through the owner's MCP server must be logged by that server or by an HTTP proxy in front of `localhost:11434`. — [local]

**DeepSeek V4 (API executor)**: no client-side store exists. Capture must happen at the API layer (§2).

### Inferences
- Tier the sources by fidelity:
  - **A (model-facing, structured):** Claude Code JSONL, Codex `response_item`, Cline `api_conversation_history.json`, and proxy-captured API traffic.
  - **B (structured, lossy):** Cursor bubbles, Copilot, Continue and Gemini CLI.
  - **C (export-only):** ChatGPT and claude.ai `conversations.json`.
  - **D (text-only):** Aider Markdown.
  - The normalized layer should record the tier per conversation, so consumers know that missing thinking or usage is a property of the source, not a bug.
- Several tools keep two parallel logs (Codex `response_item`/`event_msg`, Cline api/ui, Copilot snapshot plus deltas). The adapter must choose the model-facing log as the canonical message stream and join UI events as annotations, or prompts will be duplicated.
- The real loss risks are retention (Claude Code's 30-day default, with images now in `%TEMP%`, which the OS may clear), Cursor's database bloat and rewrites, and cloud-only sessions (Codex cloud, claude.ai/code cloud). The archiver should copy files on change (append-offset tailing for JSONL, SQLite online-backup API for `.vscdb` and `.sqlite`) rather than read them in place later.
- Never archive credential files: `~/.codex/auth.json`, `~/.claude/.credentials.json` and `~/.ollama/id_ed25519`. Transcripts themselves can contain secrets, so the archive needs encryption at rest and a secret scanner on the derived layer.

### Gaps
- No official schema exists for Claude Code JSONL entry types, Codex rollouts, Cursor, Copilot or the claude.ai/ChatGPT exports. All field lists are observed or community-sourced and version-specific.
- ChatGPT export frequency limits and link expiry were not found in this pass, and neither was the official OpenAI help article content.
- I found no way to get Codex cloud task transcripts, as opposed to diffs, and no API for claude.ai/code cloud session transcripts beyond what lands locally through Remote Control or teleport.
- No source covers the purpose of Cursor `conversation-search.db`, `~/.cursor/agents` or `~/.cursor/ai-tracking`.
- I did not verify whether Claude Code `api-request-blob` stores full request bodies or a reference.

## 2. API-level capture (DeepSeek, OpenAI, Anthropic, Ollama): proxy versus SDK wrapper

### Takeaway
A **local, loopback-only recording proxy that streams raw bytes through and tees them to disk** is the most reliable lossless capture for directly called models. It records exactly what went on the wire, including SSE chunks, `reasoning_content`, thinking signatures and usage, regardless of which SDK the caller uses. LiteLLM-style gateways normalize traffic and have shown logging bugs. Hosted observability tools (Helicone cloud, Langfuse cloud) would send transcripts to third parties and are excluded by the privacy requirement.

### Cited Findings
- **DeepSeek:** the chain of thought "is returned via the `reasoning_content` parameter, at the same level as `content`". When streaming it arrives in `delta.reasoning_content`. Without tools, sending it back is ignored. **With tools it "must be fully passed back to the API in all subsequent requests", or "the API will return a 400 error"**. Thinking is "enabled by default" with effort `high`. It is controlled with `thinking:{type}` (passed through `extra_body` in the OpenAI SDK) and `reasoning_effort`, or `output_config.effort` in Anthropic format. — [DeepSeek thinking mode (official)](https://api-docs.deepseek.com/guides/thinking_mode/)
- DeepSeek serves both an OpenAI-format endpoint (`https://api.deepseek.com`) and an Anthropic-format one (`https://api.deepseek.com/anthropic`). The current model names are `deepseek-flash` (served by DeepSeek-V4.1-Flash-1017) and `deepseek-v4-pro`, and the legacy `deepseek-v4-flash` is still accepted. — [DeepSeek reasoning model guide (official)](https://api-docs.deepseek.com/guides/reasoning_model)
- Hosted DeepSeek variants differ: Huawei's MaaS says to keep only `role`/`content` in history, which conflicts with the native rule. — [Huawei Cloud MaaS](https://support.huaweicloud.com/intl/pt-br/model-call-maas/model-call-005.html)
- **Anthropic thinking:**
  - `display` can be `"summarized"` (the default on Opus/Sonnet 4.6 and earlier), `"omitted"` (empty `thinking`, encrypted `signature`; the default on Claude 5-family, Opus 4.7/4.8 and Haiku 5.5) or `"updates"` (beta `thinking-display-updates-2026-08-18`).
  - "No `display` setting returns the raw chain of thought."
  - Summaries are produced "by a different model", and you are "charged for the full thinking tokens… The billed output token count does not match the count of tokens you see".
  - `redacted_thinking` blocks carry encrypted `data` with no readable text.
  - When streaming, `thinking_delta` events inside `content_block_delta` are followed by one `signature_delta` before `content_block_stop`.
  - With tool use, thinking blocks must be passed back "complete and unmodified", and you "can't rearrange, edit, or partially drop them".
  - — [Anthropic thinking (official)](https://platform.claude.com/docs/en/build-with-claude/thinking)
- Anthropic reports the thinking share of output in `usage.output_tokens_details.thinking_tokens`, and when streaming this breakdown appears only on the final `message_delta`. Manual `budget_tokens` thinking is deprecated, and 4.7+ models reject it. — [Anthropic extended thinking (official)](https://platform.claude.com/docs/en/build-with-claude/extended-thinking)
- **LiteLLM proxy:** request and response content is **not stored by default**. `store_prompts_in_spend_logs` (in `general_settings` or the UI toggle) writes messages and responses into the `LiteLLM_SpendLogs` table. — [LiteLLM UI logs (official)](https://docs.litellm.ai/docs/proxy/ui_logs); [LiteLLM v1.59.0 release notes](https://docs.litellm.ai/release_notes/v1.59.0). A bug report for v1.77.2 says rows had empty `{}` messages and responses even with the flag on. — [BerriAI/litellm #15641](https://github.com/BerriAI/litellm/issues/15641). I found no documentation of how LiteLLM stores streamed `reasoning_content`.
- **Langfuse** is OpenTelemetry-based and batches traces in the background. Short-lived processes "must call `flush()`" or "buffered traces may be lost". It can be self-hosted. — [Langfuse data model (official)](https://langfuse.com/docs/observability/data-model)

### Inferences
- **Recommended design: a capture-proxy in .NET, which is the natural fit with Ryzhuk.Assistant's Kestrel host.**
  - It binds only to `127.0.0.1` and acts as a reverse proxy per upstream: `/deepseek` → api.deepseek.com, `/anthropic` → api.anthropic.com, `/openai` → api.openai.com and `/ollama` → localhost:11434.
  - Clients point their `base_url` at it.
  - For each exchange it writes the raw request bytes, response headers, and response body **as received**. For SSE it records every chunk with arrival time.
  - Streams go to append-only files in the immutable archive, keyed by a request id. Reassembly (accumulating `delta.reasoning_content` and `delta.content`, or Anthropic `content_block_delta` into blocks) happens later in the derived layer. This keeps the archive lossless even if reassembly code has bugs.
- This avoids SDK wrappers, which miss calls made by other tools and cannot see the wire format. It also avoids mitmproxy-style TLS interception, which needs a trusted root certificate and is riskier. Reverse proxying by `base_url` needs no certificate.
- **API keys:** a proxy that injects keys becomes a credential holder. A safer option is pass-through, where the client still sends its own key and the proxy just forwards it. Either way:
  - strip `Authorization`, `x-api-key` and `api-key` headers before writing to disk;
  - refuse to bind to non-loopback interfaces;
  - give the archive owner-only ACLs and encryption at rest.
  - If keys are injected, keep them in Windows DPAPI/Credential Manager, never in config.
- Capturing "full thinking" is impossible for Anthropic, which gives summaries or signatures only, and for OpenAI reasoning models, which give summaries or `encrypted_content`. The schema must store the **opaque signature or encrypted payload verbatim**, because it is needed for faithful replay and DeepSeek-style continuation, and must flag `reasoning.visibility = summarized | omitted | redacted | full`.
- Cost is not in any response. It must be computed in the derived layer from a versioned price table, with a `cost.source = computed|provider_reported` flag. Cursor and ACP may report cost directly.

### Gaps
- I did not verify current self-hosted Helicone capabilities, licence or streaming handling.
- I did not find documented LiteLLM behaviour for `reasoning_content` in spend logs.
- I did not fetch the DeepSeek usage fields (`reasoning_tokens`, `prompt_cache_hit_tokens`) from the official API reference.

## 3. Canonical schemas: which can represent everything without loss

### Takeaway
No single standard is both stable and lossless. OpenTelemetry GenAI has the best-designed **message-part model**, including reasoning, server tool calls and blobs, but is entirely "Development" status as of mid-2026. OpenInference has the most explicit slots for reasoning signatures and encrypted content, plus a parent/child agent graph and cost fields. Langfuse and ACP are useful as targets or projections, not as the storage format. Agent Trace is about code attribution, not transcripts. The best approach is an **own internal schema modeled on OTel GenAI message parts**, with lossless round-trip projections to OTel and OpenInference.

### Cited Findings
- **OTel GenAI status:**
  - The conventions moved out of core semantic-conventions into `open-telemetry/semantic-conventions-genai`, and the old page "is no longer maintained". — [opentelemetry.io gen-ai spans (redirect notice)](https://opentelemetry.io/docs/specs/semconv/gen-ai/gen-ai-spans/); [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai)
  - Secondary analyses from July 2026 report that every `gen_ai.*` attribute, span, metric and event carries the **"Development"** badge, with none Stable. The move came with v1.42.0 on 2026-06-12, and the new repo had no tagged release as of 2026-07-16. — [dev.to azena-ai (secondary)](https://dev.to/azena-ai/opentelemetrys-genai-semantic-conventions-are-not-stable-yet-heres-what-actually-shipped-in-2026-3mke); [dev.to mr_manushukla (secondary)](https://dev.to/mr_manushukla/opentelemetry-genai-conventions-zero-stable-genai-attributes-in-2026-and-what-to-ship-anyway-1l5h)
  - Some blogs claim stability since v1.37, which these analyses contradict. — [Dash0 explainer](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained)
  - The JS package marks `gen_ai.input.messages` as experimental. — [OTel JS ATTR_GEN_AI_INPUT_MESSAGES](https://open-telemetry.github.io/opentelemetry-js/variables/_opentelemetry_semantic-conventions.incubating.ATTR_GEN_AI_INPUT_MESSAGES.html)
- **OTel message model:**
  - Messages are role-tagged objects with a `parts[]` array.
  - Part types: `TextPart`, `ToolCallRequestPart`, `ToolCallResponsePart`, **`ReasoningPart`**, `BlobPart`, `FilePart`, `UriPart`, `ServerToolCallPart`, `ServerToolCallResponsePart` and `GenericPart`.
  - The JSON schemas are `gen-ai-input-messages.json` and `gen-ai-output-messages.json`.
  - `gen_ai.system_instructions` is a separate attribute.
  - Agent operations are `create_agent` and `invoke_agent` (CLIENT, or INTERNAL for in-process frameworks), and tools use `execute_tool`.
  - — [Microsoft OTel distro messages module](https://learn.microsoft.com/en-us/python/api/microsoft-opentelemetry/microsoft.opentelemetry.a365.core.models.messages); [OTel LLM call examples](https://opentelemetry.io/docs/specs/semconv/gen-ai/non-normative/examples-llm-calls/index.md); [Kong OTel attribute reference](https://developer.konghq.com/ai-gateway/llm-open-telemetry); [dev.to analysis](https://dev.to/azena-ai/opentelemetrys-genai-semantic-conventions-are-not-stable-yet-heres-what-actually-shipped-in-2026-3mke)
- **OpenInference (Arize):**
  - `openinference.span.kind` ∈ {LLM, EMBEDDING, CHAIN, RETRIEVER, RERANKER, TOOL, AGENT, GUARDRAIL, EVALUATOR, PROMPT, DECISION}.
  - Messages use flattened `llm.input_messages.<i>.message.{role,content,contents.<j>.message_content.*,tool_calls,tool_call_id}`.
  - Tokens: `llm.token_count.{prompt,completion,total}`, `prompt_details.cache_read/cache_write` and `completion_details.reasoning`. Cost: `llm.cost.{prompt,completion,total}` in USD.
  - Identity and graph: `session.id`, `user.id`, `agent.name` and `graph.node.id`/`graph.node.parent_id`.
  - **Reasoning** is `message_content.type="reasoning"`, with `signature`, `data` (Anthropic `redacted_thinking`), `encrypted_content` (OpenAI) and `id` preserved. Images are `message_content.image.image.url` (URL or base64).
  - — [OpenInference semantic conventions](https://github.com/Arize-ai/openinference/blob/main/spec/semantic_conventions.md)
- **Langfuse:** traces group observations by `trace_id`. Observations nest and include generations, events and spans, with more types on a separate page. Sessions group traces, for example a chat thread. Trace attributes (`user_id`, `session_id`, `tags`, `metadata`) propagate onto every observation, and metadata is a "Flexible key-value store". — [Langfuse data model](https://langfuse.com/docs/observability/data-model)
- **Agent Client Protocol (Zed), v1:**
  - `session/prompt` takes content blocks, and the turn ends with a `stopReason` ∈ {end_turn, max_tokens, max_turn_requests, refusal, cancelled}.
  - Streaming arrives as `session/update` variants: `user_message_chunk`, `agent_message_chunk`, `agent_thought_chunk`, `tool_call`, `tool_call_update` (pending → in_progress → completed), `plan`, `usage_update` (`used`, `size`, optional `cost{amount,currency}`), `compaction_update` and `compaction_summary_chunk`.
  - `messageId` groups chunks, and `session/load` replays history.
  - — [ACP prompt turn](https://agentclientprotocol.com/protocol/prompt-turn)
- **Agent Trace (Cursor, Jan 2026):** v0.1.0-draft "Proposal"/RFC. It is a vendor-neutral record of **which code was written by AI or human** (contributor types human/AI/mixed/unknown), is VCS-agnostic, and does not cover legal ownership. Thoughtworks Radar placed it at "Assess" in April 2026, with support from Cline, OpenCode and Git AI. — [agent-trace.dev](https://agent-trace.dev/); [Thoughtworks Radar](https://www.thoughtworks.com/radar/platforms/agent-trace); [Classmethod write-up](https://dev.classmethod.jp/en/articles/agent-trace-jujutsu-ai-code-tracking/)
- txcript, a community tool, already normalizes about 18 formats (amp, chatgpt, claude-chat, claude-code, codex, cowork, cursor, cursor-desktop, opencode, grok, …) through a "Common" model. It reports that going through Common loses image blocks, encrypted thinking and some Bash fields, while "native load is byte-for-byte". — [txcript cursor-desktop doc](https://docs.rs/crate/txcript/latest/source/docs/formats/cursor-desktop.md)

### Inferences
- How each schema covers the required features (✓ native, ~ partial or extension, ✗ none):

| Feature | OTel GenAI | OpenInference | Langfuse | ACP | HF chat template |
|---|---|---|---|---|---|
| Multi-turn, roles | ✓ | ✓ | ✓ (I/O JSON) | ✓ | ✓ |
| Tool calls, parallel | ✓ parts | ✓ indexed | ~ | ✓ by id | ✓ `tool_calls[]` |
| Server-side tools (web search) | ✓ ServerToolCall | ~ | ~ | ~ | ✗ |
| Subagents and handoffs | ✓ invoke_agent spans | ✓ graph.node | ✓ nested | ✗ (per session) | ✗ |
| Reasoning, with signature or encrypted payload | ✓ ReasoningPart (opaque fields need extension) | ✓ explicit signature/data/encrypted_content | ~ | ✓ thought chunk (text only) | ~ (some templates have `reasoning_content`) |
| Attachments | ✓ Blob/File/Uri | ✓ image | ~ | ✓ resource | ✗ |
| Token usage, cache, reasoning tokens | ✓ | ✓ | ✓ | ~ context only | ✗ |
| Cost | ✗ | ✓ | ✓ | ~ | ✗ |
| Branches (ChatGPT edit trees) | ✗ | ✗ | ✗ | ✗ | ✗ |
| Raw-byte provenance | ✗ | ✗ | ✗ | ✗ | ✗ |

  The HF row is from general knowledge, not fetched this pass.
- **No standard covers conversation branching or raw-byte provenance**, so both must be first-class in the internal schema.
- OTel's span tree is a good fit for **traces** (agent → LLM call → tool call). The **conversation** is better modeled as a DAG of messages, because Claude Code `parentUuid` and ChatGPT `mapping` are already DAGs. The internal model should have both a message DAG and a span tree, linked by ids.
- Because OTel GenAI is still "Development", pin a specific commit of `semantic-conventions-genai` and treat the OTel exporter as a versioned projection, not the source of truth.

### Gaps
- I did not obtain the verbatim OTel JSON schema for `ReasoningPart`, for example whether it has a signature or encrypted field. Read `gen-ai-input-messages.json` at a pinned commit.
- I did not verify the Langfuse observation types beyond generation, span and event, or its `usage_details`/`cost_details` fields. Check the observation-types page.
- I did not fetch the HF chat template docs. The MCP message model (tools/call request and result content types) was not fetched in this pass either.

## 4. Normalization design

### Takeaway
Use two layers. The first is an immutable, content-addressed raw archive. The second is a derived store whose every normalized record points back to `(raw_blob_sha256, byte_offset, byte_length)` and keeps all fields it does not understand in an extension bag. Adapters are versioned per source format, tested against golden files, and fail closed on unknown shapes. Deduplication uses provider-native ids first and content hashes second.

### Cited Findings
- Tools keep superseded and orphaned copies of a transcript, such as Claude Code `*.orphaned-*.jsonl` and `*.jsonl.superseded-*`, so the same session can exist in several raw files. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)
- Codex rollouts carry each user prompt twice (event_msg and response_item). Token usage is cumulative, and the schema has shifted across versions. — [Codex rollout format (community)](https://codex.danielvaughan.com/2026/06/01/codex-cli-session-history-local-search-rollout-format-knowledge-mining/)
- Cursor rows carry explicit version stamps (`composerData` `_v` 17, bubble `_v` 3), and `tokenCount` zeros are a serializer default. — [txcript cursor-desktop](https://docs.rs/crate/txcript/latest/source/docs/formats/cursor-desktop.md)
- Copilot moved from a v3 JSON snapshot to a JSONL snapshot-plus-patches log. — [remember-mcp-vscode wiki](https://github.com/NiclasOlofsson/remember-mcp-vscode/wiki/VS-Code-Copilot-Chat-Session-Files-Technical-Guide); [chasm-cli versions.rs](https://docs.rs/crate/chasm-cli/latest/source/src/schema/versions.rs)
- Continue moved from a single `sessions.json` to per-session files. — [lore-cli continue watcher](https://docs.rs/crate/lore-cli/latest/source/src/capture/watchers/continue_dev.rs)
- Gemini moved from a rewritten JSON file to JSONL. — [agent-top-core gemini](https://docs.rs/agent-top-core/0.9.2/src/agent_top_core/harness/gemini.rs.html)
- Thinking blocks must round-trip unchanged (Anthropic), and DeepSeek `reasoning_content` must be replayed in tool sessions. Normalization that rewrites these would break replay. — [Anthropic thinking](https://platform.claude.com/docs/en/build-with-claude/thinking); [DeepSeek thinking mode](https://api-docs.deepseek.com/guides/thinking_mode/)

### Inferences
**Proposed canonical model.** These are internal design notes derived from the findings above.
- `Conversation {conv_id, source_tool, source_format@version, fidelity_tier A–D, provider_conversation_id, title, started_at, ended_at, workspace/cwd, git_branch, parent_conv_id (subagent or fork), ext{}}`.
- `Message {msg_id, conv_id, parent_msg_ids[] (DAG: edits, branches, Claude parentUuid, ChatGPT mapping), role (system|developer|user|assistant|tool|agent), author{kind human|model|tool|subagent, model_id, agent_name}, created_at, parts[], usage?, stop_reason?, is_sidechain, provenance[], ext{}}`.
- `Part` follows the OTel union: `text | reasoning{text?, visibility, signature?, encrypted?, redacted_data?} | tool_call{call_id, name, args_raw (string, never re-serialized), server_side?} | tool_result{call_id, content parts, is_error} | blob{mime, sha256, ref} | uri | file | generic{raw}`.
- `Span {span_id, parent_span_id, kind agent|llm|tool|handoff|compaction, conv_id, msg_range, model, request_params, usage{input, output, cache_read, cache_write, reasoning}, cost{amount, currency, source computed|reported, price_table_version}}`.
- `Provenance {raw_blob_sha256, byte_offset, byte_length, line_no?, json_pointer?, adapter_id@version, extracted_at}`.

**Raw pointer.**
- The archive stores each captured file version as a content-addressed blob (SHA-256).
- For an append-only JSONL file, each new capture of the tail is its own blob segment, or the blob is the whole file at that time with an `(offset, length)` per line. Either way, a normalized record cites exact bytes.
- For SQLite sources such as Cursor and the Codex sqlite files, snapshot with the SQLite online backup API. The pointer is then `(blob, table, rowid/key, json_pointer)`, because byte offsets inside a DB page are not meaningful.

**Extension bag.**
- Every JSON key an adapter does not map goes into `ext` under a source namespace (`ext["claude_code"]`, `ext["codex"]`, …), unchanged.
- The adapter test asserts that **mapped + ext == original** (a round-trip key-coverage check). This is how "lossless" is proven, not assumed.

**Versioned adapters and golden files.**
- There is one adapter per `(tool, format_version)`.
- Golden-file tests use small, redacted real samples: raw input → expected canonical JSON, plus a projection to OTel/OpenInference.
- Every adapter emits an **unknown-shape report**: new entry `type` values (for example the Claude Code `atis-latch` or Codex `world_state` types found locally), new keys and changed `_v` stamps.

**Format-change detection.**
- Before parsing, fingerprint every raw record as its type plus a sorted key set.
- A fingerprint not seen in the adapter's known set means the record is quarantined: raw is kept, normalization is skipped for that record, and the owner is alerted. Fail closed rather than silently dropping data.
- Also watch the tool's version stamp (Claude Code `version`, Codex `cli_version`, Cursor `_v`).

**Deduplication across paths** (hook plus JSONL, proxy plus Claude Code transcript, export plus local):
1. Use a natural key first: provider message or request id (Anthropic `msg_…`/`requestId`, OpenAI response id, Codex `call_id`, Claude `uuid`).
2. If there is none, use a content hash of `(role, normalized text, tool call ids, timestamp bucket)`.
3. Keep **all** provenance pointers on the surviving record. Do not delete the duplicate's raw data.
4. Proxy captures are the highest-fidelity view of an API call. Tool transcripts give the agent-level structure, so link them as `Span.llm` ↔ `Message`, not as duplicates.
5. For Codex's double user prompt, prefer `response_item` and attach the `event_msg` as provenance.

**Cumulative-to-delta.**
- Codex `token_count` is cumulative, so store the raw values and derive per-turn deltas in the derived layer.
- Treat Cursor zero token counts as `unknown`, not 0.

**Rebuildability.** The derived DB must be dropped and rebuilt from the archive by re-running the adapters, and the rebuild output must match. That makes the derived layer disposable and verifiable.

### Gaps
- No published reference implementation of byte-span provenance for chat transcripts was found. The design above is synthesized.
- The comparative completeness of txcript's "native" model was not examined (its licence and schema were not fetched).

## 5. Legal and terms-of-service notes

### Takeaway
Keeping local copies of your own transcripts and exports is consistent with consumer terms: providers offer exports, and OpenAI assigns output ownership to the user. The real restrictions are on **automated or programmatic extraction from app UIs**, which OpenAI's terms prohibit. Use official exports, local files the tools write themselves, and your own API traffic through a local proxy. Do not scrape the ChatGPT or claude.ai web UIs.

### Cited Findings
- OpenAI Terms of Use (Dec 2024 version and later revisions): "you (a) retain your ownership rights in Input and (b) own the Output". Prohibited uses include "automatically or programmatically extract[ing] data or Output" and using Output to develop competing models. — [OpenAI Terms of Use 2024-12-11 copy](https://open.windriver.com/info/uni-license-list/licenses/openai-tou-20241211.html); [OpenAI EU terms 2025-04-29 revision](https://openai.com/policies/eu-terms-of-use/revisions/2025-04-29/)
- Anthropic provides an official data export (Settings → Privacy, with the link valid for 24 hours), which implies that keeping exported data locally is sanctioned. — [Anthropic support 9450526](https://support.claude.com/en/articles/9450526-how-can-i-export-my-claude-data)
- Claude Code itself writes full plaintext transcripts locally by design and documents them. — [Claude directory reference](https://code.claude.com/docs/en/claude-directory.md)

### Inferences
- A local reverse proxy that you point your own API clients at is just your own HTTP client. I found nothing in the reviewed terms that restricts logging your own API requests and responses. Logging prompts your own clients send is your own data. Third-party tools' terms (Cursor, Copilot) govern their app, not your copy of files on your disk.
- Reading Cursor/Copilot local databases read-only is technically reverse engineering an undocumented format. That is low risk for personal archival, but the formats can change without notice (see §4 on fail-closed handling).
- **Privacy-first constraints:**
  - no hosted observability (Langfuse/Helicone cloud, LangSmith);
  - no LLM-based normalization that sends transcripts out;
  - local Ollama only, if a model is needed for enrichment;
  - encrypt the archive;
  - strip auth headers;
  - exclude credential files.

### Gaps
- I did not fetch the full current text of Anthropic's Consumer Terms, Usage Policy or Commercial Terms, the DeepSeek terms, the Cursor terms or the GitHub Copilot terms on local logging, proxies or automated access.
- I did not find whether any provider restricts routing API traffic through a self-hosted proxy. I am not aware of such a clause, but this is unverified.
