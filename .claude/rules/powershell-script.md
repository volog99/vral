---
paths:
  - "scripts/**/*.ps1"
  - ".claude/hooks/**/*.ps1"
---

# PowerShell script rules (Windows PowerShell 5.1 is the floor)
- No `&&`, `||`, ternary, `??`, `?.`; no `-AsHashtable`. Run as `powershell -NoProfile -File x.ps1 args` (never `-ExecutionPolicy Bypass`, never shell-built command strings).
- `$ErrorActionPreference = 'Stop'` at the top; native commands need explicit `$LASTEXITCODE` checks; do not use `2>&1` on native exes inside Stop mode (use `Continue` around the call).
- Typed `[string]$x = $null` becomes `''`: test emptiness, not `$null`. Array parameters do not split `a,b` under `-File`: use `ValueFromRemainingArguments` or split the string yourself.
- Read and write files as UTF-8 explicitly (`-Encoding UTF8`, `[IO.File]`); stdin from the agent host is UTF-8 bytes (see `guard-read.ps1`). Test non-ASCII paths, BOM, CRLF, NUL.
- Use `-LiteralPath`; validate user paths stay inside the intended root (`GetFullPath` + prefix check with the separator).
- Input is data: no `Invoke-Expression`, no string concatenation into commands; pass arguments as separate array elements.
- Scripts that touch repo, ledger or data dir take path parameters and are tested against a throwaway directory under `%TEMP%` (pattern: `scripts/tests/ops-selftest.ps1`, `process-selftest.ps1`); never against the real data dir.
- Exit codes: 0 ok, 1 check failed, 2 usage/unreadable input; print a one-line reason on failure.
- Fail closed: an unreadable config or list denies, it never allows.
- Hostile pass (5 cases by test name): malformed input, oversize input, wrong/missing argument, duplicate/replay, path or encoding abuse.
