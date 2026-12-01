---
paths:
  - "tests/**/*.cs"
---

# Test rules (time-based and concurrent tests)
- Order events with explicit gates (`TaskCompletionSource`, `SemaphoreSlim`, `ManualResetEventSlim`, a fake clock); never with `Task.Delay`/`Thread.Sleep` as the ordering mechanism. A sleep that "usually" wins the race is a flake waiting for a loaded machine.
- Waiting for an outcome: poll a condition with a generous deadline (`SpinWait`/loop with short step) and fail with the last observed state; never assert after one fixed delay. A deadline is a ceiling, not a synchronisation.
- Never raise a timeout blindly, and never delete, skip or loosen an assertion to make a test pass; find the root cause (static or shared state, ordering, a real race in `src/`). The `guard-tests` hook blocks an edit to an existing test that removes `[Fact]`/`[Theory]` or `Assert.` calls or adds a `Skip`/`#if false`; a brief that really changes a test says `[modifica-test]`. Security-test cases (hostile pass, 401): `security.md`.
- A red gate is handled by the `gate-rosso` skill (classify, bisect with exit 125, 2 rounds, park).
- Static or shared state (singletons, env vars, temp paths, ports, cwd) is per-test: unique temp dir and port per test, restore env in `Dispose`, no test depends on another.
- Concurrency tests drive the interleaving deterministically (gates at the racing points) and still run the real concurrent callers (16 workers, cancel + two callers) where the contract requires it.
- Real git/process/Kestrel/host classes carry `[Trait("Category","Slow")]` and a bounded timeout from a named constant.
- A test that fails once and passes alone is not a clean green: it goes in the flaky log and opens a follow-up task (see AGENTS.md); reproduce with `scripts/load-repro.ps1`, two identical failures are a real failure.
- Prove each new test can fail once (red first); no vacuous tests; never assert raw audit counts.
- Security tests (Fabric, EmergencyStop, Security) are never added to `docs/process/FLAKY.txt`.
- Empty field, always (METODO1): every optional input or field has a test with it empty, null and missing; an empty optional value takes its safe default and never breaks the operation (gate, approval and authority fields still fail closed: `security.md`).
- Only invented data in tests (names, emails, documents, paths); never the owner's real data or the real data dir.
- Fixed randomness: "now" through a fake `TimeProvider`, seeded `Random`, fixed GUIDs and hashes wherever an assertion depends on them.
- Speaking assertions: a failure message carries the observed values; a test that starts threads or tasks collects their exceptions and asserts them, so an intermittent red names its cause.

## Windows test patterns (DEC-032; each one failed on a Windows run at least once; verify locally with `scripts/verify.ps1`, CI runs only when the owner starts it by hand, DEC-033)
- A live file the host writes (audit.jsonl, *.db) is read with `TestDirectories.ReadSharedText/ReadSharedLines`, never `File.ReadAllText/ReadAllLines` (sharing violation while the host appends).
- A data root a host used is deleted with `TestDirectories.DeleteRecursive` (clears SQLite pools, retries), never a bare `Directory.Delete`.
- Simulating a broken audit ledger: `TestDirectories.ReplaceFileWithDirectory(path)`, never `File.Delete` + `Directory.CreateDirectory`.
- Scanning SQLite files for leaks: read `-wal`, skip `-shm` (WAL index, byte-range locked on Windows, no row data).
- A fake `TimeProvider` or hook that changes shared state is one-shot (`Interlocked`) and ignores reads made by the test thread inside a synchronous call; otherwise two threads act and the loser's assertion fails.
- A process that must hold a leaked handle outlives the test deadline by far, or a regression only slows the test instead of failing it.
- Windows-only tests return early on other OSes with a comment (see existing ones), carry `[Trait("Category","Slow")]` when they start processes, and run locally on Windows through `scripts/verify.ps1` (they are UNVERIFIED unless a local Windows run showed them green; a Linux run where the test returns early does not count).
- `scripts/lint-tests.ps1` enforces the first and third rule (TOOLS1).
