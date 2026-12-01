# evals/

Golden-case data for the eval suite (tests tagged `Category=Eval`, run with `scripts/eval.ps1`; see `tests/README.md`).

| path | content |
|---|---|
| `evals/cases/` | Case files (JSON, `{"version":1,"cases":[{id, category, input, expect}]}`): approvals, injection, intent, italian, memory, policy, router, security, structured |
| `evals/cassettes/` | Recorded responses for intent.json and italian.json |
| `evals/baseline.json` | Recorded baseline (`passed`, `total`, `k`, `recorded`) |

Code that reads these files: `src/Ryzhuk.Assistant.Core/Evals/`; tests: `tests/Ryzhuk.Assistant.Tests/Evals/`.

Identity cases (IDEVAL1): `evals/identity/identity.json` holds multi-turn conversations (`expect.turns[]` with `say`, `requires`, `requiresAny`, `forbids`) replayed with the production chat prompt and the default profile, graded by `IdentityReplyGrader` (`EvalIdentity.cs`). They stay outside `evals/cases/` and the main suite until an identity cassette is recorded locally (IDEVAL1B; the file does not exist yet, `evals/cassettes/` holds only `intent.json` and `italian.json`); until then `IdentityEvalSuiteTests` is skipped. Record with `RYZHUK_EVAL_MODE=record` against a local Ollama: the cassette is promoted only when every case passed.

Proposed cases (FEATE1): a failure-review draft accepted by the owner becomes `<data>/evals/proposed/<draftId>.json` (same format, never in the repository; `intent`/`italian` are refused because they need a recorded answer). `scripts/eval.ps1 -Proposed` (implied by `-Publish`) runs them as a separate group that never changes the exit code, prints `EVAL PROPOSED <passed>/<total> stabili=<n> saltati=<n>` and keeps the streaks in `proposed-status.json` under the generated, git-ignored `evals/reports/` folder; a case is "stabile" after 3 green runs in a row (a red resets it). Copying a stable case into `evals/cases/` stays a manual step.
