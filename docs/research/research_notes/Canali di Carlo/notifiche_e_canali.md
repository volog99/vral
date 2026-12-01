# Notification design and cross-channel assistants (state of the art, late 2026)

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation) · Author: Carlo (worker fork, Claude Opus 5.5)
Scope: how one assistant talks through many channels with one voice and one memory; notification levels, batching and
quiet hours; when a proactive agent should interrupt. Legend: **[verified]** read or searched in this session;
**[memory]** background knowledge, primary source named but not re-read; **(secondary)** primary source not read.

## 1. Cross-channel personal agents

- OpenClaw (formerly Clawdbot, self-hosted, 2026) runs one long-lived "Gateway" process that bridges WhatsApp, Telegram,
  Signal, iMessage, Matrix, Teams, WebChat and mobile apps to the agent. Sources disagree on whether all channels share one
  session by default; the README describes multi-agent routing where channels or peers go to isolated agents with their own
  sessions. New senders are approved with a pairing code; inbound DMs are treated as untrusted. **[verified, secondary]**
  ([jimmysong.io](https://jimmysong.io/ai/openclaw), [dev.to](https://dev.to/jangwook_kim_e31e7291ad98/openclaw-self-hosted-ai-gateway-for-whatsapp-telegram-discord-5eco))
- OpenClaw is also 2026's reference failure: tens of thousands of gateways exposed to the Internet (Censys 21,639 on
  31 January; later scans 135,000+), many without authentication; indirect prompt injection turned agents into persistent
  backdoors with no software bug (Zenity Labs); CVE-2026-30741 persisted across sessions by **writing the agent's memory
  files**; malicious "skills" leaked keys. Counts vary by scan. **[verified, secondary]**
  ([CSA research note](https://labs.cloudsecurityalliance.org/wp-content/uploads/2026/06/CSA_research_note_openclaw_indirect_prompt_injection_20260613-csa-styled.pdf),
  [NVD CVE-2026-53822](https://nvd.nist.gov/vuln/detail/CVE-2026-53822), [insiderllm](https://insiderllm.com/guides/openclaw-security-report-january-2026/))
- Hermes Agent (Nous Research) and OpenClaw both use signal-cli as a **linked device** with a JSON-RPC/SSE daemon on
  loopback; both recommend a separate number for the bot and an allow-list, and warn that two listeners on the same number
  produce duplicate replies. **[verified, secondary]** ([Hermes docs](https://hermes-agent.nousresearch.com/docs/user-guide/messaging/signal))

Takeaway for Carlo: one gateway, one thread, one memory is the right shape, but the gateway must have **no inbound port**,
an owner allow-list, and inbound content must never write memory, rules or skills. A single leader per channel (a lease)
avoids double answers.

## 2. Notification levels

- Android: importance is per **channel**, five levels (NONE..HIGH, "Urgent" = sound + heads-up); importance is fixed once
  the channel is created, the user can change it; "bypass Do Not Disturb" is per channel and user-controlled.
  **[verified]** ([Android channels](https://developer.android.com/training/notify-user/channels.html))
- Apple (iOS 15+): four interruption levels, `passive` (list only, no sound), `active` (default), `timeSensitive`
  (breaks Focus if the user allows), `critical` (bypasses mute, needs an Apple entitlement). **[verified]**
  ([UNNotificationInterruptionLevel](https://developer.apple.com/tutorials/data/documentation/usernotifications/unnotificationinterruptionlevel.md),
  [WWDC21 10091](https://www.wwdcnotes.com/notes/wwdc21/10091))
- ntfy: priorities 1-5 (min, low, default, high, max/urgent); max gives long vibration bursts and a pop-over; the app can
  keep alarming until acknowledged. **[verified, secondary]** ([simplemonitor ntfy](https://simplemonitor.readthedocs.io/en/latest/alerters/ntfy.html))
- Telegram: `disable_notification` sends silently **[memory]** (core.telegram.org/bots/api).

Takeaway: four levels map cleanly onto every platform: P0 = critical/urgent (breaks quiet hours), P1 = time-sensitive,
P2 = passive + digest, P3 = log only.

## 3. Batching and quiet hours

- Fitz et al. 2019, *Computers in Human Behavior* 101:84-94, randomized field study, n = 237: notifications batched
  **three times a day (9:00, 15:00, 21:00)** made people more attentive, in a better mood, more in control, less stressed,
  with fewer interruptions; hourly batching gave few benefits; **no notifications at all raised anxiety and FoMO**. The
  abstract is internally inconsistent on productivity ("more productive" and "lower productivity"). Sample in India, two
  weeks, self-report. **[verified]** ([Duke scholars](https://scholars.duke.edu/publication/1402953))
- Already in the product design: morning summary 08:00 (TASK-049, done), evening summary 21:00 (RETE RC-10).

Takeaway: 3 digests a day, never zero, with an always-open pull view (panel/app) for FoMO.

## 4. When a proactive agent should interrupt

- ProAgentBench (arXiv 2602.04482, 2026) scores the "when to intervene" stage with an F1 that weighs unnecessary
  interruptions against missed chances. **[verified]** ([arXiv](https://arxiv.org/pdf/2602.04482))
- "Assistance or Disruption?" (arXiv 2502.18658, 2025): a proactive coding agent that **lowers its own intervention rate
  over time** and cancels pending actions when the user starts talking. **[verified]** ([arXiv](https://arxiv.org/pdf/2502.18658))
- Edwards et al. (CUI 2021): people interrupt sooner when the matter is urgent and time it on cues from the task.
  **[verified]** ([arXiv 2106.02077](https://arxiv.org/pdf/2106.02077))

Takeaway: decide the level by rules (urgency is a property of the event), then learn **timing** from the owner's
corrections and measure interruption cost vs missed alerts.

## Gaps
- No primary source read for OpenClaw's session model; the shape is clear, the default is not.
- No study on notifications for professional drivers was searched; the driving mode rests on the Italian traffic code
  (art. 173, hands-free allowed) **[memory]** and on Android Activity Recognition (`IN_VEHICLE`) **[memory]**.
