# MCP1FIX - fixes for MCP1REV on task/MCP1FIX (base origin/review/MCP1)
Per-finding (red line = first failing run; detail in MCP1FIX-A/B/C/D.md):
- HIGH-1 trampoline: FIXED. Interpreter script only under owner root <data>/mcp-servers, launcher/runner entry scripts refused, later args filtered, empty launch cwd. Red: Interpreter_naming_a_package_launcher_entry_script_is_refused (23 cases).
- MED-2 import/restore: FIXED. MCP rows arrive OFF, no hash/alarm/pin, validated, skips audited by code; fake-provider id collision closed. Red: "Expected: Off Actual: On".
- MED-3 child env: FIXED. ProcessEnvironmentAllowlist + HOME/USERPROFILE to launch dir. Red: Child_environment_drops_host_only_variables...
- MED-4 legacy null hash ON: FIXED, forced OFF + alarm. Red: "Expected: Off Actual: On".
- LOW-5 launch dir reparse check: FIXED. Red: Release_does_not_follow_a_launch_directory_that_was_swapped_for_a_link.
- LOW-6 insert-only create: FIXED (mcp_server_exists). Red: "No exception was thrown".
- LOW-7 audit ids/codes only: FIXED. Red: DoesNotContain failure.
- LOW-8 emergency stop: registry check added (HTTP path already gated), stop ctor param now required, production-container test; NEXT.md documents transitive-dependency float. Red: "Expected: 1 Actual: 3" connects.
Review (revisore-sicurezza, 2 rounds): R1 2 MED (fake-provider import, runner denylist) fixed; R2 2 MED (server id vs built-in prefix takeover, shell-escape tokens in later args) fixed. No third review run on the R2-fix delta: verdict for that delta is NOT independently confirmed.
Gate (Linux, own run on final tree): BUILD PASS 0 warnings; fast Passed 6824 Failed 0 Skipped 34; -Filter Mcp Passed 618 Failed 0.
RECURRING-FINDINGS: trampoline and bulk-import classes added (reviewer also named: dispatch by id ignoring provider; shell-escape token evasion - not yet added).
Open lows: LastError/call outcome still return raw ex.Message to API callers; multi-word/metachar later args now refused (owners lose e.g. `start`, `-p 8080`); renamed runner copies undetectable; interpreters like others not on list; Windows-only paths untested; owner must create <data>/mcp-servers; the previous python heredoc in part A broke a process rule once.
