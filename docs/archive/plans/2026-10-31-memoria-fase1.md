# P11 Memory — Phase 1 (MEMLOCAL1 + MEMARCH1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the local working memory always readable without Ryzhuk OS or a model (`/memories` read routes, FTS5 text search, a first galaxy in the panel) and make it physically undeletable: "Dimentica" archives, summaries get new versions, retention makes records dormant, restore never removes rows (owner decision D6).

**Architecture:** Phase 1 is the spec's declared simple phase A on the existing `assistant.db` store (`MemoryStore`, schema v1). An additive migration v2 adds `area`, `form`, `state`, `prior_state` to `memory_items`, `consumed_at` to `memory_snapshots`, `reverted_at` to `memory_item_history`, and an FTS5 table `memory_fts` keyed on an `id UNINDEXED` column (never on the implicit rowid, which `VACUUM` may renumber) kept in sync by triggers. The new owner-only `/memories` routes sit beside `/working-memory` and read the same store through `MemoryService`. MEMARCH1 converts every physical `DELETE` of spec §3.2 (plus the embedding/orphan prunes and the trust-revert history delete found during planning) into state changes, guarded twice: a source-scan test and, once the last delete is gone, `BEFORE DELETE ... RAISE(ABORT,'D6')` triggers in the database (schema v3). `memoria.db`, `mem_versions` and the full record model are F2 (MEMPROV1), not this plan.

**Tech Stack:** .NET 10 / C#, ASP.NET Core minimal APIs, `Microsoft.Data.Sqlite` (bundled e_sqlite3 with FTS5), xUnit (`tests/Ryzhuk.Assistant.Tests`), panel HTML/JS in C# raw strings.

**Spec:** `docs/superpowers/specs/2026-10-31-memoria-design.md` (approved by the owner 2026-10-31). Sections used: §3.2, §4.1, §4.2, §4.4 step 1, §4.6, §4.7 items 8-10, §4.8, §6, §7, §8 rows F1 and F1b.

---

## Global Constraints

Copied from the spec; every task obeys all of them.

- **D6, never delete:** "'Dimentica' **does not delete**. It archives the record and hides it from recall. The record is kept forever and can be restored. **Never delete anything.**" No code path issues `DELETE`, `DROP`, `REPLACE` or an FTS `'delete'`/`'delete-all'` command against memory tables, and no code deletes or moves the database file or its `-wal`/`-shm`. There is **no permanent allow-list**: the compensating trust rollback that today deletes a committed history row (`RevertTrustChange`, `MemoryStore.cs:300-341`, the `DELETE` at :332) becomes a mark (`memory_item_history.reverted_at`) in MEMARCH1A1. At the end of MEMARCH1T the allow-list is empty and the database triggers reject any `DELETE` on `memory_items`, `memory_item_history`, `memory_snapshots`, `memory_embeddings`, and, on every `MemoryStore` connection (`PRAGMA recursive_triggers=ON`), the implicit delete of a `REPLACE` conflict too.
- **No DELETE route on `/memories`.** Forget is `POST /memories/{id}/archive` with the header `X-Confirm-Id` = id. Restore is `POST /memories/{id}/restore`. The archive list is `GET /memories/archive`.
- `DELETE /working-memory/{id}` "stays for one release as a compatible façade that archives (same response shape, `archived: true` added)".
- `/memory` (Ryzhuk OS shared memory, `MemoryEndpoints.cs`) is **unchanged**. `PATCH`/`DELETE /memory/{id}` stay 403.
- **Owner only:** every `/memories` route requires the owner bearer and owner origin (`ApiHelpers.TryParseOrigin`, `ApiHelpers.cs:62-72`). "Any other origin gets 403 and changes nothing." Every deny is audited.
- **Reads never call a model or the network** (list, card, history/versions, galaxy, text search). Reads never return 503, and they answer 200 with Ryzhuk OS down.
- Semantic search declares the step it used (`embedder`, `fell_back`).
- **FTS5** table keyed on `id UNINDEXED` (own content, no `content_rowid`) with tokenizer `unicode61 remove_diacritics 2`: "perche" finds "perché", and a `VACUUM` (`BackupService.cs:312-315` runs one on the backup copy, which can later be restored) cannot misalign it.
- **Kind mapping (migration v2):** `decision`→`decision`, `preference`→`preference`, `session_summary`→`summary`.
- `archived` and `dormant` never enter automatic recall (prompt context). `archived` never appears in list, default search or galaxy, only in `/memories/archive`. `dormant` is still searchable and listable with `state=dormant`.
- **Audit and events never contain memory text** or the search query, not even its hash (a hash of a short query is dictionary-reversible): ids, kinds, states, lengths and counts only, like `SearchAsync`.
- Panel: all text through `textContent`/`createElement` only. No `innerHTML`, no inline handlers, no browser dialogs. CSS scoped under `#memory`.
- Code, identifiers, namespaces, comments and commits are English and use `Ryzhuk.Assistant` (never "Carlo"). UI text is Italian.
- Schema changes are additive, versioned in `memory_schema`, and run in one IMMEDIATE transaction that re-reads the version (`.claude/rules/sqlite-store.md`).
- Classes touching real SQLite files or Kestrel carry `[Trait("Category","Slow")]`.
- Every new test is red first: the mutation check runs it against the old code.
- Verify only through `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"` (after `-Stage build`). Never run raw `dotnet`.
- Each task ≈ 1 h cloud run, ≤ 450 diff lines. Tasks touching `src/Ryzhuk.Assistant.Api/Endpoints/` are `Tipo=sicurezza` (`docs/process/SECURITY-PATHS.txt`, security-dirs `Endpoints`). Every MEMARCH1 task, the panel one (MEMARCH1E) included, is `Tipo=sicurezza` per spec §8.
- **Batch rule:** MEMARCH1A2, MEMARCH1B and MEMARCH1C land on `main` in one batch (1B and 1C branch from the 1A2 branch; the three merge together). If the batch is split anyway, the interim guards of MEMARCH1A2 keep archived rows from being hard-deleted on `main`.
- **Rename, no forwarder:** `MemoryService.Delete` becomes `MemoryService.Archive` and `MemoryStore.Delete` becomes `MemoryStore.Archive` (MEMARCH1A2). There is no `Delete` forwarder: a method named `Delete` that archives would lie to every future caller. Every call site is listed in MEMARCH1A2.
- Existing tests are changed only where a task says `[modifica-test]` and lists the exact assertions.

## Review Focus

These are failure modes the acceptance tests do not obviously catch. Each line names the test added to the task that owns it.

1. **A read path that skips the new state filter.** `Update`, `Promote`, `Invalidate`, `History`, `LatestSummary`, the prompt `Compose` path and the ranker input could each touch an archived record. Test: `ArchivedRecord_EveryServiceOperation_NotFoundAndAudited` (a theory over every public `MemoryService` operation) → **MEMARCH1A2**.
2. **FTS index drift.** The triggers fire on `INSERT`/`UPDATE` of `memory_items`, but a write path that bypasses them, a restore that rewrites text, or a `VACUUM` that renumbers rowids could leave old text findable or point a hit at the wrong record. Tests: `Fts_AfterVacuum_SearchStillMapsToTheRightId` → **MEMLOCAL1A**; `TextSearch_AfterCorrection_FindsOnlyNewText` → **MEMLOCAL1C1**; full version `TextSearch_AfterCorrectionSummaryReplacementAndRestore_FindsOnlyCurrentText` → **MEMARCH1D** (it needs `/memories/search` from 1C1, summary versioning from ARCH1B and restore from ARCH1C).
3. **FTS5 query syntax reaching SQLite.** Inputs such as `"`, `*`, `NEAR(`, `-x`, `OR`, a NUL or a 5 000-character q must never give 500. Test: `TextSearch_HostileQuery_NeverServerError` → **MEMLOCAL1C1**.
4. **Migration v2 on a populated v1 database under concurrent open.** Expectations: version migrated once, FTS backfilled for existing rows, `memory_schema` still one row. Test: `MigrationV2_TwoStoresOpenV1DatabaseAtOnce_MigrateOnceAndBackfillFts` → **MEMLOCAL1A**.
5. **Memory text or query leaking into audit or deny bodies** on the new routes. Test: `MemoriesRoutes_SentinelTextAndQuery_NeverInAuditOrDenyBody` → **MEMLOCAL1C1** (read routes and text search), extended by **MEMLOCAL1C2** (hybrid, galaxy) and **MEMARCH1D** (archive, restore).
6. **A delete that the source scan cannot see** (SQL built at run time, a new store in another folder, a raw connection in a test helper). Tests: `RawDelete_OnEveryMemoryTable_AbortsWithD6`, `RawReplace_OnMemoryTables_AbortsWithD6` (database triggers, schema v3, recursive triggers) → **MEMARCH1T**.

## Task DAG

| ID | Title | Tipo | DependsOn | Starts |
|---|---|---|---|---|
| MEMDOC1 | Supersede notes, roadmap rows, DEC for D6/D7 | docs | none | immediately |
| MEMLOCAL1A | Migration v2: area, form, state, reverted_at, id-keyed FTS5 | code | none | immediately |
| MEMLOCAL1B1 | `/memories` list + status (owner-only, always-local) | sicurezza | MEMLOCAL1A | after 1A |
| MEMARCH1A1 | Never-delete source guard + trust revert marks instead of deleting + embedding upsert | sicurezza | MEMLOCAL1A | after 1A, parallel with 1B1 |
| MEMLOCAL1B2 | `/memories/{id}` card + `/memories/{id}/versions` | sicurezza | MEMLOCAL1B1 | after 1B1 |
| MEMARCH1A2 | Forget = archive + façade + interim guards + renames | sicurezza | MEMARCH1A1 | after ARCH1A1, parallel with 1B2 |
| MEMLOCAL1C1 | `/memories/search` text mode (FTS5) | sicurezza | MEMLOCAL1B2 | after 1B2 |
| MEMARCH1B | Summary = new version, retention = dormant | sicurezza | MEMARCH1A2 | after ARCH1A2 (same batch) |
| MEMARCH1C | Snapshot restore without deletes (`consumed_at`) + restore from archive | sicurezza | MEMARCH1A2 | after ARCH1A2, parallel with ARCH1B (same batch) |
| MEMLOCAL1C2 | `/memories/search?mode=hybrid` + `/memories/galaxy` | sicurezza | MEMLOCAL1C1 | after 1C1 |
| MEMLOCAL1D | Panel galaxy on `/memories` | code | MEMLOCAL1C2, PANEL-P1 | after 1C2 and PANEL-P1 |
| MEMARCH1T | Schema v3 D6 delete triggers + `recursive_triggers` on memory connections + empty allow-list | sicurezza | MEMARCH1B, MEMARCH1C | after ARCH1B + ARCH1C, parallel with 1C2 |
| MEMARCH1D | `/memories/{id}/archive`, `/restore`, `/memories/archive` | sicurezza | MEMLOCAL1C2, MEMARCH1B, MEMARCH1C | after 1C2 + ARCH1B + ARCH1C, parallel with ARCH1T |
| MEMARCH1E | Panel Archive view + Restore, "Dimentica" archives | sicurezza | MEMARCH1D, MEMLOCAL1D | last |

Rounds: R1 1A · R2 1B1, ARCH1A1 · R3 1B2, ARCH1A2 · R4 1C1, ARCH1B, ARCH1C · R5 1C2, ARCH1T · R6 ARCH1D, 1D · R7 ARCH1E. Critical path: MEMLOCAL1A → 1B1 → 1B2 → 1C1 → 1C2 → MEMARCH1D → MEMARCH1E (7 serial rounds), plus the wait for PANEL-P1 on the panel branch. `MemoriesEndpoints.cs` and `MemoriesEndpointsTests.cs` are edited by 1B1 → 1B2 → 1C1 → 1C2 → ARCH1D strictly in sequence, so no two parallel tasks touch them. ARCH1T and ARCH1D (or 1C2) both edit `MemoryStore.cs` but in different regions (`Open`/`Migrate`/`SchemaVersion` against the query methods), so they merge without conflict.

---

## Task 1: MEMDOC1 — supersede notes, roadmap rows, decision record

**Cloud:** ID=MEMDOC1, Tipo=docs, DependsOn=none

**Files:**
- Modify: `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` (add a dated pointer note at the top of §5.3, under the P11 row of the slice table (line ~463) and under §14 question 3 (line ~488). Do not edit the existing text.)
- Modify: `docs/superpowers/specs/2026-10-31-memoria-design.md` line 3. `Status:` becomes `approved by the owner 2026-10-31`.
- Modify: `docs/ROADMAP.json`:
  - `PANEL-P11` dependency becomes `PANEL-P1` plus `MEMLOCAL1`;
  - add entries `MEMLOCAL1` and `MEMARCH1` (status `todo`);
  - re-scope `MEMFORGET1` per spec §10, with title "shared-memory archive/patch, needs RFC-009 contract".
- Modify: `CHANGELOG-DECISIONS.md`: one DEC entry with D6 and D7 verbatim from spec §2, dated 2026-10-31, owner-approved.
- Modify: `docs/DOCUMENTATION_INDEX.md`: add the memory spec and this plan.

**Interfaces:**
- Consumes: spec §2, §8, §10.
- Produces: roadmap ids `MEMLOCAL1`, `MEMARCH1` that `scripts/status.ps1` can show.

- [ ] **Step 1: Read the exact insertion points**

  Run: `powershell -NoProfile -File scripts/check-docs.ps1`, then grep:
  - `"PANEL-P11"` and `"MEMFORGET1"` in `docs/ROADMAP.json`;
  - `| P11 |` and `§5.3` in the 2026-10-29 spec;
  - the last `DEC-0` id in `CHANGELOG-DECISIONS.md` (the next free id is yours).

- [ ] **Step 2: Write the pointer notes** (text to insert, Italian, one line each)

  ```markdown
  > **Nota 2026-10-31:** superata da `docs/superpowers/specs/2026-10-31-memoria-design.md` (§4.7 vista memoria, §8 fasi; P11 dipende solo da P1). Testo sotto lasciato invariato.
  ```

