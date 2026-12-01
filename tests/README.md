# tests/

Rules for the area: `.claude/rules/tests.md`. Run through `scripts/verify.ps1` only (see `CLAUDE.md`).

| project (csproj) | content |
|---|---|
| `tests/Ryzhuk.Assistant.Tests/Ryzhuk.Assistant.Tests.csproj` | xUnit tests of all src projects; one folder per domain (e.g. `tests/Ryzhuk.Assistant.Tests/Policy/`, `tests/Ryzhuk.Assistant.Tests/Broker/`, `tests/Ryzhuk.Assistant.Tests/Panel/`, `tests/Ryzhuk.Assistant.Tests/Tray/`) plus test files at the project root |
| `tests/Ryzhuk.Assistant.FakeMcpServer/Ryzhuk.Assistant.FakeMcpServer.csproj` | Fake MCP server executable used by the MCP tests |

## Trait conventions (observed in the code)
- `[Trait("Category", "Slow")]`: real git / process / host classes and security sandbox tests (133 occurrences at the time of writing). `scripts/verify.ps1 -Stage fast -NoRestore` skips them; run touched Slow classes with `-Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`. Gate policy: `docs/process/PROCESSO.md` section 5.
- `[Trait("Category", "Eval")]`: golden-case evals (1 occurrence); run with `scripts/eval.ps1`, data in `evals/`.

## Where non-C# self-tests live
- PowerShell and Python self-tests of scripts: `scripts/tests/` (catalogue in `scripts/README.md`).
- rz module tests: `scripts/rz/tests/`. Idle-bot tests: `scripts/tools-mirror/`.
- Panel browser smoke test: `scripts/smoke-panel.ps1`.
