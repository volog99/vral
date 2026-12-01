# AI handoff — RyzhukAssistant

**Purpose:** Compact, provider-neutral continuation context; avoid reconstructing the project from old chats.  
**Repository:** `RyzhukAI/RyzhukAssistant`  
**Branch policy:** `main`  
**Last updated:** 2026-10-30

> Older sections (up to 2026-10-15, incl. product direction, CI status, observability notes) moved verbatim to
> `docs/archive/AI-HANDOFF-until-2026-10-15.md`. Current task status: `docs/ROADMAP.json` (rendered into `NEXT.md` / `docs/PROJECT_STATUS.md` by `scripts/status.ps1`).
> Tasks 021, 022b, 028, 030 were merged after the section below (021 merge 4f9c78c, 022b merge 7160b1c, 028 merge 1d677d1, 030 merge 53c7ae5); their evidence is in `docs/ROADMAP.json`.

<!-- GENERATED:START -->
**Stato generato** (da `docs/ROADMAP.json` via `rz docs`, non modificare qui): task done 144/171. Fase in corso: Fase 5 · Fabric peer 1.2 (T-070); Fase 7 · Voce e percezione; Fase 10 · Distribuzione; Fase 11 · Visione: assistente orientato agli obiettivi; Fase 12 · Pannello «Strumento»; Fase 14 · Settimana 28/11–4/12: lotti cloud con sessioni figlie.
Aperti: PEER12WIRE1, 023 (owner), USE1, 045, 046, 047, 048, MEMFORGET1, SPECNOTES1, TRUST10, TRUST11, PERMREAL1, PANEL-P3, PANEL-P4, PANEL-P5, PANEL-P6, PANEL-P7, PANEL-P8, PANEL-P9, PANEL-P10, PANEL-P11, PANEL-P12, PANEL-P13, PANEL-P14, PANEL-P15, PANEL-P16, PANEL-P17.
<!-- GENERATED:END -->

## BATCH1127 autonomous day — 2026-11-27
**Merged to main (PR of task/BATCH1127):** 13 tasks listed in `NEXT.md` "Progress 2026-11-27" and roadmap fase-13; full gate on the batch snapshot 890df0b: 13517 passed, 1 failed (roadmap rows, fixed in c728fd2), 122 skipped.
**What changed:** approve routes bound to the exact content hash with compare-and-swap (409 content_changed); audit ledger anchored in trust.db (limit documented, AUDITANCHOR2); command risk classifier fails closed on regex timeout; new owner routes /explain/{mission|approval}/{id}, /policies/simulate, /summary/week, /memory/hygiene; three health checks; docs archive and index; link checker in trial mode.
**Process:** child cloud sessions for parallel work (skill `batch-cloud`), `scripts/brief-from-body.py`, `scripts/roadmap-batch-entry.py`; owner decisions DEC-050 (autonomy, plain language COM9) and DEC-051 (PERMREAL1 spec).
**Next:** integrate the child branches as they finish; TRUST11B after TRUST11A review; PERMREAL1A-G.

## State realignment (DOCSYNC6) — 2026-10-31
**Docs only** (branch `task/DOCSYNC6` on `origin/main` `41e3842d`). The "Last updated: 2026-10-30" line above is superseded: last updated 2026-10-31.

| PR (merge) | Task IDs |
|---|---|
| #111 (`02ecca72`), gate 10714/0 | AUDITFIX1A `5b09af81`, AUDITFIX1C `9f1ee279` |
| #112 (`41e3842d`), batch BATCH2-1031, gate 10828/0, 40 skipped | AUDITFIX1B `2731005c`, SELFIMPROVE1 `ac1484c1`, PATHROOT1 `2e6bac99`, MEMFORGET1A `abba8a44` (phase 1 of MEMFORGET1), AUDITFIX1D `011fdf28`, APIROLE1 `a5490540`, fix `94ce127b` |

`docs/ROADMAP.json`: AUDITFIX1, SELFIMPROVE1, APIROLE1, PATHROOT1 -> done with result; MEMFORGET1 in_progress (phase 1B open).
Still open: MEMFORGET1 (phase 1B), AUDIT2, SPECNOTES1, PEER12WIRE1, PANEL-P1. Canonical next task in `NEXT.md`: PANEL-P1.
Generated blocks regenerated with `scripts/status.ps1` and `python3 -I scripts/rz/__main__.py docs --write` (`--check`: STATUS PASS).