- [ ] **Step 3: Roadmap and DEC edits** as listed under Files. Keep the JSON valid: `python -I -c "import json;json.load(open('docs/ROADMAP.json',encoding='utf-8'))"`.

- [ ] **Step 4: Verify**

  Run: `powershell -NoProfile -File scripts/check-docs.ps1` and `powershell -NoProfile -File scripts/status.ps1`.
  Expected: no errors, and `MEMLOCAL1`, `MEMARCH1` are listed.

- [ ] **Step 5: Commit** — `docs: supersede panel §5.3 memory view, add MEMLOCAL1/MEMARCH1, record D6/D7`

---

## Task 2: MEMLOCAL1A — migration v2: area, form, state, FTS5

**Cloud:** ID=MEMLOCAL1A, Tipo=code, DependsOn=none

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `SchemaVersion` at :20;
  - `Select` at :18;
  - `Valid` at :19;
  - `AddInsert`, `Read`;
  - `Migrate` at :767-807;
  - `EnsureSchema` at :719-758.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs`:
  - `MemoryItem` at :53-64 gains three optional trailing parameters;
  - add `MemoryAreas`, `MemoryForms`, `MemoryStates` next to `MemoryKinds` (:4).
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemorySchemaV2Tests.cs` (`[Trait("Category","Slow")]`, real SQLite).
- Modify `[modifica-test]`: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryTemporalTests.cs:77-78`. In the v1-migration test, `Assert.Equal(1, reader.GetInt32(1))` becomes `Assert.Equal(2, reader.GetInt32(1))`. The `COUNT(*) == 1` assertion stays unchanged.

**Interfaces:**
- Consumes: nothing new.
- Produces:
  - `public static class MemoryAreas { Projects="projects"; Owner="owner"; Experience="experience"; Knowledge="knowledge"; Skills="skills"; People="people"; Economy="economy"; Security="security"; IReadOnlyList<string> All; string DefaultFor(string kind) }`
  - `public static class MemoryForms { Fact, Event, Lesson, Procedure, Preference, Decision, Summary, Reference, Gap (lowercase slugs); string FromKind(string kind) }`. `FromKind` maps `session_summary`→`summary`, `decision`→`decision`, `preference`→`preference`.
  - `public static class MemoryStates { Active="active"; Dormant="dormant"; InConflict="in_conflict"; Archived="archived" }`
  - `MemoryItem(..., string? ValidFrom = null, string? InvalidatedAt = null, string? Area = null, string? Form = null, string? State = null)`. Null on insert means: area = `MemoryAreas.DefaultFor(kind)`, form = `MemoryForms.FromKind(kind)`, state = `active`.
  - `MemoryStore.Valid` now reads `invalidated_at IS NULL AND state = 'active'`. Every existing reader (List, Get, LatestSummary, ranker input) therefore sees active records only, with no caller change.
  - `MemoryStore.NotArchived` (`" state <> 'archived'"`): the `includeInvalidated: true` paths (`Get`, `ReadItem`) return **every non-archived row**: active or dormant, invalidated or not. This is what the card (MEMLOCAL1B2) needs to show a dormant record.
  - Schema v2 columns: `memory_items.area TEXT`, `memory_items.form TEXT`, `memory_items.state TEXT NOT NULL DEFAULT 'active'`, `memory_items.prior_state TEXT`, `memory_snapshots.consumed_at TEXT`, `memory_item_history.reverted_at TEXT` (used by MEMARCH1A1).
  - Table `memory_fts` (FTS5, own content, columns `id UNINDEXED, text, reason`, `tokenize='unicode61 remove_diacritics 2'`) and triggers `memory_items_fts_ai`, `memory_items_fts_au`. Searches join `memory_items m ON m.id = memory_fts.id`, never on rowid.
  - `MemoryStore.EnsureFtsComplete(SqliteConnection)` (private, run on every open after the migration): `INSERT INTO memory_fts(id, text, reason) SELECT id, text, reason FROM memory_items WHERE id NOT IN (SELECT id FROM memory_fts)`. A no-op on a healthy DB; it repairs a DB restored from an older backup.

**Declared choices:**
- **Column name `form`.** `memory_items.kind` already holds the legacy kind (`session_summary`) and every `/working-memory` path depends on it. The CoALA kind therefore lives in a new column `form`, and `/memories` exposes it as JSON `kind`. The legacy `kind` is never rewritten.
- **Default areas for existing rows.** `preference`→`owner`; `decision` and `session_summary`→`projects`. The owner can re-classify later (F2 Correct).
- **`memory_schema` stays one row, and nothing is deleted.** The v1 step's `DELETE FROM memory_schema; INSERT ... (1)` becomes `INSERT INTO memory_schema (version) SELECT 0 WHERE NOT EXISTS (SELECT 1 FROM memory_schema); UPDATE memory_schema SET version = 1;`. The v2 step ends with `UPDATE memory_schema SET version = 2;`. This removes the schema `DELETE`, so the guard of MEMARCH1A1 never needs a schema entry.
- **FTS keyed on `id`, not on rowid.** `memory_items` has a TEXT primary key, so its rowid is implicit and `VACUUM` may renumber it; an external-content FTS on `content_rowid='rowid'` would then return the wrong record (the backup path runs `VACUUM` at `BackupService.cs:312-315`, and that copy can be restored). The own-content table stores the text twice; at phase-1 sizes (thousands of rows) that is cheap, and `memoria.db` in F2 redesigns it.
- **No FTS delete trigger, no FTS `'delete'` command.** Rows are never deleted (D6). The insert trigger is an upsert (`UPDATE ... WHERE id = new.id`, then `INSERT ... WHERE new.id NOT IN (SELECT id FROM memory_fts)`), so a row hard-deleted by the pre-D6 code and re-inserted by a snapshot restore (the interim before MEMARCH1C) never gets a second FTS row. A hard-deleted row leaves an FTS row that no search returns (the join on `memory_items.id` drops it). The update trigger is an `UPDATE memory_fts`, so the never-delete guard has nothing to allow-list here. SQLite cannot put triggers on a virtual table, so an FTS `'delete'` command or a `DELETE FROM memory_fts` is blocked by the source scan only; that is harmless because `memory_fts` holds no original data and `EnsureFtsComplete` re-adds missing rows on every open. An `UNINDEXED` equality is a scan of the FTS table per insert: O(n) at phase-1 sizes, declared.

- [ ] **Step 1: Write the failing tests** in `MemorySchemaV2Tests.cs`

  ```csharp
  using Microsoft.Data.Sqlite;
  using Ryzhuk.Assistant.Core.Memory;
  using Ryzhuk.Assistant.Core.Storage;

  namespace Ryzhuk.Assistant.Tests.Memory;

  /// <summary>MEMLOCAL1A: schema v2 (area, form, state, snapshot consumed_at, FTS5 with diacritics folding).</summary>
  [Trait("Category", "Slow")]
  public sealed class MemorySchemaV2Tests : IDisposable
  {
      private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mem-v2-" + Guid.NewGuid().ToString("n"));
      public MemorySchemaV2Tests() => Directory.CreateDirectory(_root);
      public void Dispose() => TestDirectories.DeleteRecursive(_root);

      [Fact] public void MigrationV2_FromV1Rows_MapsKindToFormAndDefaultsAreaAndState() { /* create a v1 DB by hand (copy the
         v1 DDL of MemoryTemporalTests' v0 fixture plus the v1 migration), insert one decision, one session_summary, one preference;
         open new MemoryStore(paths); assert Form = decision/summary/preference, Area = projects/projects/owner, State = active,
         MAX(version) = 2 and COUNT(*) = 1 in memory_schema; PRAGMA table_info(memory_item_history) lists reverted_at */ }

      [Fact] public void MigrationV2_TwoStoresOpenV1DatabaseAtOnce_MigrateOnceAndBackfillFts() { /* Review Focus 4: v1 DB with
         3 rows; Parallel.For(0, 2, _ => new MemoryStore(paths)); assert memory_schema has 1 row with version 2 and
         SELECT COUNT(*) FROM memory_fts = 3 */ }

      [Fact] public void Fts_FoldsDiacritics_PercheFindsPerche() { /* insert "Scelto SQLite perché è locale"; raw query
         SELECT id FROM memory_fts WHERE memory_fts MATCH '"perche"' returns exactly the inserted id */ }

      [Fact] public void Fts_AfterTextUpdate_OldTextNotFound_NewTextFound() { /* Update(id, "testo nuovo", ...) then MATCH
         '"vecchio"' -> 0 rows, '"nuovo"' -> 1 row with that id */ }

      [Fact] public void Fts_AfterVacuum_SearchStillMapsToTheRightId() { /* Review Focus 2: insert 5 rows with distinct words,
         raw-delete 2 of them (pre-D6 DB, no triggers yet) to leave rowid gaps, run "VACUUM;" on a raw connection, reopen the
         store; for each remaining word, SELECT m.id FROM memory_fts JOIN memory_items m ON m.id = memory_fts.id
         WHERE memory_fts MATCH '"<word>"' returns exactly the id that holds that word */ }

      [Fact] public void Fts_ReinsertSameId_NoDuplicateFtsRow() { /* insert id X "uno"; raw DELETE FROM memory_items WHERE id=X
         (models the pre-D6 restore); Insert(X with text "due"); SELECT COUNT(*) FROM memory_fts WHERE id = X == 1 and
         MATCH '"uno"' joined on memory_items gives 0 rows */ }

      [Fact] public void Fts_OpenRepairsMissingRows() { /* v2 DB with 3 rows; on a raw connection drop memory_fts and re-create
         it empty with the same DDL (simulates a copy whose index is incomplete; test code, outside the src scan); open a new
         MemoryStore; SELECT COUNT(*) FROM memory_fts == 3 and each word is findable */ }

      [Fact] public void Valid_HidesNonActiveStates() { /* insert two rows, then UPDATE memory_items SET state='archived' on the
         first and state='dormant' on the second by raw SQL; List(), Get(id), LatestSummary() return neither;
         Get(dormantId, includeInvalidated: true) returns it (non-archived); Get(archivedId, includeInvalidated: true)
         returns null (state is not validity) — see Step 3 note */ }

      [Fact] public void Schema_ReopenIsIdempotent_NoRowsChange() { /* open twice, counts of memory_items/history/snapshots/fts equal */ }

      [Fact] public void TextColumns_RoundTripNonAsciiCrlfLongValue() { /* sqlite-store.md text-column rule through FTS too */ }
  }
  ```

  Each placeholder comment describes the exact arrange, act and assert. Write it out fully, building the v1 DB by hand from the DDL of `MemoryStore.EnsureSchema` before MEMLOCAL1A (copy it from `git show origin/main:src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`).

- [ ] **Step 2: Run them to see them fail**

  Run: `powershell -NoProfile -File scripts/verify.ps1 -Stage build` then `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~MemorySchemaV2Tests"`.
  Expected: FAIL. The `Area`/`Form`/`State` members are missing, so it fails to compile, which is the red step.

- [ ] **Step 3: Implement**
  - In `MemoryModels.cs`, add the three static classes and the optional record parameters.
  - Change `Select` to append `, area, form, state` and `Read` to map ordinals 11-13.
  - Have `AddInsert` write `area`, `form`, `state` with the defaults.
  - Change `Valid` to `" invalidated_at IS NULL AND state = 'active'"`.
  - `includeInvalidated: true` paths return every **non-archived** row (active or dormant, invalidated or not). Add one private `const string NotArchived = " state <> 'archived'"`. The read paths that take `includeInvalidated` (`Get` :74, `ReadItem` :607) use `includeInvalidated ? " AND" + NotArchived : " AND" + Valid`. Archived rows are then reachable only through methods MEMARCH1A2 adds.
  - The migration v2 SQL, in one IMMEDIATE transaction after the version re-read:

  ```sql
  ALTER TABLE memory_items ADD COLUMN area TEXT;
  ALTER TABLE memory_items ADD COLUMN form TEXT;
  ALTER TABLE memory_items ADD COLUMN state TEXT NOT NULL DEFAULT 'active';
  ALTER TABLE memory_items ADD COLUMN prior_state TEXT;
  ALTER TABLE memory_snapshots ADD COLUMN consumed_at TEXT;
  ALTER TABLE memory_item_history ADD COLUMN reverted_at TEXT;
  UPDATE memory_items SET form = CASE kind WHEN 'session_summary' THEN 'summary' ELSE kind END WHERE form IS NULL;
  UPDATE memory_items SET area = CASE kind WHEN 'preference' THEN 'owner' ELSE 'projects' END WHERE area IS NULL;
  CREATE INDEX IF NOT EXISTS ix_memory_items_state ON memory_items (state, updated_at);
  CREATE VIRTUAL TABLE IF NOT EXISTS memory_fts USING fts5(id UNINDEXED, text, reason, tokenize='unicode61 remove_diacritics 2');
  CREATE TRIGGER IF NOT EXISTS memory_items_fts_ai AFTER INSERT ON memory_items BEGIN
    UPDATE memory_fts SET text = new.text, reason = new.reason WHERE id = new.id;
    INSERT INTO memory_fts(id, text, reason) SELECT new.id, new.text, new.reason WHERE new.id NOT IN (SELECT id FROM memory_fts); END;
  CREATE TRIGGER IF NOT EXISTS memory_items_fts_au AFTER UPDATE OF text, reason ON memory_items BEGIN
    UPDATE memory_fts SET text = new.text, reason = new.reason WHERE id = new.id; END;
  INSERT INTO memory_fts(id, text, reason) SELECT id, text, reason FROM memory_items;
  UPDATE memory_schema SET version = 2;
  ```

  After `Migrate`, `EnsureSchema` calls `EnsureFtsComplete` (Interfaces) on every open.

  Split it into one step per version: `if (version < 1) { v1 } if (version < 2) { v2 }`. A fresh DB runs both.

  Before changing the v1 step, check that no test seeds `memory_schema` with two rows (grep `memory_schema` in `tests/`). Then make the v1 step use the no-delete form from Declared choices.

- [ ] **Step 4: Run the tests until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory"`.
  Expected: PASS, the existing memory tests included. A failure in an existing test is a regression to fix in `src/`, not in the test.

