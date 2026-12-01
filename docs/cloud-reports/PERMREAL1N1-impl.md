# PERMREAL1N1 implementation report

Fix: `MemoryService.MarkConflicts` asks `MemoryWriteGate` (action `memory.conflict_mark`) again inside `_stateChangeGate`, right before the `memory.conflict_detected` audit and `TryMarkConflict`. A denial (toggle off, locked/safe_mode, paused, emergency stop, throwing check) skips the pair: no state change, no applied-verdict audit; the check writes the `permission.denied` row (ids/action only).

Red lines (before the fix, commit dc30eab):
- Toggle_off_between_verdict_and_marking_marks_nothing: `Assert.All() Failure: 2 out of 2 items in the collection did not pass.`
- Emergency_stop_between_verdict_and_marking_marks_nothing (locked, safe_mode, paused, emergency_stop): same `Assert.All() Failure: 2 out of 2` each.
- Throwing_recheck_marks_nothing: same.
- Marking_unchanged_when_allowed: green before and after (regression guard, production default engine).

Gate: build PASS 0 warnings; test filter Memory: `Passed! Failed: 0, Passed: 1006, Skipped: 1`.
ERRORE: ho tolto per sbaglio una using con sed (Runtime) -> ricontrollare le using dopo ogni sed.