## State realignment (DOCSYNC3) — 2026-10-30
**Docs only** (branch `task/DOCSYNC3` on `origin/main` `0ed90515`). Evidence, observed 2026-10-30: `git log --merges origin/main` ("Merge task/<ID>" subjects), `git ls-remote` + `merge-base --is-ancestor` for stacked branches. The DOCSYNC1 section is archived verbatim in `docs/archive/AI-HANDOFF-DOCSYNC1-2026-10-30.md`.
**Merged to main after DOCSYNC1 (`62783f24`), by PR:**

| PR (merge) | Task IDs |
|---|---|
| #92, #102 PARITYHASH1 · #93 TASK046C2 · #94 LAUNCHREFS1 | direct task PRs |
| #99 (`63c39119`) | GATERAM2 (with the RAM bot change, owner note; RAMBOT2 has no commit in main) |
| #101 (`41c4541a`) | PANEL-P3a, PANEL-P3aFIX1, TASK033FIXB, MCP1BA, MCP1BAFIX1, MCP1BB, CLOUDGUARD1FIX3, DOCREC1, SERVIZI1A, SERVIZI1B, OPPLLM2, SBOM2, GATERAM2B |
| #103 (`62600c54`) | CMDRISK1 chain (CMDRISK1, FIX1, FIX1B, FIX1C) closed by CMDRISK1FIX1D, WINWINDOW1, CLOUDWATCH1, CLOUDWATCH2, CLOUDWATCH2FIX1, BROKERRECOV1, BROKERRECOV1FIX1 |
| #104 (`b45b29e0`, batch 3) | CHAINMAP1, CHAINMAP1FIX1, CHAINMAP1FIX2, FLAKELOAD1, MCPPIN2 |
| #105 (`0ed90515`, batch 4) | BROKERSVC1B, BROKERSVC1C, BROKERSPAWN1, PROCCLOUDINT1 (at `45c8144f` only), MEMTEMP1, MEMTEMP1B, BESTPRACT1, CFGAUDIT1, CFGAUDIT2, IDEVAL1, RECEIPT2, CLOSEPUB1, OSVSCAN1FIX1, TASK046C3, OPPUI1, TASK033FIXC, SPOTLIGHT2, TRUFFLE2, 047AFU1, PIPETESTFIX1 |
| #106 (`58b79f61`) | DOCSYNC3 |
| #107 (`8edb2a30`) | PROCCLOUDINT1FIX1 (task merge `0db12093`, commit `f1731eb5`, completes PROCCLOUDINT1) |

