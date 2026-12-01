# P11 — "Always-local memory": memory system and panel view (design spec)

**Status:** **approved by the owner 2026-10-31** (was: spec, waiting for owner review). No code yet. **Date:** 2026-10-31. **Author:** Carlo (coordinator).
**Source draft:** design v2 of 2026-10-31 (Carlo, research-backed; 21 sources R1-R21, kept in the session draft, summarised in §2).
**Supersedes, once approved:** `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §5.3 (memory view), the P11 row
of its slice table and its §14 question 3. That file is not edited; it gets a dated pointer note when this spec is approved.
**Requirements covered:** `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` §4; `docs/REQUISITI_MATRICE.md` R04-1, R04-2, R04-3, R04-4,
R04-6, R04-7, R04-9 (no expiry); DEC-040 (confidential data only to local models).

## 1. Goal

The assistant's memory is **always local, always readable, never destroyed**:

- It works with Ryzhuk OS down, Ollama down and no network. Reads never call a model and never return 503.
- Every change is a version. Nothing is ever physically deleted: "forget" archives.
- Every recall can be explained ("why do I remember this") and every owner command is signed in the audit.
- External or model-derived text never becomes trusted without the owner.

## 2. Owner decisions applied (2026-10-31)

| # | Decision | Where it lands |
|---|---|---|
| D6 | "Dimentica" **does not delete**. It archives the record and hides it from recall. The record is kept forever and can be restored. **Never delete anything.** | §4.6, §4.7, §6, F1b. Every physical `DELETE` on memory rows is removed (§3.2). The "forget forever after 30 days" option of the draft is dropped. |
| D7 | Separate database file `memoria.db` (decision delegated to Carlo; chosen for backup, move to the Mac Studio and per-level encryption). | §4.1, F2 |

Both decisions are recorded as a DEC entry in `CHANGELOG-DECISIONS.md` when the first slice merges.

Still open (§9): import trust of Carlo's files, the `secret` level, when the Sleep runs.

## 3. What exists today (read on `origin/main` 41e3842d)

### 3.1 Two different memories

| | `/memory` (shared memory) | `/working-memory` (local memory) |
|---|---|---|
| Lives in | Ryzhuk OS via `RyzhukOsAdapterClient` | local SQLite `assistant.db`, `MemoryStore` (`src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810`), WAL |
| Endpoints | `src/Ryzhuk.Assistant.Api/Endpoints/MemoryEndpoints.cs:10-197` | `src/Ryzhuk.Assistant.Api/Endpoints/WorkingMemoryEndpoints.cs:9-212` |
| Behaviour | read and propose only; 503 when Ryzhuk OS does not answer; `PATCH` and `DELETE /memory/{id}` always 403 (`ReservedToOwner`, `MemoryEndpoints.cs:136-140`) | owner reads, creates, corrects, promotes, invalidates, deletes; history (MEMTEMP1); restorable snapshots (MEMFORGET1A); semantic search (Ollama `qwen3-embedding:0.6b`, deterministic hash fallback) |
| Kinds | Ryzhuk OS kinds | `decision`, `session_summary`, `preference` (class `regola` / `preferenza` / `ipotesi`) |
| Trust | ACL of the dedicated actor | `+untrusted` suffix in `Source`; promotion only by the owner (SEC1-S5) |

Errors in the 2026-10-29 spec §5.3, verified in code:
1. "Dimentica" goes through `DELETE /memory/{id}`, which by construction always answers 403 (`MemoryEndpoints.cs:137`).
2. The "memories used now" box reads a `memory.recall` event that does not exist: 0 hits in `src/`. Only `memory.created` exists (`MemoryService.cs:80`).
3. P11 depends on P6 only for "metadata, positions". The network view and memory share no data, so P11 depends only on P1.

The audit is already fit for purpose: HMAC-SHA256 chain plus Ed25519 receipts (`AuditLedger`, `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-609`), and it never contains memory text.

### 3.2 Physical deletes that violate D6 (all must go)

| Path | Today | Under D6 |
|---|---|---|
| `MemoryStore.Delete` (`MemoryStore.cs:347-378`), called by `MemoryService.Delete` (`MemoryService.cs:268`) and `DELETE /working-memory/{id}` (`WorkingMemoryEndpoints.cs:125`) | snapshot, then `DELETE` of item, history and embedding | `Archive`: state `archived`, nothing removed |
| `MemoryStore.ReplaceSummary` (`MemoryStore.cs:38-67`, `DELETE` at 50), called from `MemoryService.cs:445` | deletes the previous summary of the same conversation | new version of the same record; the old one stays in `mem_versions` |
| `MemoryStore.DeleteSummariesUpdatedBefore` (`MemoryStore.cs:503-520`), driven by `RetentionCenter` (`src/Ryzhuk.Assistant.Core/Retention/RetentionCenter.cs:407, 541-545`, setting `Memory.SummaryDays`) | deletes old summaries **and their kept snapshots** | retention moves memory records to `dormant`; it never deletes. `Memory.SummaryDays` keeps its name and now means "make dormant after N days" |
| `MemoryStore.RestoreSnapshot` (`MemoryStore.cs:409-486`, clear block at 446-449) | deletes the live row, history, embedding and the consumed snapshot row | restore writes a new version; the snapshot row is marked `consumed_at`, never removed |

Not a violation: the compensating `DELETE` of the history row in the correction rollback (`MemoryStore.cs:332`). It undoes a row written in the same transaction and never removes committed data. It stays, with a comment citing D6.

## 4. Design ("ledger memory", approach C of the draft)

Approaches considered: A "enriched list" (textbook, kept only as declared phase F1), B full temporal graph à la Graphiti/Neo4j
(rejected: an external service, an LLM on every write, larger poisoning surface), **C one local SQLite file, event-oriented and
bi-temporal (chosen)**. C needs no new dependency: `Microsoft.Data.Sqlite`, `NSec`, `ProtectedData` and `OllamaSharp` are already in the repo.

### 4.1 Always-available local core
- **File:** `memoria.db` in the data dir (D7), opened through `SqliteConnectionFactory` (`src/Ryzhuk.Assistant.Core/Storage/SqliteConnectionFactory.cs:5-35`), WAL.
- **Migration:** the tables now in `assistant.db` (`memory_items`, `memory_item_history`, `memory_snapshots`, `memory_embeddings`; schema version 1, `MemoryStore.cs:20`) are copied, never moved, with a versioned additive migration. The old tables stay read-only for one release, then are left in place and marked superseded. They are never dropped (D6).
- **Reads without models:** list, card, history, galaxy and text search (FTS5) never call a model or the network.
- **Semantic recall degrades in steps:** Ollama, then in-process ONNX, then the existing deterministic hash. The step used is always declared (`embedder`, `fell_back`).
- **Ryzhuk OS is optional, two separate directions:**
  - outbound: only proposals through the existing `/memory/propose` (the Curator decides), never level ≥ `confidential`;
  - inbound: a read-only local copy with `origin=ryzhuk-os`, trust "external curated";
  - Ryzhuk OS down: only a badge "Shared memory not updated since HH:MM". Local memory is unaffected and local reads answer 200.

### 4.2 Taxonomy: two axes plus an author label
- **Area** (constellation colour), mapping the 10 categories of PROGETTAZIONE §4 into 8 constellations:
  projects and work · the owner · experience (actions, errors, lessons) · knowledge · skills · people and agents · economy · security and PC.
  Colours are validated with the prototype's contrast tool.
- **Form** (cognitive kind, CoALA): `fact`, `event`, `lesson`, `procedure` (always owner-approved), `preference` (with class
  `regola` / `preferenza` / `ipotesi` as today), `decision`, `summary` (today `session_summary`), `reference`, `gap` (what I do not know yet).
- **Author:** `from-owner`, `from-assistant`, `external`.
- **Links** are first-class typed edges, not a category: `cites`, `about`, `derived_from`, `supersedes`, `contradicts`, `depends_on`, `example_of`.

### 4.3 Record model

```
MemoryRecord
  id                       ULID
  area, kind, preference_class
  text, detail             text cleaned with UntrustedText; reason / alternatives / resume point
  project                  scope; null = global
  origin                   owner | owner-chat | assistant | tool | import | sleep | ryzhuk-os
  origin_ref               chat:<id> | proposal:<id> | file:<path>@<sha256> | trace:<id>
  parents[]                derived_from edges (lineage)
  trust                    sealed > owner > derived > external
  taint                    max(taint of strong parents, taint of own origin)
  seal_receipt             Ed25519 receipt id of the owner's "Pin" act
  confidence               0..1 + short reason
  verification             unverified | verified(proof: commit/file/test) | refuted
  valid_from, valid_to     world time
  recorded_at, superseded_at   system time
  version, content_hash, prev_hash   version chain (mem_versions, append-only)
  access                   internal | personal | confidential | secret
  importance, strength, recall_count, last_recalled_at
  state                    active | dormant | in_conflict | archived
