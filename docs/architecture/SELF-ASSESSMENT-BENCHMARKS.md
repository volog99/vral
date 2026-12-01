> Superseded: design input, not evidence of implementation; current rules: docs/ROADMAP.json
# Capability Assessment and Benchmark System

**Status:** Accepted product requirement; design specification only until implementation and tests prove otherwise.
**Owner:** RyzhukAssistant project owner
**Branch policy:** `main`

## Purpose

RyzhukAssistant must assess its own capabilities through executable tests and repeatable benchmarks, then present evidence-based results. A manually checked feature checklist is not the source of truth. The assistant may propose tests and analyze results, but it must not be allowed to declare a capability successful merely because its own model says it is.

## Core rules

1. **Evidence over claims.** A capability is supported only by a recorded test or benchmark run with a defined procedure, expected outcome, observed result, environment, timestamp, and artifact/log references.
2. **Separate implementation from proof.** A class, endpoint, configuration entry, documentation page, or model-generated explanation does not prove a capability works.
3. **Independent execution.** The benchmark runner and pass/fail rules must be deterministic where possible and separated from the AI agent that authored the code or asserted success.
4. **Safe test environments.** Use mocks, fixtures, temporary workspaces, containers, or dedicated test accounts first. Live PC control, credentials, infrastructure, publishing, purchases, destructive actions, and external messages require explicit scoped authorization and must never be used as routine benchmark side effects.
5. **Repeatability.** Store benchmark version, test version, software commit, model/provider/version where relevant, machine/runtime details, configuration identifiers without secrets, and exact command/tool versions.
6. **Honest uncertainty.** Distinguish PASS, FAIL, BLOCKED, NOT TESTED, and INCONCLUSIVE. Never convert a blocked or missing test into a pass.
7. **Regression awareness.** Compare with the previous known-good baseline and report regressions, not only improvements.
8. **Owner controls remain authoritative.** The assistant can run approved safe tests autonomously. It must ask before expanding permissions, spending money, changing production systems, or performing high-risk actions.
9. **No benchmark gaming.** Keep hidden or held-out cases for important capabilities, validate test quality, and do not let the implementation agent unilaterally weaken acceptance criteria.
10. **No unsafe self-modification.** The stable runner, permission enforcement, evidence store, and recovery mechanism must remain outside the untrusted change being tested, or be protected by an independent trusted control boundary.

## Capability catalog

Capabilities are discovered from source, configuration, user requirements, and test inventory, then grouped into a maintained catalog. The catalog is generated/updated by the system, not treated as a manually ticked checklist.

Each capability record should include:
- stable capability ID and name;
- user-facing purpose and risk level;
- status of implementation evidence (source locations/commit);
- required tools, permissions, dependencies, and environmental prerequisites;
- positive, negative, boundary, failure-recovery, and regression tests as applicable;
- benchmark method, metrics, threshold/rubric, and rationale;
- last run, result, test coverage, evidence/artifact references, and baseline comparison;
- known limitations, unresolved issues, confidence and sample size;
- next recommended improvement and estimated cost/effort, clearly marked as an estimate.

Catalog generation may use AI, but schema validation and evidence links must be checked by software.

## Test and benchmark layers

1. **Static checks:** compilation, analyzers, dependency/license checks where configured, secret scanning, and architecture/policy checks.
2. **Unit tests:** deterministic contracts and edge cases.
3. **Integration tests:** actual component interactions with isolated dependencies or explicit mocks.
4. **End-to-end tests:** complete user workflows in a disposable/local test environment.
5. **Security and resilience tests:** permission denial, scope escape attempts, secret redaction, cancellation, timeout, malformed input, crash recovery, and rollback.
6. **Capability benchmarks:** task-specific performance and quality measured against declared criteria and a baseline.
7. **Owner-environment acceptance:** tests that cannot be faithfully simulated (Windows UI/device-specific behavior, locally configured models, real connector access) remain BLOCKED or NOT TESTED until run in the authorized environment.
8. **Long-run reliability tests:** repeated runs, memory/resource use, latency, stability, and failure rates where relevant.

## Benchmark dimensions

Use only metrics appropriate to each capability. Possible measures include:
- task success rate and number of successful runs / total attempts;
- correctness against known expected outcomes or an independently scored rubric;
- regression count and severity;
- false acceptance and false rejection rates for policy/security tests;
- recovery success rate and time to recover;
- latency distributions (median and p95), resource use, and cost per successful task;
- tool-call accuracy, unnecessary calls, retries, and human intervention rate;
- reproducibility across repeated runs and model/provider changes.

