---
paths:
  - "src/**/Sqlite*.cs"
  - "src/**/*Store.cs"
  - "src/**/Storage/**/*.cs"
---

# SQLite / file store rules (read before adding or changing a store)
- Parameterized SQL only; identifiers never built from input. One `SqliteConnection` per operation or a documented owner; dispose on every path.
- Schema changes are additive migrations with a version row; a test opens a DB created by the previous schema.
- Writes that must not be torn use a transaction (SQLite) or temp file + atomic replace (files); a crash or exception between steps leaves the old state, tested with an injected fault.
- Check-then-act (budget, quota, claim, dedupe) happens inside one transaction or one `SemaphoreSlim`/lock; test two concurrent callers.
- Data root and file names derived from input go through `PathScope`/`AssistantDataPaths`; no `..`, junction or symlink escape; check right before use (TOCTOU), not once at startup.
- Secrets (tokens, keys, provider credentials) are never stored or exported in plain text; a test inspects the stored rows and export for known secret values. Run all store tests with production default options as well.
- Text columns: round-trip non-ASCII, BOM, CRLF, a very long value and an embedded NUL; truncate or reject on a documented cap.
- Every retention/purge/rollback path has an audit record and a test; a failure of the audit write is handled explicitly (fail closed or documented).
- Hostile pass (5 cases by test name): malformed row, oversize value, concurrent writer, duplicate key/replay, path or encoding abuse.
