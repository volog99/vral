# MCP1REV - security review of origin/review/MCP1 (dad292a), read-only
Verdict: CHANGES (1 HIGH, 3 MED, 4 LOW). Reviewed by revisore-sicurezza + coordinator.

## Findings
- HIGH-1 McpServerPin.cs:407,483-485 (FileAt checks only args[0]): interpreter as trampoline. `node <npm>/bin/npx-cli.js -y evil@latest` (also npm-cli.js, pipx __main__.py, `dotnet sdk/dotnet.dll tool exec`) passes: pinned on node.exe + the script hash, later args get only the '@' check. Re-opens every Refused launcher and floating dist-tags; IsPackageLauncher("node") is false so it also runs in host cwd (project .npmrc). Fix: refuse known launcher entry scripts / toolchain trees, restrict scripts to an owner MCP root; add negative tests (none today).
- MED-2 ToolRegistry.cs:302-315 RestoreFrom (via /tools/import ToolsEndpoints.cs:145-183) and McpServerRegistry.cs:521-532 write State, DefinitionSha256, ChangeAlarm and pin columns verbatim, skipping ValidatePatch. Scenario: definition change forces tool OFF + alarm; owner imports an older export; tool is ON with old hash and no alarm. Restoring a pre-MCP1 snapshot nulls the pin and the next refresh re-pins whatever is on disk. Fix: never import definition/alarm/pin for MCP rows; validate any ON.
- MED-3 McpGatewayClient.cs:129-151: child ProcessStartInfo inherits the full host env (no ProcessEnvironmentAllowlist.Apply, no HOME redirect). Third-party npx/uvx package sees GITHUB_TOKEN, cloud keys, SSH_AUTH_SOCK. Pre-existing, but the env-allowlist requirement fails and no test covers it. Fix: apply allowlist, point HOME/USERPROFILE to the launch dir, test a host-only var is absent.
- MED-4 McpServerRegistry.cs:363-381: a legacy tool row with DefinitionSha256 == null and State On keeps On on first refresh, and the hash is then stored without alarm (the alarm only fires when a hash already exists). Fix: null hash + On => force OFF.
- LOW-5 McpLaunchDirectory.cs:128-137,173-197: Release does not check the directory itself is a reparse point; a launched package can swap its cwd for a junction, host then recurses into the target. Enumerate-then-recurse race. Fix: IsReparsePoint check before recursing.
- LOW-6 McpServerRegistry.cs:198-225 ApplyCreate not insert-only: a second pending create for the same id overwrites a live server's command/pin while its ON tool rows survive.
- LOW-7 McpServerRegistry.cs:240,263 audit detail carries ex.Message (paths/free text), not ids only.
- LOW-8 Emergency stop: no direct check in the MCP refresh/call path (children are registered for kill; PolicyEngine gate not verified for /tools call path). Exact-version pins cover only the top package (transitive deps float; node entry-file imports unhashed): document in NEXT.md.

## Checked and sound
Pin over executable+args, '@' response files, UNC/device/ADS text, archive specs, bun/bunx/deno refused, .cmd metacharacters, unique exclusive launch dirs, reparse-safe stale sweep (top level), narrow write-backs (SetPinIfUnset, UpdateRefreshState, RecordInvocation), outputs labelled Untrusted, change alarm text escaped/bounded.

## Gates (Linux, pwsh verify.ps1)
- BUILD PASS (107.3s): 0 errors, 0 warnings
- TEST PASS fast (108.5s): Passed 6571, Failed 0, Skipped 34
- TEST PASS (8.8s) -Filter Mcp: Passed 365, Failed 0

New recurring-finding classes: (a) interpreter as trampoline; (b) bulk import/restore writing security columns unvalidated.