- [ ] **Step 5: Commit** — `MEMLOCAL1A: memory schema v2 (area, form, state, FTS5 unicode61 remove_diacritics 2)`

---

## Task 3: MEMLOCAL1B1 — `/memories` list and status

**Cloud:** ID=MEMLOCAL1B1, Tipo=sicurezza, DependsOn=MEMLOCAL1A

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/MemoriesEndpoints.cs` (`internal static class MemoriesEndpoints { public static void Map(RouteGroupBuilder group) }`, same pattern as `WorkingMemoryEndpoints.cs:9-212`).
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/MemoryQueryParser.cs` (query-string validation, pure).
- Modify: `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:467`. Add `MemoriesEndpoints.Map(group);` after `WorkingMemoryEndpoints.Map(group);`.
- Create: `src/Ryzhuk.Assistant.Core/Memory/MemoryRecordViews.cs` (query, cursor, view and result records).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Add `ListRecords` and `Status` near `List` (:66). Each starts with the existing `Deny(...)` owner check (see :295 for a read deny).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`. Add `Page(MemoryQuery q)` (keyset paging) and `CountByState()`.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoriesEndpointsTests.cs` (`[Trait("Category","Slow")]`). Reuse the host helper pattern of `WorkingMemoryEndpointsTests.cs` (`StartAsync`, `host.Request(method, route, body, origin:)`), copied, not shared.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryQueryParserTests.cs` (fast, pure; build a `QueryCollection` from a dictionary).

**Interfaces:**
- Consumes: `MemoryItem.Area/Form/State`, `MemoryStates`, `MemoryAreas.All` (MEMLOCAL1A).
- Produces (all in `MemoryRecordViews.cs`, namespace `Ryzhuk.Assistant.Core.Memory`):
  - `public sealed record MemoryQuery(string? Area, string? Form, string State, int Limit, string? Cursor)`. State is `active` (default) or `dormant`.
  - `public static class MemoryCursor { public static string Encode(string updatedAt, string id); public static bool TryDecode(string? cursor, out string updatedAt, out string id); }`. The cursor is base64url of `updated_at|id`. `TryDecode` fails on bad base64, a missing `|`, an id not matching `MemoryIdPattern` or an `updated_at` that is not ISO-8601 round-trip.
  - `public sealed record MemoryRecordView(string Id, string Area, string Kind, string? PreferenceClass, string Text, string? Detail, string Author, string State, string CreatedAt, string UpdatedAt, string? ValidFrom, string? InvalidatedAt)`. `Kind` holds the form. `Author` is `from-owner` unless `MemoryTrust.IsUntrusted(source)` → `external`; anything from summarization → `from-assistant`. Built by `public static MemoryRecordView From(MemoryItem item)`.
  - `public sealed record MemoryPageResult(MemoryOutcome Outcome, IReadOnlyList<MemoryRecordView>? Items, string? NextCursor, string? Message)` with `static Ok(items, next)` / `Fail(outcome, message)`.
  - `public sealed record MemoryStatusView(int Active, int Dormant, int Archived, string SemanticSearch, string? LastSleep, string SharedMemory, string Integrity)`:
    - `SemanticSearch`: the configured embedder name from `MemorySettings` (no call), or `"text_only"`;
    - `LastSleep`: null in phase 1;
    - `SharedMemory`: `"not_checked"` in phase 1;
    - `Integrity`: `"not_checked"` until F2.
  - `public sealed record MemoryStatusResult(MemoryOutcome Outcome, MemoryStatusView? Status, string? Message)` with `static Ok(status)` / `Fail(outcome, message)`.
  - `MemoryQueryParser` (Api, `internal static class`): `public static bool TryParse(IQueryCollection query, out MemoryQuery parsed, out string? invalid)`. Rules: each parameter at most one value (a repeated key → invalid); `area` in `MemoryAreas.All`; `kind` in `decision|preference|summary`; `state` in `active|dormant`, `archived` → invalid with message `use /memories/archive`; `limit` an integer 1..200, default 50; `cursor` ≤ 200 chars and `MemoryCursor.TryDecode` true; unknown parameters are ignored. `invalid` never echoes the raw value.
  - `MemoryStore.Page(MemoryQuery q) → (IReadOnlyList<MemoryItem> Items, bool HasMore)`; `MemoryStore.CountByState() → IReadOnlyDictionary<string,int>` (missing states count 0).
  - `MemoryService.ListRecords(MemoryQuery, ActionOrigin, string correlationId) → MemoryPageResult`
  - `MemoryService.Status(ActionOrigin, string) → MemoryStatusResult`
  - Routes: `GET /memories`, `GET /memories/status`. JSON is snake_case like the other endpoints.
  - Audit actions: `memory.records_read`, `memory.status_read`. They record denies only, with ids, never text.

**Declared choices:**
- **`/memories/status` performs no network call** in phase 1. `shared_memory: "not_checked"` is honest. The "unreachable" badge needs a cached adapter state and comes with F2.
- **`/memories/status` is mapped before any `/memories/{id}` route** (1B2 adds it); 1B2 tests the shadowing.

- [ ] **Step 1: Write the failing tests** (names, then each fully written)
  - In `MemoryQueryParserTests`:
    - `TryParse_Empty_DefaultsActiveLimit50NoCursor` (State == "active", Limit == 50, Area/Form/Cursor null);
    - `TryParse_Invalid_ReturnsFalse` (theory: `state=archived`, `state=deleted`, `area=nope`, `kind=session_summary`, `limit=0`, `limit=201`, `limit=abc`, `limit=1&limit=2`, `cursor=%%%`, a 201-char cursor, a cursor encoding `x|../../etc`) → false, and `invalid` does not contain the raw value;
    - `MemoryCursor_RoundTrip_AndRejectsTampered` (Encode/TryDecode equal; one flipped character → false).
  - In `MemoriesEndpointsTests`:
    - `EveryMemoriesRoute_WithoutValidBearer_401_AndNothingChanges` (theory: null and wrong token, every route in the shared `Routes` list, which later tasks extend).
    - `EveryMemoriesRoute_NonOwnerOrigin_403_SameBody_NothingChanged_DenyAudited`:
      - origins `untrusted_content` and `self_initiative`, for every route;
      - same body `{"error":"forbidden"}`;
      - store counts unchanged;
      - `AuditOf("memory.")` has a deny per call, filtered by action prefix, never raw counts.
    - `GetMemories_RyzhukOsUnreachable_200_WithLocalData`: configure the Ryzhuk OS adapter base URL to a closed loopback port, the way `MemoryEndpointsIntegrationTests.cs` does for its 503 case. `GET /memories` and `/memories/status` answer 200 with the seeded records, and `GET /memory` still answers 503 (unchanged).
    - `MemoriesReads_SpyEmbedder_ZeroModelCalls`: register a counting `IMemoryEmbedder` (see `tests/.../Memory/FakeEmbeddingGenerator.cs`) and a scripted model that fails the test on any call. List and status give `calls == 0` (1B2 extends it to card and versions).
    - `GetMemories_FirstPageWithoutCursor_NewestFirst` (3 records with distinct `updated_at`: ids in descending `updated_at` order, `next_cursor` null).
    - `GetMemories_FiltersAreaKindState_AndPagesWithCursor` (60 records, limit 50 → 50 items and a cursor; the cursor → 10 items, `next_cursor` null, no id twice; two records with the same `updated_at` straddling the page edge both appear once).
    - `GetMemories_StateArchived_422` and `GetMemories_MalformedCursorOrLimit_422_Never500`.
    - `GetMemories_KindIsForm_SessionSummaryShownAsSummary`.
    - `GetMemoriesStatus_CountsByState_NoNetwork` (2 active, 1 dormant, 1 archived set by raw `UPDATE` in the test DB → `{active:2, dormant:1, archived:1, shared_memory:"not_checked", integrity:"not_checked"}`).

- [ ] **Step 2: Run them to see them fail**

  Run: `powershell -NoProfile -File scripts/verify.ps1 -Stage build` and `… -Stage test -NoRestore -Filter "FullyQualifiedName~MemoriesEndpointsTests|FullyQualifiedName~MemoryQueryParserTests"`.
  Expected: FAIL with compile errors or 404s.

- [ ] **Step 3: Implement**

  Each route follows this pattern:

  ```csharp
  group.MapGet("/memories", (HttpRequest request, AssistantService assistant, MemoryService memory) =>
  {
      if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
      {
          return error!;
      }

      if (!MemoryQueryParser.TryParse(request.Query, out var query, out var invalid))
      {
          return Results.Json(new { error = "validation_error", message = invalid }, statusCode: StatusCodes.Status422UnprocessableEntity);
      }

      var result = memory.ListRecords(query, origin, ApiHelpers.CorrelationId(request));
      return result.Outcome == MemoryOutcome.Ok ? Results.Ok(new { items = result.Items, next_cursor = result.NextCursor }) : ToHttp(result.Outcome, result.Message);
  });
  ```

  `ToHttp` is a private copy of the mapping in `WorkingMemoryEndpoints`: Denied→403 forbidden, NotFound→404, Invalid→422. Reads never produce the default 503: map any other outcome to 500 and make it unreachable.

  `Store.Page` builds its SQL from two constant strings, never from input:

  ```sql
  -- base (no cursor)
  SELECT <Select> FROM memory_items
  WHERE state = $state AND invalidated_at IS NULL
    AND ($area IS NULL OR area = $area) AND ($form IS NULL OR form = $form)
  /* cursor fragment appended only when q.Cursor != null: */
    AND (updated_at < $u OR (updated_at = $u AND id < $i))
  ORDER BY updated_at DESC, id DESC LIMIT $take   -- $take = Limit + 1; HasMore = rows > Limit
  ```

  `NextCursor` = `MemoryCursor.Encode(last.UpdatedAt, last.Id)` when `HasMore`, else null.

- [ ] **Step 4: Run the tests until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~WorkingMemoryEndpointsTests"` to check for regressions.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMLOCAL1B1: owner-only /memories list and status, always local, no model calls`

---

## Task 4: MEMLOCAL1B2 — `/memories/{id}` card and `/memories/{id}/versions`

**Cloud:** ID=MEMLOCAL1B2, Tipo=sicurezza, DependsOn=MEMLOCAL1B1

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryRecordViews.cs`. Add `MemoryRecordResult`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Add `GetRecord` and `Versions` next to `History` (:361-377).
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/MemoriesEndpoints.cs`. Add `GET /memories/{id}` and `GET /memories/{id}/versions`, mapped after `/memories/status`.
- Modify: `tests/Ryzhuk.Assistant.Tests/Memory/MemoriesEndpointsTests.cs`. Add both routes to `Routes` (so the 401/403 matrices cover them) and the cases below.

**Interfaces:**
- Consumes: `MemoryRecordView.From`, `ToHttp`, the route pattern, `Routes` (MEMLOCAL1B1); `MemoryStore.Get(id, includeInvalidated: true)`, which after MEMLOCAL1A returns any **not-archived** row (active, dormant, invalidated), never an archived one.
- Produces:
  - `public sealed record MemoryRecordResult(MemoryOutcome Outcome, MemoryRecordView? Record, string? Message)` with `static Ok(record)` / `Fail(outcome, message)`.
  - `MemoryService.GetRecord(string id, ActionOrigin, string correlationId) → MemoryRecordResult`: deny check, `MemoryIdPattern` check (malformed → NotFound, same body as unknown), then `Store.Get(id, includeInvalidated: true)`; null → NotFound.
  - `MemoryService.Versions(string id, ActionOrigin, string correlationId) → MemoryHistoryResult` (existing type): deny check, then the same not-archived lookup first (null → NotFound), then the existing `History` body. An archived id is 404 here even though its history rows exist.
  - Routes: `GET /memories/{id}`, `GET /memories/{id}/versions`.
  - Audit actions: `memory.record_read`, `memory.versions_read` (denies only, ids only).

- [ ] **Step 1: Write the failing tests** in `MemoriesEndpointsTests`:
  - `GetMemoryRecord_Dormant200_Archived404`: one record set `dormant`, one `archived` by raw `UPDATE`. `/memories/{dormant}` → 200 with `state:"dormant"`; `/memories/{archived}` → 404; `/memories/{archived}/versions` → 404; `/memories/{dormant}/versions` → 200.
  - `GetMemoryRecord_Invalidated200_WithInvalidatedAt` (invalidate through `POST /working-memory/{id}/invalidate` → card 200, `invalidated_at` not null).
  - `GetMemoryVersions_AfterCorrection_ListsPreviousValue` (PATCH the text through `/working-memory/{id}` → versions has 1 entry whose text is the old value).
  - `GetMemoriesStatus_NotShadowedByIdRoute` (`/memories/status` still returns the status shape, not a 404 for id `status`).
  - `GetMemoryRecord_UnknownOrMalformedId_404` (theory: an unknown valid id, `..%2f`, a 300-char id, `mem-` → same 404 body).
  - Extend `MemoriesReads_SpyEmbedder_ZeroModelCalls` with the card and versions calls (`calls == 0`).

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, then `-Filter "FullyQualifiedName~MemoriesEndpointsTests"`.
  Expected: FAIL (404 on the new routes).

- [ ] **Step 3: Implement** the two service methods and routes with the pattern of 1B1. Map `/memories/{id}` with the route constraint `{id}` only (no regex in the template); the id check lives in the service.

- [ ] **Step 4: Run the tests until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~MemoryTemporalTests"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMLOCAL1B2: /memories card and versions, archived records 404`

---

## Task 5: MEMLOCAL1C1 — `/memories/search` text mode (FTS5)

**Cloud:** ID=MEMLOCAL1C1, Tipo=sicurezza, DependsOn=MEMLOCAL1B2

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`. Add `SearchText(string match, bool includeDormant, int limit) → IReadOnlyList<(MemoryItem Item, double Rank)>` (bm25 order).
- Create: `src/Ryzhuk.Assistant.Core/Memory/MemoryFtsQuery.cs` (`internal static class MemoryFtsQuery { public static string? Build(string q); public static int TermCount(string? match); }`).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryRecordViews.cs`. Add `MemorySearchHit` and `MemorySearchRecordsResult`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Add `SearchRecordsAsync`.
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/MemoriesEndpoints.cs`. Add `GET /memories/search?q=&mode=text&limit=`.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryFtsQueryTests.cs` (fast, pure).
- Modify: `tests/Ryzhuk.Assistant.Tests/Memory/MemoriesEndpointsTests.cs`. Add the search cases and `/memories/search?q=x` to `Routes`.

