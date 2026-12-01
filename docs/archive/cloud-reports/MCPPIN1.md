MCPPIN1 report. base 8af08ba, head d565006 (before this report commit). Status: DONE except RESTA item 1.
Gate: verify -Stage build PASS 0 warn; -Stage fast -NoRestore PASS 7167 passed 0 failed. Slow Mcp classes not run here (Linux): none touched.
Files: ToolDescriptor.cs, ToolStore.cs (column approved_definition_sha256), ToolRegistry.cs (import clears pin), McpServerRegistry.cs, new McpToolPin.cs, new McpToolPinTests.cs, McpServerPinFixTests.cs (+approve step).
C1 hash: McpToolPinTests Schema_key_order.../Description_change (red before code: First_sight/Rug_pull "Strings differ", 4 red of 10).
C2 first sight: refresh loop `approvedHash = definitionHash` for new tool (allowlist rule unchanged); test First_sight_records_the_pin.
C3 rug-pull: Rug_pull_blocks_the_tool...: OFF, CheckToolUsable/CallToolAsync refuse code mcp_tool_pin_mismatch, approval kind mcp.tool.approve_hash with old+new hash (no description text), approve re-pins.
C4 unchanged: Unchanged_tool_after_refresh...; C5 persistence + fail closed: Pins_survive_a_restart...
C6 mutation (hash over name only) turned Rug_pull + Description_change + Second_refresh red ("Assert.NotEqual() Failure: Strings are equal"); reverted.
Review: revisore-codice findings (1 major dead end for hash-less rows, 2 minor) fixed + tests; revisore-sicurezza findings 2,3(partly),4,5 fixed; not re-reviewed after fixes.
RESTA: (1) MEDIUM drop-then-relist: a tool absent in one refresh is deleted with its pin, so relisting with a new description is first sight and auto-pinned (OFF, owner can re-enable by PATCH). Needs a pin tombstone; not done (diff cap). (2) no test that import drops a pre-set pin. (3) ApplyToolApprove writes whole row (narrow race, LOW).
OWNER DECISION: existing test Owner_reenabling_an_alarmed_tool... got an approve step: enabling a changed tool now requires hash approval (brief rule); the old patch-only re-enable is refused by design.
Approved tool stays OFF after approval; owner re-enables via tool patch. Why not in bot: deterministic code, no model step.
