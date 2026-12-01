# PROC1127E review (revisore-sicurezza, read-only), round 3

Verdict: APPROVE
Head: e89b28cfc9bd7558eadbb55112c2a09fdf25f9db

Scope: fix round 2, diff 4dec77f..e89b28c (scripts/lint-spec.py, scripts/tests/test_lint_spec.py). Checked findings 5-7 and looked for regressions. test_lint_spec: 24 tests OK. Every bypass spec from rounds 1-2 was run again with --percorsi-only on a scratch copy outside the repo. Each one now gives the expected FAIL, and the full LACUNE mode is unchanged (SPEC FAIL (14) on a fixture without LACUNE headings, as before).

## Round-2 findings, status
5. FIXED (lint-spec.py:31). A bare path of two or more segments now counts as a route: "/approvals/{id}/deny" and "/v1/budget/limits" FAIL without TrustRouteTable. No false positive on src/a/b.cs, docs/x.md, an https URL, and/or, 2026/11/28 or a backticked --flag (probe gives SPEC OK). A line that starts with a bare path such as /etc/passwd is a false positive that fails closed: accepted risk (coordinator).
6. FIXED (lint-spec.py:47-52). An inline code span is kept before comments are removed, so "`<!--`" no longer hides the lines after it. A fence opener must be the marker plus an optional language word, so a line that starts with ```code``` is not a fence. Both probes FAIL as expected, and a real ```json fence still hides its content.
7. FIXED (needs_percorsi). The path goes through os.path.abspath before the folder check. A bare file name run from inside docs/superpowers/specs now gives SPEC FAIL (1) (probe and test_bare_file_name_from_inside_specs_dir_is_checked).

## Optional (low, non-blocking)
8. lint-spec.py:49. A fence closes only on a marker of exactly the same length. CommonMark also closes a ``` fence with ````, and everything after that is shown as normal text. The lint still hides it to the end of the file, so a route after a longer closer is not checked (probe: SPEC OK). Fix: close on `\1` followed by more of the same marker character.
9. lint-spec.py:31. A one-segment path with no verb and no backticks ("New route /chat read by the panel.") is not counted as a route (probe: SPEC OK). This follows the two-segment rule I proposed in round 2 to keep false positives down. The same route with a verb or in backticks FAILs as expected.

## History
Round 1 (head 614875c): CHANGES. 1 per-section route check plus missed verbless or lowercase route; 2 no step ran lint-spec.py on spec-ricercata specs; 3 path or date skipped the check; 4 fences and comments. lint-brief.ps1 Consumatori field, templates, both skill edits and the make-brief injection test were sound, and no later round touched them.
Round 2 (head 4dec77f): CHANGES. 1-4 fixed (two routes on one line: accepted risk). 5 bare-path detector matched only /api/, which this project does not use (my round-1 suggestion); 6 strip_hidden fail-open on an inline `<!--` or a ```code``` line; 7 relative bare file name skipped the check.

## New finding class (for RECURRING-FINDINGS)
"Nominal gate": a rule claimed as enforced that no step runs. Also "heuristic tuned to the example, not to the codebase": a detector matched to the reviewer's sample (/api/) instead of the project's real data (TrustRouteTable.cs prefixes).
