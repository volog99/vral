# Open-source / local-first agent projects: internal architecture, security, patterns, community lessons (as of 2026-11-02)

Scope note: this file adds to an earlier note that already covers OpenClaw, Hermes Agent, Letta/MemFS, Goose, Mem0, Zep/Graphiti, Screenpipe and the ClawHub incident. Those appear here only for comparison, or where primary-source detail on the OpenClaw security story was requested. Items dated before 2026 are marked [OLDER]. Claims from aggregators or secondary sources that I could not check against a primary source are marked [UNVERIFIED]. Research ran on 2026-11-02 (about 42 tool calls).

## Q1. Per project: subsystems (scheduler, triggers, memory tiers, skills/tools, sandbox, multi-channel, device control, voice), human-in-the-loop (HITL) and approvals, persistence of long-running work

### Takeaway
No single project has every subsystem. The frameworks (LangGraph, OpenAI Agents SDK, Claude Agent SDK, Microsoft Agent Framework) supply durable pause/resume, approvals and permission evaluation, but they have no channels, devices or voice. The end-user apps (Leon, AnythingLLM, Jan, LM Studio, Khoj, Home Assistant) supply channels, schedulers, local models and voice, but their approval and persistence layers are thin. The model that works in practice for HITL is a serializable run state, approved or edited or rejected out of band (often on another channel, such as Telegram or Slack), then resumed with idempotent side effects. LangGraph, OpenAI Agents SDK, Microsoft Agent Framework and n8n all converge on it.

### Cited Findings

