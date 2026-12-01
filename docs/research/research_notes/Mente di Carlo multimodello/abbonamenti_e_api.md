# Subscriptions and pay-per-use APIs as parts of a personal local assistant's brain (as of 2026-11-01)

Data: 2026-11-01 · Stato: research notes (input for the MENTE spec, not evidence of implementation) · Autore: research subagent (Claude Opus 5.5)

Method note: primary pages fetched on 2026-11-01 unless marked. "Second-hand" = news, blog, forum or third-party tool docs. "Unverified (prior knowledge)" = not fetched this session; check before relying on it.

## 1. Terms: may a local personal program drive the official CLI headless on a subscription? Are subscription OAuth tokens usable in third-party tools/SDKs? Automation and scraping clauses, enforcement 2025-2026

### Takeaway
Anthropic: running the **unmodified `claude` binary** signed in with your own Pro/Max/Ultra plan is allowed, but extracting or reusing the OAuth token in any other client (including your own code calling the API, or an Agent SDK *product*) is forbidden and actively enforced; a personal orchestrator that spawns `claude -p` sits in a grey zone against the Consumer Terms "no automated or non-human means" clause, mitigated by Anthropic's own docs presenting `-p` as a supported mode and saying plan limits "assume ordinary, individual usage of Claude Code and the Agent SDK". OpenAI explicitly documents ChatGPT-plan tokens for "trusted scripts, schedulers, and private CI runners", the most permissive of the three. Google removed consumer (AI Pro/Ultra) Gemini CLI access on 2026-06-18; the subscription path is now Antigravity, whose terms ban third-party tools and Google has banned accounts for it.

