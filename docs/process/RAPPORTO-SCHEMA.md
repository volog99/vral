# Report schema v1

Agent reports are plain lines `key: value` (extractable with a regex, no model needed). Linter: `scripts/lint-rapporto.ps1 -Path <file> [-Enforce all|R01,R04]`; self-test: `scripts/tests/lint-rapporto-selftest.ps1`; fixtures: `scripts/tests/fixtures/rapporto-{valid,invalid}.md`.
Design input: `docs/process/ricerca/COMUNICAZIONE-RICERCA.md` rules 1, 2, 4, 9, 29, 30, 67. Key vocabulary shared with `scripts/cloud-notify-format.py` (APPROVE, UNVERIFIED, FATTO/RESTA words colour the notification).

## Keys

| Rule | Key | Allowed values | Required | Default mode |
|---|---|---|---|---|
| R01 | `verdict:` | exactly one of `APPROVE`, `FIX`, `BLOCK` (no "APPROVE WITH FIXES"); exactly one line | yes | warn |
| R02 | `finding:` | `<high\|medium\|low> \| <file:line> \| blocking <yes\|no> \| <text>`; zero or more | no | warn |
| R03 | `criterio N:` | `N` integer, then `MET` or `UNVERIFIED` followed by the proving test or the reason | no | warn |
| R04 | `non verificato:` | free text, never empty (write `nulla` when everything was checked) | yes | warn |
| R05 | consistency | `APPROVE` must not coexist with a `finding` marked `blocking yes` | - | warn |
| R06 | length | at most 15 lines | - | warn |
| - | `decisioni:` | free text, optional (owner decisions needed) | no | not linted |

## Modes

Every rule is `warn` or `enforce`; default is `warn`. `warn`: violation prints `WARN <rule> line N: reason`, summary `REPORT WARN`, exit 0. `enforce` (`-Enforce all` or a rule list): prints `FAIL ...`, summary `REPORT FAIL`, exit 1. Valid report: `REPORT OK`, exit 0. Unreadable file or unknown rule id: exit 2. Promote a rule to enforce only after the warn period shows no false positives.

## Telegram message v2 (owner-facing, Italian)

Text sent with `scripts/cloud-notify.sh REPORT|CHIUSA <task>`: always Italian, one short line per item (about 40 characters, continuation lines indented), body in `## SECTION` headings in this order. `cloud-notify-format.py` adds the icon, bold title, closing separator and task id; it never translates.

| Section (heading) | Content | Required |
|---|---|---|
| `## ESITO: <COMPLETATO / CON AVVISI / BLOCCATO>` | verdict, then counts line `✅ n  🟡 n  🔴 n` | yes |
| `## SERVE DA TE` | the decision the owner must take, or `Niente da decidere` | yes |
| `## COSA È CAMBIATO` | `base` → `head`, files, +/− lines, one bullet per file | no |
| `## CRITERI` | one line per criterion, status emoji first | no |
| `## VERIFICHE` | one line per check; `ℹ️` for neutral notes (e.g. gate not run) | no |
| `## REVISIONE` | reviewer, verdict, findings and their fate | no |
| `## SEGRETI` | scan result | no |
| `## PROSSIMO PASSO` | what happens after the owner answers | no |
| `## NOTA` | free text | no |

Emoji scale: ✅ ok, 🟡 warning (also environment-only failures, e.g. Linux), 🔴 real problem, ℹ️ neutral. A line that already starts with a status emoji is not marked again. A missing required section prints a warning on stderr; the message is still sent (fail soft). Self-test: `python3 -I scripts/tests/cloud_notify_format_test.py`.