Batch 4 gate on the merged tree: BUILD PASS (0 errors, 0 warnings), TEST PASS 10524 passed / 0 failed / 40 skipped. PIPETESTFIX1 replaced the false-premise loopback test with an ACL read-back of the NETWORK Deny order (security review APPROVE).
**Still open (not in main):** BROKERSD1 / BROKERSD1FIX1 (local only, REJECT / APPROVE WITH FIXES, needs BROKERSD1FIX2); TASK-026 report branch (do not merge).
**Earlier merges not named in `docs/ROADMAP.json`** (branch names; most are the TASK-xxx slices or process work already rolled up there):
- 10-13: 003b-self-inspection, 003a-cli-probe-windows, p0-panel-smoke-fixes, p0-test-isolation, p0-ci-android, p0-build-fix.
- 10-14: docs-fase2, 012-vertical-slice, 011a-commit-branch, 010-dev-result, 009-required-checks, lifecycle-flake, 008-patch-paths, docs-plan, 007-dev-contracts, 005c-observations, 002b-benchmarks, docs-0405, 005b-event-store, 005-panel-status, 004-win-inventory, 003c-retest-docs, terse-reports, 003c-docs, token-efficiency, 003c-fix-workroot, 003c-approved-tasks, 003c-cpb, 003c-t7, 003c-t8, 003c-t9, 003c-t10, 003c-t11.
- 10-15: TASK-042a-budget, TASK-042b-routing, TASK-043a-memory, TASK-043b-memory, TASK-040a-chat, TASK-040b-telegram, 032a-backup, 032b-safe-mode, 034-worker-start, imp-a-devloop, imp-b-docs, imp-index, imp-tokens, d1-doctor, docs-vision, roadmap-0291, 029-dataset, 031-retention, 028-policy-versions, 030-model-costs, 021-model-proposal, 022a-presence-mode, 022b-tray, githardening-flake, docs-sync-1015, 018-promote, 020-hardware-profile, 019a-read-retry, 019a-peer-identity, 019b-envelope, 019c-adapter-negotiation, docs-fase34, 017-experiments, 015-graph-view, 016-failure-memory, 014-agent-events, docs-fase3a, docs-fase3b, 011b-merge-approval, 013a-redaction, 013b-counters-headers, 013c-approval-id.
- 10-16: SECFIX1, RAMCUT1, ORCH-N2, AUTO1, AUTO2, EXEC1a-executors, OPS2-process, OPS2-slice-rule, OPS2c-gate, USE1-one-click, TASK-044-autonomy, TASK-041-goals, TASK-OPS1-devloop, TASK-024-voice, TASK-045a-ssrf-fetcher, TASK-045b-research-mission, TASK-045c-opps, TASK-045d-searxng, TASK-049-morning-summary.
- 10-17: coordkeep1, CLOUD-C1, cloud-linuxfix, 045e-opps, SEC1-injection, QUALFIX1, RECOVERY-LOGFIX, RAMGUARD1-spec, RAMGUARD1-impl, QA1-evals, EXEC1b-router.
- 10-18: FLAKE2a-roottest, SELFTESTENC1-encoding, SCAN2-scanrange, HARDEN1-scripts, F1-stato-close, F4-gate, F6-cloud, F7-sync, F8-perm, F9-ruoli, FLAKE-wal, AUTO1-scripts.
- 10-19: SCORE1, FLOW1-flow, FIX-047a2, CLOUDSLOT1-docs, INFRA1-fix, PROC1-proc1, PROC2-gate-idle, PROC3-proc3, PROC5-proc5, PROC6-proc6, AGENTCFG1-agentcfg1, GATEPOL-gate-policy, AUDIT-PROC-1, CLOUD-FIX1, CLOUD-FIX2b, CLOUDV1b, HOOK1-hooks, FLAKE2-unstable, FLAKE3-auditpurge, GATE2-static, GATERAM1-ramwait.
- 10-20 to 10-25: GATE3, PROC-AUDIT-FIX, PROC-AUTO1-process-automation, TESTSPEED2, CLOUD2, TOKEN1, SEARX1, PANELTEST1-paneltest1.
- 10-26: NUGETLOCK1, LINTSEC1, OLLAMALOCAL1, GITLEAKSCLOUD1, GITHARD1, ORDINE2A, ORDINE2AT, ORDINE2B1, ORDINE2C, ORDINE2D1, ORDINE3, CLOSEFLOW2, LINTBRIEF2, OPPLLMMARK1, OPPLLM1FIX2, PARITY1, RAMBASE1, CMX1, CMX3, CMX4, COM0, COMSRC, TASK048O3, DOC-MATRIX1-doc-matrix1, SEARX1FIX1.
- 10-27: RZNOWIN1, BROKERUIA-SPEC, STATODOC1, MCPPIN1FIX1, CERVELLO1FIX1, TRUFFLE1, SBOM1, SPOTLIGHT1, RECEIPT1, TRIFECTA2, CLOUDBATCH1, LINTSECWIN1.
- 10-28 to 10-29: AGENTS1-agents1, SETTINGS1-hardening, GATERAM3-need, LEAKGUARD1FIX2-installer, SECREV1-secreview, PROCDOC1, UIABATCH1-merge, CLOUDBATCH1-merge, PARITAHASH1-paritahash1, SETTINGS2-settings2, CFGSCRIPT1-cfgscript1.

**ROADMAP changes:** PANEL-P3 -> in_progress (P3a backend `GET /decisions` + P3aFIX1 in main; panel column missing).
**Next:** `NEXT.md` canonical task = spec↔code audit (owner order 2026-10-30: development frozen until the owner reopens).

> Sections "Panel «Strumento» design — 2026-10-29" and "Owner interview import — 2026-10-25" moved verbatim on 2026-11-27 to `docs/archive/AI-HANDOFF-2026-10-25-to-2026-10-29.md`.

## How to hand off (template)

Add ONE new section at the top of the latest-section area when a session ends mid-task or a task needs context that is not in `NEXT.md` / `docs/ROADMAP.json`; move the section it replaces to `docs/archive/` instead of deleting it. Keep this file at most ~80 lines.

```
## <Fase/Task> — <YYYY-MM-DD>
**Merged to main:** TASK-xxx (commit <sha>, merge <sha>); gate on main: BUILD/TEST PASS lines (passed/failed/skipped).
**What changed (behavior, endpoints, error codes, security decisions):** 3-8 lines per task.
**Open follow-ups (LOW/MEDIUM):** list.
**Next / owner-required:** task ids and why.
```

Rules: record only evidence you actually observed (command + result); no secrets, tokens, absolute paths; status lives in `docs/ROADMAP.json`, not here.

> Sections QUALFIX1-fix1, SECFIX1 and Fase 4-6 (2026-10-15 to 2026-10-17) moved verbatim to `docs/archive/AI-HANDOFF-2026-10-15-to-2026-10-17.md`.
