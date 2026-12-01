"""Self-test for scripts/brief-context.py and its two callers (stdlib, offline, temp files only).
Run: python3 -I scripts/tests/test_brief_context.py"""
import importlib.util
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent.parent
SCRIPT = REPO / "scripts" / "brief-context.py"
LABEL = "Checklist (docs/process/RECURRING-FINDINGS.md; in the report tick each line ok + test name or n/a):"

FINDINGS = """# Recurring findings
## Always
- [ ] ALWAYS-ONE production defaults
- [ ] ALWAYS-TWO secrets absent
## Security-relevant slices
- [ ] SEC-ONE recheck at each hop
- [ ] SEC-TWO queued work rechecks the gate
## Tests
- [ ] TEST-ONE fixed clock
## Gates and scripts
- [ ] SCRIPT-ONE exit code of the gate
## Added 2026-11-27 (x)
- [ ] ADDED-PANEL the DOM must escape text
- [ ] ADDED-PLAIN nothing special here
"""

LESSONS = """# LEZIONI
- 2026-01-01 | backend | b-old | rule b-old
- 2026-01-02 | tests | t1 | rule t1
- 2026-01-03 | test | t2 | rule t2
- 2026-01-04 | tests | t3 | rule t3
- 2026-01-05 | tests | t4 | rule t4
- 2026-01-06 | tests | t5 | rule t5
- 2026-01-07 | backend | b-new | rule b-new
"""

SECURITY = """# paths
security-dirs: Policy Auth
security-files: Program.cs
security-prefixes: .claude/hooks scripts/verify.ps1
"""

BODY_HEAD = """Task: T
Worktree: /w
Agente: x. Rule files: tests, powershell-script
Obiettivo: o
File:
- scripts/tests/x_test.py
- {{R}}/src/Ryzhuk.Assistant.Core/Policy/X.cs:10-20
Criteri:
1. one criterion, proven by `test_x`.
ErroriNoti:
{{ERRORI}}
Tetti: letture 30, turni 60, diff 300 righe
Stop: done
Verifica: `python3 -I scripts/tests/test_brief_context.py` (unittest)
Tipo: normale
"""


def load():
    spec = importlib.util.spec_from_file_location("brief_context", SCRIPT)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


class Base(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp(prefix="bctx-"))
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.f = self.tmp / "findings.md"
        self.l = self.tmp / "lessons.md"
        self.s = self.tmp / "sec.txt"
        self.f.write_text(FINDINGS, encoding="utf-8")
        self.l.write_text(LESSONS, encoding="utf-8")
        self.s.write_text(SECURITY, encoding="utf-8")

    def sel(self, rules, files, mx=15):
        return load().select(rules, files, findings_path=self.f, lessons_path=self.l, security_path=self.s, max_lines=mx)


class SelectorTests(Base):
    def test_always_items_always_included(self):
        for rules in ([], ["tests"], ["security", "tests"]):
            _, findings = self.sel(rules, [])
            text = "\n".join(findings)
            self.assertIn("ALWAYS-ONE", text)
            self.assertIn("ALWAYS-TWO", text)

    def test_at_most_max_lines(self):
        for mx in (1, 3, 5, 15):
            lessons, findings = self.sel(["security", "tests", "powershell-script"], ["src/A/Policy/X.cs"], mx)
            self.assertLessEqual(len(lessons) + len(findings), mx, f"max {mx}")

    def test_security_file_gets_security_section(self):
        _, sec = self.sel([], ["src/Ryzhuk.Core/Policy/X.cs"])
        self.assertIn("SEC-ONE", "\n".join(sec))
        _, docs = self.sel([], ["docs/process/note.md"])
        self.assertNotIn("SEC-ONE", "\n".join(docs))

    def test_lessons_filtered_by_area_newest_first(self):
        lessons, _ = self.sel(["tests"], [])
        self.assertEqual(4, len(lessons))
        self.assertEqual(["t5", "t4", "t3", "t2"], [re.split(r" \| ", x)[2] for x in lessons])
        self.assertNotIn("backend", "\n".join(lessons))

    def test_deterministic_same_output_twice(self):
        args = ["python3", "-I", str(SCRIPT), "--rules", "security,tests", "--files", "src/A/Policy/X.cs",
                "--findings", str(self.f), "--lessons", str(self.l), "--security-paths", str(self.s)]
        a = subprocess.run(args, capture_output=True, text=True, check=True).stdout
        b = subprocess.run(args, capture_output=True, text=True, check=True).stdout
        self.assertEqual(a, b)
        self.assertIn(LABEL, a)

    def test_body_parsing_reads_rule_files_and_paths(self):
        rules, files = load().parse_body(BODY_HEAD)
        self.assertEqual(["tests", "powershell-script"], rules)
        self.assertIn("scripts/tests/x_test.py", files)
        self.assertIn("src/Ryzhuk.Assistant.Core/Policy/X.cs", files)

    def test_absolute_posix_and_windows_paths_get_areas(self):
        body = ("File:\n- /home/user/RyzhukAssistant/.claude/worktrees/x/src/Ryzhuk.Assistant.Core/Policy/A.cs:5-9\n"
                "- C:\\work\\repo\\tests\\Ryzhuk.Tests\\PolicyTests.cs\n- D:\\w\\scripts\\do-it.ps1\n")
        _, files = load().parse_body(body)
        self.assertIn("src/Ryzhuk.Assistant.Core/Policy/A.cs", files)
        self.assertIn("tests/Ryzhuk.Tests/PolicyTests.cs", files)
        self.assertIn("scripts/do-it.ps1", files)
        _, sec = self.sel([], files)
        self.assertIn("SEC-ONE", "\n".join(sec))
        _, win = self.sel([], ["C:\\work\\repo\\src\\Ryzhuk\\Policy\\A.cs"])
        self.assertIn("SEC-ONE", "\n".join(win))


