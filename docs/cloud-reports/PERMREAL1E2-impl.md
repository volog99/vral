# PERMREAL1E2 - implementation report

Task: apply `memory_delete` (forget = archive, DEC-042 D6) and add the IL-based architecture rule on `MemoryStore` (R1 of PERMREAL1E review 2).

## Files
- `src/Ryzhuk.Assistant.Core/Policy/MemoryDeleteGate.cs` (new, shape of `MemoryWriteGate`, G2, inScope true per D7).
- `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs`: `DenyDelete`, called in `Archive` and `ArchiveConfirmed` after the owner check and before any archive/snapshot write (`ArchiveConfirmed` also reaches `Archive`, which re-checks: the check right before the write).
- `src/Ryzhuk.Assistant.Core/Policy/PermissionCatalog.cs`: `memory_delete` removed from `NotYetEnforced`.
- Tests: `Policy/MemoryDeletePermissionTests.cs`, `Architecture/MemoryStoreIlRuleTests.cs`, `Architecture/PlantedStoreCallers.cs`, `Architecture/MemoryStoreMethodClassification.cs` (one read/write classification, now used by the read, write and IL rules); marker lists in `NotYetEnforcedPermission*` lose `memory_delete`; tests that used `memory_delete` as a marked name now use `git_commit`.

## Callers of the store archive methods
`MemoryStore.TryArchive/UndoArchive/Archive` are called only from `MemoryService.Archive` (endpoints DELETE `/working-memory/{id}` and POST `/memories/{id}/archive` go through `Archive`/`ArchiveConfirmed`). `RetentionCenter` only marks old session summaries dormant (owner retention policy, not an archive): allowed per method in the IL rule. No other caller (proved by the IL rule).

## Red lines (test: commit fe03b16)
- Crit 1: `Archive_creates_no_archive_and_no_snapshot_when_memory_delete_off(method: "Archive")` -> `Archive: outcome Ok` (expected Denied).
- Crit 2: `Archive_follows_mode_table`, `Throwing_check_denies_and_archives_nothing`, `Non_owner_never_reaches...` red: `Expected: Denied / Actual: NotFound|Ok`. `Archive_unchanged_when_on` stays green (on = unchanged).
- Crit 3: `Off_text_is_pinned` red before the wiring (`Expected: Denied`).
- Crit 4: `Memory_store_is_referenced_only_by_memory_service_or_allowed_methods` green on current code; mutation (alias `var rogue = _memory; rogue.TryArchive(...)` in `RetentionCenter.Purge`, reverted) gave `RetentionCenter.Purge -> MemoryStore.TryArchive` while the regex write rule stayed green. `Planted_aliases_and_compiler_generated_callers_are_detected` proves alias, awaited store, partial, lambda, iterator, method group, returned store, ctor.
- Crit 5: `NotYetEnforcedPermissionSourceRuleTests.Marker_holds_exactly_...` and `Every_catalog_permission_has_a_site_...` red (`Actual: [..., "memory_delete", ...]`) until the catalog change.

ERRORE: asserted the wrong Italian word (negata vs negato) in my own test, and the first IL classification check included the store's own private callees -> read the text I pinned and limit a rule to the callers it targets.

## Review round 1 fixes (task/PERMREAL1E3)
- M1: `MemoryService.RestoreSnapshot` reads the snapshot (immutable) before any write; when it carries the archived state it also asks `DenyDelete` (memory_delete) after the owner and `memory_write` checks. `RestoreArchived` only un-archives (no forgetting), so it needs no memory_delete. Dormant and in_conflict states do not remove an item from active use.
  Red: `Restoring_an_archived_snapshot_needs_memory_delete` -> `outcome Ok ` (expected Denied) at MemoryDeletePermissionTests.cs:235 before the fix. Companion `Restoring_an_active_snapshot_does_not_need_memory_delete` stays green (undo of a forget works with the toggle off).
- M2: `MemoryStoreIlRuleTests` builds the expected set from `src/*/*.csproj` and loads each assembly from the test output by path; a missing one fails with its name (`Every_src_assembly_is_scanned`, plus a planted missing name). `Ryzhuk.Assistant.Tray` (net10.0-windows WinExe, not loadable here) is the single justified entry in `NotLoadable`, with a source fallback: its sources must not name `MemoryStore`.
  Red by mutation (planted `var t = store; t.List();` in Host/Program.cs, reverted): `MemoryStore referenced outside MemoryService ... : PlantedHostStoreUse.Run -> MemoryStore.List`.
- L2: the allow list is keyed by `TypeKey(assembly name, full name)`. Red by mutation (bare full-name lookup, reverted): `Allow_list_matches_the_type_identity_not_the_bare_full_name` -> `Expected: ["Planted.Run -> MemoryStore.Insert"] / Actual: []`.
- L3: `Delete_route_archives_nothing_when_memory_delete_off` (Slow trait on the method; real host, engine and ledger): 403, no snapshot, item active, one `permission.denied`. Red by mutation (memory_delete check disabled in `Archive`, reverted): `200 {"id":"mem-...","archived":true,"snapshot_id":"snap-..."}`.
- L1 (documented limit, unchanged): the IL rule sees method tokens of call/callvirt/newobj/ldftn/ldvirtftn only; `dynamic` call sites and expression trees (`ldtoken` of a method) are not seen. The source rules and review cover them.

ERRORE: the first M2 design relied on the compiler's AssemblyRef list, which omits projects whose types are never used; the expected set must come from the project files, not from what the compiler emitted.

Gate lines (round 1, 2026-11-28): `-Stage build` BUILD PASS (77.7s): 0 errors, 0 warnings. Memory filter: `Passed!  - Failed: 0, Passed: 999, Skipped: 1, Total: 1000`. `-Stage fast -NoRestore`: `Failed: 1, Passed: 11288, Skipped: 34, Total: 11323`; the one failure is `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`truncated: phases[13].tasks`, docs/ROADMAP.json size; file not touched by this task, its stack points at the sibling worktree permreal1e: pre-existing, not caused by this change). PREPR: see coordinator run.