**Interfaces:**
- Consumes: `memory_fts(id UNINDEXED, text, reason)` (MEMLOCAL1A); `MemoryRecordView`, `ToHttp`, `Routes` (MEMLOCAL1B1/1B2).
- Produces:
  - `MemoryFtsQuery.Build(q)`:
    - splits `q` into runs of letters and digits (`char.IsLetterOrDigit`);
    - drops runs shorter than 2;
    - takes at most 12 runs;
    - wraps each in double quotes with a trailing `*` (prefix match);
    - joins them with ` OR `;
    - returns null when no run is left.
    No user character ever reaches FTS5 syntax.
  - `public sealed record MemorySearchHit(MemoryRecordView Record, double Rank)`
  - `public sealed record MemorySearchRecordsResult(MemoryOutcome Outcome, IReadOnlyList<MemorySearchHit>? Hits, string Mode, string? Embedder, bool FellBack, string? Message)`
  - `MemoryService.SearchRecordsAsync(string? q, string? mode, int? limit, ActionOrigin, string correlationId, CancellationToken) → Task<MemorySearchRecordsResult>`. Limits: `q` 1..1000 chars (empty or longer → Invalid); `limit` 1..100, default 20; `mode` null or `text` in this task, anything else → Invalid (1C2 adds `hybrid`).
  - Response `{ items: [{ record: MemoryRecordView, rank: number }], mode: "text", embedder: null, fell_back: false }`.
  - Audit action `memory.records_searched`: denies, and one `ok` entry per search with detail `mode=text q_len=<n> terms=<k> results=<m>`. **No hash of the query**, no query text.

**Declared choices:**
- **Default mode `text`.** Spec §1: reads never call a model.
- **Text search includes `dormant`** (spec §4.5: "still searchable") and never includes `archived`.

- [ ] **Step 1: Write the failing tests**
  - In `MemoryFtsQueryTests`: `Build_HostileInput_OnlyQuotedLetterDigitRuns` (theory over `"`, `*`, `NEAR(a b)`, `-x`, `a OR b`, `col:x`, `\0`, a 5 000-character string, `perché`: the output matches `^("[\p{L}\p{N}]{2,}\*"( OR "[\p{L}\p{N}]{2,}\*"){0,11})?$`) and `Build_NoUsableRun_ReturnsNull`.
  - In `MemoriesEndpointsTests`:
    - `TextSearch_PercheFindsPerche_ZeroModelCalls` (spy embedder `calls == 0`);
    - `TextSearch_HostileQuery_NeverServerError`: Review Focus 3, each hostile q gives 200 with empty or matching items, or 422 for an empty or 1 001-char q;
    - `TextSearch_ModeOtherThanText_422` (`mode=semantic`, `mode=hybrid` before 1C2 → 422; 1C2 changes the `hybrid` row to 200 and says so);
    - `TextSearch_AfterCorrection_FindsOnlyNewText`: Review Focus 2 seed. PATCH through `/working-memory/{id}`, then search the old word (0) and the new word (1);
    - `TextSearch_IncludesDormant_ExcludesArchived` (set the state by raw `UPDATE` in the test DB);
    - `MemoriesRoutes_SentinelTextAndQuery_NeverInAuditOrDenyBody`: Review Focus 5. Seed a record with sentinel text, search a sentinel query, read audit.jsonl with `TestDirectories.ReadSharedText`: neither sentinel appears, the lowercase hex SHA-256 of the query does not appear, and the `ok` search entry contains `q_len=` and `results=`.
  - Extend both matrices with `/memories/search?q=x`.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, then `-Filter "FullyQualifiedName~MemoryFtsQueryTests|FullyQualifiedName~MemoriesEndpointsTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement**

  Search SQL (joined on the id column, never on rowid):

  ```sql
  SELECT <Select columns with m. prefix>, bm25(memory_fts) AS rank FROM memory_fts
  JOIN memory_items m ON m.id = memory_fts.id
  WHERE memory_fts MATCH $match AND m.invalidated_at IS NULL AND m.state IN ('active', $dormant)
  ORDER BY rank LIMIT $limit
  ```

  `$dormant` is `'dormant'` or `'active'`. Catch `SqliteException` from `MATCH` and turn it into an `Invalid` outcome (422), never 500. This is defence in depth: `Build` already prevents it.

- [ ] **Step 4: Run the tests until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~MemorySearchTests"` to check for regressions.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMLOCAL1C1: /memories text search (FTS5, no model, no query hash in audit)`

---

## Task 6: MEMLOCAL1C2 — hybrid search and `/memories/galaxy`

**Cloud:** ID=MEMLOCAL1C2, Tipo=sicurezza, DependsOn=MEMLOCAL1C1

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`. Add `ListForGalaxy(int max) → (IReadOnlyList<MemoryItem> Items, bool Truncated)` (active, not invalidated, `ORDER BY updated_at DESC, id DESC LIMIT max+1`).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryRecordViews.cs`. Add `GalaxyNodeView`, `MemoryAreaCount`, `MemoryGalaxyResult`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Extend `SearchRecordsAsync` with `mode=hybrid`; add `Galaxy`.
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/MemoriesEndpoints.cs`. Add `GET /memories/galaxy`.
- Modify: `tests/Ryzhuk.Assistant.Tests/Memory/MemoriesEndpointsTests.cs`. `[modifica-test]` `TextSearch_ModeOtherThanText_422`: drop the `mode=hybrid` row (now 200). Add `/memories/galaxy` to `Routes` and the cases below.

**Interfaces:**
- Consumes: `SearchAsync` (`MemoryService.cs:529`) and its ranker step names; `SearchRecordsAsync`, `MemorySearchHit` (MEMLOCAL1C1).
- Produces:
  - `mode=hybrid`: calls the existing `SearchAsync` (no second audit entry: `SearchAsync` already audits ids and counts; the outer method does not add its own `ok` entry for hybrid), keeps only hits whose record is `active` (never dormant or archived), maps them to `MemorySearchHit`, and fills `Embedder`/`FellBack` from the step `SearchAsync` used.
  - `public sealed record GalaxyNodeView(string Id, string Area, string Kind, string? PreferenceClass, string State, string UpdatedAt, string Preview, string Author)`. `Preview` is at most 80 chars of `UntrustedText`-cleaned text.
  - `public sealed record MemoryAreaCount(string Id, int Count)`
  - `public sealed record MemoryGalaxyResult(MemoryOutcome Outcome, IReadOnlyList<MemoryAreaCount>? Areas, IReadOnlyList<GalaxyNodeView>? Nodes, bool Truncated, string? Message)`
  - `MemoryService.Galaxy(ActionOrigin, string correlationId) → MemoryGalaxyResult`: `Areas` always lists all 8 `MemoryAreas.All` in that order (count 0 included); nodes are active records only, at most 2 000 (clustering above that is F5).
  - Response `{ areas: [{ id, count }], nodes: [...], truncated: bool }`.
  - Audit action `memory.galaxy_read` (denies only).

**Declared choices:**
- **Galaxy positions** are computed in the panel (MEMLOCAL1D) from a stable hash of the id inside each area's sector. Semantic positions (anchored PCA) are F5.

- [ ] **Step 1: Write the failing tests** in `MemoriesEndpointsTests`:
  - `HybridSearch_DeclaresEmbedderAndFellBack` (fake embedder → `mode:"hybrid"`, `embedder` = its name, `fell_back:false`; failing embedder → `fell_back:true`, still 200).
  - `HybridSearch_ExcludesArchived` (an archived and a dormant record matching the query never appear).
  - `Galaxy_ActiveOnly_PreviewCapped_NoModelCalls` (a 300-char record → `preview.Length <= 80`; dormant/archived ids absent; spy embedder `calls == 0`).
  - `Galaxy_AllEightAreasListed_EvenWhenEmpty` (empty store → 8 areas, all count 0, `nodes` empty).
  - `Galaxy_Over2000_TruncatedFlag` (2 001 records inserted in one transaction through the store → 2 000 nodes, `truncated:true`).
  - Extend `MemoriesRoutes_SentinelTextAndQuery_NeverInAuditOrDenyBody` with a hybrid search and a galaxy read.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, then `-Filter "FullyQualifiedName~MemoriesEndpointsTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement** as specified. The galaxy query never reads embeddings.

- [ ] **Step 4: Run the tests until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~MemorySearchTests"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMLOCAL1C2: hybrid /memories search with declared step, galaxy nodes`

---

## Task 7: MEMLOCAL1D — panel galaxy on `/memories`

