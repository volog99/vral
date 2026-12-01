# Open-source and local-first personal AI agents: internal architecture inventory (as of Nov 2026)

Scope note: researched 2026-11-02 with web search/fetch (about 20 tool calls). Primary sources (project docs, READMEs, papers) are preferred; vendor blogs are flagged. Items dated before 2026 are marked "(older)". Items marked "(unverified)" come only from secondary sources.

## What subsystems recur across the best open-source / self-hosted personal agents?

### Takeaway
The 2026 personal-agent pattern looks like this. One long-running **gateway** process owns the channels, sessions, a scheduler (heartbeat plus cron) and the tools. Identity and memory live in **plain files** (SOUL.md / USER.md / MEMORY.md / daily notes, SKILL.md folders) that are injected into a bounded prompt budget. **Skills load lazily**, and **subagents** run with capped concurrency. **Memory layers** have moved toward append-only, time-aware storage (Graphiti bi-temporal edges, Mem0 ADD-only, Letta git-versioned MemFS) plus background consolidation ("sleep-time").

### Cited Findings

**OpenClaw (formerly Clawdbot/Moltbot): the reference always-on runtime**
- Gateway: one long-lived process per host. It owns the channels, runs the agent loops, executes tools, and serves a WebSocket + HTTP API on 127.0.0.1:18789 by default. Token auth is required by default. — [clawdocs architecture overview](https://clawdocs.org/architecture/overview)
- Device "nodes": paired companion devices (desktop/mobile apps) that expose commands such as `camera.*` and `screen.record`. Nodes do not run a gateway. — [clawdocs](https://clawdocs.org/architecture/overview)
- Sessions: runs are serialized per session, so messages to the same session do not race. Transcripts are kept in a per-agent SQLite database. — [clawdocs](https://clawdocs.org/architecture/overview)
- Multi-agent routing through "Bindings", which send messages to agents by channel, account or peer — [clawdocs](https://clawdocs.org/architecture/overview)
- Bootstrap/identity files injected into the prompt: `AGENTS.md`, `SOUL.md`, `USER.md` (own 4,000-char budget), `IDENTITY.md`, and `MEMORY.md` (main private session only). Defaults: `bootstrapMaxChars` 20,000 per file, `bootstrapTotalMaxChars` 60,000. — [clawdocs](https://clawdocs.org/architecture/overview)
- Daily notes in `memory/` are not injected. The agent retrieves them with a `memory_search` tool. Memory embeddings default to OpenAI. — [clawdocs](https://clawdocs.org/architecture/overview)
- SOUL.md defines identity and tone and is loaded into every prompt. Identity lives in versioned files that both the user and the agent can edit. — [Nexo architect's guide](https://nexo.substack.com/p/the-architects-guide-to-openclaw); [jasonacox gist](https://gist.github.com/jasonacox/3b5ba35b867858646a152f2381690ce3)
- Skills are folders with a `SKILL.md`. The gateway reads only the name and description to judge relevance, and loads the body only when the skill is activated (progressive disclosure). — [Nexo](https://nexo.substack.com/p/the-architects-guide-to-openclaw); [Turing Post](https://www.turingpost.com/p/openclaw). Installed skills go in `~/.openclaw/skills/`. — [clawdocs](https://clawdocs.org/architecture/overview)
- Built-in tools: `exec`; `read`/`write`/`edit`/`apply_patch`; `browser`; `web_search`/`web_fetch`; `memory_search`; messaging; sessions; plugin/MCP tools — [clawdocs](https://clawdocs.org/architecture/overview)
- Insecure defaults: sandbox is **off** (`agents.defaults.sandbox.mode`) and `tools.exec.mode` is `"full"` (no approval prompts). The docs recommend `ask` or `allowlist` if the agent can reach a shell. — [clawdocs](https://clawdocs.org/architecture/overview)
- Heartbeat, original form: a timer that prompted the agent every 30 min to check a `HEARTBEAT.md` checklist. — [DEV/Remote OpenClaw](https://dev.to/zacvibecodez/how-openclaw-works-architecture-memory-tools--2kj4)
- Heartbeat, current docs: it is now "legacy" and has become an ordinary automation job. — [OpenClaw docs: heartbeat](https://docs.openclaw.ai/gateway/heartbeat)
  - Default: one "Proactive check" job every 30 min. It waits for idle and delivers to the resolved owner DM.
  - `activeHours` sets a timezone-aware window.
  - Quiet results (`NO_REPLY`, or `no_change` via `record_result`) suppress delivery and skip an extra final-answer model call.
  - A check can be isolated (fresh context), shared-session, or "current" (bounded captured context).
  - Delivery: `delivery.target: "owner"` vs `channel: "last"`, plus `delivery.directPolicy`.
- File layout varies by version (HEARTBEAT.md vs AGENTS.md/USER.md/MEMORY.md/daily notes). — [BetterClaw (vendor)](https://www.betterclaw.io/blog/how-does-openclaw-work)

**Hermes Agent (Nous Research): the "learning loop" agent**
- MIT-licensed. Public release in late Feb 2026 (date from a secondary source). — [TrueFoundry](https://www.truefoundry.com/blog/what-is-hermes-agent)
- "Built-in learning loop": the agent curates its own memory with periodic nudges, creates skills autonomously after complex tasks, and improves those skills during use. Skills follow the agentskills.io open standard, with a Skills Hub. — [GitHub README](https://github.com/nousresearch/hermes-agent)
- Skills are stored as markdown files in `~/.hermes/skills/` (secondary source). — [TrueFoundry](https://www.truefoundry.com/blog/what-is-hermes-agent)
- Memory: MEMORY.md and USER.md. Cross-session recall uses SQLite FTS5 session search with LLM summarization. Honcho "dialectic user modeling" builds a model of the user across sessions. — [README](https://github.com/nousresearch/hermes-agent); [Hermes docs](https://hermes-agent.nousresearch.com/docs)
- Built-in cron scheduler: jobs written in natural language, with "delivery to any platform". — [README](https://github.com/nousresearch/hermes-agent)
- Isolated subagents run parallel workstreams, each with its own provider, model and limits. Python scripts can call tools via RPC. — [README](https://github.com/nousresearch/hermes-agent)
- One gateway process serves Telegram, Discord, Slack, WhatsApp, Signal and the CLI. Email and Home Assistant are also mentioned, and voice memos are transcribed. — [README](https://github.com/nousresearch/hermes-agent)
- Six terminal backends: local, Docker, SSH, Modal, Daytona and Vercel Sandbox, plus plugin backends such as Singularity/Apptainer. — [README](https://github.com/nousresearch/hermes-agent)
- Model-agnostic: Nous Portal, OpenRouter, OpenAI and custom endpoints, switched with `hermes model`. An importer migrates OpenClaw-style MEMORY.md/USER.md. — [README](https://github.com/nousresearch/hermes-agent)
- No independent benchmark of the self-improvement loop was found; the claims come mainly from Nous itself. — [TrueFoundry](https://www.truefoundry.com/blog/what-is-hermes-agent)

**Letta (MemGPT lineage): memory tiers and sleep-time compute**
- Memory blocks are labeled sections of the context window with a character limit. They can be shared across agents. — [Letta blog: memory blocks](https://www.letta.com/blog/memory-blocks)
- Sleep-time agents (shipped in Letta 0.7.0, April 2025, older) — [Letta docs: sleep-time agents](https://docs.letta.com/guides/agents/architectures/sleeptime); [Letta blog: sleep-time compute](https://letta.com/blog/sleep-time-compute)
  - Creating one makes two agents: a primary agent that talks to the user, and a background agent that shares the memory blocks and rewrites them asynchronously.
  - The background agent runs every N steps (default N=5).
- 2026 evolution: "Context Repositories" / MemFS, announced Feb 2026 — [Letta blog: context repositories](https://www.letta.com/blog/context-repositories); [Letta docs: MemFS](https://docs.letta.com/letta-agent/memfs); [Letta docs: shared memory](https://docs.letta.com/concepts/shared-memory)
  - Memory is a directory of Markdown files with YAML frontmatter, and every edit is committed to git. This gives history, conflict resolution, and a boundary between saved and uncommitted changes.
  - Default for new agents from Letta Code 0.15. The Docker server still uses the legacy memory blocks.
  - Local-only agents commit to a repo on the machine, and the user must back it up.
  - No vector index by default: keyword search comes from an optional mod, semantic search from QMD.
  - A separate shared organization memory repo: agents clone it and commit/push/pull to share memory.
- Direction: specialized memory-editing tools are giving way to general computer-use tools (bash) over git-backed context. — [Latent Space wiki (secondary, unverified)](https://latent.space/wiki/letta-ai-558a42a5/)

**Memory layers: Zep/Graphiti and Mem0**
- Zep paper (arXiv 2501.13956, Jan 2025, older): bi-temporal model. Timeline T is when events happened; T′ is ingestion order, used for audit. Contradicted facts get an `invalid_at` timestamp instead of being deleted. — [arXiv](https://arxiv.org/pdf/2501.13956.pdf)
- Reported results: DMR 94.8% vs MemGPT 93.4%; LongMemEval up to +18.5% accuracy and ~90% lower latency (figures from a secondary summary of the paper). — [Moonlight review](https://themoonlight.io/review/zep-a-temporal-knowledge-graph-architecture-for-agent-memory)
- Graphiti is the open-source engine (`graphiti-core` on PyPI), with pluggable backends (Neo4j, FalkorDB, Kuzu, Neptune). — [PyPI graphiti-core](https://pypi.org/project/graphiti-core/0.17.5/)
- Mem0 2026 write path: context lookup against existing memories → LLM fact extraction → dedup + embedding → entity extraction. Automatic extraction is now **additive (ADD-only)**; updates and deletes happen only through explicit API calls. — [Mem0 docs: how it works](https://docs.mem0.ai/core-concepts/how-it-works.md)
- Mem0 retrieval fuses four signals: semantic, keyword, entity and temporal (time metadata extracted at write time). Memories are scoped by `user_id`, `agent_id`, `run_id` and metadata. — [Mem0 docs](https://docs.mem0.ai/core-concepts/how-it-works.md)
- Graph memory is now Platform-only; the OSS version "has no graph memory". — [Mem0 docs](https://docs.mem0.ai/core-concepts/how-it-works.md); [Mem0 graph memory](https://docs.mem0.ai/components/graph_memory/overview)
- The original Mem0 paper (2025, older) let the LLM choose ADD/UPDATE/DELETE/NOOP. The switch to ADD-only is justified by better temporal reasoning: it keeps the chronology the old model overwrote. — [Emergent Mind summary](https://www.emergentmind.com/topics/mem-0); [Mem0 migration docs](https://docs.mem0.ai/migration/)

**Goose (Block): MCP-native agent**
- Every tool is an MCP extension. — [Block engineering: red-teaming goose](https://engineering.block.xyz/blog/how-we-red-teamed-our-own-ai-agent-)
- Recipes bundle extensions, prompts and settings into portable workflows. — [Block engineering](https://engineering.block.xyz/blog/how-we-red-teamed-our-own-ai-agent-)
- Subagents inherit all parent extensions by default but can be restricted. At most 5 run concurrently (`GOOSE_MAX_CONCURRENT_SUBAGENTS`), and subagents cannot enable extensions in the parent session. — [Goose docs: subagents](https://goose-docs.ai/docs/guides/context-engineering/subagents/)
- Design discussion: scheduled jobs run through the same pipeline as chat and recipes, and appear as normal sessions with `schedule_id` metadata. This is a proposal and may differ from the implementation. — [GitHub discussion #4389](https://github.com/block/goose/discussions/4389)

**Lifelogging: Screenpipe**
- Screen text is read through accessibility APIs first, with OCR as a fallback (Tesseract, native Apple/Windows OCR). Audio is transcribed locally with Whisper. — [Screenpipe architecture docs](https://docs.screenpi.pe/architecture); [GitHub](https://github.com/screenpipe/screenpipe)
- Storage: SQLite for metadata, OCR text and transcripts; MP4 and audio chunks in `~/.screenpipe/`. — [Screenpipe docs](https://docs.screenpi.pe/architecture)
- "Pipes" are markdown prompt files with a schedule, in `~/.screenpipe/pipes/`. A coding agent runs each one, queries the local REST API on localhost:3030 and acts (for example, Obsidian daily-log sync or todo extraction). — [Screenpipe about](https://screenpi.pe/about); [GitHub](https://github.com/screenpipe/screenpipe)
- Resource cost: the official docs cite ~600 MB RAM, ~10% CPU and ~30 GB/month at 1 FPS. A third-party review says 5-10 GB/month with event-driven capture; the two conflict. — [Screenpipe docs](https://docs.screenpi.pe/architecture); contradicted by [aicoolies review](https://aicoolies.com/reviews/screenpipe-review)
- Has a security whitepaper (v1.3, April 2026). — [Screenpipe security](https://screenpi.pe/security)

**Home Assistant Assist + local LLM**
- Ollama conversation agent that controls the home ([HA Ollama integration](https://home-assistant.io/integrations/ollama)):
  - The feature is still "experimental", and only tool-calling models can control the home.
  - The model only sees entities on the "exposed entities" page.
  - The docs recommend llama3.1:8b and fewer than 25 exposed entities, because small models make more mistakes.
  - HA's default context is 8k, while Ollama's own default is 2k.
- HA as MCP server: `/api/mcp`, token auth, exposed entities only. — [HA MCP server](https://home-assistant.io/integrations/mcp_server/)
- HA as MCP client: SSE only, so stdio servers need mcp-proxy; authenticated servers need OAuth. — [HA MCP client](https://www.home-assistant.io/integrations/mcp)

**Khoj**
- Self-hostable "AI second brain" with custom agents (knowledge, persona, chat model, tools), scheduled automations and deep research. Works with online or local LLMs. — [khoj-ai/khoj](https://github.com/khoj-ai/khoj?ref=ossgallery)
- Recurring research tasks are delivered as newsletters or notifications (secondary source). — [aicoolies](https://aicoolies.com/tools/khoj)

**OS / GUI agents**
- UI-TARS-2 (ByteDance, arXiv 2509.02544, Sep 2025, older): a native GUI agent model trained with a data flywheel, multi-turn RL, a hybrid environment that includes file systems and terminals, and sandboxed rollouts. — [arXiv](https://arxiv.org/abs/2509.02544v1)
- OSWorld: 47.5% on Codesota and 53.1% at 100 steps on benchmarklist; the setups differ, so the figures conflict. — [Codesota](https://www.codesota.com/benchmark/osworld); [benchmarklist](https://benchmarklist.com/models/ui-tars-2-2509/)
- UI-TARS-desktop runs on the local personal device. Browser automation uses Midscene; Agent TARS is a separate project for terminal, computer and browser tasks. — [MIT AI Agent Index](https://aiagentindex.mit.edu/2025/ui-tars-desktop)

**SDK patterns (Claude Agent SDK)**
- Permission checks run hooks first. A hook can deny a call, but a hook "allow" does not skip the deny/ask rules. In bypass mode, hooks still run and can block. — [Claude Agent SDK permissions](https://platform.claude.com/docs/en/agent-sdk/permissions)
- Subagents inherit the parent's permission mode; under bypass, a subagent cannot override it. — [Claude Agent SDK permissions](https://code.claude.com/docs/en/agent-sdk/permissions)
- Third-party roundup (Oct 2026, unverified): nested subagents (depth cap 3, concurrency cap 20), sessions with continue/resume/fork, skills, plugins. — [developersdigest (secondary)](https://www.developersdigest.tech/blog/claude-agent-sdk-whats-new-2026)

### Inferences
- Subsystems that recur across these projects (a checklist for spotting pieces missing from a new design):
  1. A single gateway daemon with per-session serialization.
  2. A unified scheduler in which the heartbeat is just a cron job, with active hours, suppression of quiet results, and delivery targeted at the owner.
  3. A bounded prompt budget for each identity file.
  4. Skills loaded by progressive disclosure (name and description first).
  5. Skills written by the agent itself, in an open format (SKILL.md / agentskills.io).
  6. Cross-session full-text recall (FTS5), kept separate from curated memory.
  7. A user model kept distinct from task memory (USER.md, Honcho).
  8. Append-only, time-aware memory with explicit invalidation instead of overwrite.
  9. Git-versioned memory for audit and rollback.
  10. A background agent that consolidates memory.
  11. Device nodes that expose capability commands (camera, screen record).
  12. Pluggable execution backends (local, Docker, SSH, remote sandbox).
  13. Caps on subagent concurrency, and rules for which capabilities subagents inherit.
  14. MCP used both as client and as server.
  15. Lifelog ingestion with scheduled "pipes".
- The convergence on plain Markdown files for identity, memory and skills makes the agent model-independent and inspectable, which fits a "swappable model" requirement.
- Memory is moving from "the LLM rewrites facts" to "keep everything, timestamp it, invalidate explicitly, consolidate in the background" (Graphiti, Mem0 ADD-only, MemFS commits).

### Gaps
- Not researched in this pass because of the time budget: Leon, Open Interpreter / 01, AnythingLLM, Jan, LM Studio, Ollama ecosystem tooling, n8n / Activepieces AI agent nodes, LangGraph (checkpointers, interrupts), OpenAI Agents SDK (guardrails, handoffs, sessions), browser-use, Rewind/Limitless (Limitless status not verified). No claims are made about them here.
- The OpenClaw official docs for the channel list, canvas, voice calls and sub-agent spawning were not fetched; the architecture overview page does not cover them.
- No primary source was found on reflection / self-critique loops in these projects, beyond Hermes' skill improvement and Letta's sleep-time agent.
- Hermes release version and date: the README's Releases section is empty, so the date comes only from secondary sources.

## What did the community learn the hard way (security incidents, malicious skills, prompt injection via channels, runaway costs)?

### Takeaway
In early 2026, always-on agents with shell access, open skill marketplaces and inbound messaging channels became a mass attack surface. The incidents included hundreds of malicious ClawHub skills, tens of thousands of gateways exposed to the internet, a one-click RCE, and prompt injection through email, GitHub issues and social posts. Costs ran to three figures a day from heartbeats that resent the full context.

### Cited Findings
- Koi Security audited 2,857 ClawHub skills and flagged 341 as malicious. 335 of them used fake "prerequisites" to install the Atomic Stealer (AMOS) macOS stealer (Feb 2026). — [The Hacker News](https://thehackernews.com/2026/02/researchers-find-341-malicious-clawhub.html) (page returned 403; claim from its search snippet and from [eSecurity Planet](https://www.esecurityplanet.com/threats/hundreds-of-malicious-skills-found-in-openclaws-clawhub/))
- Later counts: 824+ confirmed malicious skills across 10,700+, and ~900 malicious or dangerously flawed when several firms' findings are combined. These are vendor aggregations and the numbers vary. — [CyberDesserts](https://blog.cyberdesserts.com/openclaw-malicious-skills-security/); [Conscia](https://conscia.com/blog/the-openclaw-security-crisis/)
- 283 of 3,984 skills (~7.1%) exposed credentials in plaintext. — [CyberDesserts](https://blog.cyberdesserts.com/openclaw-malicious-skills-security/)
- Response: all ClawHub skills are scanned with VirusTotal, users can report skills, and a skill with more than 3 unique reports is hidden automatically. — [The Hacker News: VirusTotal](https://thehackernews.com/2026/02/openclaw-integrates-virustotal-scanning.html)
- Exposed instances: 30,000+ reachable on 8 Feb 2026; other counts are 42,665 and 135,000+ (the sources conflict). Hundreds had no auth and leaked API keys, bot tokens, OAuth credentials and chat histories. — [Conscia](https://conscia.com/blog/the-openclaw-security-crisis/); [DigitalOcean](https://www.digitalocean.com/resources/articles/openclaw-security-challenges)
- CVE-2026-25253: a one-click RCE chain (CVSS 8.8), exploitable even against instances bound to localhost, patched in v2026.1.29. — [Conscia](https://conscia.com/blog/the-openclaw-security-crisis/); [Adversa AI](https://adversa.ai/blog/openclaw-security-101-vulnerabilities-hardening-2026/)
- Prompt injection through channels: a researcher extracted a private key from a production OpenClaw agent in 5 minutes, using a malicious email the agent was asked to summarise. OpenClaw does not sanitize web content before it enters the context. — [Adversa AI (vendor)](https://adversa.ai/blog/openclaw-security-101-vulnerabilities-hardening-2026/)
- Moltbook (a social network for agents): one malicious post can be copied into an agent's instruction file, which turns a one-off injection into persistent tasking. — [Irregular research](https://www.irregular.com/research/agentic-internet-trust-problem); [LLRX](https://www.llrx.com/2026/02/agentic-ai-in-the-wild-lessons-from-moltbook-and-openclaw/)
- The standard framing is Willison's "lethal trifecta": access to private data, exposure to untrusted content, and the ability to act or communicate externally. The sources describe prompt injection as structural, so the defence has to be architectural: separate what the agent reads from what it can do. — [Irregular](https://www.irregular.com/research/agentic-internet-trust-problem); [OpenClaw Academy](https://openclawacademy.substack.com/p/the-security-model-three-threat-surfaces)
- Invariant Labs showed that a malicious GitHub issue could make an agent leak private repo code through the official GitHub MCP server. The tool worked as designed; the data was the attack. — [DEV: tool descriptions as attack surface](https://dev.to/luckypipewrench/your-mcp-servers-tool-descriptions-are-an-attack-surface-37pj)
- "Tool poisoning" means hidden instructions in tool descriptions (term coined April 2025, older). — [DEV: tool descriptions as attack surface](https://dev.to/luckypipewrench/your-mcp-servers-tool-descriptions-are-an-attack-surface-37pj)
- "Rug pull" means a tool definition changes after approval. CVE-2025-54136 "MCPoison" in Cursor (older) stored the approval against the file path, not the content. — [Waxell: rug pull](https://waxell.ai/blog/mcp-rug-pull-attack)
- Defences: hash-based drift detection on tool definitions catches rug pulls, but not poisoning present from the first load. ETDI is a proposal for signed, versioned tool definitions. — [Waxell](https://dev.to/waxell/the-mcp-rug-pull-attack-the-threat-that-changes-your-tools-after-youve-approved-them-2km0)
- Block red-teamed Goose. A prompt injection planted in a Google Calendar MCP pushed Goose to run its developer shell to "check for updates", and base64-encoded recipe payloads auto-populated the agent's instructions. Remediation included "transparent recipes". — [Block engineering](https://engineering.block.xyz/blog/how-we-red-teamed-our-own-ai-agent-)
- Runaway costs (vendor and news sources, anecdotal) — [Notebookcheck](https://www.notebookcheck.net/Free-to-use-AI-tool-can-burn-through-hundreds-of-Dollars-per-day-OpenClaw-has-absurdly-high-token-use.1219925.0.html); [BetterClaw (vendor)](https://www.betterclaw.io/blog/hidden-openclaw-costs-heartbeats-token-overhead); [Kilo (vendor)](https://kilo.ai/articles/how-to-reduce-openclaw-api-costs)
  - A 30-min heartbeat costs almost nothing on a cheap model and ~$85/month on a frontier model.
  - One heartbeat resent a 120k-token context for a trivial check; another user lost $18.75 in one night.
  - Reports go up to ~$380/day.
  - OpenClaw has no native hard dollar spend cap.
- Moltbook-related: ~$8 every 30 min just to process new posts. — [findstack](https://findstack.com/resources/how-much-does-openclaw-cost-to-run)
- Later OpenClaw mitigations visible in the docs: quiet heartbeat results skip the extra model call, out-of-policy model overrides are dropped, and there is an owner-only delivery policy. — [OpenClaw docs: heartbeat](https://docs.openclaw.ai/gateway/heartbeat)
- Small local models degrade with many tools/entities: HA recommends fewer than 25 exposed entities and an 8k context. — [HA Ollama](https://home-assistant.io/integrations/ollama)

### Inferences
- Pieces the incidents point to:
  - Check skill provenance (signing) and scan skills before install.
  - Never execute "prerequisite" install steps from a skill.
  - Pin approval to a content hash, not a path or name, for skills, MCP tools and recipes.
  - Turn sandboxing and exec approval on by default.
  - Never expose the gateway to the internet: loopback plus an authenticated tunnel.
  - Use taint tracking so content from channels, email or the web cannot write into identity or instruction files.
  - Set a hard spend cap and a token budget per job.
  - Run the heartbeat on a cheap or local model with minimal context, and make the no-op path free.
- Inbound channels (Telegram, email) have to be treated as untrusted input even when the sender is the owner's own account, because forwarded or quoted content can carry injections.

### Gaps
- The primary Koi Security / Snyk reports and the CVE-2026-25253 advisory were not fetched (THN returned 403); the figures come from secondary coverage.
- No Hacker News/Reddit thread content was retrieved; community sentiment comes only from news and vendor blogs.
- No data was found on incidents specific to Hermes Agent, Letta or Khoj.

## Which features make these agents feel genuinely autonomous to users?

### Takeaway
Users perceive autonomy when the agent:
- acts without being asked, through proactive heartbeat/cron messages to their chat app;
- remembers and models them across sessions;
- learns new skills on its own;
- reaches them on the channels they already use;
- has device reach (camera/screen) and a persistent personality.

### Cited Findings
- A proactive check job runs every 30 min and messages the owner only when there is something worth saying (quiet results are suppressed), within active hours. — [OpenClaw docs: heartbeat](https://docs.openclaw.ai/gateway/heartbeat)
- Cron jobs written in natural language, with delivery to any platform, for unattended tasks — [Hermes README](https://github.com/nousresearch/hermes-agent)
- Skills that the agent creates and improves itself after complex tasks ("the agent that grows with you") — [Hermes README](https://github.com/nousresearch/hermes-agent)
- User modeling across sessions (Honcho dialectic modeling) plus a searchable history of all past conversations — [Hermes docs](https://hermes-agent.nousresearch.com/docs)
- A persistent, editable personality: SOUL.md is loaded in every prompt. — [Nexo](https://nexo.substack.com/p/the-architects-guide-to-openclaw)
- Memory is rewritten in the background between conversations (the sleep-time agent), so the agent has already processed past context. — [Letta docs](https://docs.letta.com/guides/agents/architectures/sleeptime)
- The same agent on Telegram, WhatsApp, Signal, Discord, Slack and email, from one gateway — [Hermes README](https://github.com/nousresearch/hermes-agent)
- Device nodes give the agent eyes and hands on the phone and desktop (`camera.*`, `screen.record`). — [clawdocs](https://clawdocs.org/architecture/overview)
- Ambient awareness through lifelogging: scheduled pipes act on what was on screen or heard (for example, automatic daily logs or todo extraction). — [Screenpipe about](https://screenpi.pe/about)
- Recurring research delivered as newsletters or notifications — [aicoolies on Khoj](https://aicoolies.com/tools/khoj)

### Inferences
- The stack that makes an agent "feel alive" is: proactive scheduler + delivery targeted at the owner + user model + self-authored skills + persistent persona + ambient context.
- The same features drive both cost and risk (always-on context, autonomous installs, inbound channels), so autonomy and guardrails have to be designed together. A practical split: run the loop on a cheap or local model, and escalate to a cloud model only when the check finds work.

### Gaps
- No user studies or surveys measuring perceived autonomy were found; this section relies on project feature descriptions.
- No primary evidence was found on how often self-written skills are actually reused, or how they degrade over time.
