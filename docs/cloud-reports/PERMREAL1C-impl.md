# PERMREAL1C implementation report

Task: enforce `repo_read` (spec permessi-reali sec. 4.2). Commits: bced799 (red tests + seams), 71e6aa0 (production code).

DONE
- `Policy/RepoReadGate.cs`: one check (capability repo_read, G0, inScope true, fail closed if the check throws). `Policy/DeferredPermissionPolicy.cs` breaks the DI cycle AssistantService -> MissionService -> MissionRunner -> IPermissionCheck (the first red run hung on it).
- `IsolatedCloneManager.CreateAsync` / `CreateAtCommitAsync` (new `CloneAtCommitErrors.PermissionDenied`): check right after the allowlist lookup, before any directory or process call.
- `RepositoryMapContextProvider.BuildAsync`: empty context when off. `MissionRunner`: re-check before every turn (after the emergency stop) and before every tool call; pause with an Italian reason via `ApplyStop` (audit `mission.pause`).
- `CodingAgentsEndpoints` GET /self-inspection: origin via `TryParseOrigin`, 403 when off. A request without origin headers is now 400 (like the other endpoints); the existing 200 test sends the headers.
- `repo_read` removed from `PermissionCatalog.NotYetEnforced`; three existing tests that listed it in the marker were updated (marker list, theory data, not_enforced example now git_commit).
- Tests: `Policy/RepoReadPermissionTests.cs` (8), `Architecture/RepoReadSourceRuleTests.cs` (2), shared helper `Policy/TestPermissionChecks.cs`; 9 existing test files pass `TestPermissionChecks.Allow`.

GATE
- build PASS 0 warnings; brief filter: Passed 3199, Failed 0, Skipped 51; `-Stage fast -NoRestore`: Passed 10789, Failed 0, Skipped 34.

RISKS / NOTES
- `MissionRunner.cs` carries a whitespace-only reformat (97 lines in `ExecuteToolCallAsync`) because the pre-commit `dotnet format` check failed on that untouched region.
- Mission and endpoint tests are Slow host tests; they ran green here on Linux.
