# MCPPIN1FIX1 report
Base task/MCPPIN1 a7dfb4a; head 1e4e9e7 (+ this report).
Fix: removed MCP tool keeps its approved hash in table mcp_tool_pin_tombstones (written by ToolStore.Delete, cleared by Upsert and DeleteBySourceServer); refresh first-sight checks it; different hash or NULL hash = changed (OFF, mcp.tool.approve_hash request); identical = as before.
Red first: 3 of 5 new tests red (drop-relist, restart/unreadable, import). Mutation (tombstone write disabled): same 3 red; reverted.
Verify: -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage fast -NoRestore exit 0 "Passed: 7172, Failed: 0, Skipped: 34". Slow classes not run (none touched).
Files: Core/Mcp/McpServerRegistry.cs, Core/Storage/ToolStore.cs, tests/Mcp/McpToolPinTests.cs (+134/-6).
Criteria 1-3 (drop-relist, identical, restart/NULL), 4 (import test), 5 (mutation), 7: proved above.
Review (diff vs task/MCPPIN1 and full origin/main...HEAD): VERDICT: pass (code); VERDICT: pass (security).
Open LOW (not fixed, out of scope/cap): L1 two concurrent RefreshAsync of one server can lose the tombstone (no per-server serialization); fix = keyed semaphore or conditional first-sight write. L2 ToolRegistry.ApplyCreate does not check MCP id vs sourceServer (owner-approved path). Minor: Upsert+tombstone delete not in one transaction (harmless).
Why not in the bot: pure C# store logic, no script or model step added.
