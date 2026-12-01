# Browser-using agents, prompt-injection defenses, secrets, real-Chrome control, email/calendar delegation (state of the art to 2026-11)

Date: 2026-11-02. Author: research subagent (Claude). Scope: dense notes to specify (A) the assistant's own Chromium (Playwright/CDP, separate profile) and (B) optional control of the owner's real Chrome via an extension limited to its own tab group. Method: web search + primary-page fetches; vendor numbers are self-reported unless noted. The OpenAI Atlas hardening post returned HTTP 403 to the fetcher, so its content here comes from search snippets and secondary coverage.

## 1. How current agents perceive pages (accessibility tree vs DOM vs screenshots/vision, set-of-marks, hybrid) and how reliable they are

### Takeaway
Production stacks are hybrid. The accessibility snapshot with stable element refs is the cheap default for acting (Playwright MCP is built on it), and screenshots or vision handle canvas, image-heavy and visually-hidden content. Vision also brings its own injection channel (Comet screenshot attack). Live-web reliability has jumped: vendors self-report 86-97% on Online-Mind2Web, academic setups report 40-54%, OSWorld tops out around 60-63%, and WebArena around 71-74%. The numbers depend heavily on the harness and the judge.

### Cited Findings
- Playwright MCP is built on accessibility snapshots with a stable reference per element. Microsoft's docs suggest adding screenshots for canvas, chart or image-heavy pages. Snapshots cost about 200-400 tokens; screenshots through a vision model cost about 3,000-5,000 — [playwright.dev MCP snapshots](https://playwright.dev/mcp/snapshots)
- Third-party token figures vary widely: about 114K tokens per task for Playwright MCP vs 27K for the Playwright CLI, and one source gives about 26K vs 114K for a typical page. Both are vendor-influenced. Context grows turn after turn, and prompt caching kept cost per task similar — [morphllm](https://morphllm.com/playwright-mcp); [itnext](https://itnext.io/why-does-playwright-mcp-use-so-many-tokens-da56b6dbd2db)
- Snapshots miss visual defects such as colour, animation and layout breaks. They need no vision model, which makes local models viable — [dev.to](https://dev.to/pointchecknote/browser-automation-with-claude-playwright-mcp-why-accessibility-snapshots-beat-screenshots-2pke)
- Claude in Chrome takes screenshots that capture everything visible in active tabs, and those screenshots become part of the conversation — [Anthropic support, "Use Claude in Chrome safely"](https://support.claude.com/en/articles/12902428-use-claude-in-chrome-safely)
- Online-Mind2Web (300 live-site tasks), self-reported by vendors: Browser Use 97%, GPT-5.4 native computer use 93%, UI-TARS-2 88%, ABP + Claude Opus 4.6 86% (Steel lists the same entry at 90.53%), Navigator 79%, OpenAI Operator 61% — [browser-use.com](https://browser-use.com/posts/online-mind2web-benchmark); [Steel leaderboard](https://leaderboard.steel.dev/leaderboards/online-mind2web/)
- Academic Online-Mind2Web numbers are lower: Avenir-Web with Gemini 3 Pro reaches 53.7% — [arXiv 2602.02468](https://arxiv.org/pdf/2602.02468); the Holistic Agent Leaderboard measured Claude Sonnet 4 + Browser-Use at 40.0% (May 2025) — [arXiv 2510.11977](https://arxiv.org/pdf/2510.11977)
- OSWorld: Agent S3 with bBoN 63.5 (2025), GLM-5V-Turbo 62.3 (2026), CoAct-1 60.8 — [codesota](https://www.codesota.com/tasks/web-agents)
- WebArena: WebTactix (DeepSeek v3.2) 74.3%, OpAgent 71.6%, ColorBrowserAgent 71.2% — [Steel](https://leaderboard.steel.dev/). Codesota lists a 95.6 entry (Qwen3-235B) that contradicts this and is likely a different setup — [codesota](https://www.codesota.com/tasks/web-agents)
- Online-Mind2Web scores depend on the automatic judge (e.g. WebJudge-7B), and vendor scores are often not reproducible — [Steel](https://leaderboard.steel.dev/); [HAL arXiv 2510.11977](https://arxiv.org/pdf/2510.11977)

### Inferences
- For mode A, the default perception should be the a11y snapshot with refs, plus a screenshot on demand. This matches the owner rule about model independence, because a text-only local model can still drive the browser.
- Treat every perception channel as untrusted input. The a11y tree carries hidden or off-screen text, and screenshots carry low-contrast text (see the Comet October 2025 finding in §2). A hybrid is safer only if both channels get the same untrusted label.
- Real-world success is far below 97% outside vendor harnesses. The spec should budget retries, plan for human handoff, and verify end state, not assume completion.

### Gaps
- I did not fetch primary sources for set-of-marks (numbered overlays on screenshots) or for token and accuracy comparisons of hybrid DOM+pixel methods.
- No independent, dated snapshot of the OSWorld-Verified leaderboard was retrieved. The codesota and Steel pages are aggregators.

## 2. Prompt-injection defenses with evidence, and what vendors ship

### Takeaway
No vendor claims to have solved prompt injection, and OpenAI says it "may never be fully solved". Vendors ship defence in depth: adversarially trained models, an input classifier, an action classifier or critic isolated from web content, origin gating, confirmations for sensitive actions, watch or take-over, and blocklists. The only approaches with provable or deterministic guarantees are architectural: CaMeL, FIDES and the 2025 design patterns. These separate a privileged planner from untrusted data and enforce policy on data flow before each tool call. They cost utility, but they are what a personal assistant with real credentials should adopt.

### Cited Findings
**Architectural / research defenses**
- CaMeL ("Defeating Prompt Injections by Design", Google DeepMind, arXiv 2503.18813). A privileged LLM plans from the trusted query only. A quarantined LLM parses untrusted data and has no tool access. A custom interpreter tracks data provenance (capabilities) and checks policy before each tool call — [HF paper page](https://huggingface.co/papers/2503.18813); [arXiv 2505.02077 case study](https://arxiv.org/pdf/2505.02077)
- CaMeL's AgentDojo result is reported in two versions. The earlier one says 67% of tasks solved with provable security; a later summary says 77%, vs 84% undefended. The canonical figure is unclear — [HF](https://huggingface.co/papers/2503.18813); [liner](https://liner.com/review/defeating-prompt-injections-by-design); [sotaverified](https://sotaverified.org/papers/defeating-prompt-injections-by-design). The utility cost is concentrated in the Travel suite: Claude 3.5 Sonnet with CaMeL 25% vs 75% native — [liner](https://liner.com/review/defeating-prompt-injections-by-design)
- FIDES (Microsoft, "Securing AI Agents with Information-Flow Control", arXiv 2505.23643; May 2025, revised Sep 2025). The planner attaches confidentiality and integrity labels and enforces policies deterministically. Tool results are stored as variables, so the LLM sees only what it needs. With policy checks on, it stops all prompt-injection attacks in AgentDojo; without them, every planner tested was vulnerable. With OpenAI reasoning models it completes about 16% more tasks than a basic planner. MIT-licensed code is at microsoft/fides — [arXiv](https://arxiv.org/pdf/2505.23643); [MSR](https://www.microsoft.com/en-us/research/publication/securing-ai-agents-with-information-flow-control/)
- "Design Patterns for Securing LLM Agents against Prompt Injections" (Beurer-Kellner et al., Google/Microsoft/IBM/ETH/EPFL, June 2025) proposes six patterns:
  - Action-selector: a fixed action set with no feedback from tool outputs, which the authors describe as immune.
  - Plan-then-execute: the tool-call sequence is fixed before untrusted data is read.
  - Map-reduce.
  - Dual LLM: the quarantined LLM returns symbolic variables such as $VAR1.
  - Code-then-execute.
  - Context-minimization: the user prompt is dropped from context after processing.
  — [Simon Willison 2025-06-13](https://simonwillison.net/2025/Jun/13/prompt-injection-design-patterns/); [armosec](https://www.armosec.io/blog/design-patterns-for-securing-llm-agents/)
- A critique of the design patterns: none of the six constrains the object of an action (e.g. an email's recipients or body), so untrusted data can still steer arguments. This is one commentator's view — [cusy](https://cusy.io/en/blog/design-patterns-for-securing-llm-agents.html)

**Benchmarks**
- AgentDojo (ETH, arXiv 2406.13352) is a dynamic environment for injection attacks and defenses across tool-using suites (workspace, travel, banking, Slack). It is the shared yardstick for CaMeL and FIDES — [arXiv](https://arxiv.org/pdf/2406.13352)
- WASP (Meta FAIR, NeurIPS 2025, arXiv 2504.18575) runs end-to-end on a sandbox built from VisualWebArena. It separates intermediate hijack from end-to-end attacker-goal success. A secondary summary reports intermediate success of 17-86% across agents but end-to-end success of only 0-17%, which the authors call "security by incompetence". Simple human-written injections fool top reasoning models. Prioritising instructions or adding warnings is not sufficient. Code is at github.com/facebookresearch/wasp — [NeurIPS](https://papers.nips.cc/paper_files/paper/2025/hash/1c9818387f5dd0a0bc151214660f059d-Abstract-Datasets_and_Benchmarks_Track.html); [alphaxiv summary](https://www.alphaxiv.org/overview/2504.18575v1)

**Anthropic (Claude in Chrome)**
- Pilot (Aug 2025): 123 tests across 29 scenarios. Attack success was 23.6% without mitigations and 11.2% with them in autonomous mode. On 4 browser-specific attack types it fell from 35.7% to 0% — [Anthropic blog](https://www.claude.com/blog/claude-for-chrome)
- Nov 24, 2025 (Opus 4.5): 1% attack success against an internal Best-of-N adaptive attacker with 100 attempts per environment. Anthropic says "no browser agent is immune" — [Anthropic research](https://www.anthropic.com/research/prompt-injection-defenses). On the separate Gray Swan test, one strong attack succeeded 4.7% of the time, 33.6% at 10 tries and 63% at 100 — [The Decoder](https://the-decoder.com/claude-opus-4-5-resists-prompt-injections-better-than-rivals-but-still-falls-to-strong-attacks-alarmingly-often/)
- Current support page: an incoming-content classifier plus a second classifier that checks every action before it runs (blocks it or pauses for approval), RL training, granular permissions and site blocklists. Attack success is below 0.08% with Claude Opus 4.8 on internal tests; the page gives no date for this — [support](https://support.claude.com/en/articles/12902428-use-claude-in-chrome-safely)
- Hard prohibitions: stock trading or investing, bypassing CAPTCHAs, inputting sensitive data, and scraping facial images. Blocked sites: adult and piracy sites. Financial sites need permission. Downloads and entering sensitive information need confirmation. Two modes: "Automatically approve", where the agent self-screens and pauses when needed, and "Manually approve", where the user reviews every action. Team/Enterprise admins get allowlists and blocklists. The page advises a separate browser profile and avoiding sensitive pages; HIPAA orgs have it off by default — [support](https://support.claude.com/en/articles/12902428-use-claude-in-chrome-safely)
- Later model figures come from secondary coverage and were not checked against system cards. Opus 4.8 browser: 31.5% raw, 0.5% with safeguards — [VentureBeat](https://venturebeat.com/security/anthropic-browser-agent-hijacked-31-percent-before-safeguards-engaged). Opus 5: 0% across 129 scenarios only with Auto Mode protections, 3.7% without — [The Decoder](https://the-decoder.com/opus-5-may-have-solved-browser-based-prompt-injection-the-biggest-security-flaw-haunting-ai-agents/). A GA claim of 0% for Sonnet 5 and Opus 5 and 0.3% for Fable 5 is unverified — [Banyan](https://www.banyanoutcomes.com/attention/claude-in-chrome-general-availability/)

**OpenAI (Atlas / agent mode)**
- Dec 2025: OpenAI built an LLM attacker trained end to end with RL. It can steer agents through workflows of tens to hundreds of steps, and it uses a simulator for "counterfactual rollouts". Its findings feed adversarial training and updates to monitoring and system safeguards. A new adversarially trained checkpoint shipped to all Atlas users; for example, the agent now flags an injection and asks the user. OpenAI says prompt injection is unlikely ever to be fully solved. It recommends logged-out mode where possible, reviewing confirmations, and narrowly scoped instructions — [OpenAI](https://openai.com/index/hardening-atlas-against-prompt-injection/) (403 to the fetcher; content via [Cyberscoop](https://cyberscoop.com/openai-chatgpt-atlas-prompt-injection-browser-agent-security-update-head-of-preparedness/), [The Decoder](https://the-decoder.com/openai-admits-prompt-injection-may-never-be-fully-solved-casting-doubt-on-the-agentic-ai-vision/))

**Google (Gemini in Chrome / Mariner lineage)**
- Dec 8, 2025 architecture:
  - User Alignment Critic: a separate Gemini model, isolated from untrusted content, that sees only metadata about the proposed action and vetoes actions that do not serve the user's stated goal. The planner replans; after repeated failures, control returns to the user.
  - Agent Origin Sets: a gating function, also shielded from untrusted content, sorts task-relevant origins into read-only and read-write sets. The model does not see iframes from origins outside the sets. The first version tracks only the read-write set.
  - A work log, pause/stop, and confirmation before sensitive actions such as banking or purchases.
  — [Google blog](https://blog.google/security/architecting-security-for-agentic/); [9to5Google](https://9to5google.com/2025/12/08/gemini-chrome-agentic-security/)
- Gartner advised enterprises to block agentic AI browsers until the risks are manageable — [The Hacker News](https://thehackernews.com/2025/12/google-adds-layered-defenses-to-chrome.html)

**Perplexity Comet incidents**
- Brave reported indirect prompt injection on 2025-07-25 and disclosed it on 2025-08-20. Hidden page content could steal account credentials and OTPs. Perplexity claimed a fix by 2025-08-13; Brave called it incomplete, and Willison reported the fixes were later defeated — [Simon Willison](https://simonwillison.net/2025/Aug/25/); [Decrypt](https://decrypt.co/336763/perplexity-comet-flaw-exposed-user-data-attackers-brave-reports?amp=1); primary: brave.com/blog/comet-prompt-injection/ (not fetched)
- Brave found a screenshot-channel injection on 2025-10-01 (faint light-blue text on yellow, hard for humans to see) and disclosed it on 2025-10-21. Perplexity acknowledged on 2025-10-22 that injection is unsolved industry-wide — [ppc.land](https://ppc.land/comet-browser-faces-multiple-security-vulnerabilities-from-prompt-injection/)
- "HashJack" (Nov 2025) hid instructions in URL fragments after `#`, reportedly fixed by 2025-11-18. The source is an aggregator — [rankiteo](https://blog.rankiteo.com/per3034930112625-perplexity-vulnerability-november-2025/)

### Inferences
- Model-level robustness (classifiers, RL) gets to about 0.1-1% against adaptive attackers, and repeated tries raise that sharply (Gray Swan: 63% at 100 tries). For an always-on personal agent that sees thousands of pages, the residual risk has to be bounded by architecture: a CaMeL/FIDES-style planner/quarantine split, provenance labels and a deterministic policy on sinks (send, pay, post, download, navigate to a new origin, form submit).
- Specify a Google-style alignment critic that sees only action metadata plus the trusted task, never page content. Pair it with origin sets per task. Both are cheap and model-independent.
- Close the design-patterns gap on action objects: policy must constrain arguments, e.g. a recipient must be in the trusted task or the address book; a URL must be in the task's origin set.
- WASP's "security by incompetence" will erode as agents get better (97% Online-Mind2Web), so do not rely on it.

### Gaps
- I did not fetch primary numbers for spotlighting (Microsoft, Hines et al. 2024), OpenAI's instruction hierarchy (Wallace et al. 2024) or InjecAgent (Zhan et al. 2024). The research brief named them, but no evidence was gathered this session.
- No primary Project Mariner security documentation was retrieved. The Gemini in Chrome post is the closest Google source.
- No primary Operator documentation on "takeover mode" or "watch mode" was retrieved.

## 3. Secret handling: credentials at the boundary, passkeys, payment pages, CAPTCHAs, human handoff, live view / take-over

### Takeaway
The shipped pattern is a password manager that fills credentials directly into the browser under per-use human approval, so they never enter the model's context. Examples are 1Password Secure Agentic Autofill (with Browserbase) and 1Password for Claude. Vendors ban the agent from CAPTCHA solving and from entering sensitive data on its own, and require confirmation on financial sites and for purchases.

### Cited Findings
- 1Password Secure Agentic Autofill, launched 2025-10-08 in Early Access with Browserbase: the 1Password extension injects credentials into the browser on the agent's behalf only when required, and a person always authorizes it. The LLM never sees credentials, and they do not appear in Browserbase logs. Browserbase cannot access the vault without approval. The channel between device and extension is encrypted with the Noise Framework. These protections are vendor-described, and no independent audit was found — [1Password blog](https://1password.com/blog/closing-the-credential-risk-gap-for-browser-use-ai-agents); [press](https://1password.com/press/2025/oct/browserbase-ai-security-partnership); [TechRadar](https://www.techradar.com/pro/security/1password-might-just-have-a-solution-to-the-password-security-problem-posed-by-ai-agents)
- With 1Password for Claude, passwords and one-time codes stay out of Claude's context. Claude in Chrome is prohibited from bypassing CAPTCHAs and from inputting sensitive data, and entering sensitive information needs confirmation — [Anthropic support](https://support.claude.com/en/articles/12902428-use-claude-in-chrome-safely)
- Comet's injection exfiltrated credentials and OTPs, which shows what happens when the agent can read secrets on pages and mailboxes — [Decrypt](https://decrypt.co/336763/perplexity-comet-flaw-exposed-user-data-attackers-brave-reports?amp=1)
- Gemini in Chrome requires confirmation before banking or purchases, keeps a work log, and lets the user pause or stop at any time — [Google](https://blog.google/security/architecting-security-for-agentic/)
- OpenAI advises logged-out mode for tasks that do not need login, and careful review of confirmation prompts — [Cyberscoop](https://cyberscoop.com/openai-chatgpt-atlas-prompt-injection-browser-agent-security-update-head-of-preparedness/)

### Inferences
- Mode A: keep secrets in the assistant's vault (the owner's "caveau"). Fill them through a host-side Playwright `fill()` on a locator the policy has resolved, never through model text. Redact the filled field from later snapshots and screenshots. Bind each secret to its origin, so it is filled only if the page origin equals the stored origin, and never on a page reached by redirect from untrusted content.
- Passkeys and WebAuthn on the agent profile: either a virtual authenticator that the host controls (CDP WebAuthn domain) or an explicit human handoff on the owner's phone or Windows Hello. This needs a design decision; see Gaps.
- Payment pages, CAPTCHAs, OTPs and 2FA prompts are terminal states for the agent. The agent pauses, notifies the owner (Telegram) with a live view link, and the owner takes over. The agent resumes only after the owner hands control back and the page state is re-snapshotted.

### Gaps
- No primary source was retrieved on agent use of passkeys or the CDP WebAuthn virtual authenticator, on Operator's take-over UX, on Browserbase live view, or on Stripe/Visa/Mastercard agentic-payment tokens (e.g. Visa Intelligent Commerce, Mastercard Agent Pay, Stripe agent toolkit).
- No source documents a measured injection rate for credential-entry flows specifically.

## 4. Controlling the owner's real browser: extension APIs, CDP risks, own-tabs limits, site allowlists, logged-in session risks

### Takeaway
Through `chrome.debugger`, an extension gets close to full CDP power. Research documents abuse of that power: stealing data, monitoring traffic, changing site permissions, bypassing interstitials. Chrome's mitigations are a per-attach infobar, enterprise policy blocks, and, since Chrome 136, ignoring `--remote-debugging-port` on the default profile. The real-browser mode therefore needs extension-side scoping that the model cannot widen. Vendors and Google all recommend a separate profile or logged-out use.

### Cited Findings
- "Chrowned by an Extension" (2023): the Debugger API is "arguably the most powerful" extension API. Shown attacks include stealing user information, monitoring network traffic, changing site permissions (camera, microphone), bypassing security interstitials without user action, and changing browser settings. The authors blame questionable design decisions and an overpowered Debugger API — [deepai](https://deepai.org/publication/chrowned-by-an-extension-abusing-the-chrome-devtools-protocol-through-the-debugger-api)
- History of debugger-API bypasses:
  - CVE-2014-3172: tab URL not validated before attach — [INCIBE](https://www.incibe.es/incibe-cert/alerta-temprana/vulnerabilidades/cve-2014-3172)
  - CVE-2018-6140: attach to WebUI pages led to code execution (CVSS 8.8) — [SUSE](https://www.suse.com/security/cve/CVE-2018-6140/)
  - CVE-2018-16081: file:// access without permission — [search summary of NVD; no primary page fetched]
- `chrome.debugger` behaviour:
  - Attaching shows an infobar per attached target, removed when the last target detaches — [Chromium commit](https://chromium.googlesource.com/chromium/src/+/d73ce43f031b7e5acdc5c501d9c93e08a89307eb%5E%21)
  - `onDetach` fires when the tab closes or DevTools opens.
  - Enterprise policy can block attach ("Host access is restricted by policy").
  - Flat sessions since Chrome 125 let the extension attach child targets without extra `attach()` calls.
  — [developer.chrome.com debugger](https://developer.chrome.com/docs/extensions/reference/debugger)
- Chrome 136 (announced March 2025) ignores `--remote-debugging-port`/`--remote-debugging-pipe` on the default user data directory, because attackers used them to extract cookies after App-Bound Encryption shipped. A non-default directory uses a different encryption key. Google recommends a custom user data dir or Chrome for Testing for automation — [Chrome blog](https://developer.chrome.com/blog/remote-debugging-port)
- SpecterOps (2026-08) counters that CDP can still be enabled in a running browser, so session theft is not ended — [SpecterOps](https://specterops.io/blog/2026/08/13/chrome-devtools-protocol-cookie-theft/)
- Google's Agent Origin Sets: read-only and read-write origin sets per task, decided by a gate isolated from web content; cross-origin iframes outside the set are hidden from the model — [Google](https://blog.google/security/architecting-security-for-agentic/)
- Anthropic advises a separate browser profile and not opening the agent on sensitive pages. Admins can allowlist or blocklist sites, financial sites require permission, and side-panel sessions sync to history on other devices — [Anthropic support](https://support.claude.com/en/articles/12902428-use-claude-in-chrome-safely)

### Inferences
- Mode A (own Chromium): use Chrome for Testing or Chromium with a dedicated user data dir. Connect over `--remote-debugging-pipe` rather than a TCP port, so no other local process can attach. Keep it logged out by default, and log in per site only with vault-injected credentials. This matches the Chrome 136 direction and keeps the owner's cookies out of reach.
- Mode B (real Chrome): enforce the extension-side guarantees in extension code, not in the prompt:
  1. Attach `chrome.debugger` only to tab IDs the extension itself created, tracked in the extension's own tab group. Refuse attach to existing tabs.
  2. Re-check the URL against the task origin set on every `chrome.tabs.onUpdated` and every navigation commit. Detach if it leaves the set.
  3. Have a hard denylist that ignores the allowlist: banking, the password manager, `chrome://`, `chrome-extension://`, `file://`, the Google account and security pages, email unless the email mode is enabled.
  4. Never call CDP domains that read cookies or storage across origins (`Network.getAllCookies`, `Storage.*`), and allow only a fixed whitelist of CDP methods.
  5. Keep the infobar visible as the "agent is acting" signal.
- Logged-in risk: in mode B every site already carries the owner's session. One injection on any allowed origin can act as the owner (Comet showed exactly this). Make mode B opt-in per task, read-only by default, and require confirmation for writes. Prefer mode A for anything autonomous.

### Gaps
- I did not fetch the current `chrome.tabGroups` and `chrome.tabs` API reference, so I cannot cite the exact grouping and ownership semantics. I also did not verify whether a tab group can be locked against the user moving tabs into it.
- No primary documentation was retrieved on how Claude in Chrome implements its tab group or "own tabs" scoping internally.

## 5. Email/calendar delegated agents: Gmail OAuth scopes, sending as owner vs own account, injection via incoming mail and invites

### Takeaway
`gmail.send` is the only send-capable Gmail scope classed merely "sensitive". `gmail.compose`, `gmail.modify`, `gmail.readonly`, `gmail.metadata` and full `mail.google.com` are all "restricted", which requires restricted-scope verification, plus a security assessment if the data touches servers. Incoming email and calendar invites are proven zero-click injection vectors: EchoLeak (CVE-2025-32711) and SafeBreach's Gemini calendar "promptware" (Black Hat, Aug 2025). Reading the owner's mail must therefore be quarantined, and sending must be gated.

### Cited Findings
- Gmail scope classes:

  | Scope | Access | Class |
  |---|---|---|
  | `gmail.send` | send as the user | Sensitive |
  | `gmail.compose` | drafts + send | Restricted |
  | `gmail.modify` | read, compose, send; no permanent delete | Restricted |
  | `gmail.readonly` | read | Restricted |
  | `gmail.metadata` | headers and labels, no body | Restricted |
  | `gmail.insert` | add messages | Restricted |
  | `gmail.settings.basic` | settings and filters | Restricted |
  | `mail.google.com` | full access; only if permanent delete is needed | Restricted |
  | `gmail.labels` | view/edit labels | Non-sensitive |
  | `gmail.addons.current.action.compose` | add-on context only | Non-sensitive |

  Restricted scopes need restricted-scope verification, and apps that store or transmit restricted data on servers need a security assessment. Public apps without verification show an "unverified app" warning — [Google Gmail API scopes](https://developers.google.com/workspace/gmail/api/auth/scopes)
- EchoLeak (CVE-2025-32711, Aim Labs, 2025) was a zero-click exploit in Microsoft 365 Copilot. One crafted email gave remote, unauthenticated exfiltration. It evaded Microsoft's cross-prompt-injection classifier by phrasing instructions as if to a human. It reached the model later through RAG, when the user asked an unrelated question. Exfiltration got past CSP by abusing an allow-listed Teams domain — [arXiv 2509.10540](https://arxiv.org/pdf/2509.10540); [BleepingComputer](https://bleepingcomputer.com/news/security/zero-click-ai-data-leak-flaw-uncovered-in-microsoft-365-copilot)
- "Invitation Is All You Need" (Nassi, Cohen, Yair; SafeBreach/Tel Aviv Univ./Technion; Black Hat USA, Aug 2025):
  - Instructions hidden in a Google Calendar invite's title hijacked Gemini for Workspace when the user asked about their events.
  - 14-15 scenarios, including smart-home control (lights, windows, boiler) triggered later by phrases like "thank you", and malicious links.
  - The UI showed only the 5 most recent events, so a 6th malicious invite stayed hidden under "Show more" but was still parsed.
  - Disclosed to Google in Feb 2025; Google deployed a "multi-layer mitigation".
  — [The Decoder](https://the-decoder.com/attackers-can-hijack-google-gemini-with-a-simple-prompt-hidden-in-a-calendar-invite/); [Bitdefender](https://www.bitdefender.com/en-us/blog/hotforsecurity/gemini-ai-compromised-through-malicious-calendar-invites-researchers-warn); [TechRepublic](https://www.techrepublic.com/article/news-google-gemini-indirect-prompt-injection-attack/)
- OpenAI cites email-borne injection as a core Atlas threat and recommends narrow instructions and confirmation review — [Cyberscoop](https://cyberscoop.com/openai-chatgpt-atlas-prompt-injection-browser-agent-security-update-head-of-preparedness/)

### Inferences
- Least-privilege scope plan for a personal, unpublished app used only by the owner (testing mode, owner as test user, no public verification needed):
  - Read: `gmail.readonly`, or `gmail.metadata` for triage only.
  - Write: prefer drafts. `gmail.compose` creates drafts the owner sends from Gmail, so a human is the send boundary.
  - `gmail.send` only if autonomous sending is approved, and only behind a deterministic recipient policy (address book or recipients in the trusted task).
  - Never request `mail.google.com` or `gmail.settings.basic`. Filters and forwarding are classic persistence and exfiltration paths.
- Calendar scopes were not retrieved this session; the same split applies (read-only vs events write).
- Owner's account vs agent's own account: sending from a separate agent mailbox (e.g. an agent address that cc's the owner) limits the blast radius. An injection then cannot read the owner's inbox through the send identity, and recipients see that an assistant wrote the mail. Sending as the owner needs per-message confirmation unless the recipient is allowlisted. This is a design inference, not a sourced vendor practice.
- Every email or invite body, subject, attachment and sender display name is untrusted. Process it in the quarantined role (CaMeL/FIDES), and return only typed fields to the planner: sender address, date, a classified intent, extracted entities. Never pass free text that can carry instructions. Block automatic link following and image loading from mail, since EchoLeak exfiltrated through allow-listed URLs.
- "Trigger later" attacks (calendar promptware fired by "thank you") mean the taint must persist. Content read in a past session must still carry its untrusted label when retrieved from memory.

### Gaps
- Google Calendar API scope classes (`calendar.readonly`, `calendar.events`, `calendar.events.owned`, etc.) were not fetched.
- The rules for Google OAuth "testing" mode (refresh-token expiry for unverified apps in testing, the test-user limit) were not verified this session.
- No primary source on Gmail "send mail as" or delegated-mailbox practice for AI agents was retrieved.
- No primary SafeBreach write-up was fetched; details come from consistent secondary coverage, which differs on 14 vs 15 scenarios.
