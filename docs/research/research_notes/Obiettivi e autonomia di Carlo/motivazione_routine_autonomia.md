# Needs, curiosity, routines, proactive reports and autonomy ladders

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation) · Author: Carlo (coordinator fork, Opus 5.5)
Scope: how an assistant can have measured needs and desires of its own, learn routines, decide when to speak, and grow its
autonomy. Evidence legend as in `obiettivi_piani_lunghi.md`.

## 1. Needs and desires of the agent itself

### Takeaway
Two families exist and they combine. **Homeostatic drives**: internal variables with a set point; the drive is the
deviation, and the agent acts to reduce it. **Autotelic curiosity**: the agent invents its own goals and prefers those where
it is **learning fastest** (learning progress), not those that are easiest or hardest. Both are measurable, so they fit the
owner's rule that Carlo speaks in the first person only with a measure behind it (MENTE DM1).

### Evidence
- Homeostatic reinforcement learning (Keramati and Gutkin 2014; continuous-time extension by Laurençon, Ségerie, Lussange,
  Gutkin, arXiv 2109.06580): reward defined on the agent's internal state; the agent "minimize[s] internal deviations from its
  homeostatic set point". **[verified for the extension; 2014 paper from memory]**
- Cognitive Homeostatic Agents (arXiv 2103.03359). **[verified, listing]**
- **MAGELLAN** (Gaven, Carta, Romac, Colas, Lamprier, Sigaud, Oudeyer, ICML 2025, arXiv 2502.07709): LLM agents "learn to
  predict their competence and LP online"; semantic relations between goals give sample-efficient learning-progress estimates
  in large, evolving goal spaces. **[verified, abstract]**
- **D2A, desire-driven autonomy** (arXiv 2412.06435, v3 September 2025): an LLM agent proposes and selects its own tasks from a
  set of intrinsic desires. **[verified, listing]**
- Nachkov, Wang, Van Gool, "LLM Agents Beyond Utility: An Open-Ended Perspective" (arXiv 2510.14548): LLM agents can generate
  whole goals in natural language, a key mechanism for open-ended behaviour. **[verified, listing]**
- "Language Model Goal Selection Differs from Humans'" (arXiv 2603.03295): LLM goal choice is not a valid proxy for human goal
  choice. **[verified, title only]** Consequence: Carlo's goals for the owner come from the owner, never from Carlo's taste.

### Consequence for Carlo
- **Needs** = a short list of measured variables with a set point and a source (examples: free RAM vs the owner's 6000 MB
  target, weekly quota left, error count vs budget, test health, freshness of the owner dossier, progress of the "home"
  goal). A need fires when the deviation is outside its band; it produces a Carlo-origin goal.
- **Pleasures/desires** = learning progress: Carlo tracks his competence per skill domain and prefers self-improvement goals
  where the measured progress is highest (MAGELLAN), plus the declared desire for his own home (Mac Studio, 2026-10-31).
- No invented feelings: each first-person sentence is generated from the measure (number, window, sample).

## 2. Routines

### Takeaway
Nothing in the literature combines LLMs with routine mining cleanly; the robust part is still classical: **periodic pattern
mining over time-stamped logs**, then an assistant that proposes the routine with its evidence.

### Evidence
- Periodic mining of desktop behaviour (COMSATS Lahore, 2019): time-based routines from logs, decision tree best for
  predicting the next routine activity. **[verified, listing]**
- ProactiveAgent (thunlp, ICLR 2025): activity watcher on real traces, reward model scoring proactive suggestions.
  **[verified, project page]**
- ProAgentBench (arXiv 2602.04482): proactive help split into **timing** prediction and **content** generation, from screen
  snapshots over time. **[verified, abstract]**

### Consequence for Carlo
- Routine candidates from the archive by deterministic statistics (period, phase, support n, confidence), no model needed
  (R7); a model only names and explains the candidate. Owner-declared routines enter directly. Both kinds run as recurring
  missions at the autonomy level of their action types.

## 3. When to speak

### Evidence
- Codellaborator (CHI 2025, arXiv 2502.18658, 18 participants): proactive help raised efficiency but disrupted work; the best
  moments are low workload; idle can also mean deep thought. **[verified, abstract]**
- Cost-gated interruption for coding agents (arXiv 2605.06717, 2026): interruption cost depends on activity, urgency and
  recovery cost; compare show-everything, idle-threshold and cost-gated policies. **[verified, abstract]**
- Horvitz, mixed-initiative principles (CHI 1999) and attention-sensitive alerting: act, ask or defer by expected utility
  against interruption cost. **[memory]**

### Consequence for Carlo
- Every message to the owner has an urgency and an expected interruption cost; low-value news waits for the morning summary.
  The owner's response times are measured and the policy learns from them.

## 4. Autonomy ladders

### Evidence
- Feng, McDonald, Zhang, "Levels of Autonomy for AI Agents" (arXiv 2506.12469, 2025): five levels by the user's role:
  operator, collaborator, consultant, approver, observer (emergency off-switch only). Autonomy is a design choice decoupled
  from capability. **Assisted evaluation**: run the agent with a standby user, add involvement step by step until the success
  threshold is met, classify by the logged types of involvement. **Autonomy certificates** tied to tools and environment, to
  renew when they change. **[verified, fetched]**
- Cloud Security Alliance, Agentic AI Autonomy Levels and Control Framework v2.0 (March 2026). **[verified, existence only]**

### Consequence for Carlo
- The product already has per-action-type levels (strumenti S3) and per-entity trust (fiducia §5.4). What is missing is the
  **measure of autonomy at the goal level**: log every owner involvement by type (approve, correct, unblock, stop), compute
  the share of steps without involvement, and re-certify when a tool or environment changes.

## Gaps
- No study measured homeostatic needs in an LLM personal assistant; Carlo's set points must be measured on his own logs first.
- MAGELLAN's method beyond the abstract was not read.