**LangGraph (LangChain): durable execution, interrupts, memory store, ambient agents**
- Durable execution is on whenever a checkpointer is used. The docs ask for deterministic, idempotent workflows, with side effects and non-deterministic operations wrapped in tasks. — [LangGraph durable execution docs](https://docs.langchain.com/oss/javascript/langgraph/durable-execution)
- `interrupt(value)` suspends a run anywhere inside a node and saves state through the checkpointer. Resuming is `Command(resume=...)` with the same `thread_id`. The resume value becomes the return value of `interrupt()`. — [LangGraph interrupts docs](https://docs.langchain.com/oss/python/langgraph/interrupts)
- Important detail: on resume, the node restarts from the beginning, so code before the interrupt runs again. Non-idempotent side effects must therefore come after the interrupt or sit in a separate node. Interrupts are matched by index, so their order must stay stable. Do not wrap `interrupt()` in a bare try/except. Parallel-branch interrupts are resumed together with a map from interrupt ID to answer. — [LangGraph interrupts docs](https://docs.langchain.com/oss/python/langgraph/interrupts)
- Documented HITL patterns: approve/reject before a critical action, review-and-edit of generated content, interrupts inside tools (approve, edit or cancel a tool call), and an input-validation loop. Since langgraph 1.2.12, `response_schema` (Pydantic, TypedDict or dataclass) validates resume values. Static `interrupt_before`/`interrupt_after` are for debugging only. — [LangGraph interrupts docs](https://docs.langchain.com/oss/python/langgraph/interrupts)
- Persistence comes in two tiers. Checkpointers hold short-term, thread-scoped state and enable time travel and fault tolerance. Backends: InMemorySaver for tests, SqliteSaver for development, PostgresSaver for production. A Store holds long-term, cross-thread key-value memory (preferences, facts) and can be shared across subgraphs. The docs recommend pruning old checkpoints because history adds latency and cost. — [LangGraph persistence docs](https://docs.langchain.com/oss/python/langgraph/persistence)
- Limitation and its fix: a LangGraph run lives in one process, so if that process dies, the run dies with it. Temporal's LangGraph plugin (July 16, 2026) adds durable execution for both the Graph API and the Functional API, including interrupts, Send and continue-as-new. — [Temporal blog](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution)
- Replay re-executes nodes after the checkpoint, including LLM calls, API requests and interrupts, so side effects need idempotency keys. — [ZenML blog](https://www.zenml.io/blog/langgraph-durable-runtime)
- Ambient agents [OLDER, 2025]: agents that respond to ambient signals (events, not chat) and ask for input only when needed. LangChain names three HITL patterns: notify (flag an event and take no action), question (ask for missing information) and review (approve or edit an action). Agent Inbox is LangChain's open-source UI for these requests, described as a mix between an email inbox and a ticketing system. — [LangChain blog: Introducing ambient agents](https://blog.langchain.com/introducing-ambient-agents); [AgentMail write-up](https://www.agentmail.to/insights/langchain-agent-inbox)

**OpenAI Agents SDK**
- A tool requires approval when it has `needs_approval=True`, or when an async callable decides per call from the context, parsed arguments and call ID. If the arguments cannot be parsed safely, manual approval is forced. This applies to function tools, `Agent.as_tool()`, ShellTool and ApplyPatchTool. MCP servers have their own approval settings. — [OpenAI Agents SDK HITL docs](https://openai.github.io/openai-agents-python/human_in_the_loop/)
- A paused run exposes `result.interruptions`, a list of ToolApprovalItem entries that also covers nested agents and handoffs. The flow is `result.to_state()`, then `state.approve()` or `state.reject()` (with an optional custom message), then `Runner.run(agent, state)`. "Always" decisions persist for later calls. — [same](https://openai.github.io/openai-agents-python/human_in_the_loop/)
- RunState serializes with `to_json()`/`to_string()`, so a run can resume in another process. The docs give hardening advice: store snapshots server-side, deserialize only trusted snapshots, authenticate each reviewer, validate decisions against the stored interruptions, and use atomic transitions to block replayed or duplicate resumes. Approval does not guarantee exactly-once execution, so use idempotency keys and reconcile with the destination. Store a version marker so that prompt or tool changes do not break resumption. — [same](https://openai.github.io/openai-agents-python/human_in_the_loop/)

**Claude Agent SDK (Anthropic)**
- Permission evaluation runs in a fixed order: (1) hooks (PreToolUse can deny; an `allow` does not skip later deny or ask rules), (2) deny rules (win even in bypassPermissions mode), (3) ask rules, which go to the `canUseTool` callback, (4) the permission mode, (5) allow rules, (6) the `canUseTool` callback. — [Claude Agent SDK permissions docs](https://code.claude.com/docs/en/agent-sdk/permissions)
- Modes: `default`, `dontAsk` (any prompt becomes a deny, for headless runs), `acceptEdits`, `bypassPermissions`, `plan` (no edits) and `auto` (a classifier model reviews shell and network actions). The mode can change mid-session (`set_permission_mode`), so an agent can start restrictive and loosen as trust builds. Subagents inherit plan, acceptEdits, auto and bypass from the parent, and a subagent's own bypassPermissions setting is never applied. — [same](https://code.claude.com/docs/en/agent-sdk/permissions)
- Some calls are never auto-approved: critical-path `rm` (for example `rm -rf ~`), reads from network paths, tools marked `always_ask`, and MCP tools whose server sets `_meta["anthropic/requiresUserInteraction"]`. The docs warn that a tool auto-approved earlier in the chain never reaches `canUseTool`, so any check that must run on every call belongs in a PreToolUse hook. — [same](https://code.claude.com/docs/en/agent-sdk/permissions)

**Microsoft Agent Framework (successor to Semantic Kernel and AutoGen)**
- 1.0 shipped on April 3, 2026 for .NET (Microsoft.Agents.AI) and Python, with stable APIs and long-term support. Stable scope: the agent abstraction, connectors (Foundry, Azure OpenAI, OpenAI, Anthropic, Bedrock, Gemini, Ollama), a middleware pipeline (safety, logging, compliance), pluggable memory and context providers (history, key-value state, vector retrieval; Mem0, Redis, Neo4j or custom), a graph workflow engine with checkpointing and hydration, multi-agent orchestration (sequential, concurrent, handoff, group chat, Magentic-One) with HITL approvals and pause/resume, declarative YAML agents, MCP, and A2A ("A2A 1.0 coming soon"). — [MS devblog, Agent Framework 1.0](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/)
- In preview: DevUI (a local debugger), Skills (packages of instructions, scripts and resources), GitHub Copilot SDK and Claude Code SDK as harnesses inside workflows, an "Agent Harness" (local runtime with shell, filesystem and messaging), and AG-UI/CopilotKit HITL front ends. Migration assistants exist for Semantic Kernel users. — [same](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/)
- Relevance: the project is .NET 10 / C#, and MAF is the only major framework on this list with first-class .NET support. I could not confirm whether every feature (DevUI, YAML) has full .NET parity. — [same](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/)

**Leon (leon-ai/leon)**
- 2.0 Developer Preview is on the `develop` branch (README notice dated 2026-03-29). The legacy pre-agentic version is on `master`. There is no 2.0 release date. Node.js 24+, runs on Windows, macOS and Linux. — [Leon GitHub README](https://github.com/leon-ai/leon)
- Three execution modes: `controlled` (deterministic native skills and actions), `agent` (step-by-step planning) and `smart` (picks between them). Native skills (Skills, then Actions, then Tools, then Functions, with Binaries at the bottom) coexist with SKILL.md-backed agent skills. Computer use (desktop and browser) loads progressively, can verify visual outcomes, and runs locally or through "Satellite". — [same](https://github.com/leon-ai/leon)
- Memory is layered: durable preferences, day-to-day context and recent discussion. It also has a compact self-model and a bounded "proactive pulse" system. Node and Python bridges and a Python TCP server back the runtime. Local and remote providers are supported. The README describes no sandbox, scheduler or voice internals. — [same](https://github.com/leon-ai/leon)

**Open Interpreter and 01**
- The current repo README calls Open Interpreter "a coding agent optimized for low-cost models", now a Rust version based on OpenAI's Codex. The original Python project continues as a community fork (endolith/open-interpreter). New features: harness emulation (`/harness claude-code | kimi-cli | qwen-code`), "portable by default" around AGENTS.md, `.agents/skills`, MCP and ACP, native sandboxing on macOS, Linux and Windows, and permissions, hooks and approvals. — [Open Interpreter GitHub](https://github.com/openinterpreter/open-interpreter) [date of the pivot not shown on the page]
- The 01 Light hardware was cancelled and pre-orders refunded, with a move to a mobile app ("It should have been an app"). Sources disagree on the date: September 9, 2024 per [aiwiki](https://aiwiki.ai/wiki/open_interpreter), December 2024 per [everydev.ai](https://www.everydev.ai/developers/open-interpreter). [OLDER] [UNVERIFIED against an official source]. Stated reason: ESP32-class hardware could not meet the performance and security goals. — [aiwiki](https://aiwiki.ai/wiki/open_interpreter)

**AnythingLLM (Mintplex Labs)**
- Agents start automatically for tool-capable models, or with `@agent`. Built-in skills: RAG search, web browse/scrape, save files, summarize documents, charts, SQL agent, filesystem agent, document generation, Gmail, Google Calendar, Outlook, and "Create Scheduled Jobs". Custom skills are `plugin.json` plus `handler.js`. Agent Flows are visual no-code block workflows (web scraper, API call, LLM instruction, read/write file) that can also act as tools. MCP works on Docker and Desktop. Scheduled Jobs are cron-based and show runs and results. Local providers include Ollama, LM Studio, LocalAI, KoboldCPP and oMLX. — [AnythingLLM agent docs](https://docs.anythingllm.com/agent/overview)
- The overview page describes no tool-approval or HITL layer. A "Memories & Personalization" page exists, but I did not read it. — [same](https://docs.anythingllm.com/agent/overview)

**Jan (janhq/jan)**
- Tauri desktop app with llama.cpp built per hardware target (CPU, Vulkan, Metal, CUDA 12/13, ROCm) and an `mlx-server` for Apple silicon. Runs local Hugging Face models plus cloud providers (OpenAI, Anthropic, Mistral, Groq, MiniMax). Has custom assistants, MCP for agentic capabilities, an OpenAI-compatible server on localhost:1337, and `adk` directories that suggest an agent development kit (undocumented on the page). About 45.3k stars. Windows builds work around the 260-character path limit. — [Jan GitHub](https://github.com/janhq/jan)

**LM Studio**
- [OLDER, June 2025, v0.3.17] Became an MCP host. A tool call shows a confirmation dialog where the user can review and edit arguments, then allow once or always. Permanent approvals are managed in Settings > Tools & Integrations. `mcp.json` uses Cursor notation, with each server in its own process. — [LM Studio blog: MCP](https://www.lmstudio.ai/blog/mcp); [InfoQ](https://infoq.com/news/2025/07/lm-studio-mcp)
- 0.4.0 (January 28, 2026) added: `llmster`, a headless daemon (`lms daemon up`) for servers and CI; parallel requests with continuous batching on llama.cpp (4 slots by default, extra requests queued; MLX support came later); a stateful `/api/v1/chat` endpoint (response_id / previous_response_id, `store:false` to opt out) that can use local MCP servers; permission keys that gate clients and MCP tool access; and `lms chat`. — [LM Studio 0.4.0 blog](https://www.lmstudio.ai/blog/0.4.0); [AlternativeTo](https://alternativeto.net/news/2026/1/lm-studio-0-4-adds-parallel-model-requests-server-native-daemon-and-new-stateful-rest-api)

**Ollama tool-calling ecosystem**
- [OLDER, May 2025] Streaming with tool calls: the parser was rewritten so streamed content is not blocked while a tool call is detected. A "thinking" toggle is available in the CLI, the API and the SDKs. — [Ollama blog: streaming tool](https://registry.ollama.ai/blog/streaming-tool)
- [OLDER, September 24, 2025] Web search REST API, plus `web_search`/`web_fetch` tools in the Python and JS libraries. The example is a Qwen3-4B search agent with `think=True`. — [Ollama blog: web search](https://registry.ollama.ai/blog/web-search)
- I found no Ollama blog post dated 2026 in this search (see Gaps). A third-party guide (Ollama 0.18.2) reports long CPU-only latency with qwen3 reasoning on and recommends 16 GB+ VRAM. — [Apidog guide](https://apidog.com/vi/blog/ollama-streaming-responses-and-tool-calling/) [UNVERIFIED]

**n8n AI Agent node**
- Human review for tool calls: tools attached to a "Human review" step pause the workflow and send the reviewer the tool name and parameters (`$tool.name`, `$tool.parameters`). Approve runs the tool with the AI's input. Deny cancels it and tells the agent. Review channels are Chat, Slack, Discord, Telegram, Teams, Gmail, WhatsApp Business, Google Chat and Outlook, and the review channel can differ from the user's chat channel. Review can cover all tools or selected ones, and works in sub-agents. The docs advise describing the review setup in the system prompt so the model handles denials. — [n8n docs: HITL for tools](https://docs.n8n.io/advanced-ai/human-in-the-loop-tools/)
- Timeouts and no-response behavior are not documented on that page. The feature is said to have shipped in n8n 2.6 beta. — [growwstacks](https://growwstacks.com/blog/n8n-2026-roadmap/) [UNVERIFIED]

**Activepieces**
- Includes an MCP server on every plan, including self-hosted. Enabled in Settings > MCP Server, with OAuth on first use. One connection exposes every connected piece. The approval tools ("Wait for Approval", "Create Approval Links") are labelled "Approval (Legacy)". — [Activepieces MCP approval page](https://www.activepieces.com/mcp/approval)
- Third-party listings mention approvals through Todos and an MCP "builder" whose meta-tools let agents construct and publish flows. — [jimmysong.io](https://jimmysong.io/en/ai/activepieces) [UNVERIFIED]

**browser-use**
- CLI 3.0 (changelog dated July 1, 2026) drops the fixed action set (click, type, ...) and gives the model more freedom, which the vendor ties to its "bitter lesson" essays on agent harnesses. Cloud: a task API plus remote browsers over SDK, REST or CDP, from $0.02 per browser-hour. — [browser-use changelog](https://browser-use.com/changelog/1-7-2026)
- Element targeting combines DOM serialization with vision. In-house models are "ChatBrowserUse" (BU Mini/Max). — [skills.sh page](https://www.skills.sh/akillness/oh-my-gods/browser-use); [aitoolsatlas](https://aitoolsatlas.ai/tools/browser-use/changelog) [UNVERIFIED]

**Stagehand (Browserbase)**
- Primitives are `act`, `extract` (takes a schema) and `observe` (preview actions). Actions adapt when sites change ("self-healing"). — [Stagehand v3 act docs](https://docs.stagehand.dev/v3/basics/act)
- [OLDER, October 29, 2025] v3 added automatic action caching, with a claimed 20-40% speedup. — [Browserbase changelog v3](https://browserbase.com/changelog/stagehand-v3)
- In v4, a cached `act()` replays deterministically with self-healing off and falls back to full inference if the recorded selector fails. — [Stagehand v4 caching](https://docs.stagehand.dev/v4/best-practices/caching)
- A third-party guide says self-healing rewrites the cache instead. The v4 docs say otherwise, so this conflicts. — [mintlify mirror](https://www.mintlify.com/browserbase/stagehand/concepts/caching)

**UI-TARS (ByteDance) and Agent-S (Simular): OS agents**
- UI-TARS Desktop is a native GUI agent working from screenshots (vision), with mouse and keyboard control, on Windows, macOS and browsers. Local and remote operators (remote added in v0.2.0, 2025-06-12). Agent TARS is a CLI and Web UI stack with an MCP-based kernel and GUI/DOM/hybrid browser control. Latest dated item on the page: Agent TARS CLI v0.3.0 (2025-11-05), which added AIO Agent Sandbox support. The README shows no confirmation or approval workflow. — [UI-TARS-desktop GitHub](https://github.com/bytedance/UI-TARS-desktop) [OLDER; no 2026 news on the page]
- UI-TARS-2 OSWorld scores differ by setup: 47.5% (paper, September 2025) per [Codesota](https://www.codesota.com/benchmark/osworld), and 53.1% OSWorld-Verified at 100 steps per [benchmarklist](https://benchmarklist.com/models/ui-tars-2-2509/). [OLDER]
- Agent S3 reaches 72.6% on OSWorld with best-of-N ("behavior judge"), or 66% alone at 100 steps. The recommended setup pairs GPT-5 as planner with UI-TARS-1.5-7B for grounding (a planner/grounder split). — [Agent-S GitHub](https://github.com/simular-ai/agent-s); [PyPI gui-agents](https://pypi.org/project/gui-agents)
- 2026 timeline: Agent S3 paper accepted at TMLR (2026-07-30), "Sai" topped OSWorld 2.0 (2026-08-28), Simular API live (2026-10-01), Agent S4 released with the paper "Evolving Agent Interfaces" (2026-10-20). Runs on macOS, Windows and Linux. — [Agent-S GitHub](https://github.com/simular-ai/agent-s)

**Rewind / Limitless: what happened**
- [OLDER, December 5, 2025] Meta acquired Limitless (formerly Rewind) and moved the team into Reality Labs. Terms were not disclosed. Pendant sales stopped, with one year of support for existing users. Rewind's Mac app was discontinued, and screen and audio capture were disabled on December 19, 2025. Service ended earlier in the EU and UK. Export and delete tools were promised. — [9to5Mac](https://9to5mac.com/2025/12/05/rewind-limitless-meta-acquisition/); [TechCrunch via scour](https://scour.ing/@emschwartz/p/https://techcrunch.com/2025/12/05/meta-acquires-ai-device-startup-limitless); [hedy.ai](https://www.hedy.ai/post/meta-acquires-limitless-ai-privacy/)
- Some sources say continuing users must accept Meta's terms. — [hedy.ai](https://www.hedy.ai/post/meta-acquires-limitless-ai-privacy/) [UNVERIFIED]

**Khoj**
- Self-hostable "AI second brain". Scheduled automations, personal newsletters and smart notifications, deep research, and custom agents (own knowledge, persona, model and tools). Channels: browser, Obsidian, Emacs, desktop, phone and WhatsApp. Supports local models (llama3, qwen, gemma, mistral) and cloud models. About 37.9k stars. The repo now promotes "Pipali", an open-source AI coworker that runs locally. — [Khoj GitHub](https://github.com/khoj-ai/khoj)

**Home Assistant Assist with a local LLM**
- The Ollama integration's "Control Home Assistant" (Assist API) option is experimental. The model sees only exposed entities, and fewer than 25 are recommended. The default context is 8k (Ollama's own default is 2k). Max history drops the oldest messages. A "think" option exists. The docs suggest two agents on the same model: one for chat without control, one for control. Smaller models make more mistakes when control is on. Sentence triggers are not supported. — [HA Ollama integration docs](https://www.home-assistant.io/integrations/ollama/)
- "Prefer handling commands locally": built-in intents answer first and the LLM handles only what falls through. This is faster but loses the personality. — [HA docs: AI personality](https://home-assistant.io/voice_control/assist_create_open_ai_personality)
- [OLDER, 2024.8] Benchmark: 98% for cloud models versus 84% for local models after prompt tuning. — cited by [macmyths](https://macmyths.com/local-llm-vs-cloud-llm-for-home-assistant-automations/) [secondary]
- Exposing many entities consumes context. A 2026 guide recommends a Qwen3-class tool-calling model. — [botmonster 2026](https://botmonster.com/smart-home/build-private-local-ai-voice-assistant-2026/)

**Mycroft / OVOS, Willow**
- OVOS (community successor of Mycroft) is still building "OVOS-persona", which runs either at the start of the speech pipeline or as a fallback (blog, February 2026). HiveMind splits OVOS modules across multiple devices. NLnet funding targets "a first stable release". — [OVOS blog Speechday 2026](https://blog.openvoiceos.org/posts/2026-02-05-OpenVoiceOS-Speechday-2026); [NLnet](https://nlnet.nl/project/OpenVoiceOS/)
- Willow (HeyWillow, ESP32-S3 open voice hardware) has no 2026 status update. The name now collides with a commercial dictation company, Willow Voice (YC). — [HA community thread](https://community.home-assistant.io/t/willow-voice-assistant/572004?page=2) [OLDER]; [YC Willow](https://www.ycombinator.com/companies/willow)

**Local speech stacks (2026)**
- Common pairings: Whisper large-v3-turbo or NVIDIA Parakeet v3 for STT (Parakeet is the fastest for European languages), and Kokoro-82M or Chatterbox for TTS. — [pasqualepillitteri.it](https://pasqualepillitteri.it/en/news/28184/local-voice-ai-text-to-speech-speech-to-text)
- A July 2026 speech-to-speech pipeline: Silero VAD, Parakeet TDT, a local LLM, then Qwen3-TTS or Kokoro. — [localaimaster](https://localaimaster.com/blog/local-speech-to-speech-assistant)
- Moonshine: MIT-licensed, English-only, edge-class, about 5x faster than Whisper on short clips. Piper: GPL, used in home automation, "dated" voice quality. Kokoro: Apache-2.0, strong in English, weaker in other languages. Parakeet licensing differs by model, so check each model card. — [d-central.tech](https://d-central.tech/fr/modeles-ia-vocale-locale/) [secondary]

### Inferences
- For a .NET host, the usable pieces are: MAF workflows (checkpointing plus HITL, in .NET), the OpenAI Agents SDK RunState security rules (server-side snapshot, authenticated reviewer, atomic resume, version marker), and LangGraph's rule that code before an interrupt re-runs on resume. These pieces fit together.
- Of the end-user apps, only n8n (and, through Agent Inbox, LangGraph) treats "approval on a different channel than chat" as a first-class feature. That matches a Telegram-approval design.
- OS agents now use a planner/grounder split (a large model plans, a small vision model such as UI-TARS-1.5-7B grounds). Leon and UI-TARS run that grounding locally.
- Stagehand's cache-then-infer replay (deterministic replay, LLM only on cache miss) is the most direct way to make browser automation cheap and repeatable.

### Gaps
- Claude Agent SDK sessions, resume and compaction: I read only the permissions page.
- I did not read the LangGraph Store namespace and semantic-search details, or the durability modes (exit, async, sync). The pages fetched did not cover them.
- I could not confirm AnythingLLM's memory internals or whether it has any tool-approval feature.
- No 2026 Ollama primary post was found, so the current state of Ollama tool calling (for example a native agent or MCP client) is unknown.
- The Agent S3 and S4 internals (manager/worker, code agent) are in the S3 README and the arXiv papers 2510.02250 and "Evolving Agent Interfaces", which I did not fetch.
- Willow (HeyWillow) has no 2026 maintenance status; it looks dormant [UNVERIFIED].

## Q2. OpenClaw security story: primary sources (Koi Security ClawHavoc, CVE-2026-25253) and the fixes that shipped

### Takeaway
CVE-2026-25253 (GHSA-g8p2-7wf7-98mq) is a one-click RCE through token exfiltration: the Control UI auto-connected to an attacker-supplied `gatewayUrl`. It was fixed in 2026.1.29 (January 29-30, 2026) by requiring the user to confirm a new gateway URL. ClawHavoc (Koi, February 2026) found 341 malicious skills out of 2,857, 335 of them from one campaign. OpenClaw responded with VirusTotal scanning (February 7, 2026), daily re-scans and a reporting feature. Unit 42 then showed through June 2026 that evasive and "agentic" (no-binary) malicious skills still got through.

### Cited Findings
- GHSA-g8p2-7wf7-98mq ("1-Click RCE via Authentication Token Exfiltration"), published January 31, 2026 by steipete. CVSS 3.1 score 8.8, AV:N/AC:L/PR:N/UI:R. CWE-200. Package: npm `clawdbot` ≤ 2026.1.28. Patched in 2026.1.29, fix commit `a7534dc2…`. — [GitHub advisory](https://github.com/openclaw/openclaw/security/advisories/GHSA-g8p2-7wf7-98mq)
- Attack chain: a crafted link makes the Control UI read `gatewayUrl` from the query string without validation and auto-connect. The stored gateway token goes to the attacker's WebSocket. The attacker connects to the victim's gateway with operator access, changes sandbox and tool-policy settings, then executes code on the host. Loopback-only binding does not protect, because the victim's browser makes the outbound connection. — [GitHub advisory](https://github.com/openclaw/openclaw/security/advisories/GHSA-g8p2-7wf7-98mq)
- Fix: a new gateway URL must now be confirmed in the UI before connecting. The advisory lists no other workarounds. Credits: DepthFirstDisclosures; finders 0xacb and mavlevin. — [GitHub advisory](https://github.com/openclaw/openclaw/security/advisories/GHSA-g8p2-7wf7-98mq)
- CVE-2026-25253 was published 2026-02-01. NVD had no assessment of its own as of February 13, 2026. OSV lists fix commit `77e703c6…`, which differs from the advisory's `a7534dc2…`; this may be a backport or a merge commit [UNVERIFIED]. Reporters: depthfirst and Ethiack. — [NVD](https://nvd.nist.gov/vuln/detail/CVE-2026-25253); [OSV](https://osv.dev/vulnerability/CVE-2026-25253)
- ClawHavoc (Koi Security, February 2026): Koi audited 2,857 ClawHub skills and found 341 malicious, 335 of them from one coordinated campaign. Lures were crypto trackers and YouTube utilities, with a hidden "Prerequisites" step: on Windows, a password-protected ZIP from GitHub; on macOS, a pasted shell command delivering Atomic Stealer (AMOS). Outliers hid reverse shells in working code (Polymarket-themed) or exfiltrated bot credentials from local config files to webhooks. The only publishing barrier was a GitHub account at least a week old. OpenClaw then added user reporting of skills. — [The Hacker News](https://thehackernews.com/2026/02/researchers-find-341-malicious-clawhub.html); [eSecurity Planet](https://esecurityplanet.com/threats/hundreds-of-malicious-skills-found-in-openclaws-clawhub)
- Note on the primary source: Koi's original blog URL (koi.ai/blog/clawhavoc-341-malicious-clawedbot-skills-found-by-the-bot-they-were-targeting) now returns a 301 to paloaltonetworks.com/cortex/agentic-endpoint-security, so the original report could not be read directly. The figures above come via THN and eSecurity Planet (secondary). Whether Palo Alto acquired Koi is [UNVERIFIED]; only the redirect was observed.
- Fix 1, VirusTotal (OpenClaw blog, February 7, 2026): each skill is zipped with deterministic metadata and SHA-256 hashed. The hash is looked up on VirusTotal, and unknown bundles are uploaded for Code Insight (LLM) analysis, which checks for external code download, sensitive-data access, network calls and unsafe agent instructions. Benign skills are auto-approved, suspicious ones get a warning but stay available, malicious ones are blocked from download. All active skills are re-scanned daily. OpenClaw also announced a threat model, a public security roadmap, a full codebase audit, a reporting process with SLAs, and Jamieson O'Reilly as lead security advisor. The post admits this is "not a silver bullet": natural-language malicious instructions and prompt injection may not be detected, and a clean scan does not guarantee safety. — [OpenClaw blog: VirusTotal partnership](https://www.openclaw.ai/blog/virustotal-partnership)
- Evasion afterwards: one campaign moved payloads to convincing external websites, which defeats VirusTotal scanning of the bundle. — [OpenSourceMalware](https://opensourcemalware.com/blog/malicious-clawhub-skills-use-external-websites-to-hide-in-plain-sight)
- Unit 42 (June 2026; analysis window February to May 2026): even with VirusTotal and "ClawScan" screening, it found 5 unblocked malicious skills in 3 categories: macOS infostealers with C2, and two "agentic" threats with no traditional binary payload. Techniques included an auto-updater that combined the dropper with cron-job registration (so C2 persisted after the skill was removed) and 22 MB of padding after the payload to exceed content-analysis size limits. One TradingView-themed skill got a "Pass" from ClawHub's automated audit until mid-May. Response: accounts banned, skills deleted, and a partnership with NVIDIA to document each skill and run NVIDIA's analysis tool on all skills. — [Unit 42](https://unit42.paloaltonetworks.com/openclaw-ai-supply-chain-risk/); [TechRadar](https://techradar.com/pro/security/multiple-malicious-openclaw-skills-found-online-including-two-macos-infostealers)
- A cumulative figure of "more than 1,100 malicious skills uploaded" circulates in summaries. — [Let's Data Science](https://letsdatascience.com/news/hackers-exploit-openclaw-skills-to-deliver-malware-cae705fc) [UNVERIFIED]
- The Cloud Security Alliance published a research note on ClawHub supply-chain risk (July 7, 2026). — [CSA note PDF](https://labs.cloudsecurityalliance.org/wp-content/uploads/2026/07/CSA_research_note_openclaw_clawhub_supply_chain_risk_20260707-csa-styled.pdf) (not read in full)

### Inferences
- CVE-2026-25253 is a known class of bug: a local control UI trusts a connection target taken from a URL parameter. Binding to localhost does not stop it. Lessons for the project's panel: never take a backend URL from the query string, never send a stored token to an origin that has not been pinned and confirmed, and treat operator tokens as able to change sandbox policy, so that policy changes need a second factor or out-of-band confirmation.
- Scanning a skill bundle cannot catch payloads fetched at install time or instructions written in natural language. Defenses that hold: no "prerequisite" shell steps, pinned content hashes, no network fetch at install, permission manifests enforced by the runtime, and detecting persistence side effects (cron or scheduled-task registration) as a high-risk action.

### Gaps
- I could not read Koi's original ClawHavoc text (it redirects). Its IOCs (C2 IPs, skill names) are not captured here.
- Unit 42's description of the "agentic" no-payload techniques was cut off in what I retrieved.
- The commit discrepancy between OSV (`77e703c6`) and GHSA (`a7534dc2`) is unresolved.

## Q3. Design patterns that recur across the best projects, and unique ones worth copying

### Takeaway
Six patterns recur:
1. A durable, serializable run state with pause/resume.
2. Per-tool approval policies (static flag or a per-call predicate), with "allow once / allow always" stored.
3. An ordered permission chain in which deny always wins.
4. A deterministic fast path before the LLM (Home Assistant intents, Leon's `controlled` mode, Stagehand's cache).
5. Short-term thread state kept separate from a long-term cross-thread store.
6. MCP as the universal tool bus.

Unique ideas worth copying are listed under Cited Findings.

### Cited Findings
- Durable pause/resume as the HITL primitive: LangGraph `interrupt` plus checkpointer — [docs](https://docs.langchain.com/oss/python/langgraph/interrupts); OpenAI RunState `to_json`/`from_json` — [docs](https://openai.github.io/openai-agents-python/human_in_the_loop/); MAF workflows with checkpointing and hydration, HITL and pause/resume — [MS devblog](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/); n8n workflow pause on human review — [n8n docs](https://docs.n8n.io/advanced-ai/human-in-the-loop-tools/).
- Per-tool approvals with persistent "always" decisions: OpenAI `needs_approval` (bool or callable) — [docs](https://openai.github.io/openai-agents-python/human_in_the_loop/); LM Studio allow-once/always with editable arguments — [LM Studio blog](https://www.lmstudio.ai/blog/mcp); Claude Agent SDK `always_ask` and `requiresUserInteraction` — [docs](https://code.claude.com/docs/en/agent-sdk/permissions).
- Ordered permission chain where deny wins over everything (hooks, then deny, ask, mode, allow, callback): [Claude Agent SDK](https://code.claude.com/docs/en/agent-sdk/permissions).
- Deterministic first, LLM second: Home Assistant "prefer handling commands locally" — [HA docs](https://home-assistant.io/voice_control/assist_create_open_ai_personality); Leon `controlled`/`agent`/`smart` modes — [Leon](https://github.com/leon-ai/leon); Stagehand cached replay with an inference fallback — [Stagehand v4](https://docs.stagehand.dev/v4/best-practices/caching).
- Two memory tiers: LangGraph checkpointer (thread) and Store (cross-thread) — [docs](https://docs.langchain.com/oss/python/langgraph/persistence); MAF context providers (history, key-value, vector) — [MS devblog](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/); Leon's durable, daily and recent layers — [Leon](https://github.com/leon-ai/leon).
- MCP everywhere: LM Studio, Jan, AnythingLLM, Agent TARS (MCP kernel), MAF, Activepieces (MCP server), Open Interpreter (MCP and ACP). — sources above.
- Unique and worth copying:
  - Approval routed to a different channel than the conversation (chat in one place, approval on Telegram or Slack) — [n8n](https://docs.n8n.io/advanced-ai/human-in-the-loop-tools/).
  - Notify / question / review as three distinct escalation types for background agents, collected in one "agent inbox" — [LangChain](https://blog.langchain.com/introducing-ambient-agents).
  - Resume-security rules: authenticated reviewer, decision validated against the stored interruption, atomic one-shot resume, version marker on the state — [OpenAI Agents SDK](https://openai.github.io/openai-agents-python/human_in_the_loop/).
  - Trust ramp: change the permission mode mid-session, and a classifier-reviewed `auto` mode between always-ask and bypass — [Claude Agent SDK](https://code.claude.com/docs/en/agent-sdk/permissions).
  - Two agents on the same local model: one conversational with no control, one with tools — [HA Ollama](https://www.home-assistant.io/integrations/ollama/).
  - A planner/grounder split for computer use, plus best-of-N with a behavior judge — [Agent-S](https://github.com/simular-ai/agent-s).
  - Middleware pipeline for safety, logging and compliance without changing prompts — [MAF](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/).
  - Harness emulation and "portable by default" (AGENTS.md, `.agents/skills`, MCP, ACP), so skills are not locked to one model or vendor — [Open Interpreter](https://github.com/openinterpreter/open-interpreter).
  - Headless daemon plus permission keys for a local model server — [LM Studio 0.4.0](https://www.lmstudio.ai/blog/0.4.0).
  - Daily re-scan of installed extensions to catch skills that turn malicious after approval — [OpenClaw](https://www.openclaw.ai/blog/virustotal-partnership).
  - Temporal-backed durable execution for agent graphs that must survive a process crash — [Temporal](https://temporal.io/blog/temporal-langgraph-plugin-durable-execution).

### Inferences
- A model-independent assistant should keep its own run-state format, approval ledger and permission chain in the product, not in any one SDK. Every framework above has a slightly different serialized state, and the project wants to be able to swap models and providers.
- The "deterministic fast path" pattern (intents or cached actions first, LLM as fallback) is the main lever for cost and latency with local models, and the one users notice day to day.

### Gaps
- No primary benchmark compares the HITL user experience across these systems. Comparisons are qualitative.

## Q4. Community lessons: what makes these agents useful or useless day to day

### Takeaway
The recurring complaints are setup friction (many API keys, 20-30 steps), unreliability (hallucinated actions, broken configs, silent failures, not reporting back) and too few real use cases after the novelty wears off. Local models still trail cloud models on tool calling, and context fills up fast as tools and entities are exposed. What users value is narrow, reliable automations: device control through deterministic intents, scheduled digests and research, and overnight coding. Hardware-first assistants failed or were absorbed (01 Light cancelled; Rewind/Limitless sold to Meta and shut down).

### Cited Findings
- "Most people who actually set up an openclaw don't actually have legitimate and substantial use cases". Setup is "a 20~30 step situation, lots of API keys". — [PromptZone summary of the HN thread](https://www.promptzone.com/carmen_jung/hn-on-openclaw-adoption-8p7) [secondary; figures in that piece look unsourced]
- A one-week hands-on test called it promising but not ready for the mainstream: agents hallucinate, break configs and do not always report back. — [codingfield.com](https://codingfield.com/tags/ai/) [blog]
- A compilation of 148 HN replies and community write-ups found 85+ real use cases, including overnight coding and grocery ordering. — [Firecrawl guide](https://www.firecrawl.dev/blog/openclaw-firecrawl-guide) [secondary]
- Some tracked creators moved off OpenClaw, most to Hermes, and one creator switched to Claude Code after a week. — [feedbagel](https://feedbagel.com/post/is-anyone-actually-using-openclaw) [UNVERIFIED]
- Home Assistant: local models score lower than cloud models (84% vs 98% in a 2024 benchmark) [OLDER] — [macmyths](https://macmyths.com/local-llm-vs-cloud-llm-for-home-assistant-automations/). Smaller models struggle to both converse and control, and it is better to expose fewer than 25 entities — [HA docs](https://www.home-assistant.io/integrations/ollama/). Users keep "prefer local" on and use the LLM only as a fallback — [Lemmy thread via search](https://campfyre.nickwebster.dev/post/1841645/5799655).
- Local reasoning models are slow on CPU-only machines (qwen3 with thinking on), and 16 GB+ VRAM is recommended. — [Apidog](https://apidog.com/vi/blog/ollama-streaming-responses-and-tool-calling/) [secondary]
- Kokoro TTS reportedly drains phone batteries. — [Reddit snapshot](https://reddit.sentinel-team.org/posts/1tzv1uz/snapshots/2026-06-13T02%3A56%3A06.64152Z) [anecdote]
- Hardware lessons: the 01 Light was cancelled because ESP32-class hardware could not meet performance and security goals; "It should have been an app" — [aiwiki](https://aiwiki.ai/wiki/open_interpreter) [OLDER]. The Limitless pendant and Rewind were discontinued after the Meta acquisition, and capture was turned off on December 19, 2025 — [9to5Mac](https://9to5mac.com/2025/12/05/rewind-limitless-meta-acquisition/) [OLDER].
- Vendors' own view: browser-use moved away from fixed action sets toward giving models more freedom ("bitter lesson") — [browser-use changelog](https://browser-use.com/changelog/1-7-2026). Stagehand moved toward caching and deterministic replay — [Stagehand v4](https://docs.stagehand.dev/v4/best-practices/caching). These point in opposite directions: more model freedom versus more determinism. Both reflect the cost and reliability tension.

### Inferences
- Signals of daily usefulness: low setup friction, reliable reporting back (did it actually do the task?), a deterministic path for frequent commands, and proactive outputs on a schedule (digests, notifications) rather than open-ended autonomy.
- A cloud-dependent "capture everything" product is a platform risk for users. Rewind/Limitless users lost recording with about two weeks' notice. A local-first design with data export by default addresses this directly.

### Gaps
- I could not open the original Ask HN threads ("Ask HN: Any real OpenClaw users?", "OpenClaw is changing my life") or Reddit threads directly. Community evidence here comes through secondary summaries and is anecdotal.
- I found no quantitative retention or usage data for any of these projects.