**Cloud:** ID=MEMLOCAL1D, Tipo=code, DependsOn=MEMLOCAL1C2, PANEL-P1

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Panels/MemoryPanel.cs` (156 lines: `Css`, `SectionHtml`, `Script`). If PANEL-P1 has merged and introduced the module registry (pannello spec §6 / plan `docs/superpowers/plans/2026-10-29-pannello-p1-ossatura.md`), register the galaxy as the "Nucleo · Memoria" module there instead. Grep the registry symbol first with `scripts/ref.ps1`.
- Create: `tests/Ryzhuk.Assistant.Tests/Panel/MemoryPanelGalaxyTests.cs` (same style as `MemoryPanelTemporalTests.cs`).

**Interfaces:**
- Consumes: `GET /memories/status` (MEMLOCAL1B1), `GET /memories/{id}` (MEMLOCAL1B2), `GET /memories/search?mode=text` (MEMLOCAL1C1), `GET /memories/galaxy` (MEMLOCAL1C2). The existing `memCall`/`memHeaders` (`MemoryPanel.cs:82`).
- Produces:
  - DOM ids `memGalaxy` (canvas), `memGalaxyList` (accessible list), `memStatus` (status header), `memCard`;
  - JS functions `memGalaxyLoad()`, `memGalaxyDraw(nodes)`, `memStatusLoad()`, `memCardOpen(id)`.

**Scope (phase 1 of spec §4.7, declared):**
- A 2D canvas with one sector per area (8 constellations).
- A stable hash position of the id inside the sector.
- Radius by kind (rules and decisions larger).
- Opacity by recency (minimum 40%).
- Search dims non-matching nodes to 12%.
- Clicking a node opens the card through `/memories/{id}`.
- A keyboard-focusable list mirror.
- With `prefers-reduced-motion`, the list is the primary view and there is no rotation.
- The status header reads «Memoria locale: N · ricerca semantica: … · memoria condivisa: non verificata».
- An empty galaxy always shows the reason («Nessun ricordo ancora» or «Memoria non raggiungibile: …»).
- When `truncated` is true the header adds «mostrati i 2000 più recenti».
- Out of this task (later phases): rings, axes, two-column labels with leaders, links, the time machine and lenses.

**Colours (local-only pre-step, coordinator).** The 8 area colours are CSS custom properties `--mem-area-<slug>`, picked so they pass the prototype contrast tool. The contrast tool runs only on the owner machine (skill `prototipo-pannello`, `docs/design/pannello-strumento`), not in the cloud container. Before launching this run the coordinator runs it locally and writes the 8 hex values (light and dark) into the brief; the implementer copies them and records them in a test comment. A cloud run without the values in its brief stops and reports instead of guessing colours.

- [ ] **Step 1: Write the failing tests** in `MemoryPanelGalaxyTests`:
  - `MemoryPanel_Galaxy_ReadsMemoriesRoutes`: the script contains `memCall("GET","/memories/galaxy")`, `"/memories/status"` and `"/memories/"+encodeURIComponent(`, and does not contain `"/memory/"` (shared memory) as the galaxy source.
  - `MemoryPanel_Galaxy_SafeDom`: the forbidden list from `MemoryPanelTemporalTests`, no `on*=`, no `style=`.
  - `MemoryPanel_Galaxy_ReducedMotionFallbackAndEmptyReason`: `matchMedia("(prefers-reduced-motion: reduce)")`, `"Nessun ricordo ancora"`, `memGalaxyList`.
  - `MemoryPanel_Galaxy_AreaColoursScoped` (`#memory` prefix on every new CSS rule and 8 `--mem-area-` vars, with the exact hex values from the brief).
  - If `PanelBrowserTests` has a headless smoke harness, add one smoke case `Galaxy_RendersNodesFromStubbedRoutes` (Slow).

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryPanelGalaxyTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement** in `MemoryPanel.cs`. Use `createElement`/`textContent` for all text. Draw the canvas with `ctx.fillText` for labels (no DOM markup), keep `requestAnimationFrame` only when motion is allowed, and add no new external assets.

- [ ] **Step 4: Run until they pass**

  Run the same filter plus `-Filter "FullyQualifiedName~MemoryPanelTemporalTests"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMLOCAL1D: memory galaxy (phase 1) on /memories with accessible list and status header`

---

## Task 8: MEMARCH1A1 — never-delete source guard, trust revert marks, embedding upsert

**Cloud:** ID=MEMARCH1A1, Tipo=sicurezza, DependsOn=MEMLOCAL1A

**Files:**
- Create: `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryNeverDeleteSourceRuleTests.cs` (fast; pattern of `ProcessStartSourceRuleTests.cs` in the same folder).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `RevertTrustChange` (:300-341): the `DELETE` at :332-333 becomes a mark (below); the read at :304 becomes `ReadItemAnyState` (below), so an item archived between promotion and the failed audit is still reverted; the source check (:305, the `UPDATE ... AND source = $changed` at :315) stays the guard;
  - add `private static MemoryItem? ReadItemAnyState(SqliteConnection, SqliteTransaction?, string id)` (the `ReadItem` select without any `state`/invalidation filter);
  - every select `FROM memory_item_history` that feeds `History`/snapshots (`ReadHistory` :210-216; grep the rest) adds `AND reverted_at IS NULL`;
  - `SaveEmbedding` (:555-570): `INSERT OR REPLACE` becomes an upsert (below).
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryTrustRevertTests.cs` (`[Trait("Category","Slow")]`, real SQLite file in a temp dir).

**Interfaces:**
- Consumes: `memory_item_history.reverted_at`, `memory_items.state` (MEMLOCAL1A).
- Produces:
  - `RevertTrustChange(MemoryItem original, string changedSource, string changedBy)`, same signature, same IMMEDIATE transaction, the source/class `UPDATE` unchanged, then:

    ```sql
    UPDATE memory_item_history SET reverted_at = $at
    WHERE rowid = (SELECT MAX(rowid) FROM memory_item_history
                   WHERE item_id = $id AND changed_by = $by AND reverted_at IS NULL)
    ```

    The caller `MemoryService.RestoreUntrusted` (`MemoryService.cs:254-262`) is unchanged.
  - `SaveEmbedding`, same signature:

    ```sql
    INSERT INTO memory_embeddings (item_id, embedder, text_hash, dims, vector)
    SELECT $id, $embedder, $hash, $dims, $vector
    WHERE EXISTS (SELECT 1 FROM memory_items WHERE id = $id AND state <> 'archived')
    ON CONFLICT(item_id) DO UPDATE SET embedder = excluded.embedder, text_hash = excluded.text_hash,
      dims = excluded.dims, vector = excluded.vector
    ```

    (The `WHERE` on the `SELECT` is required by SQLite's upsert parser; `item_id` is the PK, :737.)
  - `MemoryNeverDeleteSourceRuleTests` (all `internal static`, one file):
    - `record AllowEntry(string File, string Method, int Count, string RemovedBy)`; `AllowList` holds, for `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
      `("ReplaceSummary", 1, "MEMARCH1B")`, `("DeleteSummariesUpdatedBefore", 2, "MEMARCH1B")`, `("PruneOrphanEmbeddings", 2, "MEMARCH1B")`, `("Delete", 2, "MEMARCH1A2")`, `("DeleteEmbedding", 1, "MEMARCH1A2")`, `("RestoreSnapshot", 4, "MEMARCH1C")`. One entry per line, each with its own `// removed by` comment, so the parallel ARCH1B/ARCH1C removals touch non-adjacent lines. Nothing is permanent.
    - `DynamicSqlAllowList`: `("src/Ryzhuk.Assistant.Core/…/SqliteAgentActivityStore.cs", "ApplyRetention", 1)` (:210) and `("…/CommercialStore.cs", "DeleteClosedBefore", 1)` (:355). These are not memory stores; the test also asserts those two files contain no `memory_` or `mem_` text.
    - `StrictPattern`, applied to every `.cs` under `src/Ryzhuk.Assistant.Core/Memory/` and `src/Ryzhuk.Assistant.Core/Retention/`, on the whole file text, comments and strings included: case-sensitive `(?<!\b(?:BEFORE|AFTER)\s+)\b(?:DELETE|DROP|REPLACE|TRUNCATE)\b`, plus case-insensitive `delete\s+from`, `drop\s+(?:table|index|trigger|view|column)`, `replace\s+into`, `\bor\s+replace\b`, `'delete(?:-all)?'`. The C# identifiers `Delete…`, `Replace…` (PascalCase) do not match the uppercase alternation.
    - `MemoryTablePattern`, applied to every `.cs` under `src/`, `RegexOptions.IgnoreCase | RegexOptions.Singleline` (so a statement split across raw-string lines matches):
      `\b(?:DELETE\s+FROM|DROP\s+(?:TABLE|INDEX|TRIGGER|VIEW)(?:\s+IF\s+EXISTS)?|(?:INSERT\s+OR\s+)?REPLACE\s+INTO|TRUNCATE(?:\s+TABLE)?)\s+` + `Name`; or `\bOR\s+REPLACE\s+(?:INTO\s+)?` + `Name` (`INSERT OR REPLACE` and `UPDATE OR REPLACE`); or `\bALTER\s+TABLE\s+` + `Name` + `\s+(?:DROP|RENAME)\b`; or `memory_fts\s*\(\s*["`\[]?memory_fts` (the FTS5 command column). `Name` = `(?:["`\[]?\w+["`\]]?\s*\.\s*)?["`\[]?(?:memory_|mem_)\w*` (optional quoted schema prefix, then a quoted or bracketed table name).
    - `DynamicSqlPattern` over `src/`: `(?i)\b(?:DELETE\s+FROM|DROP\s+(?:TABLE|INDEX|TRIGGER|VIEW)|REPLACE\s+INTO)\s*(?:\{|"\s*\+|\+)` (table name from interpolation or concatenation).
    - `DbFilePattern` over `src/`, Singleline: `\bFile\.(?:Delete|Move|Replace)\s*\([^;]*?(?:DatabasePath|assistant\.db|-wal\b|-shm\b)`.
    - `EnclosingMethod(text, index)`: the name of the nearest preceding line matching `^\s*(?:public|private|internal|protected)\b[^=;{]*?\b(\w+)\s*\(`.

**Declared choices:**
- **The scan has two layers.** Inside the two memory folders any destructive keyword is suspect (strict, literal, comments too, since a comment-only hit is cheap to fix). Across `src/` only statements aimed at a memory table are flagged, with quoting, brackets, schema prefixes and line breaks handled. A table name built at run time is caught by `DynamicSqlPattern` and allowed only in the two listed non-memory methods. What no regex can see is closed at run time by the schema v3 triggers (MEMARCH1T): every `DELETE`, and the implicit delete of a `REPLACE` conflict only on `MemoryStore` connections, which turn `recursive_triggers` on; a `REPLACE` on another connection (no `recursive_triggers`) skips the triggers and is covered by this scan only.
- **The allow-list is keyed by file + method + exact count**, never by line text, so moving a line or adding a second delete in an allowed method still fails.
- **The trust revert never deletes.** A failed promotion leaves a marked, hidden history row: the audit trail keeps it, `History` hides it.
- **The embedding cache is never deleted either.** A changed text leaves a stale vector that `MemoryRanker` already ignores (`MemoryRanker.cs:96` checks `TextHash`) and the upsert overwrites. Spec §3.2 does not list these deletes, but the spec §7 guard covers every memory table.

- [ ] **Step 1: Write the failing tests**
  - In `MemoryNeverDeleteSourceRuleTests`:
    - `MemoryFolders_NoDeleteDropReplaceLiteral_OutsideAllowList`: every `StrictPattern` hit, grouped by (file, enclosing method), must equal an `AllowList` entry's count; else fail listing file:line:method.
    - `AllSrc_NoDeleteDropReplaceOnMemoryTables`: same, for `MemoryTablePattern` over `src/`.
    - `AllSrc_DynamicTableDelete_OnlyAllowListed_AndNeverMemoryTables`: `DynamicSqlPattern` hits equal `DynamicSqlAllowList` exactly; those files contain no `memory_`/`mem_`.
    - `AllSrc_NoFileDeleteOrMoveOfTheDatabase`: zero `DbFilePattern` hits.
    - `AllowList_EveryEntryStillMatchesSource`: an entry whose method no longer has exactly `Count` hits fails, so every removal deletes its entry.
    - `Patterns_CatchKnownBypasses` (theory, snippets as strings): positives `delete from memory_items`, `DELETE FROM "memory_items"`, `DELETE FROM [memory_items]`, `DELETE FROM main.memory_items`, `"DELETE\n FROM\n memory_items"`, `REPLACE INTO memory_items`, `INSERT OR REPLACE INTO memory_embeddings`, `UPDATE OR REPLACE memory_items SET id = 'x'`, `DROP TRIGGER IF EXISTS memory_items_no_delete`, `DROP TABLE IF EXISTS memory_fts`, `ALTER TABLE memory_items DROP COLUMN area`, `ALTER TABLE memory_items RENAME TO x`, `INSERT INTO memory_fts(memory_fts) VALUES('delete-all')`, `$"DELETE FROM {table}"`, `"DELETE FROM " + t`, `File.Delete(_paths.DatabasePath + "-wal")`; negatives `CREATE TRIGGER t BEFORE DELETE ON memory_items`, `ALTER TABLE memory_items ADD COLUMN area TEXT`, `public bool DeleteSummariesUpdatedBefore(`, `UPDATE memory_items SET state = 'archived'`.
  - In `MemoryTrustRevertTests`:
    - `FailedPromotion_RevertMarksHistoryRow_NothingDeleted`: `TryChangeTrust` then `RevertTrustChange` → item source back to the untrusted value; `History(id)` empty; raw `SELECT COUNT(*), COUNT(reverted_at) FROM memory_item_history WHERE item_id = $id` = (1, 1).
    - `Revert_Twice_MarksOnlyOneRow`: two trust changes by the same `changedBy`, one revert → exactly one row has `reverted_at`, the newest; `History(id)` has the older one.
    - `SaveEmbedding_Upsert_ReplacesVectorWithoutDelete`: save, save again with another hash → `CountEmbeddings() == 1` and the stored hash is the new one; the row's `rowid` is the same before and after (REPLACE deletes and reinserts, so it gets a new rowid).
    - `SaveEmbedding_ForMissingItem_StoresNothing` (unknown id → count 0; an item set `archived` by raw `UPDATE` → count unchanged).
    - `Revert_AfterArchiveBetweenPromotionAndFailure_StillRevertsSource`: `TryChangeTrust`, then raw `UPDATE memory_items SET state = 'archived'`, then `RevertTrustChange` → raw read: source back to the untrusted value, `state` still `archived`, the history row has `reverted_at`.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryNeverDeleteSourceRuleTests|FullyQualifiedName~MemoryTrustRevertTests"`.
  Expected: the guard fails on `MemoryStore.cs:332` (`RevertTrustChange`, not allow-listed) and :562 (`INSERT OR REPLACE`, `SaveEmbedding`); `Revert_AfterArchive…` fails (the :304 read skips the archived item); `SaveEmbedding_Upsert_ReplacesVectorWithoutDelete` fails on the rowid assertion (REPLACE is a hidden delete; with `recursive_triggers` off it would not even fire the v3 delete trigger, which is why the source scan flags it).

- [ ] **Step 3: Implement** the two SQL changes, `ReadItemAnyState` in `RevertTrustChange` and the history filter. Touch no other delete.

- [ ] **Step 4: Run until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1A1: never-delete source guard (file+method+count); trust revert marks history; embedding upsert`

---

## Task 9: MEMARCH1A2 — Forget = archive, façade, interim guards, renames

**Cloud:** ID=MEMARCH1A2, Tipo=sicurezza, DependsOn=MEMARCH1A1

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `Delete` (:343-378) becomes `Archive(string id, string? snapshotId = null, string? at = null, string? changedBy = null) → bool`;
  - remove `DeleteEmbedding` (:582-589) and its call in `Update` (:161-165);
  - add `public MemoryItem? GetIncludingArchived(string id)`, built on `ReadItemAnyState` (MEMARCH1A1);
  - interim guards: `ReplaceSummary`'s delete (:50) gets `AND state <> 'archived'`; `DeleteSummariesUpdatedBefore` (:509) and `CountSummariesUpdatedBefore` (:493) get `AND state <> 'archived'`; the snapshot delete in `DeleteSummariesUpdatedBefore` (:517) gets `AND item_id NOT IN (SELECT id FROM memory_items WHERE state = 'archived')`; `RestoreSnapshot` reads the current item (:436) and the restored item (:483) with `ReadItemAnyState`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:135`. Add `MemorySnapshotOperations.Archive = "archive"`; keep `Delete = "delete"` for rows already stored.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`:
  - `Delete` (:268-290) becomes `Archive(string id, ActionOrigin origin, string correlationId) → MemoryResult`, audit action `memory.archived`;
  - `History` (:361-377) first checks `_store.Get(id, includeInvalidated: true)` (not archived) and returns NotFound before reading entries (today an archived id with history rows would return Ok).
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/WorkingMemoryEndpoints.cs:125-134`. The façade calls `memory.Archive` (:132) and returns `200 { id, archived: true, snapshot_id }`.
- Modify: `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryNeverDeleteSourceRuleTests.cs`. Remove the `Delete` and `DeleteEmbedding` entries.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryArchiveTests.cs` (`[Trait("Category","Slow")]`, uses `ChatRig` like `MemorySnapshotTests.cs:18`).
- Modify `[modifica-test]`. Plain renames `Memory.Delete(` → `Memory.Archive(` and `MemoryStore.Delete(` → `MemoryStore.Archive(` with no assertion change: `Chat/ChatExecutorRoutingTaintTests.cs:104,139`; `Memory/MemorySnapshotTests.cs:49,76,139,143,167,188,202,229,230,244,256`; `Memory/MemoryServiceTests.cs:342,356,372,373,425`; `Memory/MemorySearchTests.cs:179,204`; `Memory/MemoryTemporalTests.cs:219,220`. Assertion changes:
  - `Memory/MemorySearchTests.cs`: :156 test renamed `Search_EmbedsEachItemOnce_ReEmbedsAfterAPatch_AndKeepsTheVectorOnArchive`; :173 `Equal(2, …)` → `Equal(3, …)` (the stale vector stays); :180 `Equal(2, …)` → `Equal(3, …)`; :181 `DoesNotContain(removed.Id, …)` → `Contains(removed.Id, …)`; :200 renamed `ASaveRacingAnArchive_StoresNoVectorForTheArchivedItem` (:208 `Equal(0)` holds through the `state <> 'archived'` upsert guard).
  - `Memory/MemoryServiceTests.cs`: :337 renamed `Archive_HidesTheItem_AndTheNextPromptNoLongerHasIt`, :345 keeps `Null(Get)` and adds `Equal("archived", _store.GetIncludingArchived(id)!.State)`; :431 `"memory.deleted"` → `"memory.archived"`.
  - `Memory/MemoryTemporalTests.cs`: :210 renamed `Archive_KeepsTheHistory_AlsoOfAnInvalidatedItem`; :222-223 `Assert.Empty(History(…))` → `Assert.NotEmpty(…)`; :224 keeps `Null(Get(other.Id, includeInvalidated: true))` and adds `NotNull(GetIncludingArchived(other.Id))`.
  - `Memory/MemorySnapshotTests.cs`: :153 and :170 `"memory.deleted"` → `"memory.archived"`; :177 renamed `Archive_WhenTheSnapshotCannotBeWritten_ChangesNothing` (the `Throws<SqliteException>` at :188 holds).
  - `Memory/WorkingMemoryEndpointsTests.cs`: :148, :161, :252 `HttpStatusCode.NoContent` → `HttpStatusCode.OK` plus `archived == true` in the body; :149 `Null(Get(id))` holds; :254 `"memory.deleted"` → `"memory.archived"`.

**Interfaces:**
- Consumes: `memory_items.state`, `prior_state`, `MemoryStates` (MEMLOCAL1A); the guard and its allow-list (MEMARCH1A1).
- Produces:
  - `MemoryStore.Archive(...)`, all in one IMMEDIATE transaction:
    - writes the snapshot as `Delete` did today, with operation `MemorySnapshotOperations.Archive`;
    - `UPDATE memory_items SET prior_state = state, state = 'archived', updated_at = $at WHERE id = $id AND state <> 'archived'`;
    - returns false when 0 rows change (unknown or already archived).
  - `MemoryStore.GetIncludingArchived(string id) → MemoryItem?` (used by MEMARCH1C restore and by tests).
  - `MemoryService.Archive(string id, ActionOrigin, string correlationId) → MemoryResult` (`Ok` carries the item and the snapshot id the façade returns).

**Declared choices:**
- **Rename, no forwarder** (Global Constraints). Every call site is in the list above; the build proves none is missed.
- **Interim guards.** Until MEMARCH1B and MEMARCH1C land, the remaining deletes in `ReplaceSummary`, `DeleteSummariesUpdatedBefore` skip archived rows, and `RestoreSnapshot` sees an archived item (so it writes the undo snapshot of it before its clear block). These guards make an archived row survive on `main` even if the batch is split.
- **Façade status changes from 204 to 200.** A 204 cannot carry `archived: true`. The panel's `memDelete` only checks success, so it keeps working until MEMARCH1E.

- [ ] **Step 1: Write the failing tests** in `MemoryArchiveTests`:
  - `Forget_ArchivesAndHides_FromListGetSearchPromptLatestSummary`.
  - `Forget_KeepsItemHistorySnapshotsAndEmbedding_RowCountsNonDecreasing`: spec §7(b) for Forget. Count `memory_items`, `memory_item_history`, `memory_snapshots` and `memory_embeddings` before and after.
  - `ArchivedRecord_EveryServiceOperation_NotFoundAndAudited`: Review Focus 1, a theory over Update, Promote, Invalidate, History, Archive again.
  - `Forget_NonOwnerOrigin_403_NothingChanged`.
  - `Forget_TwoConcurrentCalls_ExactlyOneOk` (gate with a `TaskCompletionSource`, 16 workers per `tests.md`).
  - `InterimGuard_RetentionAndSummaryReplacement_KeepArchivedRows` (an archived old summary survives `DeleteSummariesUpdatedBefore` and a `ReplaceSummary` for the same conversation; `GetIncludingArchived` still returns it; raw `SELECT COUNT(*) FROM memory_snapshots WHERE item_id = <archived id>` is unchanged after `DeleteSummariesUpdatedBefore`). MEMARCH1B renames the calls.
  - In `WorkingMemoryEndpointsTests`: `DeleteFacade_Returns200ArchivedTrue_RecordStillInDb`.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryArchiveTests|FullyQualifiedName~WorkingMemoryEndpointsTests"`.
  Expected: compile errors, then FAIL on the archived-state assertions.

- [ ] **Step 3: Implement** as specified. Leave the remaining allow-listed deletes untouched apart from the interim `state <> 'archived'` predicates.

- [ ] **Step 4: Run until they pass**

  Run the same filter, then `-Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory|FullyQualifiedName~MemoryNeverDeleteSourceRuleTests|FullyQualifiedName~ChatExecutorRoutingTaintTests"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1A2: Forget archives (D6), DELETE /working-memory archives, interim guards, Delete renamed Archive`

---

## Task 10: MEMARCH1B — summary replacement = new version, retention = dormant

**Cloud:** ID=MEMARCH1B, Tipo=sicurezza, DependsOn=MEMARCH1A2

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `ReplaceSummary` (:38-67);
  - `CountSummariesUpdatedBefore` (:488-497);
  - `DeleteSummariesUpdatedBefore` (:499-520), renamed `MarkSummariesDormantBefore`;
  - remove `PruneOrphanEmbeddings` (:591-600) and its calls (:65, :523).
- Modify: `src/Ryzhuk.Assistant.Core/Retention/RetentionCenter.cs`:
  - :393 and :407 (purge preview/apply for `RetentionCategories.Memory`);
  - :540-545 (scheduled run);
  - `RetentionRunSummary` :85, where `MemorySummariesDeleted` becomes `MemorySummariesDormant`;
  - the audit field at :588, which becomes `memory_summaries_dormant`;
  - `ExplainMemory` :260-264.
- Modify: `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryNeverDeleteSourceRuleTests.cs`. Remove the `ReplaceSummary`, `DeleteSummariesUpdatedBefore` and `PruneOrphanEmbeddings` entries.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemorySummaryVersionTests.cs` (Slow).
- Modify `[modifica-test]`:
  - `Memory/MemoryServiceTests.cs`: :458 renamed `Store_CountsAndMarksDormantOnlyOldSummaries`; :468 `DeleteSummariesUpdatedBefore` → `MarkSummariesDormantBefore`; :470 keeps `Null(Get(old.Id))` and adds `Equal("dormant", GetIncludingArchived(old.Id)!.State)`.
  - `Memory/MemorySnapshotTests.cs`: :223 renamed `RetentionRun_KeepsTheSnapshotsOfOldSummaries_AndTheOthers`; :232 and :246 → `MarkSummariesDormantBefore`; :234-235 `Assert.Single(…) == kept` → `Assert.Equal(2, snapshots.Count)` and `Contains(kept, …)`; :239 renamed `RetentionRun_KeepsTheSnapshotOfARecentSummary` (:248 holds).
  - `Memory/MemoryTemporalTests.cs`: :245 renamed `ReplacingOrRetainingASummary_KeepsItsHistory`; :259 `Assert.Empty(History(first.Id))` → `Assert.Equal(2, History(first.Id).Count)` (the :253 correction plus the replacement) plus `Null(Get("mem-0000000000c3"))` and `Equal("Riassunto nuovo", Get(first.Id)!.Text)` (updated in place, id stable); :261 → `MarkSummariesDormantBefore`; :263 `Assert.Empty(History(second.Id))` → `Assert.NotEmpty`.
  - `Retention/RetentionCenterTests.cs`: :463 and :469 `MemorySummariesDeleted` → `MemorySummariesDormant`; :438 and :456 test names `…deletes…`/`…removes…` → `…marks dormant…`; the list/get assertions at :447, :452, :470-473 hold (dormant rows are hidden from `List`/`Get`).
  - `RetentionEndpointTests`: no occurrence (checked); unchanged.

**Interfaces:**
- Consumes: `MemoryStates.Dormant`, `InsertHistory` (existing private helper), `GetIncludingArchived`, the guard allow-list (MEMARCH1A1/1A2).
- Produces:
  - `MemoryStore.ReplaceSummary(MemoryItem summary)`, same signature, all in one IMMEDIATE transaction:
    - find the **not-archived** summary row (`state IN ('active','dormant')`) for `source IN ($source,$tagged)`, newest first;
    - if found: `InsertHistory(current, at, changedBy: null)`, then `UPDATE memory_items SET text, reason, alternatives_json, source, updated_at, valid_from = $at, state = 'active', prior_state = NULL WHERE id = $existingId`. The record id stays stable, a dormant summary revives, and the FTS trigger fires on the update;
    - else (none, or only an archived one): insert the new row; an archived summary is never revived by summarization.
  - `int MemoryStore.MarkSummariesDormantBefore(DateTimeOffset cutoff)`: `UPDATE memory_items SET prior_state = state, state = 'dormant' WHERE kind = 'session_summary' AND state = 'active' AND updated_at < $cutoff`. Snapshots are untouched.
  - `CountSummariesUpdatedBefore` counts `state = 'active'` only.
  - `RetentionRunSummary(..., int MemorySummariesDormant = 0, ...)`.

**Declared choices:**
- **The setting keeps its name** `Memory.SummaryDays` (spec §3.2). The panel help text becomes: «I riassunti delle sessioni non aggiornati da più di {days} giorni diventano dormienti: restano nella memoria e si ritrovano con la ricerca, ma non entrano più nel contesto della chat. Nulla viene mai cancellato.»
- **The retention category stays `memory`** for compatibility. The purge preview now reports "would become dormant", with the same count semantics.
- **The "dormant but text-searchable" check is a raw FTS query here** (`/memories/search` is not on this branch); the HTTP version is in MEMARCH1D.

- [ ] **Step 1: Write the failing tests** in `MemorySummaryVersionTests`:
  - `ReplaceSummary_SameConversation_KeepsIdAndAddsHistoryVersion`;
  - `ReplaceSummary_TaggedAndUntaggedSource_SameSlot`, which keeps the comment of :49;
  - `ReplaceSummary_DormantSummary_RevivesActiveSameId`;
  - `ReplaceSummary_OnlyArchivedExists_InsertsNewRow_ArchivedUntouched`;
  - `ReplaceSummary_RowCountsNonDecreasing`;
  - `Retention_MarksSummariesDormant_NeverDeletes_DecisionsUntouched`;
  - `Retention_DormantSummary_NotInPromptOrLatestSummary_ButInFts` (raw `SELECT id FROM memory_fts WHERE memory_fts MATCH '"word"'` returns the id);
  - `Retention_SnapshotsOfOldSummaries_Kept`;
  - `Retention_RunTwice_NoFurtherChange`;
  - `Retention_AuditRecordHasDormantCountNoText`.

  In `RetentionCenterTests`, add `ExplainMemory_SaysNothingIsDeleted`.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemorySummaryVersionTests|FullyQualifiedName~RetentionCenterTests|FullyQualifiedName~MemoryNeverDeleteSourceRuleTests"`.
  Expected: FAIL on row counts and states; the guard goes red on stale entries once the deletes are removed and green when the entries are removed.

- [ ] **Step 3: Implement** as specified.

- [ ] **Step 4: Run until they pass**

  Run the same filter, plus `-Filter "FullyQualifiedName~RetentionEndpointTests|FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1B: summary replacement versions the record, memory retention makes summaries dormant (D6)`

---

## Task 11: MEMARCH1C — restore without deletes, restore from archive

**Cloud:** ID=MEMARCH1C, Tipo=sicurezza, DependsOn=MEMARCH1A2

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `RestoreSnapshot` (:409-486);
  - `ListSnapshots` (:381-398) and `HasSnapshot` (:400-407), which skip `consumed_at IS NOT NULL`;
  - add `RestoreArchived(string id, string at, string? changedBy) → MemoryItem?`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Update `RestoreSnapshot` (:307-333) and add `RestoreArchived(string id, ActionOrigin origin, string correlationId) → MemoryResult` with audit action `memory.restored`.
- Modify: `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryNeverDeleteSourceRuleTests.cs`. Remove the `RestoreSnapshot` entry.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryRestoreNoDeleteTests.cs` (Slow).
- Modify `[modifica-test]`: none expected. `MemorySnapshotTests.cs:84` (`Equal(history, History(item.Id))`) holds because a restore whose value equals the current row writes no version; :85 (`DoesNotContain(ListSnapshots, snapshotId)`) holds because consumed snapshots are hidden. If either fails, stop and report instead of changing it.

**Interfaces:**
- Consumes: `prior_state`, `consumed_at` (MEMLOCAL1A); `GetIncludingArchived` (MEMARCH1A2), `ReadItemAnyState` (MEMARCH1A1).
- Produces:
  - `RestoreSnapshot(...)`, same signature, all in one IMMEDIATE transaction:
    - read the snapshot `WHERE id = $id AND consumed_at IS NULL`;
    - read the current row with `ReadItemAnyState` (any state, archived included); write the undo snapshot as today;
    - if the row exists: when its value (text, reason, alternatives, class, source) differs from the snapshot item, `InsertHistory(current, at, changedBy)`; then `UPDATE memory_items SET` the snapshot values, plus `state = COALESCE(snapshot state, 'active')`, `prior_state = NULL`, `valid_from = $at`, `updated_at = $at`;
    - else (a pre-D6 hard delete): `INSERT` the snapshot item, then insert the snapshot history entries that are not already present (same `valid_from`, `valid_to`, `text`);
    - finally `UPDATE memory_snapshots SET consumed_at = $at WHERE id = $snapshot`; the restored item is read with `ReadItemAnyState`.
    A second restore of the same snapshot still gives NotFound.
  - `RestoreArchived`: `UPDATE memory_items SET state = COALESCE(prior_state,'active'), prior_state = NULL, updated_at = $at WHERE id = $id AND state = 'archived'`, then `GetIncludingArchived(id)`. Returns the item, or null when nothing changed.
  - `MemoryService.RestoreArchived` → `MemoryResult.Ok(item)` / NotFound / Denied.

**Declared choice:**
- **Restoring from the archive is a state change**, audited through the existing audit. It writes no `memory_item_history` row because the value is unchanged. The full "new version" row arrives with `mem_versions` in F2. Snapshot restore writes a history version only when it changes the value.

- [ ] **Step 1: Write the failing tests** in `MemoryRestoreNoDeleteTests`:
  - `RestoreSnapshot_MarksConsumed_NoRowRemoved_AllTables`: spec §7(b) for restore.
  - `RestoreSnapshot_ReplacedValueBecomesHistoryVersion` (patch, then restore the pre-patch snapshot → history gains the patched value).
  - `RestoreSnapshot_SameValue_WritesNoVersion` (archive, then restore → history unchanged).
  - `RestoreSnapshot_SecondRestore_NotFound`.
  - `RestoreSnapshot_TwoConcurrent_ExactlyOneWins` (existing semantics, rewritten on the new path).
  - `RestoreSnapshot_OfPreD6HardDelete_ReinsertsWithoutDuplicatingHistory` (the row removed by a raw `DELETE` in the test before v3 triggers exist).
  - `RestoreArchived_BringsBackPriorState_VisibleInListAndGet` (archive a dormant record → restore → `dormant` again).
  - `RestoreArchived_NotArchived_NotFound`.
  - `RestoreArchived_NonOwner_403_NothingChanged`.

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryRestoreNoDeleteTests|FullyQualifiedName~MemorySnapshotTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement** as specified, and remove the `clear` block at :442-454.

- [ ] **Step 4: Run until they pass**

  Run the same filter, plus `MemoryNeverDeleteSourceRuleTests`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1C: snapshot restore marks consumed_at and versions only real changes; restore from archive (D6)`

---

## Task 12: MEMARCH1T — database delete triggers (schema v3), recursive triggers, empty allow-list

**Cloud:** ID=MEMARCH1T, Tipo=sicurezza, DependsOn=MEMARCH1B, MEMARCH1C

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Storage/SqliteConnectionFactory.cs:30`. Add an opt-in parameter `bool recursiveTriggers = false`; when true the pragma line also runs `PRAGMA recursive_triggers=ON;`. The default stays off, so the other stores with triggers (`CommercialStore`, `OpportunityStore`, `OpportunityExperimentStore`, `AgentMessageStore`, `OwnerRequestStore`, `OwnerRuleStore`) are unchanged.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`:
  - `Open()` passes `recursiveTriggers: true` and becomes `internal` (for the pragma test);
  - `SchemaVersion = 3` (:20) and a v3 step in `Migrate`, one IMMEDIATE transaction that re-reads the version and ends with `UPDATE memory_schema SET version = 3;`;
  - `EnsureDeleteTriggers(SqliteConnection)` (private), run on every open after the migration, like `EnsureFtsComplete`, so a dropped trigger comes back on the next open:

    ```sql
    CREATE TRIGGER IF NOT EXISTS memory_items_no_delete BEFORE DELETE ON memory_items BEGIN SELECT RAISE(ABORT, 'D6'); END;
    CREATE TRIGGER IF NOT EXISTS memory_item_history_no_delete BEFORE DELETE ON memory_item_history BEGIN SELECT RAISE(ABORT, 'D6'); END;
    CREATE TRIGGER IF NOT EXISTS memory_snapshots_no_delete BEFORE DELETE ON memory_snapshots BEGIN SELECT RAISE(ABORT, 'D6'); END;
    CREATE TRIGGER IF NOT EXISTS memory_embeddings_no_delete BEFORE DELETE ON memory_embeddings BEGIN SELECT RAISE(ABORT, 'D6'); END;
    ```
- Modify: `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryNeverDeleteSourceRuleTests.cs`. Add `AllowList_IsEmpty`.
- Create: `tests/Ryzhuk.Assistant.Tests/Memory/MemoryDeleteTriggerTests.cs` (Slow).
- Modify `[modifica-test]` (the v3 triggers break every test that writes a raw delete, and the version asserts):
  - `Memory/MemoryTemporalTests.cs:77-78`: `Assert.Equal(2, reader.GetInt32(1))` (set by MEMLOCAL1A) → `Assert.Equal(3, …)`; `COUNT(*) == 1` holds.
  - `Memory/MemorySchemaV2Tests.cs` `MigrationV2_FromV1Rows_MapsKindToFormAndDefaultsAreaAndState`: `MAX(version) = 2` → `= 3` (migration tests assert the final version; the v2 mapping assertions are unchanged).
  - `Memory/MemorySchemaV2Tests.cs` `MigrationV2_TwoStoresOpenV1DatabaseAtOnce_MigrateOnceAndBackfillFts`: `version 2` → `version 3`; one row, FTS count 3 hold.
  - `Memory/MemorySchemaV2Tests.cs` `Fts_AfterVacuum_SearchStillMapsToTheRightId`: before its raw `DELETE` of 2 rows, the test runs `DROP TRIGGER memory_items_no_delete;` on its own raw connection (test code, outside the `src/` scan); the reopen at the end re-creates the trigger, which the test ignores. All id assertions unchanged.
  - `Memory/MemorySchemaV2Tests.cs` `Fts_ReinsertSameId_NoDuplicateFtsRow`: same `DROP TRIGGER memory_items_no_delete;` on the test connection before the raw `DELETE`; assertions unchanged.
  - `Memory/MemoryRestoreNoDeleteTests.cs` `RestoreSnapshot_OfPreD6HardDelete_ReinsertsWithoutDuplicatingHistory` (MEMARCH1C): drop `memory_items_no_delete` and `memory_item_history_no_delete` on the test connection before the raw `DELETE`; assertions unchanged.
  - Then grep `tests/` for `DELETE FROM memory_`, `OR REPLACE` and `REPLACE INTO memory_`: no other raw delete exists (checked 2026-10-31 on `main`; the list above covers the tests this plan adds). A new hit means stop and report.

**Interfaces:**
- Consumes: every product delete already removed (MEMARCH1A1, 1A2, 1B, 1C); `EnsureFtsComplete` (MEMLOCAL1A).
- Produces: schema v3; four `*_no_delete` triggers; every `MemoryStore` connection with `recursive_triggers` on, so the implicit delete of a `REPLACE` conflict (`INSERT OR REPLACE`, `UPDATE OR REPLACE`, `REPLACE INTO`) fires the trigger and aborts; `AllowList` empty.

**Declared choices:**
- **The triggers land here, in v3, not in v2.** Under v2 they would abort the deletes that MEMARCH1A2, 1B and 1C remove only later. Here every product delete is already gone (`AllowList_IsEmpty` proves it), so a trigger hit can only be a bug or a bypass.
- **This task waits only for MEMARCH1B and MEMARCH1C**, not for the read routes: it touches no endpoint.
- **`recursive_triggers` is opt-in in the factory.** SQLite fires delete triggers for `REPLACE` conflict deletions only with `recursive_triggers` on; turning it on for every store could change the behaviour of the other stores' triggers. A connection to `assistant.db` opened outside `MemoryStore` does not get it, which is why the `src/` scan (MEMARCH1A1) also flags any `OR REPLACE` aimed at a memory table.
- **No trigger on `memory_fts`.** SQLite does not allow triggers on a virtual table. An FTS `'delete'` command or a `DELETE FROM memory_fts` is blocked by the source scan only; that is harmless because `memory_fts` holds no original data and `EnsureFtsComplete` re-adds missing rows on every open.
- **`VACUUM` and backup are unaffected**: `VACUUM` deletes no rows, and `BackupService.cs:312-315` copies the file.

- [ ] **Step 1: Write the failing tests** in `MemoryDeleteTriggerTests`:
  - `RawDelete_OnEveryMemoryTable_AbortsWithD6` (theory over the four tables: a raw connection to the store file runs `DELETE FROM <table>` → `SqliteException` whose message contains `D6`; row count unchanged).
  - `RawReplace_OnMemoryTables_AbortsWithD6` (theory, on a connection from `SqliteConnectionFactory.Open(cs, recursiveTriggers: true)`): `INSERT OR REPLACE INTO memory_items` with an existing id; `REPLACE INTO memory_embeddings` with an existing `item_id`; `UPDATE OR REPLACE memory_items SET id = '<other existing id>' WHERE id = '<id>'` → each `SqliteException` with `D6`, row counts and both rows unchanged.
  - `MemoryStore_Connection_HasRecursiveTriggersOn` (`PRAGMA recursive_triggers` on `store.Open()` returns 1; on a default factory connection 0).
  - `Store_UpsertsStillWork_WithTriggers` (`SaveEmbedding` twice for one id, `Update`, `ReplaceSummary`, `Archive`, `RestoreSnapshot` all succeed; one FTS row per id).
  - `MigrationV3_OnV2Database_AddsTriggersOnce` (a v2 file opened twice, also concurrently → 4 triggers in `sqlite_master`, version 3, one schema row).
  - `Open_RecreatesADroppedDeleteTrigger` (drop `memory_items_no_delete` on a raw connection, reopen the store → the trigger exists and a raw `DELETE` aborts with D6).
  - `Vacuum_WithTriggers_KeepsRowsAndFtsIds` (`VACUUM`, then the raw FTS join on `m.id` still returns the right id for each word).
  - In `MemoryNeverDeleteSourceRuleTests`: `AllowList_IsEmpty` (`Assert.Empty(AllowList)`; `DynamicSqlAllowList` keeps its two non-memory entries).

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryDeleteTriggerTests|FullyQualifiedName~MemoryNeverDeleteSourceRuleTests"`.
  Expected: the trigger, REPLACE and pragma tests FAIL (no triggers, pragma 0); `AllowList_IsEmpty` already passes once ARCH1B and ARCH1C are merged, and a red one means a delete is still allow-listed: stop and report.

- [ ] **Step 3: Implement** the factory parameter, the v3 step, `EnsureDeleteTriggers` and the `[modifica-test]` edits.

- [ ] **Step 4: Run until they pass**

  Run the same filter, plus `-Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory|FullyQualifiedName~Retention"` and `-Stage fast -NoRestore` (the factory is shared).
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1T: schema v3 D6 delete triggers with recursive_triggers on memory connections; empty allow-list`

---

## Task 13: MEMARCH1D — archive and restore routes, archive list

**Cloud:** ID=MEMARCH1D, Tipo=sicurezza, DependsOn=MEMLOCAL1C2, MEMARCH1B, MEMARCH1C

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/MemoriesEndpoints.cs`. Add:
  - `POST /memories/{id}/archive`;
  - `POST /memories/{id}/restore`;
  - `GET /memories/archive?limit=&cursor=` (mapped before `/memories/{id}`).
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/MemoryQueryParser.cs`. Add `TryParseArchive(IQueryCollection query, out MemoryArchiveQuery parsed, out string? invalid)` (only `limit` 1..200, default 50, and `cursor`, same rules as `TryParse`).
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryRecordViews.cs`. Add `public sealed record MemoryArchiveQuery(int Limit, string? Cursor)`.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`. Add `ListArchived(MemoryArchiveQuery, ActionOrigin, string correlationId) → MemoryPageResult`, audit `memory.archive_read` on deny only.
- Modify: `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs`. Add `PageArchived(MemoryArchiveQuery q) → (IReadOnlyList<MemoryItem> Items, bool HasMore)` (the `Page` SQL with `state = 'archived'` and no area/form filter, same constant cursor fragment), next to `Page`; MEMARCH1T edits other regions of this file.
- Modify: `tests/Ryzhuk.Assistant.Tests/Memory/MemoriesEndpointsTests.cs` (`Routes` and new cases).

**Interfaces:**
- Consumes: `MemoryService.Archive` (MEMARCH1A2), `RestoreArchived` (MEMARCH1C), `MarkSummariesDormantBefore` and summary versioning (MEMARCH1B), the route pattern, `ToHttp`, `MemoryCursor`, `/memories/search` text and hybrid, galaxy (MEMLOCAL1B1-1C2).
- Produces:
  - `POST /memories/{id}/archive`:
    - requires the header `X-Confirm-Id` equal to `{id}`, otherwise 422 `validation_error`, audited deny, nothing changed;
    - no body (any body is ignored, and its length is capped by the existing `MaxBodyBytes`);
    - 200 `{ id, state: "archived", snapshot_id }`;
    - a second call gives 404.
  - `POST /memories/{id}/restore`: 200 `MemoryRecordView`; 404 when not archived.
  - `GET /memories/archive`: 200 `{ items, next_cursor }`, archived only.
  - There is still no `MapDelete` under `/memories`; a test asserts it.

- [ ] **Step 1: Write the failing tests** in `MemoriesEndpointsTests`:
  - `ArchiveRoute_RequiresMatchingConfirmHeader_422_NothingChanged` (missing, different case-sensitive id, duplicated header).
  - `ArchiveRoute_ThenHiddenEverywhere_ThenRestoreBringsBack`: spec §7 "Archive hides". Over HTTP: list, card, versions, search (text and hybrid) and galaxy exclude the record; `/memories/archive` includes it; after restore, all of them include it again.
  - `GetMemoriesArchive_PagesWithCursor_ArchivedOnly` (55 archived, 3 active → 50 + 5, no active id).
  - `NeverDelete_EndToEnd_RowCountsNonDecreasing`: spec §7(b). Run all four operations (forget, retention run, summary replacement, restore) and count every memory table before and after each.
  - `TextSearch_AfterCorrectionSummaryReplacementAndRestore_FindsOnlyCurrentText`: Review Focus 2, full version (moved here from MEMARCH1C: it needs 1C1, ARCH1B and ARCH1C).
  - `Retention_DormantSummary_NotInPromptOrLatestSummary_ButTextSearchable` (HTTP version of the ARCH1B raw-FTS test: `/memories/search?q=` finds the dormant summary).
  - `MemoriesRoutes_HaveNoDeleteVerb`: `DELETE /memories/{id}` gives 405 or 404, and nothing changes.
  - Extend `Routes` (and so the 401 and 403 matrices) with the 3 new routes.
  - Extend `MemoriesRoutes_SentinelTextAndQuery_NeverInAuditOrDenyBody` to archive, restore and archive list (Review Focus 5).

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoriesEndpointsTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement** the routes with the same origin, owner and outcome pattern as MEMLOCAL1B1. Read the confirmation header with `request.Headers["X-Confirm-Id"]`: there must be exactly one value, and it must match the id with `string.Equals(..., StringComparison.Ordinal)`.

- [ ] **Step 4: Run until they pass**

  Run the same filter, plus `-Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Memory|FullyQualifiedName~Retention"`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1D: /memories archive, restore and archive list with X-Confirm-Id`

---

## Task 14: MEMARCH1E — panel Archive view and Restore

**Cloud:** ID=MEMARCH1E, Tipo=sicurezza, DependsOn=MEMARCH1D, MEMLOCAL1D

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Panels/MemoryPanel.cs`:
  - `memDelete` (:132) becomes `memArchive(id)`, which calls `memCall("POST","/memories/"+encodeURIComponent(id)+"/archive")` with header `X-Confirm-Id`;
  - extend `memCall` with an optional headers argument;
  - `memAskDelete` (:113) becomes `memAskArchive`; its inline-confirm text «Eliminare? Ne resta una copia ripristinabile.» (:113) becomes «Dimentica: il ricordo esce dalla memoria attiva ma resta nell'Archivio, da cui puoi ripristinarlo.» and its button «Sì, elimina» (:114) becomes «Sì, dimentica»;
  - the success message «Archiviato.»;
  - the help text (`SectionHtml`, «Puoi correggere o cancellare tutto.») becomes «Puoi correggere tutto; quello che dimentichi va nell'Archivio, non viene mai cancellato.»;
  - add an «Archivio» toggle that lists `/memories/archive`, each row with «Ripristina» calling `/memories/{id}/restore`.
- Create: `tests/Ryzhuk.Assistant.Tests/Panel/MemoryPanelArchiveTests.cs`.

**Interfaces:**
- Consumes: `POST /memories/{id}/archive`, `POST /memories/{id}/restore`, `GET /memories/archive` (MEMARCH1D); `memGalaxyLoad()` (MEMLOCAL1D), which is refreshed after archive and restore.
- Produces: DOM ids `memArchiveToggle` and `memArchiveList`; JS functions `memArchive(id)`, `memAskArchive(id)`, `memRestore(id)`, `memArchiveLoad()`.

**Declared choice:**
- **`Tipo=sicurezza`** (spec §8: every MEMARCH1 task): the panel sends the confirmation header and is the owner's only Forget button.

- [ ] **Step 1: Write the failing tests**
  - `MemoryPanel_Forget_UsesArchiveRouteWithConfirmHeader`: the script contains `"/archive"` and `"X-Confirm-Id"`, and does not contain `memCall("DELETE"`, `memDelete` or `memAskDelete`.
  - `MemoryPanel_ArchiveView_ListsAndRestores` (`"/memories/archive"`, `"/restore"`, `"Ripristina"`).
  - `MemoryPanel_Texts_NeverPromiseDeletion`: `SectionHtml` and `Script` contain no «cancell» (except inside «non viene mai cancellato»), «elimin», «Eliminare» or «Sì, elimina».
  - `MemoryPanel_Archive_SafeDom` (the forbidden list, as in MemoryPanelTemporalTests).

- [ ] **Step 2: Run them to see them fail**

  Run: `-Stage build`, `-Filter "FullyQualifiedName~MemoryPanelArchiveTests"`.
  Expected: FAIL.

- [ ] **Step 3: Implement** as specified, `textContent` only.

- [ ] **Step 4: Run until they pass**

  Run the same filter plus `MemoryPanelGalaxyTests|MemoryPanelTemporalTests`.
  Expected: PASS.

- [ ] **Step 5: Commit** — `MEMARCH1E: panel Forget archives, Archive view with Restore (D6)`

---

## Self-review (done while writing)

- **Spec coverage:**

  | Spec item | Task |
  |---|---|
  | F1: `/memories` + status 200 with Ryzhuk OS down | MEMLOCAL1B1 |
  | F1: card and versions, archived 404 | MEMLOCAL1B2 |
  | F1: area/kind via v2 with the mapping | MEMLOCAL1A |
  | F1: FTS5 perche/perché, VACUUM-safe | MEMLOCAL1A, 1C1 |
  | F1: semantic search declares its step | MEMLOCAL1C2 |
  | F1: galaxy reads `/memories` | MEMLOCAL1C2, 1D |
  | F1: P11 depends on P1 only | MEMDOC1 |
  | F1: owner-only 403 on every route | shared `Routes` matrices, 1B1 → ARCH1D |
  | F1b: Forget = archive | MEMARCH1A2, 1D |
  | F1b: summary = version | MEMARCH1B |
  | F1b: retention = dormant | MEMARCH1B |
  | F1b: restore `consumed_at` | MEMARCH1C |
  | F1b: guard test (source scan + database triggers) | MEMARCH1A1, 1T |
  | F1b: Archive view + Restore | MEMARCH1D, 1E |
  | F1b: façade | MEMARCH1A2 |
  | §7: always-local, spy embedder, never-delete (a)+(b), archive hides, owner-only, Slow | covered by name above |

  - §7 recall-quality fixture and confidential prompts belong to F3/F2 and are not in this plan.
  - The DEC entry (spec §2) is in MEMDOC1.
- **Step scan:**
  - Every task has the red run, then green, then a commit.
  - The tests that are only sketched (MEMLOCAL1A Step 1 comments) say exactly what to arrange and assert.
  - The `[modifica-test]` edits name file:line and the exact old → new assertion; plain renames are listed separately.
  - Every test is owned by a task that has all the routes and store behaviour it needs (the cross-task tests sit in MEMARCH1D; the trigger tests and their `[modifica-test]` list in MEMARCH1T).
- **Type consistency:**
  - `MemoryItem` gains only optional trailing parameters, so no existing call site changes.
  - `MemoryRecordView.Kind` is always the form.
  - `MemoryStates` strings match the SQL literals.
  - Every result type is defined where it is first produced: `MemoryPageResult`, `MemoryStatusResult` (1B1), `MemoryRecordResult` (1B2, `Versions` returns the existing `MemoryHistoryResult`), `MemorySearchRecordsResult`/`MemorySearchHit` (1C1), `MemoryGalaxyResult`/`MemoryAreaCount`/`GalaxyNodeView` (1C2), `MemoryArchiveQuery` (ARCH1D); `RestoreArchived` returns `MemoryItem?` (store) / `MemoryResult` (service).
  - `RetentionRunSummary` rename is limited to MEMARCH1B.
- **Review Focus:** 6 items, each with a named test in its owning task.
- **Proportion:** 14 tasks. The largest is MEMARCH1A2 (store + service + façade + about 25 renamed call sites), estimated at 400-450 diff lines with tests; MEMARCH1D (routes + archive list) and MEMARCH1T (v3 + pragma + test edits) are each about 300; every other task is under about 350. MEMARCH1B/1C run in parallel; their only shared file is the guard test, edited on non-adjacent allow-list lines.

## Review fixes 2026-10-31

1. [HIGH] Bypassable never-delete guard → MEMARCH1A1 (Task 8): file+method+count allow-list, `StrictPattern` over Core/Memory and Core/Retention, `MemoryTablePattern` over all `src/` (quotes, brackets, schema prefix, multi-line, ALTER DROP/RENAME, FTS command column), `DynamicSqlPattern` with a two-entry non-memory list, `DbFilePattern` for `File.Delete/Move/Replace` of the db, `-wal`, `-shm`, and `Patterns_CatchKnownBypasses`; runtime `BEFORE DELETE ... RAISE(ABORT,'D6')` on the four tables plus `RawDelete_OnEveryMemoryTable_AbortsWithD6` → MEMARCH1T (Task 12, was in MEMARCH1D), schema v3 (deviation: not v2, because the triggers would abort the deletes 1A2/1B/1C remove later).
2. [MEDIUM] `RevertTrustChange` deleted a history row → MEMARCH1A1: `UPDATE ... SET reverted_at`, readers filter `reverted_at IS NULL`, tests in `MemoryTrustRevertTests`; the allow-list ends empty (`AllowList_IsEmpty`, MEMARCH1T, Task 12) and has no permanent entry (Global Constraints D6 line).
3. [MEDIUM] DAG test dependencies → `TextSearch_AfterCorrectionSummaryReplacementAndRestore_FindsOnlyCurrentText` and the HTTP `..._ButTextSearchable` test moved to MEMARCH1D; ARCH1B keeps a raw-FTS variant (`..._ButInFts`); Review Focus 2 updated.
4. [MEDIUM] Incomplete `[modifica-test]` lists, rename vs forwarder → full file:line lists with old → new assertions in MEMARCH1A2 (Task 9) and MEMARCH1B (Task 10), "none expected, stop if red" in MEMARCH1C; decision: rename `Delete` → `Archive`, no forwarder (Global Constraints).
5. [MEDIUM] sha256 of the query in audit → removed; MEMLOCAL1C1 audits `mode q_len terms results` only and the sentinel test asserts the query's SHA-256 hex is absent (Global Constraints audit line).
6. [MEDIUM] MEMARCH1E type → `Tipo=sicurezza` (DAG row and Task 14 Cloud line, declared choice).
7. [MEDIUM] `GetRecord` must read not-archived rows → MEMLOCAL1B2 uses `Get(id, includeInvalidated: true)` (non-archived after 1A); test `GetMemoryRecord_Dormant200_Archived404` (also `/versions`).
8. [MEDIUM] Interim guards → MEMARCH1A2: `AND state <> 'archived'` on `ReplaceSummary`, `DeleteSummariesUpdatedBefore`, `CountSummariesUpdatedBefore`, `ReadItemAnyState` in `RestoreSnapshot`, test `InterimGuard_RetentionAndSummaryReplacement_KeepArchivedRows`; batch rule (A2+1B+1C land together) in Global Constraints. FTS delete trigger: deviation, not added, because SQLite cannot put triggers on a virtual table: an FTS delete is blocked by the source scan only, harmless because `memory_fts` holds no original data and `EnsureFtsComplete` rebuilds missing rows on open; the id-keyed FTS joins on `m.id`, so an orphan FTS row can never surface a record (Task 2).
9. [MEDIUM] FTS on rowid drifts after VACUUM → `memory_fts(id UNINDEXED, …)` with upsert triggers and `EnsureFtsComplete` (Task 2), joins on `m.id` (Task 5), tests `Fts_AfterVacuum_SearchStillMapsToTheRightId` (Task 2) and `Vacuum_WithTriggers_KeepsRowsAndFtsIds` (MEMARCH1T, Task 12).
10. [MEDIUM] Task size → 1B split into 1B1 (list + status, Task 3) and 1B2 (card + versions, Task 4); 1C split into 1C1 (text search, Task 5) and 1C2 (hybrid + galaxy, Task 6); ARCH1A split into ARCH1A1/ARCH1A2; the 1D contrast step is a local-only coordinator pre-step with the values in the brief (Task 7).
11. [LOW] Restore uses `GetIncludingArchived`/`ReadItemAnyState` → MEMARCH1A2 (interim) and MEMARCH1C (`RestoreSnapshot`, `RestoreArchived`).
12. [LOW] Undefined types and keyset SQL → `MemoryStatusResult`, `MemoryCursor`, `MemoryQueryParser.TryParse` rules (Task 3), `MemoryRecordResult`, `Versions → MemoryHistoryResult` (Task 4), `RestoreArchived → MemoryItem?/MemoryResult` (Task 11), `MemoryArchiveQuery` + `TryParseArchive` + `PageArchived` (Task 13); `Page` has a no-cursor base SQL plus a constant cursor fragment and test `GetMemories_FirstPageWithoutCursor_NewestFirst` (Task 3).
13. [LOW] "Invalidated active only" wording → the `includeInvalidated: true` paths are described as "not-archived" everywhere (Tasks 2, 4, 9); `ReplaceSummary` revives a dormant summary (`state='active', prior_state=NULL`) and test `ReplaceSummary_DormantSummary_RevivesActiveSameId` (Task 10).
14. [LOW] `MemoryPanel.cs:113-114` «Eliminare?…»/«Sì, elimina» → MEMARCH1E renames `memAskDelete` → `memAskArchive`, new texts «Dimentica: …»/«Sì, dimentica», and `MemoryPanel_Texts_NeverPromiseDeletion` checks both are gone (Task 14).

Re-review fixes (2026-10-31, second round):

- S1 [MEDIUM] REPLACE skipped the v3 delete triggers (`SqliteConnectionFactory.cs:30` never sets `recursive_triggers`) → MEMARCH1T: opt-in `recursiveTriggers` in the factory, on in `MemoryStore.Open`; tests `RawReplace_OnMemoryTables_AbortsWithD6` (INSERT OR REPLACE, REPLACE INTO, UPDATE OR REPLACE) and `MemoryStore_Connection_HasRecursiveTriggersOn`; `OR\s+REPLACE\s+(?:INTO\s+)?` + `Name` added to `MemoryTablePattern`; `UPDATE OR REPLACE memory_items` and `DROP TRIGGER IF EXISTS memory_items_no_delete` added as bypass positives (MEMARCH1A1); the "closed by v3 triggers" wording now says REPLACE is closed only on `MemoryStore` connections, the scan covers the rest.
- S2 [MEDIUM] v3 breaks more tests → MEMARCH1T `[modifica-test]` lists old → new for `MemoryTemporalTests:77-78`, `MigrationV2_FromV1Rows_…` and `MigrationV2_TwoStoresOpenV1DatabaseAtOnce_…` (version 2 → 3, the final version), `Fts_AfterVacuum_…`, `Fts_ReinsertSameId_…` and `RestoreSnapshot_OfPreD6HardDelete_…` (drop the trigger on the test's own connection before the raw `DELETE`), plus a grep-and-stop step.
- S3 [LOW] Triggers no longer wait on MEMLOCAL1C2 → new Task 12 MEMARCH1T (v3 triggers, pragma, `AllowList_IsEmpty`, `Open_RecreatesADroppedDeleteTrigger`), DependsOn MEMARCH1B, MEMARCH1C; MEMARCH1D (Task 13) keeps only the routes; DAG row added; rounds R5 1C2, ARCH1T; MEMARCH1E is Task 14.
- S4 [LOW] Interim guard missed the snapshot delete at `MemoryStore.cs:517` → MEMARCH1A2 adds `AND item_id NOT IN (SELECT id FROM memory_items WHERE state = 'archived')`; `InterimGuard_RetentionAndSummaryReplacement_KeepArchivedRows` asserts the archived item's snapshot count is unchanged.
- S5 [LOW] `RevertTrustChange` skipped archived items (:304 `includeInvalidated: false`) → `ReadItemAnyState` moved to MEMARCH1A1 and used at :304, the source check (:305, :315) stays the guard; test `Revert_AfterArchiveBetweenPromotionAndFailure_StillRevertsSource`. Wording: SQLite has no triggers on virtual tables, so an FTS delete is stopped by the scan only, harmless because FTS is rebuilt on open (Task 2 declared choice, item 8).