```

Tables: `mem_records`, `mem_versions` (append-only), `mem_links`, `mem_fts` (external-content FTS5, `unicode61 remove_diacritics 2`),
`mem_vectors` (float32 BLOB, 256 dims, one per model), `mem_conflicts`, `mem_proposals`, `mem_recalls` (ids and scores only, never text), `mem_layout`.

**Never-delete invariant (D6):** no code path issues `DELETE` or `DROP` against `memoria.db` tables. A record changes only by a
new version or a state change. A schema guard test proves it (§7).

**Access levels:** `confidential` enters only prompts of **local** models (DEC-040) and never sync. `secret` is §9 question 2.

### 4.4 Explained hybrid recall ("why I remember this")
1. **Hard filter before any score:** access level compatible with the target model; project; validity at `as_of` (default now);
   state `active` or `in_conflict`. `archived` and `dormant` never enter automatic recall.
2. **Four channels in parallel:** BM25 on FTS5; cosine on vectors (`TensorPrimitives`, brute force up to about 50,000 records);
   spreading activation 2 hops along edges from the top seeds (light Personalized PageRank); always-included rules (current behaviour).
3. **Fusion:** RRF (k = 60), then priors: recency × strength (Ebbinghaus), importance, trust, confidence; MMR against repetition.
4. **Packing** in the `PromptMaxChars` budget, rules first as today. Tainted memories go to the separate "unverified data" block
   (`MemoryService.SplitUnverified`, `MemoryService.cs:597-602`). Conflicting memories go out **as a pair**, with the instruction to ask or abstain.
5. **New event `memory.recall`:** one record per recall with trace id, the chosen ids and the "why" of each (BM25 rank, vector rank,
   graph path, priors, rule flag, `embedder`). No text.
6. **Memory citations:** the prompt asks the model to cite `[m:<id>]`. Only cited memories gain strength. A cited id that was not in
   the context is logged as an anomaly.

### 4.5 The Sleep: consolidation, contradictions, staleness
Runs only with the machine idle, free RAM above the owner threshold (`gate_idle` from 5 GB) and a local model present; a nightly budget; never on an API model (DEC-040).
Tasks: duplicates (cosine > 0.92, same area) → "Merge" proposal; contradictions in two stages (symbolic rules first, local model as
judge only on candidate pairs) → a **Conflict object**, both records stay; implicit staleness → "No longer true" proposal; reflection
→ `lesson` / `procedure` proposals as `ipotesi`; strength decay → long-unused unsealed `ipotesi` become `dormant` (still searchable, never deleted); stable layout positions.
**Output:** only rows in `mem_proposals`, which the owner accepts or rejects one by one (each choice signed). A proposal inherits its parents' taint. The Sleep never writes `mem_records`.

### 4.6 Owner commands (each one a signed audit record: ids and hashes, never text)

| Command | Effect |
|---|---|
| **Correct** | New version; the old one stays in history. |
| **Pin** | Seal: importance 1, never dormant, `seal_receipt`. On a tainted record it is today's `promote` and clears that record's taint, not its descendants'. |
| **No longer true** | `valid_to` = now (today's `invalidate`). |
| **Forget** (D6) | Confirmation, then state `archived`. The record, its versions, links and vectors all stay. It leaves recall, the default galaxy and default search immediately. |
| **Restore** | From the Archive view: state back to the previous one, as a new version. |
| **Merge / Resolve** | From a proposal or a conflict. Merge links both records with `supersedes`; neither is deleted. Resolve sets `valid_to` on the losing record. |

### 4.7 Panel view (§5.3 v2)
**Kept from §5.3:** 2D canvas galaxy with perspective projection, rings and axes, two-column labels with elbow leaders, radius =
importance, opacity = recency (min 40%), links and amber dashed bridges, "Current thought", birth ring, rotation, search dimming to 12%,
chips, keyboard column, card, Correct · Pin · Forget, clustering above 2,000 memories.
**Removed:** the P6 dependency; the `/memory` source (now `/memories`); `memory.recall` as an existing event (MEMRECALL1 creates it).
**Added:**
1. Stable semantic positions (anchored PCA computed by the Sleep) inside each area's constellation.
2. Lenses: by area / by form / from the owner / trust (dashed halo = tainted, filled star = sealed; no red/green status colours).
3. Double stars for conflicts; click opens "Resolve".
4. Memory time machine: an `as_of` slider (bi-temporal), independent of the network one.
5. "Why" pane: contribution bars and the graph path drawn as a trail; distinguishes "brought into context" from "cited".
6. "Sleep proposals" tray with counter.
7. Extended card: provenance (clickable), trust and taint chain, confidence, verification and proof, validity, versions, usage, links, conflicts.
8. **Archive** view (D6): archived records, owner only, with Restore. Archived records never appear elsewhere.
9. Status header: "Local memory: N · semantic search: Ollama / ONNX / text only · last Sleep · shared memory: up to date / unreachable". Never an empty galaxy without an explanation.
10. Accessible fallback: with `prefers-reduced-motion` or a weak device the filtered list is the primary view, and it is always the keyboard source of truth.
All text is rendered with `textContent` only.

### 4.8 API routes
All routes require the owner bearer and owner origin (`ApiHelpers.TryParseOrigin`, `src/Ryzhuk.Assistant.Api/ApiHelpers.cs:62-72`);
any other origin gets 403 and changes nothing. `/memories` is the local memory; `/memory` stays the Ryzhuk OS shared memory, unchanged.

```
GET  /memories?area=&kind=&author=&state=&as_of=&project=&limit=&cursor=   list (never a model)
GET  /memories/status            counters, embedder step, last Sleep, sync state, chain integrity
GET  /memories/{id}              record + links + conflicts + usage
GET  /memories/{id}/versions     bi-temporal history
GET  /memories/search?q=&mode=hybrid|text&as_of=   results + "why"
GET  /memories/galaxy?lod=       positions, areas, counts, edges (no text beyond the preview)
GET  /memories/archive           archived records (owner)
GET  /memories/recalls?since=    GET /memories/events (SSE: birth, recall, change, proposal)
POST /memories                   create          PATCH /memories/{id}             Correct
POST /memories/{id}/seal         Pin             POST  /memories/{id}/invalidate  No longer true
POST /memories/{id}/archive      Forget (header X-Confirm-Id = id)
POST /memories/{id}/restore      Restore
POST /memories/conflicts/{id}/resolve    GET /memories/proposals    POST /memories/proposals/{id}/accept|reject
POST /memories/import/carlo?apply=false  plan (dry run); apply=true applies    GET /memories/import/{runId}
```

There is **no DELETE route** on `/memories`. `DELETE /working-memory/{id}` stays for one release as a compatible façade that archives
(same response shape, `archived: true` added), then is declared superseded. The rest of `/working-memory/*` maps onto the same store.

## 5. Data flow
1. Chat turn → `MemoryService` builds the context: hard filter → 4 channels → RRF → packing → `memory.recall` event.
2. Model answer → cited `[m:id]` → strength update. Usage counters (`strength`, `recall_count`, `last_recalled_at`) are not content: they are updated in place in batches and do not create a version; `mem_recalls` keeps the full usage trail.
3. Owner command (panel) → endpoint → `MemoryService` → new version or state change in one transaction → audit record with receipt → SSE event.
4. Idle machine → Sleep → `mem_proposals` → owner tray → accept/reject → signed act → version.
5. Import of Carlo's files → dry-run plan → apply → records as `derived` / `ipotesi` until the owner confirms.

## 6. Errors and security

**Poisoning:** no trusted write without the owner; inherited taint along `derived_from`; tainted text enters prompts only as data in
the separate block; the Sleep never promotes; **lineage gate** (F6): a G2+ action whose plan cites tainted memories requires owner approval (`ControlPlaneGate`, `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs:68-175`).
**Integrity:** hash chain of `mem_versions`, checked at startup and by `/memories/status`. A broken chain puts memory in read-only
mode with a panel warning (fail-closed); writes answer 423. No automatic "repair" writes.
**Confidentiality:** the access filter runs before scoring, so a `confidential` record never reaches an API-model prompt, not even as a candidate. Audit and events never contain text.
**Never delete (D6):** archive is the only "forget". The guard test of §7 fails any `DELETE`/`DROP` on memory tables.

| Failure | Behaviour |
|---|---|
| Ryzhuk OS unreachable | All local reads 200; badge on shared memory. |
| Ollama down | ONNX, then hash; full text search; `fell_back` declared. |
| No local model | The Sleep does not start and says why; no invented proposals. |
| `memoria.db` locked or corrupt | Reads from the last backup marked "copy of dd/mm hh:mm"; writes refused with an Italian message. |
| Malformed import file | Reported as "skipped: reason"; the rest proceeds; one transaction per file. |
| Low RAM during the Sleep | Stops between tasks; each proposal is atomic. |

## 7. Testing
- Tests first in every slice; mutation check (the new test fails against the old code).
- **Always-local:** an adapter that always fails → `GET /memories` and `/memories/status` answer 200 with local data, never 503.
- **No model on reads:** a spy embedder counts 0 calls for `mode=text`, list, card, galaxy.
- **Never delete:** (a) a source scan test fails if any statement in the memory store contains `DELETE FROM` or `DROP` against memory
  tables (allow-list: only the compensating rollback of `MemoryStore.cs:332`, by exact text); (b) Forget, retention, summary replacement
  and restore all keep the row count of `mem_records` and `mem_versions` non-decreasing.
- **Archive hides:** an archived record never appears in recall, default list, default search or galaxy; it appears in `/memories/archive`; Restore brings it back.
- **Owner only:** the same 403 test for every `/memories` route from a non-owner origin, with nothing changed.
- **Recall quality:** an Italian fixture (≥ 40 questions, the 5 LongMemEval abilities); recall@5 ≥ the current cosine-only baseline, recorded in the test.
- **Confidential:** two targets (local vs API model) → the confidential record is only in the local prompt.
- Area rules: `.claude/rules/` and `scripts/verify.ps1`. Classes touching real SQLite files or Kestrel are tagged `Slow`.

## 8. Phases (one slice = one task, tests first)

| Phase | Slice | Acceptance (summary) | Depends on |
|---|---|---|---|
| F1 | **MEMLOCAL1** (declared simple phase = approach A on the existing store) | `/memories` + `/memories/status` 200 with Ryzhuk OS down; `area` and `kind` columns via migration v2 (`decision`→`decision`, `preference`→`preference`, `session_summary`→`summary`); FTS5 ("perche" finds "perché"); panel galaxy reads `/memories`; P11 depends on P1 only; owner-only 403 on every route | P1 |
| F1b | **MEMARCH1** (D6, security path) | every row of §3.2 converted: Forget = archive, `ReplaceSummary` = new version, retention = dormant, restore marks the snapshot consumed; never-delete guard test; Archive view + Restore; `DELETE /working-memory/{id}` archives | MEMLOCAL1 |
| F2 | **MEMPROV1** | `memoria.db` (D7) with copy migration, old tables untouched; full record (provenance, trust, taint, bi-temporal, version, access); append-only `mem_versions` hash chain, tamper → 423; signed commands with Ed25519 receipt, no text in audit; confidential never in API prompts | MEMARCH1 |
| F3 | **MEMRECALL1** | RRF over 4 channels, fixture recall@5 ≥ baseline; `memory.recall` event; conflicting pairs; `[m:id]` citations; "Why" pane | MEMPROV1 |
| F4 | **MEMIMPORT1** | dry run on a temp copy of Carlo's memory: plan with the 23 files + CRESCITA lines, writes nothing; idempotent by sha256; `[[link]]` → `cites` edges, dangling ones reported; text cleaned; nothing sealed or `regola` before owner confirmation | MEMPROV1 |
| F5 | **MEMSLEEP1** | starts only idle + RAM + local model, else logs why; a fixture contradiction → Conflict object, both active; zero changes to `mem_records` after a Sleep; proposals keep taint; tray, double stars, stable positions | MEMRECALL1 |
| F6 | **MEMGATE1** | lineage gate on G2+ via `ControlPlaneGate`; `as_of` correct with a retroactive correction; Ryzhuk OS copy read-only; nothing confidential in `/memory/propose`; sqlite-vec benchmark behind a flag only above a measured threshold | MEMSLEEP1 |

MEMARCH1 and MEMPROV1 touch audit and owner-only routes: security reviewer (`revisore-sicurezza`) per `scripts/pick-reviewer.ps1`.

## 9. Open questions for the owner (with Carlo's default if not answered)
1. **Import trust of Carlo's files:** confirm `user` and `feedback` in bulk with one signed act, the rest item by item? *Default: yes.*
2. **`secret` level** (DPAPI-encrypted at rest, never in any prompt, panel only): needed? *Default: not before F2; the field exists, the level is rejected until decided.*
3. **Sleep schedule:** only at night or at every long pause? *Default: night only in F5, measured, then widened.*

## 10. Relation with MEMFORGET1 (`docs/ROADMAP.json`)
MEMFORGET1 asked for owner-authenticated `PATCH`/`DELETE /memory/{id}` on Ryzhuk OS with a snapshot first, and is blocked on a Ryzhuk OS
delete/patch contract (RFC-009 §3.2). Under D6 it changes meaning:
- the owner's "Forget" is served by the **local** store (`POST /memories/{id}/archive`); it no longer needs Ryzhuk OS at all;
- the Ryzhuk OS contract to ask for is **archive/patch, not delete**: `PATCH` (correct) and `archive` (hide from recall, kept). The assistant never asks Ryzhuk OS to delete;
- `PATCH`/`DELETE /memory/{id}` in `MemoryEndpoints.cs:136-137` stay 403 until that contract exists. MEMFORGET1 is re-scoped as "MEMFORGET1: shared-memory archive/patch, needs RFC-009 contract" and is not on P11's critical path.

## 11. Out of scope
- Graph database, Python services, an LLM on every write (approach B).
- sqlite-vec and Semantic Kernel connectors before the F6 benchmark.
- GPU rendering (cosmos.gl) before 20,000 points.
- Any physical deletion, cryptographic erase or "forget forever" (D6).
- Changes to the Ryzhuk OS shared memory beyond the read-only copy and the existing propose route.

## History

- 2026-10-31 14:40 · Carlo · created · commit 5ace8f39
- 2026-10-31 · owner · approval · no separate commit
- 2026-10-31 · Carlo · unified memory document in preparation: `2026-10-31-memoria-unica-design.md` · no commit yet
