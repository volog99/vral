---
paths:
  - "src/**/Endpoints/**/*.cs"
  - "src/**/*Endpoints.cs"
  - "src/Ryzhuk.Assistant.Api/**/*.cs"
---

# HTTP endpoint rules (read before adding or changing a route)
- Bearer / 401 and the hostile pass: see `security.md` (single definition); add those tests for every route.
- State-changing routes check Origin / `Sec-Fetch-Site`, require JSON content type and cap the body (declared length AND chunked/streamed). Over the cap: 413, never 500.
- Request parsing is total: bad JSON, wrong types, missing `JsonRequired` keys, duplicate keys, unknown or bogus `charset` (e.g. utf-7), BOM, NUL/control chars and very long strings give 400 with a redacted message, never 500 and never an echo of secrets.
- Double POST / replay: decide the semantics (idempotent or 409) and test it; check-then-act on shared state is serialized (see `sqlite-store.md`).
- Every deny and every failure path writes an audit record (action prefix filtered in tests, never raw audit counts) and leaves state unchanged; test the failure path, including an audit write that fails.
- Cancellation: the request token cancels only the request; an accepted run is not lost or double-paid when the client disconnects. Test cancel before and after the commit point.
- Rate / size / count caps and their 429/413 answers have tests with production default options, not test-cheap ones.
- Responses never contain tokens, keys or raw exception text; payloads shown in the panel are data, not markup.
- Owner-facing messages are plain Italian and say what to do next; never an exception name or a technical error in the UI (the detail goes to the log, redacted with `SecretRedactor` as in `security.md`). An optional field left empty takes its safe default and never fails the request; fields that carry a gate, approval or authority still fail closed when empty (METODO1).
