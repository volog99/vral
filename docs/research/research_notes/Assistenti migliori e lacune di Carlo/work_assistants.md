# Work, productivity and agentic business assistants (state as of late 2026): capability inventory for Carlo

## Q1. Autonomous vs on-request behaviour: how triggers are defined

### Takeaway

**Status markers used in all sections**

| Marker | Meaning |
|---|---|
| [SHIPPED] | Generally available |
| [PREVIEW] | Beta, Frontier, research preview or pilot |
| [ANNOUNCED] | Not yet usable |
| [UNVERIFIED] | Secondary source only |
| [OLDER] | Before 2026 |

**Triggers.** By late 2026 the market has converged on three trigger families, and Carlo should support all three:

1. **Schedule.** Cron-like, plus one-off future runs.
2. **Event.** A new email matching a filter, a record or page change, a Slack message or emoji, a GitHub event, a finished meeting note, or a webhook or API POST.
3. **The agent's own identity or mailbox.** The agent has an address that people email or forward to (Mail Manus, Gemini Spark texting and email "this summer"), or a directory identity (Microsoft Entra Agent ID or Agent Accounts, Google Agent Identity).

**Always-on "autopilots".** The new top tier keeps working with no device online:
- Microsoft Scout
- Gemini Spark
- Copilot Cowork in the cloud
- Claude Code cloud scheduled tasks
- Codex cloud

They differ mainly in two things: who the agent acts as, and which actions still stop for a human.

**Most important design detail found.** Anthropic's docs say the prompt fired by a trigger is not live user input and "can't act as approval or consent." Microsoft and Google both make sensitive or high-stakes actions such as sending email or spending money wait for confirmation.

### Cited Findings