### Cited Findings
**Anthropic**
- Claude Code legal page (undated, fetched 2026-11-01): Claude Code use is under the "Consumer Terms of Service - for Free, Pro, Max, and Ultra users" and Commercial Terms for Team, Enterprise and API — [Claude Code: Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Same page, exact clause: "**OAuth authentication** is intended exclusively for purchasers of Claude Free, Pro, Max, Ultra, Team, and Enterprise subscription plans and is designed to support ordinary use of Claude Code and other native Anthropic applications." — [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Same page: "Developers building products or services that interact with Claude's capabilities, including those using the Agent SDK, should use API key authentication ... Anthropic does not permit third-party developers to offer Claude.ai login into their own applications, or to route requests through Free, Pro, Max, or Ultra plan credentials on behalf of their users. Moreover, developers may not collect, store, or intermediate Claude.ai credentials or session tokens — sign-in to a Claude account must complete through Anthropic's own flow." — [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Same page, the carve-out relevant to a personal setup: "Nor does it prevent an end user from signing in to the unmodified Claude Code binary with their own Claude subscription" — and "Anthropic reserves the right to take measures to enforce these restrictions and may do so without prior notice." — [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Same page, usage policy: "Advertised usage limits for Pro, Max, and Ultra plans assume ordinary, individual usage of Claude Code and the Agent SDK." — [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Same page, for products embedding Claude Code: "The Claude Code binary must not be modified" and "Customers may not pay for, resell, or intermediate Claude usage on their end users' behalf." — [Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Consumer Terms, effective **Oct 8, 2025**, sec. 3 item 7 prohibits: "Except when you are accessing our Services via an Anthropic API Key or where we otherwise explicitly permit it, to access the Services through automated or non-human means, whether through a bot, script, or otherwise." (the "or where we otherwise explicitly permit it" part is quoted by The Register; the fetch summary gave the first half only) — [Anthropic Consumer Terms](https://www.anthropic.com/legal/consumer-terms); [The Register 2026-02-20](https://www.theregister.com/software/2026/02/20/anthropic-clarifies-ban-on-third-party-tool-access-to-claude/5014546)
- Consumer Terms sec. 3 item 4: "To crawl, scrape, or otherwise harvest data or information from our Services other than as permitted under these Terms." Sec. 2: "You may not share your Account login information, Anthropic API key, or Account credentials with anyone else" — [Anthropic Consumer Terms](https://www.anthropic.com/legal/consumer-terms)
- Second-hand: The Register (2026-02-20) reports the Feb 2026 legal-page wording "Using OAuth tokens obtained through Claude Free, Pro, or Max accounts in any other product, tool, or service" (naming the Agent SDK as an example) and that sec. 3.7 had been unchanged since Feb 2024 — [The Register](https://www.theregister.com/software/2026/02/20/anthropic-clarifies-ban-on-third-party-tool-access-to-claude/5014546). The current legal page (fetched 2026-11-01) no longer contains that sentence; it was reworded into the "developers building products ... Agent SDK ... should use API key" text above. A third-party blog also notes this rewrite — [search summary citing autonomee.ai](https://autonomee.ai/blog/claude-code-terms-of-service-explained/)
- Enforcement (second-hand): Anthropic engineer Thariq Shihipar, January 2026: "Third-party harnesses using Claude subscriptions create problems for users and are prohibited by our Terms of Service"; steps taken against tools "spoofing the Claude Code harness"; OpenCode removed Claude Pro/Max support citing "anthropic legal requests" (week of 2026-02-19) — [The Register](https://www.theregister.com/software/2026/02/20/anthropic-clarifies-ban-on-third-party-tool-access-to-claude/5014546); [WinBuzzer 2026-02-19](https://winbuzzer.com/2026/02/19/anthropic-bans-claude-subscription-oauth-in-third-party-apps-xcxwbn/)
- Enforcement (second-hand): technical blocking of subscription tokens outside Claude Code reported from 2026-01-09; further blocking of third-party harnesses (incl. OpenClaw) reported around April 2026 — [paddo.dev](https://paddo.dev/blog/anthropic-walled-garden-crackdown/); [Medium](https://medium.com/@SyedAbbasT/anthropic-cuts-off-openclaw-and-third-party-tools-from-claude-subscriptions-a15cf1518fda); [GitHub issue #28091](https://github.com/anthropics/claude-code/issues/28091)
- `--bare` mode (recommended for scripts and "will become the default for `-p` in a future release") "never reads OAuth credentials or the system keychain" — i.e. bare runs need `ANTHROPIC_API_KEY`, only non-bare `claude -p` uses the subscription login — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)

**OpenAI**
- Codex auth doc (undated, fetched 2026-11-01): two sign-in methods, ChatGPT sign-in (subscription) and API key (usage-based); "API keys are still the recommended default for automation"; "Use API key authentication for programmatic Codex CLI workflows, such as CI/CD jobs." — [Codex: Authentication](https://learn.chatgpt.com/docs/auth) (redirected from developers.openai.com/codex/auth)
- Same doc: "Access tokens are intended for trusted scripts, schedulers, and private CI runners." and "Don't expose Codex execution in untrusted or public environments." Copying `~/.codex/auth.json` to a headless machine is a documented fallback; "Treat ~/.codex/auth.json like a password: it contains access tokens."; for headless devices "prefer device code authentication (beta)" — [Codex: Authentication](https://learn.chatgpt.com/docs/auth)
- Same doc: credentials cached "in a plaintext file at `~/.codex/auth.json` or in your OS-specific credential store"; `cli_auth_credentials_store` = `file` | `keyring` | `auto` | `ephemeral` — [Codex: Authentication](https://learn.chatgpt.com/docs/auth)
- No official OpenAI statement found on ChatGPT OAuth in third-party tools; community OpenCode plugins reuse it and OpenClaw docs claim it is "explicitly supported" (second-hand, not an OpenAI statement) — [OpenAI community thread](https://community.openai.com/t/login-with-chatgpt-instead-of-bring-your-own-token/1380525); [opencode-openai-codex-auth](https://github.com/numman-ali/opencode-openai-codex-auth)

**Google**
- Official deprecation notice: "Starting June 18, 2026, Gemini Code Assist IDE extensions stopped serving requests for the Gemini Code Assist for individuals, Google AI Pro, and Google AI Ultra tiers. This also applies to usage of Gemini CLI." and "you can no longer use the Login with Google option to access the IDE extensions or Gemini CLI." Migration target: Antigravity product family / Antigravity CLI — [Google: Code Assist for individuals deprecation](https://developers.google.com/gemini-code-assist/docs/deprecations/code-assist-individuals)
- Second-hand: announced 2026-05-19; Gemini CLI "will remain accessible via paid Gemini and Gemini Enterprise Agent Platform API keys" — [gemini-cli discussion #27274](https://github.com/google-gemini/gemini-cli/discussions/27274); [DEV Community](https://dev.to/gabrielanhaia/google-switched-off-gemini-cli-for-consumer-accounts-never-bet-a-workflow-on-one-agent-n51)
- Antigravity terms (undated), clause 6: "Using third party software, tools, or services to access the Service" is a breach, with OpenClaw + Antigravity OAuth as the example, and can lead to suspension/termination of Antigravity and/or Gemini CLI accounts (fetch summary, paraphrase partly) — [Antigravity Terms](https://antigravity.google/terms)
- Enforcement (second-hand): from mid-Feb 2026 Google disabled accounts (403 "ToS") of paid AI Pro/Ultra users who authenticated OpenClaw with Antigravity/Gemini CLI OAuth; WinBuzzer reported no refunds; a forum post of 2026-03-02 reports an automated system-wide unban — [openclaw issue #14203](https://github.com/openclaw/openclaw/issues/14203); [Google AI forum](https://discuss.ai.google.dev/t/urgent-mass-403-tos-bans-on-gemini-api-antigravity-for-open-source-cli-users-paid-tier/124508); [WinBuzzer 2026-02-23](https://winbuzzer.com/2026/02/23/google-bans-ai-subscribers-openclaw-no-refunds-xcxwbn/); [gemini-cli discussion #20632](https://github.com/google-gemini/gemini-cli/discussions/20632)
- OpenClaw now refuses new Gemini CLI/Antigravity OAuth setup and recommends "an AI Studio API key or Vertex AI instead" — [OpenClaw Google provider docs](https://docs.openclaw.ai/providers/google)

### Inferences
- Safe Anthropic pattern: the assistant spawns the official, unmodified `claude` binary (non-bare `claude -p`) as a child process on the owner's own machine, signed in by the owner through Anthropic's flow; the assistant never reads, copies or forwards `~/.claude` credentials or the keychain token, and never calls api.anthropic.com with that token. Any direct API call uses an API key.
- Residual Anthropic risk: Consumer Terms 3.7 literally forbids "script" access except via API key "or where we otherwise explicitly permit it". The headless docs and the "Agent SDK" sentence in the usage policy are the best available evidence of explicit permission, but there is no clause that says "personal automation on a subscription is allowed". Keep usage "ordinary, individual" (one human owner, no resale, no serving others, no 24/7 saturation) and treat a subscription specialist as revocable: the router must degrade to API key automatically.
- The Agent SDK (Python/TS packages) running locally uses the same binary; whether it may use the owner's subscription login for a personal tool is not stated explicitly. Lowest-risk reading: use the Agent SDK with an API key; use the subscription only via the `claude` CLI.
- OpenAI is the clearest legal path for a scheduler-driven subscription specialist (`codex exec` with ChatGPT sign-in on a private machine).
- Google subscription quota is effectively not usable from a custom orchestrator as of 2026-11: Gemini CLI needs an API key; Antigravity forbids third-party access. Treat Google as API-only (AI Studio / Vertex) unless Antigravity CLI headless use is confirmed allowed.

### Gaps
- OpenAI Terms of Use text (automation / "programmatically extract data or Output" clause, date) could not be fetched (HTTP 403). Unverified (prior knowledge): OpenAI Terms prohibit to "automatically or programmatically extract data or Output" — check before citing.
- No Anthropic statement found that explicitly addresses a personal orchestrator spawning `claude -p` on a Pro/Max plan.
- Antigravity CLI headless/automation terms and whether calling it from your own program counts as "third party software" — not found.
- Google AI Pro/Ultra consumer terms for Antigravity (Google ToS + Gemini Apps privacy) not fetched.

## 2. Quotas and rate limits per plan, reading remaining quota programmatically, overage behaviour

### Takeaway
Claude plans have a rolling 5-hour window plus a 7-day window; Claude Code exposes both as `rate_limits.five_hour/seven_day.used_percentage` and `resets_at` to the status-line script (subscribers only), which is the only official programmatic quota signal found. Codex limits are per 5 hours (Plus/Business) with weekly limits, visible via `/status` and a web dashboard; overage is bought as credits. Google consumer quota now lives in Antigravity (no official figures found).

### Cited Findings
- Claude Code status line JSON: "`rate_limits.five_hour.used_percentage`, `rate_limits.seven_day.used_percentage` | Percentage of the 5-hour or 7-day rate limit consumed, from 0 to 100" and "`rate_limits.five_hour.resets_at`, `rate_limits.seven_day.resets_at` | Unix epoch seconds when the 5-hour or 7-day rate limit window resets" — [Claude Code: Status line](https://code.claude.com/docs/en/statusline)
- Same page: "`rate_limits`: appears only for claude.ai Pro, Max, and Ultra subscribers ... it appears only after the first API response in the session. Each window ... may be independently absent" — [Claude Code: Status line](https://code.claude.com/docs/en/statusline)
- `claude -p --output-format json` returns `total_cost_usd` and a per-model cost breakdown; "Both figures are client-side estimates and can differ from your actual bill." — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Retryable failures emit a `system/api_retry` stream event with `error` in {`authentication_failed`, `oauth_org_not_allowed`, `account_on_hold`, `billing_error`, `rate_limit`, `overloaded`, ...} and `retry_delay_ms` — usable to detect quota exhaustion and account problems — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Consumer Terms define "Technical Limitation" as "the number of Inputs you may submit to the Service or the number of Outputs you may receive within a certain period of time" — [Anthropic Consumer Terms](https://www.anthropic.com/legal/consumer-terms)
- Second-hand: Max 5x / 20x give 5x / 20x Pro's per-session allowance, each with a weekly cap; on 2026-05-06 Anthropic reportedly doubled Claude Code 5-hour limits for Pro/Max/Team and removed peak-hour throttling, weekly caps unchanged; "extra usage" bills pay-per-token after limits and does not reset the window — [ai-toolbox](https://www.ai-toolbox.co/claude-management-and-productivity/claude-usage-limits-2026); [claude-monitor (updated Oct 2026)](https://claude-monitor.com/claude-usage-limits); [speedguide](https://speedguide.net/news/anthropic-confirms-its-been-adjusting-claude-usage-8772)
- Codex plans: Plus $20/month; "Plans at $100, $200, or $500 USD per month" for Pro; Business $20/user/month — [Codex pricing](https://learn.chatgpt.com/docs/pricing)
- Codex: estimates of "local messages per five-hour period for Plus and Standard Business" (e.g. GPT-6.1 Sol 15–160, GPT-6.1 Terra 35–285, GPT-6 Luna 350–3,000); "Pro plans currently have no five-hour limit."; "Weekly limits may also apply."; "These estimates are not fixed message limits." — [Codex pricing](https://learn.chatgpt.com/docs/pricing)
- Codex overage: "If you reach your usage limits during an active turn, the agent will be able to continue working on that turn, subject to fair use limits."; Plus and Pro can "purchase additional credits"; or use an API key at standard API rates. Remaining usage: dashboard chatgpt.com/codex/settings/usage, and "`/status`" in a CLI session. "GPT-5.5 retires from Codex with ChatGPT sign-in on October 14, 2026" — [Codex pricing](https://learn.chatgpt.com/docs/pricing)
- "When you sign in with an API key, Codex uses standard API pricing instead of included ChatGPT plan credits." — [Codex: Authentication](https://learn.chatgpt.com/docs/auth)
- Google (second-hand): before the switch, OAuth Gemini CLI had "a hard cap of 200 requests on a 24 hour rolling window" (May 2026 forum post); Antigravity users report hitting weekly quota quickly; deprecation page defers to "Antigravity pricing" for quota — [Google AI forum](https://discuss.ai.google.dev/t/usage-quotas-as-of-last-month-or-so-has-made-gemini-ai-pro-with-cli-and-antigraivity-worthless/144049); [Google deprecation notice](https://developers.google.com/gemini-code-assist/docs/deprecations/code-assist-individuals)

### Inferences
- Quota-first router for Claude: run a tiny status-line command (or read the stream) in each subscription session to persist the last `rate_limits` snapshot; skip the Claude specialist when `five_hour.used_percentage` or `seven_day.used_percentage` crosses an owner threshold, and on an `api_retry` with `error=rate_limit` fall back to API. Never enable "extra usage" silently — it is a second, uncapped pay-per-use path outside the assistant's monthly cap.
- Codex has no documented machine-readable quota field in `codex exec`; detect exhaustion from errors and keep a local counter. Note the model naming mismatch: Codex plan page lists "GPT-6.x" names while the API price page lists "gpt-5.6-sol/terra/luna" — they may be different products; verify before mapping.

### Gaps
- Official Anthropic per-plan numbers (Pro / Max 5x / Max 20x / Ultra weekly hours or tokens) and current Pro/Max/Ultra prices were not fetched; only second-hand figures.
- Whether `/status` output in Codex or any `codex exec --json` event exposes remaining quota — not verified.
- Google AI Pro/Ultra Antigravity quotas, "AI Credits" overage — no official source found.

## 3. Headless CLI capabilities and limits (as a specialist called by an orchestrator)

### Takeaway
`claude -p` is a full, documented specialist interface: JSON / stream-JSON output, JSON-Schema-validated structured output, session resume by ID, tool allow-lists, permission modes, MCP config, budget cap, and exit codes. Codex (`codex exec`) and Gemini CLI (`gemini -p`) have comparable headless modes, but they were not verified from primary docs in this session.

### Cited Findings
- `-p`/`--print` runs non-interactively; exit code 0 on success, non-zero on failure; "When a failure happens inside the run, such as missing authentication, Claude Code prints the failure as the result on stdout." — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- `--output-format text|json|stream-json`; `--json-schema` puts schema-conforming output in `structured_output` ("If a run ends without valid structured output ... the response has no `structured_output` field"); streaming with `--output-format stream-json --verbose --include-partial-messages` — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Sessions: `--continue`, `--resume <session_id>` (ID from `.session_id` in JSON output), works across directories — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Tool control: `--allowedTools` with permission-rule syntax (e.g. `Bash(git diff *)`); `--permission-mode auto|dontAsk|acceptEdits`; "With Claude Code v2.1.302 or later, `claude -p` runs start in Manual mode when nothing sets a permission mode"; `--permission-prompts none` for unattended runs (v2.1.259+) — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Isolation: without `--bare`, "a `-p` session runs the hooks in a project's `.claude/settings.json` and connects the servers in its `.mcp.json`, even in a folder you've never trusted" with no trust dialog; `--bare` skips hooks, skills, plugins, MCP, CLAUDE.md, memory, but also skips the OAuth login — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- MCP: `--mcp-config`; `system/init` reports `mcp_servers` and `mcp_server_errors`; other flags `--append-system-prompt(-file)`, `--system-prompt`, `--settings`, `--agents`, `--max-budget-usd`, `/model sonnet` inside the prompt — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Limits: piped stdin capped at 10MB; background work waits up to 10 minutes idle by default (`CLAUDE_CODE_PRINT_BG_WAIT_CEILING_MS`); SIGTERM → exit 143 and unfinished turn; SIGINT ends the turn cleanly — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Agent SDK (Python/TypeScript) gives "the same tools, agent loop, and context management that power Claude Code" with structured outputs and tool-approval callbacks — [Claude Code: Run programmatically](https://code.claude.com/docs/en/headless)
- Codex: device-code auth for headless devices; `cli_auth_credentials_store=ephemeral|keyring` options — [Codex: Authentication](https://learn.chatgpt.com/docs/auth)

### Inferences
- For a subscription Claude specialist the assistant cannot use `--bare` (it drops OAuth), so it must neutralise ambient config another way: run in a dedicated empty working directory it controls, pass `--settings`/`--mcp-config`/`--allowedTools` explicitly, set `--permission-mode dontAsk` + `--permission-prompts none`, and use `--json-schema` for machine-readable answers. Re-check when `--bare` becomes the `-p` default.
- `--max-budget-usd` and `total_cost_usd` give a per-call budget guard on the API path; on the subscription path cost is notional.

### Gaps
- Codex `codex exec` flags (`--json`, `--output-schema`, `resume`, `--sandbox`, `--model`) and Gemini CLI `-p --output-format json` — unverified (prior knowledge), not fetched.
- Antigravity CLI headless capabilities — not researched.

## 4. API side: prices per million tokens (dated), batch and caching discounts, spend caps and usage APIs

### Takeaway
As of 2026-11-01 list prices: Anthropic Opus 5.5 $4/$20, Sonnet 5.5 $2/$10, Haiku 5.5 $0.10/$0.50 (≤100k prompt); OpenAI gpt-5.6-sol $4/$20, -terra $2/$12, -luna $0.20/$1.20; Google Gemini 3.1 Pro Preview $2/$12, 3.8 Flash $0.75/$3.75 (until 2026-12-31). All three give 50% off for batch; cache reads are 2.5–10% of input. Anthropic has spend-limit and cost-report Admin APIs; OpenAI/Google cap mechanisms were not verified.

### Cited Findings
**Anthropic (USD/MTok; input · 5m cache write · 1h cache write · cache hit · output), fetched 2026-11-01** — [Anthropic pricing](https://platform.claude.com/docs/en/about-claude/pricing)
- Claude Fable 5.1: $10 · $12.50 · $20 · $0.25 · $50 (cache hits 0.025x base input); Mythos 5.1 same, "limited availability"
- Claude Opus 5.5: $4 · $5 · $8 · $0.20 · $20; Opus 5 / 4.8 / 4.7 / 4.6 / 4.5: $5 · $6.25 · $10 · $0.50 · $25
- Claude Sonnet 5.5: $2 · $2.50 · $4 · $0.10 · $10; Sonnet 5: $2 · $2.50 · $4 · $0.20 · $10; Sonnet 4.6/4.5: $3 · ... · $0.30 · $15
- Claude Haiku 5.5: $0.10 · $0.125 · $0.20 · $0.01 · $0.50 for prompts ≤100,000 tokens; $0.50 · ... · $0.05 · $2.50 above; Haiku 4.5: $1 · $1.25 · $2 · $0.10 · $5
- Batch API: "50 percent discount on both input and output tokens" (e.g. Opus 5.5 $2/$10, Sonnet 5.5 $1/$5, Haiku 5.5 $0.05/$0.25); fast mode Opus 5.5 $8/$40, not available with Batch; US-only `inference_geo` = 1.1x on all categories
**OpenAI (USD per 1M tokens, input · cached input · output, ≤272K input), fetched 2026-11-01** — [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)
- gpt-5.6-sol 4.00 · 0.40 · 20.00; gpt-5.6-terra 2.00 · 0.20 · 12.00; gpt-5.6-luna 0.20 · 0.02 · 1.20; gpt-5.5 5.00 · 0.50 · 30.00; gpt-5.4-mini 0.75 · 0.075 · 4.50; gpt-5.4-nano 0.20 · 0.02 · 1.25; gpt-5.3-codex 1.75 · 0.175 · 14.00
- Batch and Flex: half price (e.g. gpt-5.6-sol 2.00 · 0.20 · 10.00); Priority (renamed from "Fast" 2026-07-30) roughly 2x (gpt-5.6-sol 8.00 · 0.80 · 40.00)
**Google Gemini Developer API (USD per 1M tokens), page last updated 2026-10-30** — [Gemini API pricing](https://ai.google.dev/gemini-api/docs/pricing)
- Gemini 3.1 Pro Preview (paid): input $2.00 (≤200k) / $4.00 (>200k); output $12.00 / $18.00; caching $0.20 / $0.40 + $4.50/1M tokens/hour storage; Batch half; no free tier
- Gemini 3.8 Flash: $0.75 in / $3.75 out through 2026-12-31, $1.50 / $7.50 from 2027-01-01; caching $0.075 / $0.15; Batch half; free tier available
- Gemini 3.5 Flash-Lite: $0.30 in / $2.50 out; caching $0.03; Batch $0.15 / $1.25; free tier available
**Spend caps / usage APIs**
- Anthropic has a Spend Limits API (`spend_limits/effective`, Admin API key) separate from the Usage and Cost reporting (Analytics/Admin APIs, e.g. `/v1/organizations/cost_report?...&group_by[]=workspace_id`); setting org/workspace limits via API reported as early-access (partly second-hand) — [Anthropic Spend limits API](https://platform.claude.com/docs/en/manage-claude/spend-limits-api); [Anthropic support: workspaces](https://support.anthropic.com/en/articles/9796807-creating-and-managing-workspaces); second-hand [toriihq](https://www.toriihq.com/articles/how-to-monitor-spending-claude)
- Claude Code behind a "Claude apps gateway" exposes `rate_limits.spend_limit.used_usd/limit_usd/period` (daily|weekly|monthly) as estimates — [Claude Code: Status line](https://code.claude.com/docs/en/statusline)

### Inferences
- Enforce the owner's monthly cap in the assistant itself (pre-call estimate from list prices + post-call actuals from `usage` fields), and set a provider-side hard limit as a backstop (Anthropic workspace limit; OpenAI project budget; Google billing budget) because provider reports lag.
- Cheapest capable fallbacks per call: Haiku 5.5 / gpt-5.6-luna / Gemini 3.5 Flash-Lite for routine work; batch for anything not urgent (nightly summaries).

### Gaps
- OpenAI project budgets / hard limits and Usage/Costs API endpoints — not found this session.
- Google Cloud billing budget caps for the Gemini API (budgets alert but do not hard-stop by default — unverified prior knowledge).
- Anthropic Console self-serve monthly spend limit for individual (non-enterprise) orgs — primary page not read.

## 5. Data use: training defaults per plan, opt-outs, appropriate tier for private data

### Takeaway
Consumer subscriptions train by default unless opted out (Anthropic Free/Pro/Max incl. Claude Code; ChatGPT consumer; Antigravity/Gemini consumer with human review), while all three providers' paid APIs do not train by default; Google's free API tier does. For private owner data the paid API tier (ideally with zero data retention where offered) is the appropriate brain; subscription specialists should only see data the owner accepts sharing under consumer terms, with training opted out.

### Cited Findings
- Anthropic Consumer Terms (effective Oct 8, 2025) sec. 4: Materials may be used "including training our models, unless you opt out of training through your account settings"; even after opt-out, Materials "flagged for safety review" may be used — [Anthropic Consumer Terms](https://www.anthropic.com/legal/consumer-terms)
- Anthropic privacy (dated 2026-08-18): "we will not use your inputs or outputs from our commercial products" to train by default; consumer treatment applies when "accounts from those plans use Claude Code"; feedback conversations kept "up to 5 years" — [Anthropic Privacy: model training](https://privacy.claude.com/en/articles/7996868-is-my-data-used-for-model-training)
- Claude Code Zero Data Retention exists for qualifying organizations ("ZDR isn't available for all organizations") — [Claude Code: Legal and compliance](https://code.claude.com/docs/en/legal-and-compliance)
- Codex: ChatGPT sign-in follows the workspace's permissions and retention settings; API-key usage "follows your API organization's retention and data-sharing settings instead" — [Codex: Authentication](https://learn.chatgpt.com/docs/auth)
- OpenAI consumer: training toggle under Data Controls; Temporary Chats "deleted after 30 days" and not used for training — [OpenAI Help: Data controls FAQ](https://help.openai.com/en/articles/7730893-data-controls-faq); default-on for consumer and API not used for training by default are second-hand — [pureinfotech](https://pureinfotech.com/stop-chatgpt-data-ai-training/); [magicmirrorsecurity FAQ](https://www.magicmirrorsecurity.com/faq-pages/chatgpt-faqs)
- Google Gemini API: "Used to improve our products" = Yes on free tier, No on paid tier (Gemini 3.8 Flash, 3.5 Flash-Lite; 3.1 Pro paid-only) — [Gemini API pricing](https://ai.google.dev/gemini-api/docs/pricing)
- Antigravity terms clause 5: "We use Interactions to evaluate, develop, and improve Google and Alphabet research"; employees/contractors may review; users told to avoid confidential info; opt-out in settings — [Antigravity Terms](https://antigravity.google/terms)

### Inferences
- Route by data class: owner-private data (identity vault, documents, messages) → local model or paid API without training (Anthropic API, OpenAI API, paid Gemini API/Vertex); never Gemini free tier or Antigravity. Subscription specialists (Claude Code, Codex) only for code/non-sensitive tasks, with the training opt-out set on each account.
- The assistant should record the opt-out state per account in config as an owner-asserted fact; there is no API to read it.

### Gaps
- Anthropic consumer retention when training is on vs off (unverified prior knowledge: 5 years if opted in, 30 days otherwise, since the Sept/Oct 2025 terms update) — consumer-specific privacy article not fetched.
- OpenAI exact API retention (30 days abuse monitoring, ZDR eligibility) and current ChatGPT Plus/Pro default — only second-hand.
- Google AI Pro/Ultra (Gemini Apps Activity) training defaults — not fetched.