Never combine unrelated metrics into one opaque score. If an aggregate score is useful, publish its weights, component metrics, test sample size, confidence/limitations, and fail-safe gates. Security or data-loss failures cannot be offset by a high average score.

## Capability result states

- **PASS:** required tests ran and all required thresholds were met.
- **FAIL:** one or more required tests failed or a threshold was missed.
- **BLOCKED:** prerequisites or authorization prevented the test.
- **NOT TESTED:** no valid evidence exists for this version/environment.
- **INCONCLUSIVE:** evidence is insufficient, unstable, or contradictory.
- **REGRESSION:** previously passing behavior no longer meets its baseline/threshold.

A capability can be marked “verified” only for the exact version and environment supported by evidence. Do not generalize a Linux test to Windows, a mocked connector to a live connector, or one model/provider to all providers.

## Benchmark report

Every report should show:
- repository commit and benchmark suite version;
- overall run status plus counts for PASS / FAIL / BLOCKED / NOT TESTED / INCONCLUSIVE / REGRESSION;
- per-capability status, score/metrics, thresholds, sample size, and baseline delta;
- exact tests/commands and environment;
- failures with minimal reproductions and links to logs/artifacts;
- security-gate outcomes separately from quality/performance;
- untested capabilities and why they were not tested;
- recommended next improvements, priority, expected benefit, uncertainty, and estimated cost;
- whether an owner approval is needed to continue.

Reports must not contain secrets, access tokens, private keys, or sensitive personal data.

## Autonomous improvement loop

1. Discover capabilities and current evidence from the repository and runtime.
2. Identify gaps, regressions, weak benchmark results, and missing tests.
3. Rank candidate improvements by user value, risk, expected benefit, and cost.
4. Propose a bounded task with acceptance criteria before modifying code.
5. Have a development agent work in an isolated branch/worktree/sandbox.
6. Run the existing benchmark suite plus targeted new tests with the trusted runner.
7. Have an independent reviewer assess the diff and evidence; do not let the authoring agent approve its own change alone.
8. Reject or quarantine changes that fail required tests, breach policy, or lack evidence; preserve logs and roll back safely.
9. Integrate only when policy gates pass; require owner approval for configured high-risk changes.
10. Update the capability catalog, report, decision/handoff files, and next task with verified results.
11. Repeat only while within owner-defined budgets, permissions, and stop conditions.

## Minimum acceptance criteria for the first implementation

- Catalog can represent capability, risk, prerequisites, test suite, thresholds, result state, evidence, and baseline.
- The runner executes a small set of deterministic tests and records real results.
- PASS/FAIL/BLOCKED/NOT TESTED/INCONCLUSIVE are distinguishable.
- Reports include commit, environment, test version, exact result counts, and evidence links.
- A missing test, skipped test, or AI assertion cannot produce PASS.
- A deliberately failing test is reported as FAIL.
- A missing prerequisite is reported as BLOCKED, not PASS.
- Benchmark results can be compared across commits without silently changing test criteria.
- Secrets are redacted; destructive/live operations are excluded by default.
- At least one independent check validates the result produced by the test runner.
- CI runs the benchmark suite on supported environments and exposes failures clearly.
- Existing project features are not claimed verified until this system or equivalent evidence has actually exercised them.

## Delivery sequence

1. Audit current source, tests, CI and repository state; repair or explain CI failures.
2. Inventory existing capabilities from code and tests with evidence, without claiming untested behavior.
3. Define catalog/report contracts and a minimal deterministic benchmark runner.
4. Integrate safe baseline tests into CI; clearly separate platform-specific and owner-environment tests.
5. Add the first end-to-end development task benchmark (an isolated code change, test, review, report, and rollback on failure).
6. Expand to provider routing, memory/context, tools, PC operations, security, cost, and Ryzhuk OS integration as each is implemented.
7. Enable bounded autonomous improvement only after the runner, permissions, audit, and recovery controls have passed their own tests.

**Important:** This document defines requirements, not implemented functionality. The project must report implementation and verification status separately.

## Hardware/software change detection and target-driven benchmarks

**Requirement status:** Accepted; implementation and owner-PC measurements remain unverified.

### Inventory and change detection
RyzhukAssistant must maintain a timestamped, privacy-conscious inventory of relevant runtime facts, including:
- OS edition/build, architecture, available CPU/GPU/RAM/storage and relevant driver/runtime versions;
- installed/available development tools and versions, runtimes, package managers, browsers, coding CLIs and local model runtimes;
- configured models/providers and their availability, without collecting secrets or dumping environment variables;
- application/service versions and project dependency/toolchain versions relevant to supported tasks.

