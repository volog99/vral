# Goals, plans and long-horizon execution for an LLM assistant

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation) · Author: Carlo (coordinator fork, Opus 5.5)
Scope: how a goal-oriented assistant represents goals, decomposes them into plans and keeps long plans alive across sessions,
reboots and model changes. Evidence legend: **[verified]** read or searched in this session; **[memory]** background knowledge
with the primary source named but not re-read; check before it enters a plan.

## 1. Goal representation and hierarchical planning

### Takeaway
The 2025 work converges on one shape: a **global, continuously updated plan of milestones** on top of a reactive executor.
Pure step-by-step ReAct loops lose the long-term goal; pure up-front plans break on the first surprise. The best results
couple both and re-plan at milestone boundaries.

### Evidence
- **GoalAct** (arXiv 2504.16563, April 2025) introduces "a continuously updatable global planning mechanism" coupled
  tightly with execution, and decomposes execution into high-level skills (search, coding, writing). **[verified, abstract]**
- **HiPlan** (arXiv 2508.19076, August 2025) splits guidance into milestone action guides (direction) and step-wise hints
  (detail). **[verified, abstract]**
- **ReAcTree** (2025) decomposes a complex goal into subgoals inside a dynamically built agent tree. **[verified, listing]**
- **BDI + LLM** (IJPEDS 2025, DOI 10.1080/17445760.2025.2541956): BDI agents generate plans with an LLM from goals, beliefs
  and structural data, "reducing the need for manual plan definition, while maintaining goal-oriented reasoning".
  **[verified, bibliographic record only; full title and authors to check]**
- **LUMI** (ECAI 2025 workshop, CEUR Vol-4165): beliefs and desires as fuzzy sets and utility functions, an LLM layer that
  produces milestone-based strategies. **[verified, listing]**
- BDI itself (Rao and Georgeff 1995): beliefs, desires, intentions; an intention is a desire the agent has committed to,
  with a reconsideration policy. **[memory]**
- HTN planning (Erol, Hendler, Nau 1994; SHOP2): compound tasks decomposed by methods into primitive tasks with
  preconditions; plans are checkable before execution. **[memory]**

### Consequence for Carlo
- Keep the existing goal tree (`GoalService`, TASK-041: metric, target, criteria, sub-goals, activities with dependencies)
  as the **belief/desire store**; add an explicit **intention** state (committed, with a reconsideration trigger).
- Plans are **milestones with checkable acceptance criteria** (HiPlan/GoalAct), produced by a model and validated by
  deterministic code (HTN-style preconditions, dependencies, budgets) before any step runs (owner R7: scripts before AI).
- Re-plan at milestone boundaries and on surprise, never silently: every plan version is kept (R9).

## 2. Long-horizon execution

### Takeaway
Long tasks fail because every step is a chance to fail and because agents lose state between sessions. The working
answer is **durable state outside the model**: a structured task list whose status only changes on evidence, a progress
log, checkpoints, a start-of-session health check, and one unit of work at a time.

### Evidence
- METR: the 50% time horizon of frontier agents has grown exponentially, doubling about every 7 months over 6 years
  (Kwa et al. 2025); some secondary sources claim about 4 months since 2024. **[verified for 7 months; 4 months unconfirmed]**
- Ord, "Is there a half-life for the success rates of AI agents?" (arXiv 2505.05115): a constant-hazard model explains the
  decay of success with task length; a later analysis suggests the hazard falls as a task goes on. **[verified, abstract]**
- Anthropic, "Effective harnesses for long-running agents" (engineering post, November 2025): an initializer session sets
  up `init.sh`, a progress log and a first commit; a JSON feature list where agents may change only the status field
  ("less likely to overwrite" than Markdown); one feature per session; each session starts by reading git log and progress
  file and running a basic end-to-end test; failure modes: declaring victory early, leaving undocumented state, marking
  features passed without end-to-end proof. **[verified, fetched]**
- Durable execution: LangGraph checkpointers snapshot state at each step keyed by thread id (interrupt, resume, recover);
  Temporal argues checkpoints are not durable execution because the run dies with its process, and offers exactly-once
  side effects and free long waits for human review. Vendor material. **[verified, vendor/blog sources]**
- Sagas (Garcia-Molina and Salem 1987): long transactions as steps with written compensations. **[memory]**

### Consequence for Carlo
- A plan is an **event-sourced, durable workflow**: each step idempotent, with a key, a recorded preview for irreversible
  steps (strumenti S9) and a compensation written before it runs. Waiting for the owner costs nothing.
- **Checkpoint review** at milestones: Carlo reruns the milestone's acceptance check, writes a progress entry, and only
  then moves on. Status changes only on evidence (Anthropic's rule), never on the model's say-so.
- Start-of-session and after-reboot health check of every active plan (the owner restarts work by hand, 2026-10-18).

## Gaps
- No primary source compared GoalAct/HiPlan against a durable-workflow engine on personal-assistant tasks.
- The METR 4-month doubling and the 2026 Time Horizon 1.1 numbers were not checked against METR's own pages.
