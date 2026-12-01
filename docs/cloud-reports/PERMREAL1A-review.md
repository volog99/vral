# Review PERMREAL1A - revisore-sicurezza

Verdict: APPROVE
Head: 907e339

Range reviewed: `git diff 63fe33f..907e339` (10 files, +359/-19). Brief criteria 1-6, spec permessi-reali §4.3 and §5 row PERMREAL1A.

## Blocking findings
None.

## Optional findings (non-blocking, follow-up)
- LOW (same class as GAP-S2, "read surface shows a marker name as on"): `src/Ryzhuk.Assistant.Core/Nodes/NodeService.cs:108-116` (`FromPermission`, `Status = RyzhukJson.EnumLabel(entry.State)`) serves `GET /v1/assistant/nodes/permission:memory_read` (`NodesEndpoints.cs:28-33`, NodeService answers before the graph fallback) with `status: "on"`, while `GET /graph` now shows the same node `blocked` and the engine denies it (step 0.6). `GET /config` also still returns the raw `state: "on"`. Scenario: the owner or a CLI client reads the node detail, sees "on"/"off" and believes the toggle controls memory reads. No decision impact (PolicyEngine 0.6 still denies), no panel caller of `/nodes/` found, and neither surface is in the spec §4.3 list, so it is not a regression of this slice. However the new comment at `src/Ryzhuk.Assistant.Core/Policy/PermissionCatalog.cs:76-77` says "every read surface ... shows a marked name as not enforced", which is not true for these two. Fix: in a follow-up, make `FromPermission` use `PermissionCatalog.IsEnforced(name)` (e.g. status `not_enforced` or `blocked`), or narrow the comment to the three surfaces actually covered.

## Checks done
1. Decisions outside the marker unchanged: `IsEnforced` is used only in the three read surfaces (PermissionsEndpoints GET/PATCH response, GraphService:191, PermissionSyncService:192); `PolicyEngine.cs:99` still reads `NotYetEnforced`; `EffectiveState`, PatchConfig validation and PolicyEngine are untouched. The only decision change is `governor_manage` -> always deny at step 0.6.
2. governor_manage owner flows: no `"governor_manage"` literal or computed `*_manage` capability in src outside the catalog and the sync D8 list (excluded files); no caller passes it to the engine (spec D2: "nessun effetto pratico oggi"). `ryzhuk_os_control` scope `-governor` is independent. Denial is fail-closed.
3. Policy coverage: `NotYetEnforcedPermissionTests.cs:18` adds governor_manage to `AuditedLabels`; the theory iterates every origin x mode x {G0,G1} x owner-rule verdicts with `Permission = On`, asserting Deny, the step 0.6 reason and `Audit = true`.
4. JSON compatibility: `PermissionView` keeps `state` (type-level `JsonStringEnumConverter`), `scope`, `owner_command_only` in the same order, adds `enforced` and `effective_state`; `PermissionEntry` untouched; no `JsonUnmappedMemberHandling.Disallow` on PermissionEntry so a GET body round-tripped into PATCH still parses; RegistryIntegrationTests deserialize GET into `Dictionary<string, PermissionEntry>` (extra fields ignored). No JSON schema for /permissions. PATCH `result` unchanged; `not_enforced` contains only body keys that are in the constant marker (no echo of arbitrary input; unknown names are rejected earlier by PatchConfig).
5. Sync payload: marker names travel "off" regardless of state; scope unchanged; existing race tests use a `read_files`-only matrix so `IsOn/IsOff` helpers are unaffected. New test `PermissionSyncRaceTests.NotEnforced_marker_names_travel_off_...` asserts memory_read and governor_manage "off", read_files "on" with scope, write_files "off".
6. Source rule test: exemption and its OwnerCommandOnly assert removed; `Problems` keeps both branches (missing site, stale marker) and its temp-dir self-test still exercises both. governor_manage has no quoted literal in scanned src (only comments, stripped), so the stale check passes; adding a real site would turn it red. Stricter than before.
7. Tests can fail: GET test asserts memory_read and governor_manage `enforced=false`/`not_enforced`; graph test asserts both `blocked` with state on and read_files `idle`; sync test asserts both "off". Removing either name from the marker or reverting any surface to state-only fails at least one of criteria 1, 3, 4 (trace by reading; the "exactly the marker" and "every marker name" assertions are tautological w.r.t. marker content but are backed by the hard-coded lists in `Marker_holds_exactly_...` and `AuditedLabels`).
8. Leaks: new fields are booleans and constant strings; no tokens, paths or input echoed. Routes stay in the bearer-protected group. New host test classes tagged Slow and use temp data roots with `TestDirectories.DeleteRecursive`.

Not run: tests (coordinator runs the gate).

New finding class for RECURRING-FINDINGS: none new (the optional item is the GAP-S2 "label shown as a control" class on a surface outside the listed ones).