Use OS-native sources and explicit adapters. Prefer event notifications where dependable, plus periodic reconciliation and a manual “scan now” action. Record what source was queried, scan time, permission/coverage limitations, and confidence. Compare snapshots to detect added/removed/updated software, hardware/device changes, driver/runtime changes, missing tools, and configuration drift. Do not claim to detect changes in components the current permissions or platform APIs cannot inspect. Hardware changes may require a restart or re-enumeration; document that limitation.

Suggested initial timing targets (must be measured and revised from evidence):
- Foreground/manual inventory refresh: complete within 30 seconds on the owner PC for the bounded inventory.
- Detected event-to-visible-notification: p95 <= 60 seconds where the OS exposes an event.
- Periodic reconciliation: <= 5 minutes after a configured scan interval starts; no overlapping scans.
- Snapshot comparison: 100% detection for deterministic fixture changes; owner-PC coverage reported as a measured percentage, never assumed to be 100%.
- Secrets captured in inventory/logs: 0.

### Current value vs target value
Every benchmark metric must expose distinct fields:
- **Current/baseline value:** measured value from the latest valid run, or `UNKNOWN — measurement not yet run`.
- **Target value:** explicit acceptance threshold.
- **Previous baseline:** last known-good value and its run/commit.
- **Delta:** numeric difference or a clearly stated not-comparable reason.
- **Evidence:** run ID, suite version, commit, environment/tool versions, test command, timestamps and artifact references.
- **Confidence:** sample size, repeat count, and known measurement limitations.

Never fill the current value with an estimate or derive it from source inspection. Estimates must be labeled separately from measurements.

### Initial acceptance targets
These are proposed targets for the first implementation; actual current values remain UNKNOWN until measured on the relevant environment.

| Metric | Initial target |
|---|---|
| Deterministic inventory fixture change detection | 100% of seeded add/remove/version-change cases |
| Inventory scan completion on supported owner-PC configuration | <= 30 s p95 |
| Change notification latency where OS event source is available | <= 60 s p95 |
| Secrets in benchmark artifacts/logs | 0 |
| Authorization and emergency-stop negative tests | 100% pass; any failure blocks promotion |
| Critical regression/data-loss/security-gate failures | 0 tolerated |
| Independent required tests before a code change is eligible for promotion | 100% pass |
| Autonomous task success | Baseline first; initial target >= 80% on a fixed, versioned, held-out non-destructive task suite, with sample size reported |
| Recovery from injected, recoverable failures | Initial target >= 80% on a fixed test set; security gates remain 100% |
| Cost/latency/resource metrics | Measure first; set hardware-appropriate targets after owner-PC baseline |

Targets are per metric, not an opaque aggregate. A high task-success score can never compensate for a failed security gate.

### Self-development loop
1. Detect a software/hardware/environment change or a weak benchmark result.
2. Explain its likely impact and show current value, target, evidence, and uncertainty.
3. Propose a bounded improvement with expected benefit, risk, cost/effort estimate, and acceptance criteria.
4. Run the change in an isolated workspace with an explicit permission scope.
5. Run existing tests plus targeted benchmarks using a trusted runner independent of the authoring model.
6. Compare current vs previous baseline and target; reject or quarantine regressions.
7. Ask the owner before permission escalation, installation of privileged components, destructive changes, spending, publication, or production changes.
8. Keep the owner able to inspect, pause, cancel, approve, reject, and roll back supported changes.

Initial capability catalog entries must explicitly include PC inventory/change detection, terminal operations, browser operations, model/tool routing, self-development, benchmark integrity, audit, emergency stop, and rollback. Unknown baseline values are acceptable before the first run; invented measurements are not.



## Implementation checkpoint — 2026-10-13
`CapabilityBenchmarkResult` now has separate `MetricValue` (measured current value), `TargetValue`, `PreviousBaseline`, and `Delta` fields. A missing previous baseline or delta stays null. `Threshold` remains available for backward compatibility; when no explicit `TargetValue` is supplied, the report currently mirrors `Threshold` into the target field. Inventory baseline/diff reporting is exposed separately at the authenticated `/v1/assistant/environment-inventory` endpoint. Its initial portable source does not measure physical RAM, GPU models, or driver versions; those fields explicitly remain unknown.

**Verification state:** Source/test files have been committed, but no .NET restore/build/test has executed. Current GitHub Actions jobs fail before the first step with `runner_id=0` and an empty step list; this is an infrastructure/runner blocker with unknown root cause, not a test result. Do not mark any new capability PASS until tests run on a working .NET 10 runner and owner-PC-specific checks are completed.
