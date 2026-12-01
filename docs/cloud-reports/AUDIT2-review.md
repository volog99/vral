# Review AUDIT2 - revisore-sicurezza (docs only)

Verdict: APPROVE
Head: 11bd390a5321df52188816b86f03acf4d0778ac3

Scope: docs/audits/2026-11-28-rfc008-vs-codice.md + 1 row in docs/DOCUMENTATION_INDEX.md. Worktree /home/user/RyzhukAssistant/.claude/worktrees/audit2 (base a3593ab). About 16 tool calls.
Sampled: all 17 rows spot-checked for file:line; fully traced: Memory, Quality (fatta); Models, Audit, Snapshots, Skills (mancante); Approvals, Missions, Permissions, Observability, Overview, Tools, Voice, Neural Core (parziale).
Security/privacy: no secret, token, personal data or local absolute path in the doc. Index row is correct and sits in the audits table. Counts are consistent (2+11+4 = 17).

## Evidence confirmed (file:line exists and supports the status)
- Models: ModelsEndpoints.cs:15,17,20,63,118,148,175 + ModelRoutingEndpoints.cs:24 exist; no panel calls /models (only RoadmapPanel text). mancante (solo API) is right.
- Snapshots: SnapshotsEndpoints.cs:22,24,66; SnapshotService.cs:55 (CreateAsync), :85 (Restore); no snapshot/rollback/ripristina in any panel except MemoryPanel (archive restore, unrelated). Right.
- Skills: no route containing "skill" in Endpoints; only memory-area label (MemoryPanel.cs:32,204-205) and Identity import. Right.
- Approvals: PerchePanel.cs:79 (/decisions read-only), CodingTasksPanel.cs:113, CommercialPanel.cs:50, ApprovalsEndpoints.cs:23,28,92; ROADMAP PANEL-P3 in_progress (line 407), P2/P6/P12 todo. Right.
- Missions: MissionsEndpoints.cs:23,34,91,102,115,121,169 exist; panel only lists (PerchePanel.cs:79). Right.
- Permissions: PermessiPanel.cs:70, ProvaPermessoPanel.cs:56, PoliciesEndpoints.cs:29,106,179 (rollback route, no UI), no /permissions call in any panel. Right.
- Observability: TracesPanel.cs:31,44,52, TracesEndpoints.cs:22,38; no /observability/* route. Right.
- Memory: MemoryPanel.cs:126,177-178,313; MemoriesEndpoints.cs:22-158; MemoryEndpoints.cs:136-137 are 403 stubs (reserved_to_owner). Right.
- Overview/Neural Core/Tools/Voice/Agents/Developer lines all exist and match (GraphPanel.cs:132,147; McpPanel.cs:49,54; ChatPanel.cs:117; VoiceEndpoints.cs:30,75-103; DashboardEndpoints.cs:197,247,306; BattitoPanel.cs:113 + 401/403 at 208,271).
- Lens names in line 4 (Nucleo, Adesso, Lavori, Soldi, Sicurezza, Sistema, Memoria) match ShellPanel.cs:47-58. ryzhukai.net head 3da79a8 matches.

## Findings (blocking = status/evidence wrong)

### B1 (medium, blocking) Quality is graded "fatta" with a laxer rule than Observability/Tools
Row Quality (doc line 28): the panel is read-only (QualityEndpoints.cs:15-20 "There is no write route"; QualityPanel.cs:49 "Read only") and none of the RFC-009 Quality routes exist (`POST /eval/run`, `GET /eval/runs`, `/eval/runs/:id`, `POST /eval/promote`, RFC-009 lines 110-112; grep "/eval" in Endpoints = 0 hits). The doc itself says so in the Note column. Observability is "parziale" for the same kind of gap (missing RFC-009 routes, doc line 29) and Tools is "parziale" for read-only. The same rule must apply: Quality = parziale (run/promote/eval_type missing), or the doc must state a criterion under which Quality passes and Observability does not.
Fix: change Quality to parziale; counts become fatta 1, parziale 12, mancante 4 (lines 4 and 33); optionally add one line under "Fuori dai 5": eval run/promote/eval_type (M).

### B2 (low-medium, blocking for accuracy) Audit row says the ledger is "mai esposto" and "nessuno" states
- Hash-chain state is surfaced: ExplainEndpoints.cs:42 uses `explanation.LedgerVerified`; PerchePanel.cs:64 shows "Registro non verificato" from `ledger_verified`; BudgetPanel.cs:179 mentions the audit registry.
- The Overview page has a persisted event history with filters (DashboardEndpoints.cs:189,318-350; routes `GET /events` and `GET /events/history` at AssistantApiHost.cs:418,405). It is not the hash-chained audit, but it is the closest existing viewer and the doc does not mention it (the Overview row omits it too).
Fix: keep "mancante" if desired (no /audit route, no hash-chain browser) but reword the Note: "servizio mostrato solo come avviso 'Registro non verificato' in Perche' (ledger_verified) e come cronologia eventi nella Panoramica (/events/history, AssistantApiHost.cs:405); nessun registro con catena hash consultabile", and add the events viewer to the Overview evidence. Gap G4 stays valid.

### B3 (low, blocking for accuracy) "Stati gestiti" column is inconsistent with the shared api() helper
All api()-based panels get no-permission for free: DashboardEndpoints.cs:299 maps 401/403 to "Token non valido o accesso non autorizzato." (QualityPanel.cs calls api() 4 times; MemoryPanel goes through memCall -> api, MemoryPanel.cs:126). So Quality lacks no-permission in the table while Missions/Permissions list it. Conversely Memory lists "offline" but MemoryPanel.cs has no 401/403/offline branch (grep = 0): a failed fetch shows the browser error text via memSay (MemoryPanel.cs:174), not a dedicated offline state. The Limiti section admits the grep-based derivation, but the table still reads as fact.
Fix: add one line under the table, "no-permission e' comune a tutti i pannelli che usano api() (DashboardEndpoints.cs:299)", and drop "offline" from Memory (or add "no-permission" to Memory/Quality). This also sharpens G5: the shared helper covers only error + no-permission.

### B4 (low, blocking per brief) First 5 lines are not fully plain Italian for a non-technical owner
- Line 1: "RFC-008 §8" in the title. Line 3: "(/assistant)" URL path.
- Line 5: "l'API e' pronta", "registro interno". Line 6: "9 stati richiesti", "rollback disponibile" (English, technical).
Suggested wording: title "Le 17 schede del pannello: cosa c'e' e cosa manca"; line 5 "Per Modelli e Snapshot (punti di ripristino) la parte dietro le quinte e' pronta e manca solo la schermata; per Audit c'e' un registro interno ma nessuna schermata; per Competenze non c'e' ancora nulla."; line 6 "nessuna scheda mostra tutti i 9 stati previsti (in particolare 'salvato' e 'ripristino disponibile')". Keep technical names in the table.

## Optional (not blocking)
- O1 Top-5 is sensible and sized. G5 (common states kit, M) is a prerequisite for G1-G4 UIs and arguably should be first or flagged "do first"; G4 sized L is fair only if a new hash-chain verify endpoint is built (if /explain's ledger_verified is reused it is closer to M).
- O2 Audit evidence has no line number (C/Audit/AuditLedger.cs); add the class line for traceability.
- O3 Commit line cites a3593ab while the doc sits on a5ba2ff (docs only, code unchanged); add "codice invariato".

## Areas checked and found sound
Index row, no secrets/PII, row counts, RFC-008 §3.3/§7/§8 numbers (17 cards), lens names, PANEL-P* statuses, routes cited for Models/Snapshots/Missions/Approvals/Permissions/Policies/Tools/Voice/Traces/Graph/Nodes.

## Round 2 (head 11bd390, focused on B1-B4)
- B1 resolved: Quality is parziale with the missing `/eval/run`, `/eval/runs`, `/eval/promote` cited; counts 1/12/4 match the table (grep: 1 fatta, 12 parziale, 4 mancante) and the line-4 summary.
- B2 resolved: Audit note now names `ledger_verified` (ExplainEndpoints.cs:42, PerchePanel.cs:64) and the event history; Overview evidence adds DashboardEndpoints.cs:189,318-350 and AssistantApiHost.cs:405,418 (verified `/events/history` at 405). AuditLedger.cs:22 is the class declaration.
- B3 resolved: Memory drops "offline" and gains no-permission; Quality gains no-permission; a Nota under the table explains the shared `api()` (DashboardEndpoints.cs:299) and the grep-based derivation.
- B4 resolved: title and lines 3-6 are plain Italian (no RFC/API/URL/rollback wording).
- O1/O3 applied: G5 first with rationale, G4 size note, eval run/promote added to "Fuori dai 5". No new findings; diff touches only the audit doc.