def powershell():
    return shutil.which("powershell") or shutil.which("pwsh")


def selected_lines(text, start, stop):
    block = text.split(start, 1)[1].split(stop, 1)[0]
    return [x for x in block.splitlines() if x.startswith("- ")]


class CallerTests(Base):
    def test_brief_from_body_errori_uses_selector(self):
        body = self.tmp / "body.md"
        out = self.tmp / "out.md"
        body.write_text(BODY_HEAD, encoding="utf-8")
        run = subprocess.run(["python3", "-I", str(REPO / "scripts" / "brief-from-body.py"), str(body), str(out)],
                             capture_output=True, text=True)
        text = out.read_text(encoding="utf-8")
        self.assertIn(LABEL, text)
        self.assertLessEqual(len(selected_lines(text, "ErroriNoti:", "Tetti:")), 15)
        self.assertNotIn("{{ERRORI}}", text)
        if powershell():
            self.assertIn("BRIEF OK", run.stdout, run.stdout + run.stderr)

    def test_plan_brief_uses_selector(self):
        repo = self.tmp / "repo"
        for rel in ("scripts/plan-brief.sh", "scripts/brief-context.py", "docs/process/RECURRING-FINDINGS.md",
                    "docs/process/LEZIONI.md", "docs/process/SECURITY-PATHS.txt", "docs/process/briefs/TESTA.txt"):
            (repo / rel).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(REPO / rel, repo / rel)
        (repo / "plan.md").write_text("# Plan\n## Global Constraints\nx\n### Task One (T1)\nFiles: src/Ryzhuk.Core/Policy/X.cs and tests/PolicyTests.cs\n### Task Two (T2)\ny\n", encoding="utf-8")
        (repo / "wt/docs/process/riuso").mkdir(parents=True)
        (repo / "wt/docs/process/riuso/T1.md").write_text("riuso", encoding="utf-8")
        out = self.tmp / "brief.md"
        subprocess.run(["bash", str(repo / "scripts/plan-brief.sh"), "T1", "plan.md", "security,tests", "wt", str(out)],
                       capture_output=True, text=True, check=True)
        text = out.read_text(encoding="utf-8")
        self.assertEqual(1, text.count("Checklist (docs/process/RECURRING-FINDINGS.md"))
        picked = selected_lines(text, "ErroriNoti:", "Tetti:")
        self.assertLessEqual(len(picked), 15)
        self.assertGreater(len(picked), 0)
        self.assertLess(len([x for x in picked if x.startswith("- [ ]")]), 15)


class RealRepoSmoke(unittest.TestCase):
    def test_security_tests_in_real_repo(self):
        run = subprocess.run(["python3", "-I", str(SCRIPT), "--rules", "security,tests", "--files",
                              "src/Ryzhuk.Assistant.Core/Policy/X.cs"], capture_output=True, text=True, check=True, cwd=str(REPO))
        lines = [x for x in run.stdout.splitlines() if x.startswith("- ")]
        self.assertLessEqual(len(lines), 15)
        always = [x for x in lines if x.startswith("- [ ]")][:7]
        self.assertEqual(7, len(always))


if __name__ == "__main__":
    sys.exit(0 if unittest.main(exit=False).result.wasSuccessful() else 1)
