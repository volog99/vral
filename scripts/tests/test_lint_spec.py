"""Tests for the «Percorsi e consumatori» check of scripts/lint-spec.py (PROC1127E).

Run: python3 -I -m unittest scripts/tests/test_lint_spec.py
Fixtures live in a throwaway temp directory; the repository is only read.
"""
import os
import subprocess
import sys
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "lint-spec.py")
REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MISSING = ("FAIL section missing: ## Percorsi e consumatori (who reads every new type, route, table, flag, "
           "counter; TrustRouteTable row per route)")
EMPTY = "FAIL section empty: ## Percorsi e consumatori"


def route_fail(n):
    return f"FAIL Percorsi e consumatori line {n}: route without TrustRouteTable row"


def line_of(text, needle):
    return text[:text.index(needle)].count("\n") + 1

BASE = "# Spec\n\n| Data | 2026-11-28 |\n\n## 1. Decisioni\n\ntext\n"


def spec_with(section):
    return BASE + ("\n" + section if section is not None else "") + "\n## Storico\n\nx\n"


class LintSpecPercorsi(unittest.TestCase):
    def setUp(self):
        self._td = tempfile.TemporaryDirectory()
        self.addCleanup(self._td.cleanup)
        self.root = self._td.name

    def run_lint(self, rel, text, sep="/", extra=()):
        path = os.path.join(self.root, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(text.encode("utf-8"))
        arg = path if sep == "/" else path.replace("/", sep)
        r = subprocess.run([sys.executable, "-I", SCRIPT, arg, *extra], capture_output=True, text=True, cwd=self.root)
        return r.returncode, r.stdout

    NEW = "docs/superpowers/specs/2026-11-28-x-design.md"

    def test_new_spec_without_section_fails(self):
        code, out = self.run_lint(self.NEW, spec_with(None))
        self.assertIn(MISSING, out.splitlines())
        self.assertEqual(code, 1)

    def test_section_present_passes_check(self):
        for heading in ("## Percorsi e consumatori", "## 13 Percorsi e consumatori",
                        "## 13. Percorsi e consumatori", "## PERCORSI E CONSUMATORI"):
            code, out = self.run_lint(self.NEW, spec_with(heading + "\n\nFlag X is read by Y.\n"))
            fails = [l for l in out.splitlines() if l.startswith("FAIL") and "Percorsi" in l]
            self.assertEqual(fails, [], heading)

    def test_empty_section_fails(self):
        code, out = self.run_lint(self.NEW, spec_with("## Percorsi e consumatori\n\n   \n\n## 13. Altro\n\nx"))
        self.assertIn(EMPTY, out.splitlines())
        self.assertNotIn(MISSING, out.splitlines())
        self.assertEqual(code, 1)

    def test_route_without_trust_row_fails(self):
        for route_line in ("`GET /api/x` is read by the panel.", "The route `/api/y` serves Z."):
            text = spec_with("## Percorsi e consumatori\n\n" + route_line + "\n")
            code, out = self.run_lint(self.NEW, text)
            self.assertIn(route_fail(line_of(text, route_line)), out.splitlines())
            self.assertEqual(code, 1)
        text = spec_with("## Percorsi e consumatori\n\nPOST /api/x: TrustRouteTable row Trusted.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertNotIn("route without TrustRouteTable", out)

    def test_two_routes_one_row_fails_only_the_bare_one(self):
        text = spec_with("## Percorsi e consumatori\n\n- `POST /api/a` read by panel; TrustRouteTable row Trusted.\n"
                         "- `POST /api/b` read by phone.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertIn(route_fail(line_of(text, "`POST /api/b`")), out.splitlines())
        self.assertNotIn(route_fail(line_of(text, "`POST /api/a`")), out.splitlines())

    def test_unrelated_trust_sentence_does_not_clear_routes(self):
        text = spec_with("## Percorsi e consumatori\n\nNo TrustRouteTable row needed for flags.\n"
                         "`DELETE /api/z` read by the panel.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertIn(route_fail(line_of(text, "`DELETE /api/z`")), out.splitlines())

    def test_lowercase_verb_and_bare_api_path_fail(self):
        for route_line in ("post /api/x read by panel.", "New route /api/v1/missions/cancel read by the panel.",
                           "| `/api/q` | panel |"):
            text = spec_with("## Percorsi e consumatori\n\n" + route_line + "\n")
            code, out = self.run_lint(self.NEW, text)
            self.assertIn(route_fail(line_of(text, route_line)), out.splitlines(), route_line)

    def test_table_row_with_trust_passes(self):
        text = spec_with("## Percorsi e consumatori\n\n| route | reader | trust |\n|---|---|---|\n"
                         "| `POST /api/a` | panel | TrustRouteTable Trusted |\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertNotIn("route without TrustRouteTable", out)

    def test_section_only_in_html_comment_is_missing(self):
        code, out = self.run_lint(self.NEW, spec_with("<!--\n## Percorsi e consumatori\n\nFlag X read by Y.\n-->"))
        self.assertIn(MISSING, out.splitlines())

    def test_section_only_in_code_fence_is_missing(self):
        code, out = self.run_lint(self.NEW, spec_with("```\n## Percorsi e consumatori\n\nFlag X read by Y.\n```"))
        self.assertIn(MISSING, out.splitlines())

    def test_hash_line_in_fence_does_not_end_section(self):
        text = spec_with("## Percorsi e consumatori\n\n```\n# list\n```\n`POST /api/x` read by panel.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertIn(route_fail(line_of(text, "`POST /api/x`")), out.splitlines())

    def test_route_inside_html_comment_is_ignored(self):
        text = spec_with("## Percorsi e consumatori\n\nFlag X read by Y.\n<!-- `POST /api/x` -->\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertNotIn("route without TrustRouteTable", out)

    def test_dotted_and_invalid_date_paths_are_checked(self):
        for rel in ("docs/superpowers/specs/./2026-11-29-e-design.md", "docs/superpowers/specs/2026-11-31-e-design.md",
                    "docs/superpowers/SPECS/2026-11-29-e-design.md", "docs/x/../superpowers/specs/2026-11-29-e-design.md"):
            code, out = self.run_lint(rel, spec_with(None))
            self.assertIn(MISSING, out.splitlines(), rel)

    def test_bare_multi_segment_paths_count_as_routes(self):
        for route_line in ("New route /approvals/{id}/deny read by the panel.", "New route /v1/budget/limits read by the phone."):
            text = spec_with("## Percorsi e consumatori\n\n" + route_line + "\n")
            code, out = self.run_lint(self.NEW, text)
            self.assertIn(route_fail(line_of(text, route_line)), out.splitlines(), route_line)

    def test_file_paths_and_urls_are_not_routes(self):
        text = spec_with("## Percorsi e consumatori\n\nRead by src/a/b.cs and docs/x.md; see https://host.example/a/b/c "
                         "and 1/2.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertNotIn("route without TrustRouteTable", out)

    def test_backtick_span_with_comment_opener_does_not_hide_lines(self):
        text = spec_with("## Percorsi e consumatori\n\nThe panel shows `<!--` as text.\n`POST /approvals/x` read by panel.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertIn(route_fail(line_of(text, "`POST /approvals/x`")), out.splitlines())

    def test_inline_triple_backtick_line_is_not_a_fence(self):
        text = spec_with("## Percorsi e consumatori\n\n```POST /approvals/x``` read by panel.\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertIn(route_fail(line_of(text, "```POST")), out.splitlines())

    def test_real_fence_with_language_word_still_hides(self):
        text = spec_with("## Percorsi e consumatori\n\nFlag X read by Y.\n```json\n`POST /approvals/x`\n```\n")
        code, out = self.run_lint(self.NEW, text)
        self.assertNotIn("route without TrustRouteTable", out)

    def test_bare_file_name_from_inside_specs_dir_is_checked(self):
        d = os.path.join(self.root, "docs", "superpowers", "specs")
        os.makedirs(d)
        with open(os.path.join(d, "2026-11-29-e-design.md"), "wb") as f:
            f.write(spec_with(None).encode("utf-8"))
        r = subprocess.run([sys.executable, "-I", SCRIPT, "--percorsi-only", "2026-11-29-e-design.md"],
                           capture_output=True, text=True, cwd=d)
        self.assertEqual((r.returncode, r.stdout.splitlines()), (1, [MISSING, "SPEC FAIL (1)"]))

    def test_percorsi_only_new_style_spec(self):
        good = "# Spec\n\n## Percorsi e consumatori\n\nnessuno: no new type.\n"
        code, out = self.run_lint(self.NEW, good, extra=["--percorsi-only"])
        self.assertEqual((code, out.splitlines()), (0, ["SPEC OK"]))
        code, out = self.run_lint(self.NEW, "# Spec\n\ntext\n", extra=["--percorsi-only"])
        self.assertEqual(code, 1)
        self.assertEqual(out.splitlines(), [MISSING, "SPEC FAIL (1)"])
        code, out = self.run_lint("docs/superpowers/specs/2026-11-27-x.md", "# Spec\n", extra=["--percorsi-only"])
        self.assertEqual((code, out.splitlines()), (0, ["SPEC OK"]))

    def test_heading_not_reported_as_extra(self):
        code, out = self.run_lint(self.NEW, spec_with("## Percorsi e consumatori\n\nnone: no new type.\n"))
        self.assertFalse([l for l in out.splitlines() if "extra heading" in l and "Percorsi" in l], out)

    def test_old_spec_ignored(self):
        code, out = self.run_lint("docs/superpowers/specs/2026-11-27-x-design.md", spec_with(None))
        self.assertNotIn("Percorsi", out)

    def test_outside_specs_dir_ignored(self):
        for rel in ("docs/research/briefs/2026-11-28-x.md", "2026-11-28-x.md", "docs/superpowers/plans/2026-11-28-x.md"):
            code, out = self.run_lint(rel, spec_with(None))
            self.assertNotIn("Percorsi", out, rel)
        code, out = self.run_lint("docs/superpowers/specs/notes-without-date.md", spec_with(None))
        self.assertNotIn("Percorsi", out)

    def test_path_rule_accepts_both_separators(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location("lint_spec_mod", SCRIPT)
        mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(mod)
        for p in ("docs/superpowers/specs/2026-11-28-a.md", "docs\\superpowers\\specs\\2026-11-28-a.md",
                  "C:\\r\\docs\\superpowers\\specs\\2027-01-02-a.md", "docs/superpowers/specs/2026-11-31-a.md", "/abs/docs/superpowers/specs/2026-12-01-a.md"):
            self.assertTrue(mod.needs_percorsi(p), p)
        for p in ("docs/superpowers/specs/2026-11-27-a.md", "docs/superpowers/specs/a.md", "docs/other/2026-11-28-a.md",
                  "docs/superpowers/specs/2026-11-27-b.md"):
            self.assertFalse(mod.needs_percorsi(p), p)


if __name__ == "__main__":
    unittest.main()