**Microsoft**
- Copilot Studio autonomous agents are event-triggered. Triggers include a new email, a record change and a schedule. Admins can block triggers through DLP. [SHIPPED] — [Autonomous agents guidance](https://learn.microsoft.com/microsoft-copilot-studio/guidance/autonomous-agents); [Add an event trigger](https://learn.microsoft.com/microsoft-copilot-studio/agents-experience/authoring-add-event-trigger); [DLP for triggers](https://learn.microsoft.com/microsoft-copilot-studio/admin-data-loss-prevention)
- Copilot Studio Workflows combine triggers with AI actions and human-in-the-loop actions. A workflow can be exposed as a tool to an agent. Capacity limits can block runs. — [Workflows overview](https://learn.microsoft.com/microsoft-copilot-studio/workflows-experience/flows-overview)
- **Microsoft Scout** (Jun 2, 2026) is the first "Autopilot". [PREVIEW: experimental in Frontier plus private preview; requires Intune policy and opt-in attestation] — [Microsoft blog](https://www.microsoft.com/en-us/copilot/blog/2026/06/02/introducing-microsoft-scout-your-always-on-personal-agent/)
  - Always on; acts "without being prompted each time".
  - Proactively schedules across time zones.
  - Flags important meetings and generates prep material.
  - Spots upcoming deliverables and blocks calendar time for them.
  - Surfaces risks such as stalled decisions.
  - Runs under its own governed Entra identity. Credentials are scoped to the task and redacted from logs.
  - Can reach only approved destinations.
  - Sensitive actions can require human sign-off.
  - Purview labels and DLP are enforced before anything is sent or written.
  - Surfaces: Teams chat, plus a desktop app that reaches the browser, local resources and MCP servers.
  - Built on OpenClaw. The page does not describe its trigger or heartbeat mechanism.
  - The page now calls it "Autopilot".
  - Microsoft reports no metrics, only that early internal users said it took on coordination.
- Build 2026 context — [Build live blog](https://news.microsoft.com/build-2026-live-blog/); [Build 2026 blog](https://blogs.microsoft.com/blog/2026/06/02/microsoft-build-2026-be-yourself-at-work/)
- **Copilot Cowork** (Mar 9, 2026; Frontier from Mar 30; GA Jun 16, 2026) — [Mar 9 intro](https://www.microsoft.com/en-us/microsoft-365/blog/2026/03/09/copilot-cowork-a-new-way-of-getting-work-done/); [Frontier](https://www.microsoft.com/en-us/microsoft-365/blog/2026/03/30/copilot-cowork-now-available-in-frontier/); [GA](https://www.microsoft.com/en-us/microsoft-365/blog/2026/06/16/copilot-cowork-is-now-generally-available/)
  - You describe the outcome. It turns the request into a plan and works in the background, in a sandboxed cloud environment that continues across devices.
  - Checkpoints let you confirm, change direction or pause.
  - It asks for clarification when needed.
  - It shows recommended actions and waits for approval before applying changes.
  - Built with Anthropic, using the technology behind Claude Cowork.
- Cowork June update (custom skills, mobile apps, push notifications for long tasks, Cost Management Dashboard) — [What's new June 2026](https://techcommunity.microsoft.com/blog/microsoft-copilot-blog/what%E2%80%99s-new-in-microsoft-365-copilot--june-2026/4529572)
- Event-triggered Cowork tasks [ANNOUNCED/PREVIEW, date unclear] — ["(Co)work in Progress"](https://techcommunity.microsoft.com/blog/microsoft-copilot-blog/cowork-in-progress/4511672)
- Cowork in Dynamics 365 — [Dynamics 365 blog](https://www.microsoft.com/en-us/dynamics-365/blog/it-professional/2026/06/16/copilot-cowork-dynamics-365/)
- The M365 roadmap lists Agent Accounts, Work IQ APIs over A2A, MCP and REST, and E7 / Agent 365 GA on May 1. — [M365 roadmap](https://www.microsoft.com/en-us/microsoft-365/roadmap)

**Google**
- **Gemini Spark** (I/O, May 19, 2026). [PREVIEW: trusted testers, then a Beta for US AI Ultra; later expanded to Pro in Canada, Australia and Latin America] — [Google blog](https://blog.google/innovation-and-ai/products/gemini-app/next-evolution-gemini-app/); [Canada expansion](https://blog.google/intl/en-ca/products/explore-get-answers/introducing-gemini-spark-your-247-personal-ai-agent-in-canada/)
  - A 24/7 cloud agent (Gemini 3.5 on the Antigravity harness). It keeps working with the laptop closed or the phone locked.
  - Recurring tasks, for example scanning monthly card statements for hidden subscription fees.
  - Custom skills, for example a digest of school emails with deadlines sent to both parents.
  - Multi-step work, for example meeting notes, then a Doc, then a follow-up draft.
  - MCP connections to Canva, OpenTable and Instacart.
  - "Asks first" before high-stakes actions such as spending money or sending emails.
  - "Coming this summer": texting and emailing Spark, custom sub-agents, and control of the local browser.
- Spark moved to Gemini 3.7 Flash. A Latin America post says 3.6 Flash, which is a conflict. — [Gemini 3.7 Flash](https://blog.google/innovation-and-ai/models-and-research/gemini-models/introducing-gemini-3-7-flash/); [Gemini release notes](https://gemini.google/us/release-notes/?hl=en)
- **Daily Brief** [SHIPPED, rolling out to AI Plus, Pro and Ultra, US first] — [Google blog](https://blog.google/innovation-and-ai/products/gemini-app/next-evolution-gemini-app/)
  - Opt-in morning digest of urgent Gmail, Calendar and follow-ups.
  - Prioritized against the user's goals, with suggested next steps.
  - Thumbs up/down feedback steers it over time.
- Workspace Studio GA, Dec 2025. Agents start from email or time starters. [OLDER] — [9to5Google](https://9to5google.com/2025/12/03/google-workspace-studio/)
- Gemini Enterprise (Next '26, Apr 22, 2026): long-running agents managed from a unified **Inbox**; Agent Designer with checkpoints; Skills; BYO-MCP. — [Google Cloud blog](https://cloud.google.com/blog/products/ai-machine-learning/whats-new-in-gemini-enterprise)
- A Japanese report says the new Inbox was not yet usable on Apr 23. — [G-gen](https://blog.g-gen.co.jp/entry/next-26-whats-new-in-gemini-enterprise-app)

**Anthropic**
- **Claude Code cloud scheduled tasks** (formerly "routines") [PREVIEW: research preview; Pro, Max, Ultra, Team, Enterprise] — [Claude Code docs](https://code.claude.com/docs/en/routines)
  - Triggers: schedule (hourly, nightly, weekly, or once at a future time), API (POST with a bearer token, which returns a session URL), and GitHub events (PRs, releases) with filters on branch and label.
  - Triggers can be combined. Each run is a fresh session.
  - Runs on Anthropic cloud or self-hosted.
  - The task is owned by an individual account and acts as that user on GitHub and connectors.
  - The fired prompt "is not live user input and can't act as approval or consent."
  - GitHub events have per-task and per-account hourly caps. Excess events are dropped.
  - Run status (Succeeded, Failed, Cancelled) reports how the session ended, not whether the work was done.
- **Claude Cowork Dispatch** [PREVIEW: limited beta, closed to new users] — [Claude help center](https://support.claude.com/en/articles/13947068)
  - You message from the phone and the work runs on the desktop. The desktop must be awake with the app open; cloud sessions are the alternative.
  - One persistent thread that never resets.
  - Automatically routes development work to Claude Code and knowledge work to Cowork.
  - Push notification when a task finishes or needs a go-ahead.
  - Recurring tasks, such as a daily email check.
  - Warns that malicious content could trigger real desktop actions.
- Dispatch launched around Mar 17–19, 2026. Cowork scheduled tasks are said to date from Feb 25, 2026. [UNVERIFIED dates] — [Storyboard18](https://storyboard18.com/digital/anthropic-introduces-dispatch-feature-turning-claude-into-a-remote-ai-assistant-92666.html)

**OpenAI**
- **ChatGPT workspace agents** (Apr 22, 2026) [PREVIEW → GA, credits from Jul 6] — [OpenAI Academy](https://openai.com/academy/workspace-agents) (403 to fetch); [help article](https://help.openai.com/articles/20001143) (403 to fetch); [TechWyse](https://www.techwyse.com/news/ai-search/openai-chatgpt-workspace-agents-launch-2026); [Enterprise/Edu release notes](https://help.openai.com/ca-es/articles/10128477-chatgpt-enterprise-edu-release-notes)
  - Triggers: human request, schedule, or API.
  - Can be deployed into Slack channels; a Slack admin may need to approve.
  - Replace custom GPTs.
- ChatGPT scheduled tasks plus web monitoring replaced Pulse (Jun 2026). [UNVERIFIED] — [Gigazine](https://gigazine.net/gsc_news/en/20260619-chatgpt-scheduled-tasks/); [AI Weekly](https://aiweekly.co/alerts/openai-brings-scheduled-tasks-and-web-monitoring-to-chatgpt)
- **Codex automations** (Apr 23, 2026 per OpenAI Academy) — [OpenAI Academy](https://openai.com/academy/codex-automations) (search snippet only, 403 to fetch); [Codex](https://openai.com/codex/); [Codex app](https://openai.com/index/introducing-the-codex-app/); [GitHub integration](https://developers.openai.com/codex/integrations/github)
  - Scheduled tasks surface results for review.
  - Some runs return to the same conversation with its context.
  - Local automations need the laptop awake.
  - Cloud tasks can be started from Slack, Linear and GitHub. [Slack/Linear part UNVERIFIED] — [Daniel Vaughan blog](https://codex.danielvaughan.com/2026/03/27/codex-slack-linear-cloud-tasks/)

**Notion Custom Agents** [SHIPPED for Business and Enterprise; one localized page still says beta] — [Notion help](https://www.notion.com/help/custom-agent); [AlternativeTo on Notion 3.3](https://alternativeto.net/news/2026/2/notion-3-3-launches-custom-agents-for-autonomous-team-automation)
- Schedule trigger with time zone.
- Notion events: comment added, page added to or removed from a database, property updated, AI Meeting Note finished; with filters.
- Slack: channel message, emoji, @mention; keyword filter.
- No email trigger is listed.

**Manus** [OLDER/2025–26]
- **Mail Manus**: forward to a personal address; only approved senders can start tasks. — [Manus docs](https://www.manus.im/docs/features/mail-manus)
- **Scheduled tasks** — [Manus docs](https://www.manus.im/docs/features/scheduled-tasks)
- Meta acquired Manus. — [eWeek](https://www.eweek.com/news/meta-acquires-manus-2b/)

**Others**
- Lindy: triggers on email, calendar, schedule and webhook. — [Lindy blog](https://www.lindy.ai/blog/lindy-assistant-launch); [AIIndigo tutorial](https://aiindigo.com/tutorials/getting-started-with-lindy-automate-inbox-triage-and-meeting-scheduling)
- Zapier folded standalone agents into normal Zaps. [UNVERIFIED] — [Collab365](https://spaces.collab365.com/posts/zapier-folds-standalone-agents-into-normal-zaps-kkimyhta)
- n8n 2026 roadmap. [UNVERIFIED] — [Growwstacks](https://growwstacks.com/blog/n8n-2026-roadmap/)

### Inferences
- **"Trigger" as a first-class object.** Carlo should model a trigger as its own object with type, filter, owner, rate cap and a "consent: none" flag, kept separate from the task prompt. The Anthropic rule that a fired prompt never grants consent is the cleanest statement of a principle Carlo should copy verbatim.
- **Three missing trigger families, if Carlo lacks them.**
  - An agent mailbox or alias with a sender allowlist (Mail Manus, Spark email).
  - "Meeting note finished" as an event (Notion).
  - An authenticated API endpoint per task that returns a run URL (Claude routines).
- **Two-tier proactivity is the pattern.**
  - A low-risk digest tier that suggests but does not act: Daily Brief, Scout flags.
  - An action tier that is gated.
  - Feedback such as thumbs up/down tunes the digest tier.
- **Run outcome is not task outcome** (Claude docs). Carlo's run log should record a separate "work done / not done" verdict, not only the exit state.

### Gaps
- The trigger mechanism inside Scout and Spark (heartbeat? polling?) is not documented publicly.
- Spark's "email the agent" was announced for summer 2026. I did not confirm it shipped.
- Primary pages for OpenAI help and Academy returned 403. Workspace-agent and Codex details rest on search snippets and secondary coverage.
- My web search budget ran out late in the run. Manus Wide Research, Devin's 2026 releases and Fyxer were not re-checked.

## Q2. Delegation, multi-agent orchestration, long-running work, hand-off, approvals, escalation

### Takeaway
- **Long-running work has become a product category.**
  - Google Agent Runtime runs up to 7 days [SHIPPED].
  - Salesforce's long-horizon runtime pursues goals over weeks; first agent Hunter [PREVIEW, GA Nov '26].
  - Cowork plans run in the background with checkpoints.
- **The control surface is converging on a supervision inbox** with "needs attention" and "completed" (Microsoft Agent feed, Gemini Enterprise Inbox, push notifications in Cowork and Dispatch), plus per-tool approval gates (n8n, Zapier HITL, Copilot Studio AI approvals).
- **Orchestration is now routine:** connected or sub-agents (Copilot Studio, Notion Workers/sub-agents, Salesforce Multi-Agent Orchestration GA, Dispatch auto-routing).
- **Governance planes** (Agent 365, ServiceNow AI Control Tower, Google Agent Identity, Registry and Gateway) treat agents as identities with least privilege and audit.
- **Escalation timeouts** (what happens when nobody answers an approval) are rarely documented. This is a gap Carlo can fill.

### Cited Findings

**Salesforce**
- Long-horizon runtime (Sep 2026) — [Salesforce press release](https://www.salesforce.com/ap/news/press-releases/2026/09/14/sg-salesforce-expands-agentforce-with-a-new-portfolio-of-ai-agents-built-for-high-value-work/)
  - Agents pursue goals over days and weeks.
  - Built on memory across sessions, durable execution (resume or course-correct) and dynamic steering from user feedback.
  - Hunter (outbound sales, research to outreach over weeks or months) sets guardrails for when it acts alone and when a seller must approve. [PREVIEW: pilot; GA November '26]
  - Multi-Agent Orchestration is GA.
  - AI Skills in Agentforce Coworker ("teach a task once") is a pilot, GA October '26.
  - Agent Optimizer (session-trace analysis to improve agents) is due GA October '26.
  - Named GA agents: Casey (service, voice, SMS, WhatsApp, with human escalation), Paige (IT/HR in Slack), Marshall (supply chain, keeps an audit record of each action), Piper (inbound lead qualification).
- Agentforce 360 GA (Oct 13, 2025): hybrid reasoning plus **Agent Script**, deterministic flows combined with LLM reasoning (conditionals, guardrails, hand-offs). [OLDER] — [Business Wire](https://www.businesswire.com/news/home/20251013376339/en/Welcome-to-the-Agentic-Enterprise-With-Agentforce-360-Salesforce-Elevates-Human-Potential-in-the-Age-of-AI); [SD Times](https://sdtimes.com/ai/salesforce-announces-general-availability-of-its-unified-agentic-ai-platform-agentforce-360/)
- Agent Script reported GA by Feb 2026. [UNVERIFIED] — [Smartbridge](https://smartbridge.com/agentforce-360-deep-dive-agent-script/)
- Agentforce Builder beta review — [SalesforceBen](https://www.salesforceben.com/new-agentforce-builder-released-in-beta-our-first-thoughts/)
- The current salesforce.com/agentforce360 page lists five capabilities: Purpose-built agents, Long-Horizon Runtime, Agent Optimizer, AI Skills in Coworker, Multi-Agent Orchestration. "Built-in checkpoints" keep people in control. — [Salesforce](https://salesforce.com/agentforce360)

**Google**
- Gemini Enterprise Agent Platform (Jul 30, 2026). Items marked GA:
  - Agent Runtime, continuous for up to 7 days.
  - Agent Memory Bank: structured extraction of preferences, past decisions and account history.
  - Agent Identity: a native IAM type, least privilege, token bound to the runtime, non-repudiable audit logs, automatic removal of dormant credentials.
  - Agent Gateway: IAM conditions plus natural-language rules, Model Armor against prompt injection and tool poisoning.
  - Agent Registry.
  - Observability and online Evaluation are listed without status.
  - Human-in-the-loop is not mentioned.
  — [Google Cloud blog](https://cloud.google.com/blog/products/ai-machine-learning/whats-new-in-gemini-enterprise-agent-platform)
- Gemini Enterprise app (Apr 22, 2026): Inbox command center; long-running agents "for hours or days"; Agent Designer checkpoints; Deep Research; Marketplace; A2UI. — [Google Cloud blog](https://cloud.google.com/blog/products/ai-machine-learning/whats-new-in-gemini-enterprise)

**Microsoft**
- Agent feed: supervise autonomous agents through "Needs attention" and "Completed"; agents wait asynchronously for human input. — [Power Platform release plan](https://learn.microsoft.com/power-platform/release-plan/2025wave2/power-apps/supervise-autonomous-agents-agent-feed)
- AI approvals: AI stages combined with human stages. — [AI approvals FAQ](https://learn.microsoft.com/microsoft-copilot-studio/faqs-ai-approvals)
- Connected agents, multi-agent — [Agents checklist](https://learn.microsoft.com/microsoft-365/copilot/agent-essentials/m365-agents-checklist)
- Ignite 2025: Work IQ, Agent 365 (registry and governance), Facilitator GA, Agent Mode, Sales Development Agent, Windows 365 for Agents. [OLDER] — [Ignite 2025 blog](https://www.microsoft.com/en-us/copilot/blog/2025/11/18/microsoft-ignite-2025-copilot-and-agents-built-to-power-the-frontier-firm/)
- Cowork GA economics — [GA blog](https://www.microsoft.com/en-us/microsoft-365/blog/2026/06/16/copilot-cowork-is-now-generally-available/)
  - Billed per task; off by default.
  - Spending limits at tenant, group and user level; Cost Management Dashboard.
  - Multi-model: Anthropic Opus/Sonnet, GPT in Frontier, and a Microsoft "Cowork 1" model announced.
  - Covered by audit and eDiscovery; DLP "coming soon".

**ServiceNow** (Knowledge 2026) — [Constellation Research](https://www.constellationr.com/insights/news/servicenow-knowledge-2026-ai-control-tower-action-fabric-autonomous-workforce-and); [ITdaily](https://itdaily.com/news/software/servicenow-ai-control-tower-microsoft-agent-365-nvidia/)
- Autonomous Workforce specialists; L1 Service Desk agent GA.
- Action Fabric exposes workflows over MCP, including to Claude Cowork.
- AI Control Tower: Discover, Observe, Govern, Secure, Measure.

**Anthropic**
- **Dispatch**: a single thread hands off to Claude Code or Cowork; push for go-ahead. — [Claude help center](https://support.claude.com/en/articles/13947068)
- **Scheduled tasks**: in auto mode a classifier allows or blocks actions. Repeated blocks or "ask" rules raise a permission prompt that waits in the run's session until someone answers. Branch protection is the recommended push guard. — [Claude Code docs](https://code.claude.com/docs/en/routines)
- **Agent Skills** (packaged instructions) — [Anthropic](https://www.anthropic.com/news/skills)
- Managed Agents memory — [Claude blog](https://claude.com/blog/claude-managed-agents-memory)

**Workflow tools**
- **n8n**: per-tool human review for AI Agent tools. The workflow pauses and sends the tool name and AI-chosen parameters to Chat, Slack, Discord, Telegram, Gmail, Google Chat or Outlook. A denial cancels the call and tells the agent. The approval channel can differ from the chat channel. — [n8n docs](https://docs.n8n.io/advanced-ai/human-in-the-loop-tools)
- **Zapier**: Human in the Loop pauses a Zap for review. Reviewers need Zapier accounts. A "New Approval Requested" trigger fans out notifications. — [Zapier help](https://ob-zapier.helpjuice.com/use-human-in-the-loop-to-pause-zaps-pending-human-review); [Zapier blog](https://zapier.com/de/blog/human-in-the-loop-guide)
- Approval inside Zapier Agents is prompt-driven, not a hard gate. [UNVERIFIED] — [Carly blog](https://www.usecarly.com/blog/human-in-the-loop-automation-tools/)

**Notion**
- Custom Agents hand off to sub-agents ("Workers"); hand-offs add credits.
- An Activity tab logs trigger, actions and errors for each run; Enterprise audit log.
- Access is granted per agent (explicit pages, databases, apps, channels).
— [Notion help](https://www.notion.com/help/custom-agent)

**Devin** [UNVERIFIED as 2026-current]
- An independent measure found 61.3% of Devin PRs merged, but only 13.3% human-reviewed. — [Amplifying](https://amplifying.ai/coding-agents/devin)
- Cognition reports 67%. — [Ry Walker](https://rywalker.com/research/devin-cognition)

### Inferences
- **Durable plan object.** Carlo should have a plan that survives restarts (Salesforce "durable execution", Cowork checkpoints), with resume, course-correct and steer operations.
- **Approval messages carry exact parameters.** The approval prompt should show the exact tool and parameters (n8n), and the approval channel should be selectable (for example Telegram, separate from the chat).
- **Spending guardrails.** Per-task budgets plus cost dashboards (Cowork) map directly onto Carlo's cloud-cost discipline.
- **Agent identity as a governed principal.** Least privilege, token bound to the runtime, automatic expiry of dormant credentials (Google). This is the state-of-the-art bar.
- **Explicit escalation policy is a differentiator.** Specify the timeout, the fallback channel, then a default-deny that is reported. No vendor documents this clearly.
- **"Teach once" skills** (Salesforce AI Skills, Anthropic Skills, Cowork custom skills) are standard. Carlo should be able to turn a completed run into a reusable skill.

### Gaps
- Salesforce, Google and Microsoft did not publicly document approval timeout or escalation semantics.
- The Gemini Enterprise Inbox GA date is unconfirmed.
- Hunter is still a pilot. No independent results.
- I did not find 2026 primary data on Devin, because search was exhausted.

## Q3. Inbox and calendar autonomy: auto-replies, third-party negotiation, follow-up chasing, commitment tracking

### Takeaway
- **What shipped or is in preview by late 2026 is inbox triage and drafting**, not unsupervised sending:
  - prioritizing, flagging replies needed, auto drafts in the user's voice
  - drafting follow-ups, creating rules
- **Calendar actions are the most autonomous area:**
  - accepting or declining invites, rescheduling 1:1 conflicts, rebooking rooms
  - blocking focus time, proposing what to decline, delegate or make async
  - Scout scheduling across time zones
- **Scheduling negotiation with third parties** mostly happens through drafts that include availability (Superhuman, Gmail "Help me schedule") or scheduling links, not through agent-to-agent negotiation.
- **Commitment tracking** ("I said I would…" / "they owe me…") exists only as nudges (an Outlook 24-hour no-reply prompt) or small add-ons. A true two-way commitment ledger is not shipped by any major vendor.

### Cited Findings

**Microsoft Outlook** (Apr 27, 2026) [PREVIEW: Frontier; calendar features on Windows and web] — [Outlook blog](https://techcommunity.microsoft.com/blog/outlook/copilot-in-outlook-new-agentic-experiences-for-email-and-calendar/4514601); [Thurrott](https://www.thurrott.com/cloud/335438/); [itelio MC1332811](https://www.itelio.com/en/microsoft-message-center/mc1332811)
- Inbox: prioritizes, flags needed replies, drafts follow-ups, creates rules. The user can review or step in at any step.
- Calendar: responds to invites, reschedules 1:1 conflicts, rebooks rooms, blocks focus time, reschedules or cancels on request, drafts agendas.
- Recommends which meetings to decline, delegate or make async; prepares meeting briefings.
- The body of the primary page did not render when fetched this round. Details come from the earlier fetch and secondary coverage.
- Cannot create Planner tasks. — [IT Brief Australia](https://itbrief.com.au/story/microsoft-adds-agentic-copilot-tools-to-outlook-inbox)
- Follow-up prompt when there is no reply after 24 hours. [UNVERIFIED] — [UC Today](https://www.uctoday.com/project-management/the-end-of-inbox-overload-microsofts-copilot-update/)

**Copilot Cowork calendar flow**: reviews the schedule, asks about priorities, flags conflicts and low-value meetings. After approval it accepts, declines or reschedules, adds focus blocks and sends a prep doc. — [Mar 9 intro](https://www.microsoft.com/en-us/microsoft-365/blog/2026/03/09/copilot-cowork-a-new-way-of-getting-work-done/)

**Microsoft Scout**: proactive cross-time-zone scheduling; blocks time for upcoming deliverables. [PREVIEW] — [Microsoft blog](https://www.microsoft.com/en-us/copilot/blog/2026/06/02/introducing-microsoft-scout-your-always-on-personal-agent/)

**Google**
- Gmail in the Gemini era (Jan 8, 2026). — [Google blog](https://blog.google/products-and-platforms/products/gmail/gmail-is-entering-the-gemini-era/)
- "Help me schedule" inserts proposed times into a reply. — [Gmail help](https://support.google.com/mail/answer/16831098)
- Spark only asks first before sending emails. — [Google blog](https://blog.google/innovation-and-ai/products/gemini-app/next-evolution-gemini-app/)

**Superhuman** — [Superhuman help](https://help.superhuman.com/hc/en-us/articles/40144492186515); [Superhuman blog](https://blog.superhuman.com/auto-drafts-for-scheduling/); [TechCrunch](https://techcrunch.com/2026/07/14/superhumans-new-auto-draft-feature-almost-makes-me-like-ai-replies/)
- Auto Drafts write replies and follow-ups ahead of time.
- Auto drafts for scheduling propose times.
- Company-reported: 40% of drafts sent within a day, 60% sent unedited. [vendor metric] — [Latent Space](https://latent.space/wiki/superhuman-ddf4b158/)
- Pricing history — [PricingSaaS](https://pricingsaas.com/companies/superhuman/diffs/2025Q2)
- Grammarly rebranded as Superhuman (Oct 2025). **Superhuman Go** is a cross-app proactive assistant with first- and partner agents (Fireflies, Box, Gamma and others added Feb 23, 2026). Agents SDK and MCP client are in private beta. — [Grammarly blog](https://www.grammarly.com/blog/company/superhuman-go-new-partner-agents/); [Business Wire](https://www.businesswire.com/news/home/20260223993440/en)

**Shortwave and Tasklet**: AI email client; Tasklet integration for agentic tasks. — [Shortwave](https://shortwave.com/); [Shortwave blog](https://shortwave.com/blog/shortwave-tasklet-integration/)

**Lindy**: inbox triage, drafted replies, meeting scheduling, follow-ups. [partly UNVERIFIED] — [Lindy blog](https://www.lindy.ai/blog/lindy-assistant-launch); [ZoomInfo](https://pipeline.zoominfo.com/sales/lindy-ai-features)

**Reclaim** [secondary sources]
- "Reclaim 2.0" (Jun 2026): AI Assistant, scheduling agents, recommendations, preview-and-approve workflows. [UNVERIFIED] — [Yespress](https://yespress.io/products/reclaim.md)
- Focus time, habits, Smart Meetings, buffer time — [Morgen](https://www.morgen.so/blog-posts/motion-vs-reclaim)
- Acquired by Dropbox (Aug 2024). [OLDER] — [TechCrunch](https://techcrunch.com/?p=2841072)
- The reclaim.ai/features page returned 404.

**Motion**: "AI Employees" that schedule and execute tasks. [vendor] — [Motion](https://www.usemotion.com/ai-employees); [Sacra](https://sacra.com/c/motion)

**Commitment-tracker add-ons** [small vendors] — [Follow Through](https://peerpush.com/p/follow-through); [Chrome Web Store](https://chromewebstore.google.com/detail/hpknlojfeafojahjaeobmbnmilmgcimg)

**Otter Meeting Agent** (2025): schedules follow-up calls and drafts emails from meetings. [OLDER, UNVERIFIED] — [Yahoo Tech](https://tech.yahoo.com/article/otterais-meeting-agent-can-schedule-calls-and-write-emails-for-you-130048189.html) (404 when fetched)

### Inferences
- **Gap 1: two-way commitment ledger.** Extract promises from sent and received mail and from meetings, with owner, counterparty, due date, evidence link and status. Chase automatically through drafts. No major vendor ships this; Carlo can lead.
- **Gap 2: agent-to-agent or agent-to-human scheduling negotiation.** A multi-turn exchange with a third party, under policy and within limits ("any slot Tue–Thu, never before 8:00, max 2 proposals, then ask me"). Vendors stop at drafts or links.
- **Gap 3: measured send autonomy.** Track the share of drafts sent unedited per category of correspondent, and unlock auto-send per category only after a threshold. Superhuman's 60%-unedited metric shows the instrumentation is possible.
- **Calendar defence before email auto-reply.** Carlo's first autonomous actions should be on the calendar: focus blocks, declining with a template, resolving conflicts. The market has already normalized these.

### Gaps
- No primary data on error rates of auto-calendar actions (wrong declines, missed meetings).
- I did not verify whether Spark's email channel, or any Gmail-side agent, sends without confirmation for low-stakes mail.
- No primary confirmation of Reclaim 2.0, Fyxer or Motion features (search exhausted).

## Q4. Knowledge: enterprise search, personal knowledge graph, document understanding, meeting memory

### Takeaway
- **The leaders split memory into three layers:**
  1. An organizational graph or context layer: Microsoft Work IQ = data + memory + inference, exposed over A2A, MCP and REST; Google Agent Memory Bank; Salesforce context and memory.
  2. Per-user explicit and inferred memory: Copilot saved and inferred memory; Claude memory, categorized since Jul 2026.
  3. Meeting memory as a first-class store: Teams meeting memory with a 5-year default; Granola, Otter and Fireflies cross-meeting chat; MCP servers.
- **Weakness of memory.** It is poorly auditable. Copilot memory has no audit log and admins cannot restrict it. Copilot Studio memory is deleted after 28 days of inactivity.
- **Meeting tools converge on:** pre-meeting briefs, cross-meeting agentic chat with citations, an MCP server so other agents can read notes, and in-call voice assistants.

### Cited Findings

**Microsoft**
- Copilot memory: saved and inferred memory; no audit log; admins cannot restrict it. — [Copilot memory docs](https://learn.microsoft.com/microsoft-365/copilot/copilot-personalization-memory)
- Copilot Studio agent memory: per user, deleted after 28 days of inactivity. — [Copilot Studio memory](https://learn.microsoft.com/microsoft-copilot-studio/agents-experience/memory-overview)
- Teams meeting memory or archive (`.meeting`, 5-year default expiry). — [Teams docs](https://learn.microsoft.com/microsoftteams/ai-archive-teams-meetings)
- Facilitator: live notes, agenda, action items. — [Facilitator docs](https://learn.microsoft.com/microsoftteams/facilitator-teams)
- Work IQ APIs through A2A, MCP and REST; Researcher Critique/Council. — [M365 roadmap](https://www.microsoft.com/en-us/microsoft-365/roadmap)
- Researcher memory RM562996 — [Merill](https://mc.merill.net/message/RM562996)
- Researcher and Analyst reasoning agents [OLDER] — [The Decoder](https://the-decoder.com/microsoft-adds-reasoning-agents-and-company-search-to-365-copilot/)
- Scout builds context through Work IQ ("how you work, what you care about, what needs to happen next"). — [Microsoft blog](https://www.microsoft.com/en-us/copilot/blog/2026/06/02/introducing-microsoft-scout-your-always-on-personal-agent/)

**Google**
- Agent Memory Bank GA: structured schemas for preferences, past decisions and account history. — [Google Cloud blog](https://cloud.google.com/blog/products/ai-machine-learning/whats-new-in-gemini-enterprise-agent-platform)
- Gemini Enterprise Projects, Canvas, Deep Research, Data Insights — [Google Cloud blog](https://cloud.google.com/blog/products/ai-machine-learning/whats-new-in-gemini-enterprise)

**Anthropic**
- Memory restructured into categorized, viewable and editable entries (Jul 2026); connector roles (May 2026). — [Claude release notes](https://support.claude.com/en/articles/12138966-release-notes); [Claude memory article](https://claude.com/resources/articles/memory)
- Dispatch memory can be viewed, edited and deleted. — [Claude help center](https://support.claude.com/en/articles/13947068)

**Salesforce**: long-horizon memory preserves context across sessions. — [Salesforce press release](https://www.salesforce.com/ap/news/press-releases/2026/09/14/sg-salesforce-expands-agentforce-with-a-new-portfolio-of-ai-agents-built-for-high-value-work/)

**Granola** [mostly secondary; dates conflict]
- MCP server (Feb 4 or Apr 21, 2026) for Claude, ChatGPT and Cursor; OAuth.
- Agentic Chat across notes, with citations and Recipes.
- Pre-meeting briefs (May or Jul 2026).
- The official MCP is per user. The free plan covers only your own notes from the last 30 days, without transcripts.
— [Granola author page](https://www.granola.ai/authors/jack); [Releases.sh](https://releases.sh/release/rel_DT7GWSS8cbBfekJB4gZwn-introducing-granola-mcp); [Spinach](https://www.spinach.ai/blog/granola-mcp-org-wide-meeting-data); [Layer3 Labs](https://www.layer3labs.io/guides/granola-mcp)

**Otter**
- Relaunched Apr 2026 as a "Conversational Knowledge Engine" across meetings and enterprise tools. [UNVERIFIED]
- Voice commands in calls; sales agent with live coaching on the Enterprise plan.
— [The Neuron](https://theneuron.ai/guides/best-ai-meeting-assistants/); [AI Agent Rank](https://aiagentrank.io/blog/otter-vs-fireflies-vs-granola-2026)

**Fireflies** [UNVERIFIED]
- "Talk to Fireflies" in-call voice assistant ("Hey Fireflies", with Perplexity web search).
- AskFred chat over meetings.
- 200+ AI Skills/Apps, such as BANT and MEDDIC templates.
— [Grain](https://grain.com/blog/fireflies-vs-otter); [AI Productivity](https://aiproductivity.ai/tools/fireflies/)

**Notion**
- Agents use pages and databases as context.
- An "AI Meeting Note finished" trigger chains meeting capture into automation.
— [Notion help](https://www.notion.com/help/custom-agent)

**Genspark** (AI workspace, slides, sheets, calls) [secondary] — [Eesel](https://www.eesel.ai/blog/genspark-ai-review); [Fast.io](https://fast.io/resources/genspark-ai-review-2026/)

### Inferences
- **Memory audit trail as a differentiator.** Every memory write gets its source, time, reason and confidence, and it can be undone. Microsoft explicitly lacks this. It fits Carlo's "archive never deleted" owner rule.
- **Meeting memory exposed over MCP.** Carlo should expose its own meeting memory over MCP (as Granola does) and consume others. "Note finished → extract commitments → ledger" is the high-value chain.
- **Structured memory schemas.** Use explicit schemas (preferences, decisions, account history; Google Memory Bank) rather than free text, so memory can be queried and audited.
- **Pre-meeting brief generated at join time.** This is now table stakes (Granola, Outlook, Scout, Cowork).

### Gaps
- No vendor publishes accuracy of inferred memory or rates of wrong memory.
- Granola, Otter and Fireflies features rest mostly on third-party reviews. Their official changelogs were not reached.
- How Work IQ's "inference" layer decides what is important is not documented publicly.

## Q5. Measured outcomes and failure modes

### Takeaway
- **Hard, independent outcome data remains scarce.**
  - Government trials of Copilot show modest self-reported savings of about 12–26 minutes a day; a notable share of users saved nothing.
  - Benchmarks put general office-agent task success around 24–35% for multi-step work.
- **Vendor metrics are resolution or volume rates on narrow service flows:** 50–90% resolution in Salesforce case studies, 79% of Fin conversations resolved autonomously.
- **Coding agents have the only semi-independent merge data** (Devin about 61% merged, but only about 13% human-reviewed).
- **Recurring failure modes:**
  - Status that shows the session ended but not whether the work was done.
  - Dropped events beyond rate caps.
  - Prompt injection through content that triggers real actions (Dispatch warning).
  - Memory that cannot be audited.
  - Plans that depend on a device staying awake.

### Cited Findings

**Government trials**
- UK cross-government Copilot experiment: about 26 min/day self-reported; 17% saved nothing. [OLDER 2024–25] — [GOV.UK report](https://www.gov.uk/government/publications/microsoft-365-copilot-experiment-cross-government-findings-report/microsoft-365-copilot-experiment-cross-government-findings-report-html); [The Register](https://www.theregister.com/2025/06/03/uk_government_study_ai_time_savings)
- DWP: 19 min/day. — [Computing](https://www.computing.co.uk/news/2026/government/civil-servants-save-19-minutes-day-copilot/)
- HMRC: about 12 min/day. — [GOV.UK HMRC evaluation](https://www.gov.uk/government/publications/evaluation-report-phase-3-trial-of-microsoft-copilot/evaluating-the-impact-of-microsoft-copilot-in-hmrc)
- NHS "43 minutes a day" claim criticized as an extrapolation. — [Office Watch](https://office-watch.com/2026/copilot-43-minutes-a-day-nhs-claim/)

**Benchmarks and analyst forecasts**
- TheAgentCompany: 24–30% task success. Gartner forecasts more than 40% of agentic projects cancelled by 2027. — [The Register](https://www.theregister.com/2025/06/29/ai_agents_fail_a_lot/)
- CRMArena-Pro: 58% single-turn vs 35% multi-turn success. — [Eastgate Software](https://eastgate-software.com/ai-agent-adoption-stumbles-benchmarks-reveal-only-30-task-success-rate-in-office-use)

**Vendor-reported metrics**
- Salesforce (Sep 2026, vendor-reported):
  - Engine: 50% of chats fully resolved.
  - Perk: 60% of pipeline built by Hunter.
  - Autism Queensland: 70% of admin requests resolved by Paige.
  - Hibbett: 90% of shopper journeys handled.
  - Anthropic: 79% of Fin conversations resolved autonomously.
  - 7 billion "Agentic Work Units" over two years.
  — [Salesforce press release](https://www.salesforce.com/ap/news/press-releases/2026/09/14/sg-salesforce-expands-agentforce-with-a-new-portfolio-of-ai-agents-built-for-high-value-work/)
- Salesforce Customer Zero: more than 80% resolved, earlier 68%. — [Salesforce](https://www.salesforce.com/agentforce/use-cases/customer-zero/)
- Copilot Cowork: more than half of the Fortune 500 used it in preview; claimed 30–40% lower cost per prompt than Claude Cowork. [vendor] — [Cowork GA blog](https://www.microsoft.com/en-us/microsoft-365/blog/2026/06/16/copilot-cowork-is-now-generally-available/)
- Superhuman: 60% of auto drafts sent unedited. [vendor] — [Latent Space](https://latent.space/wiki/superhuman-ddf4b158/)

**Coding agents**
- Devin: 61.3% merged, 13.3% human-reviewed (independent). Cognition reports 67%. — [Amplifying](https://amplifying.ai/coding-agents/devin); [Ry Walker](https://rywalker.com/research/devin-cognition)

**Documented failure modes**
- Claude scheduled tasks — [Claude Code docs](https://code.claude.com/docs/en/routines)
  - "Succeeded" means only that the session ended without a reported failure. Blocked requests and incomplete work appear only in the transcript.
  - GitHub events over the hourly cap are dropped.
- Claude Dispatch — [Claude help center](https://support.claude.com/en/articles/13947068)
  - Malicious content could trigger real desktop actions.
  - Needs an awake desktop.
- Copilot memory has no audit log. — [Copilot memory docs](https://learn.microsoft.com/microsoft-365/copilot/copilot-personalization-memory)
- Cowork security posture (DLP "coming soon" at GA) — [Cowork GA blog](https://www.microsoft.com/en-us/microsoft-365/blog/2026/06/16/copilot-cowork-is-now-generally-available/); [Harmonic Security](https://harmonic.security/resources/securing-claude-cowork-a-security-practitioners-guide)
- Notion: when credits run out, high-credit models pause mid-operation. Duplicated agents lose their tool connections and history. — [Notion help](https://www.notion.com/help/custom-agent)

### Inferences
- **Carlo should report measured outcomes, not self-reported ones:**
  - task-done verdict separate from run status
  - share of drafts sent unedited
  - approvals asked vs granted vs timed out
  - actions later reverted or corrected by the owner
  - minutes saved estimated from real action counts
- **Independent review of autonomous output must be measured.** A low human-review share alongside a high merge rate (Devin) is a warning sign. This matches DEC-005, where the author never approves alone.
- **Design against the three failure modes that recur across vendors:**
  - silent "success" with nothing done
  - dropped triggers
  - content-borne prompt injection reaching action tools

### Gaps
- There is no independent 2026 study of inbox or calendar agents' error rates (wrong sends, wrong declines). My web search budget ran out before a final pass for 2026 RCTs or field studies.
- The Salesforce and Microsoft metrics are vendor-reported and unaudited.
- No public data on Scout or Spark outcomes; both are still in preview.
