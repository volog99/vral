"""Tests of the gate module (rz batch merge|overlap|close, rz gate prove). Every repo is a throwaway git repo under
%TEMP% (non-ASCII path); verify.ps1 is replaced by a fake script, so no .NET gate, no real data dir, no real lock."""
import json
import os
import re
import subprocess
import sys
import unittest
from unittest import mock

import support  # noqa: F401  (sys.path)
import state
from modules import gate
from modules.base import Context

FAKE_VERIFY = r'''
import os, sys
args = sys.argv[1:]
stage = args[args.index("-Stage") + 1]
flt = args[args.index("-Filter") + 1] if "-Filter" in args else ""
with open(os.environ["FAKE_LOG"], "a", encoding="utf-8") as f:
    f.write("%s|%s\n" % (stage, flt))
if os.path.exists("RED_" + stage):
    sys.exit(1)
move = os.environ.get("FAKE_MOVE", "")   # "batch" or a repo path: a commit lands there while the gate runs
if move and stage == "all" and not os.path.exists(os.path.join(os.environ["FAKE_STATE"], "moved")):
    open(os.path.join(os.environ["FAKE_STATE"], "moved"), "w").close()
    import subprocess
    subprocess.run(["git", "-C", os.getcwd() if move == "batch" else move, "commit", "-q", "--allow-empty", "-m", "moved"],
                   check=True, capture_output=True)
late = os.environ.get("FAKE_LATE") == "1"   # "late" markers turn red only at gate time, after the proof
if late and os.path.exists("RED_%s_late" % stage) and not os.path.exists("FIX_%s_late" % stage):
    sys.exit(1)
if late and os.path.exists("FLAKY_%s_late" % stage):
    mark = os.path.join(os.environ["FAKE_STATE"], "flaky-" + stage)
    if not os.path.exists(mark):
        open(mark, "w").close()
        sys.exit(1)
sys.exit(0)
'''

FAKE_LESSONS = r'''
import sys
with open(sys.argv[1], "a", encoding="utf-8") as f:
    f.write(" | ".join(sys.argv[2:]) + "\n")
'''

FAKE_TIER = r'''
import subprocess, sys
a = sys.argv[1:]
repo, base, head = (a[a.index(k) + 1] for k in ("-Repo", "-Base", "-Head"))
names = subprocess.run(["git", "-C", repo, "diff", "--name-only", base, head], capture_output=True, text=True).stdout.split()
print("TIER high security path" if any(n.startswith("sec/") for n in names) else "TIER low")
'''

FAKE_PICK = r'''
import sys
a = sys.argv[1:]
with open(a[a.index("-DiffFile") + 1], encoding="utf-8") as f:
    diff = f.read()
if "+++ b/pickfail/" in diff:
    sys.exit(2)                                  # pick-reviewer failed: no REVIEWER line at all
print("revisore-codice")
print("REVIEWER: revisore-sicurezza (security path)" if "+++ b/secpick/" in diff else "REVIEWER: revisore-codice (src)")
'''

FAKE_PUSH = r'''
import sys
open(sys.argv[1], "a").close()
'''


def git(cwd, *a, check=True):
    p = subprocess.run(["git", "-C", cwd] + list(a), capture_output=True, text=True, encoding="utf-8",
                       errors="replace", stdin=subprocess.DEVNULL)
    if check and p.returncode != 0:
        raise AssertionError("git %s: %s" % (" ".join(a), p.stderr))
    return p.stdout.strip()


class GateCase(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)
        self.repo = os.path.join(self.root, "repo")
        os.makedirs(os.path.join(self.repo, "scripts"))
        git(self.root, "init", "-q", "-b", "main", self.repo)
        for k, v in (("user.name", "t"), ("user.email", "t@example.invalid"), ("core.autocrlf", "false")):
            git(self.repo, "config", k, v)
        with open(os.path.join(self.repo, ".git", "info", "exclude"), "a", encoding="utf-8") as f:
            f.write(".claude/\n")
        self._put(self.repo, "base.txt", "base\n")
        self._put(self.repo, "scripts/verify.ps1", "# stub\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "base")
        self.fake = os.path.join(self.root, "fake_verify.py")
        self._put(self.root, "fake_verify.py", FAKE_VERIFY)
        self._put(self.root, "fake_lessons.py", FAKE_LESSONS)
        self._put(self.root, "fake_tier.py", FAKE_TIER)
        self._put(self.root, "fake_pick.py", FAKE_PICK)
        self._put(self.root, "fake_push.py", FAKE_PUSH)
        self.reviews_dir = os.path.join(self.root, "reviews-é")
        self.lessons = os.path.join(self.root, "LEZIONI.txt")
        self.flog = os.path.join(self.root, "verify.log")
        os.makedirs(os.path.join(self.root, "fstate"))
        env = mock.patch.dict(os.environ, {"FAKE_LOG": self.flog, "FAKE_STATE": os.path.join(self.root, "fstate")})
        env.start()
        self.addCleanup(env.stop)
        self.data = os.path.join(self.root, "data")
        os.makedirs(self.data)
        self.store = state.StateStore(os.path.join(self.data, "STATO.json"))
        st = state.new_state()
        self.store.write(st)
        self.free = 99.0
        self.eng = self.engine()

    def engine(self):
        return gate.GateEngine(
            repo=self.repo, store=self.store, verify_argv=[sys.executable, "-I", self.fake],
            worktrees=os.path.join(self.root, "wt"),
            lessons_argv=[sys.executable, "-I", os.path.join(self.root, "fake_lessons.py"), self.lessons],
            free_ram_gb=lambda: self.free,      # default threshold: gate.GATE_MIN_FREE_GB (GATERAM3)
            tier_argv=[sys.executable, "-I", os.path.join(self.root, "fake_tier.py"),
                       "-Repo", "{repo}", "-Base", "{base}", "-Head", "{head}"],
            reviewer_argv=[sys.executable, "-I", os.path.join(self.root, "fake_pick.py"), "-DiffFile", "{diff}"],
            reviews_dir=self.reviews_dir)

    @staticmethod
    def _put(d, rel, text):
        p = os.path.join(d, rel)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)

    def review(self, tid, text=None, path=None):
        """A review file of the task in <reviews_dir>/<tid>/ (non-ASCII path, CRLF) recorded in STATO.json; `{head}` in the
        text is the task branch sha."""
        text = "Verdict: APPROVE\r\nHead: {head}\r\n" if text is None else text
        text = text.replace("{head}", git(self.repo, "rev-parse", "task/" + tid))
        p = path or os.path.join(self.reviews_dir, tid, "review-%s-revisore-é.md" % tid)
        self._put(os.path.dirname(p), os.path.basename(p), text)
        self.store.update(lambda st: st["task"][tid].__setitem__("reviews", [p]))
        return p

    def add_task(self, tid, files, area="script", base=None, prove=True, delete=(), review=True):
        """Task worktree based on the batch tip (or main), one commit, proof recorded through rz gate prove, review seeded."""
        if base is None:
            base = "batch/" + area if git(self.repo, "rev-parse", "--verify", "--quiet", "batch/" + area,
                                          check=False) else "main"
        wt = os.path.join(self.root, "tw", tid)
        git(self.repo, "worktree", "add", "-q", "-b", "task/" + tid, wt, base)
        for rel in files:
            self._put(wt, rel, "%s %s\n" % (tid, rel))
        for rel in delete:
            git(wt, "rm", "-q", rel)
        git(wt, "add", "-A")
        git(wt, "commit", "-q", "-m", "work " + tid)
        self.store.update(lambda st: st["task"].setdefault(tid, {"stato": "unita", "titolo": tid}))
        if review is not None:
            self.review(tid, None if review is True else review)
        if prove:
            r = self.eng.prove(tid, wt)
            self.assertEqual(r.code, 0, r.lines)
        return wt

    def merged_batch(self, tids_files, area="script"):
        for tid, files in tids_files:
            self.add_task(tid, files, area)
            r = self.eng.merge(tid, area)
            self.assertEqual(r.code, 0, r.lines)

    def close(self, area="script", **kw):
        with mock.patch.dict(os.environ, {"FAKE_LATE": "1"}):
            return self.eng.close(area, **kw)

    def main_head(self):
        return git(self.repo, "rev-parse", "main")

    def area(self, name="script"):
        return self.store.read()["areas"][name]


class MergeTests(GateCase):
    def test_merge_exit_20_without_proof(self):
        self.add_task("T1", ["a.txt"], prove=False)
        self.assertEqual(self.eng.merge("T1", "script").code, 20)
        # a proof on an older tree is no proof either
        wt = self.add_task("T2", ["b.txt"])
        self._put(wt, "late.txt", "x\n")
        git(wt, "add", "-A")
        git(wt, "commit", "-q", "-m", "after the proof")
        self.review("T2")                                  # a review of the new head: only the proof is missing
        self.assertEqual(self.eng.merge("T2", "script").code, 20)

    def test_merge_exit_23_without_approved_review(self):
        self.add_task("T1", ["a.txt"], review=None)
        self.assertEqual(self.eng.merge("T1", "script").code, 23)           # no review recorded
        for bad in ("", "﻿  \r\n", "Verdict: REQUEST_CHANGES\nHead: {head}\n", "looks fine\n", "APPROVED? no: REJECT\n",
                    "x\x00APPROVE\n", "Verdict: APPROVE\nHead: {head}\n" + "x" * (gate.MAX_BRIEF + 1),
                    "Verdict: BLOCK. UNCHECKED rules out APPROVE\nHead: {head}\n",
                    "Verdict: CHANGES (would APPROVE)\nHead: {head}\n", "NOT APPROVE; reject\nHead: {head}\n",
                    "Verdict: APPROVE\nHead: %s\n" % ("0" * 40), "Verdict: APPROVE\n",            # wrong / no head
                    "Verdict: APPROVE\nVerdict: APPROVE\nHead: {head}\n",                       # two Verdict lines
                    "Verdict: APPROVE\n**Verdict:** BLOCK\nHead: {head}\n", "verdict: approve\nHead: {head}\n",
                    "Verdict: APPROVE WITH FIXES\nHead: {head}\n", " Verdict: APPROVE\nHead: {head}\n",
                    "Verdict: APPROVE\nHead: {head}\nHead: %s\n" % ("0" * 40)):
            self.review("T1", bad)
            self.assertEqual(self.eng.merge("T1", "script").code, 23, ascii(bad[:50]))
        self.store.update(lambda st: st["task"]["T1"].__setitem__("reviews", [os.path.join(self.root, "missing.md")]))
        self.assertEqual(self.eng.merge("T1", "script").code, 23)           # missing file
        self.assertEqual(self.eng.merge("T1", "script", reviews="not-a-list").code, 2)
        ok = self.review("T1", "﻿Review\r\nVerdict: APPROVE\r\nHead: {head}\r\n")      # BOM + CRLF
        self.store.update(lambda st: st["task"]["T1"].pop("reviews"))
        r = self.eng.merge("T1", "script", reviews=[ok])                  # passed by close-task -Area -Reviews
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(self.store.read()["task"]["T1"]["reviews"], [ok])

    def test_merge_exit_23_review_outside_the_task_review_dir(self):
        self.add_task("T1", ["a.txt"])
        good = "Verdict: APPROVE\r\nHead: {head}\r\n"
        agent = os.path.join(os.path.dirname(os.path.dirname(support.RZ_DIR)), ".claude", "agents",
                             "revisore-sicurezza.md")
        self.assertTrue(os.path.isfile(agent))
        self.store.update(lambda st: st["task"]["T1"].__setitem__("reviews", [agent]))   # the agent definition itself
        self.assertEqual(self.eng.merge("T1", "script").code, 23)
        for path in (os.path.join(self.root, "elsewhere", "review-T1-x.md"),          # outside the review dir
                     os.path.join(self.reviews_dir, "review-T1-x.md"),                 # not in the task's own dir
                     os.path.join(self.reviews_dir, "T2", "review-T1-x.md"),           # another task's dir
                     os.path.join(self.reviews_dir, "T1", "notes.md"),                 # not named for the task
                     os.path.join(self.reviews_dir, "T1", "review-T1.md"),             # the review pack
                     os.path.join(self.reviews_dir, "T1", "review-T1-revisore-codice.prompt.md"),
                     os.path.join(self.reviews_dir, "T1", "review-t1-x.md"),           # case-sensitive name
                     os.path.join(self.reviews_dir, "T1", "sub", "review-T1-x.md")):
            self.review("T1", good, path=path)
            self.assertEqual(self.eng.merge("T1", "script").code, 23, path)
        far = os.path.join(self.root, "far-é")
        self.review("T1", good, path=os.path.join(far, "review-T1-x.md"))
        tdir = os.path.join(self.reviews_dir, "T1")
        import shutil
        shutil.rmtree(tdir)
        if sys.platform == "win32":
            import _winapi
            _winapi.CreateJunction(far, tdir)                                      # junction to a foreign dir
        else:
            os.symlink(far, tdir, target_is_directory=True)
        self.addCleanup(lambda: os.path.isdir(tdir) and os.rmdir(tdir))
        p = os.path.join(tdir, "review-T1-x.md")
        self.store.update(lambda st: st["task"]["T1"].__setitem__("reviews", [p]))
        self.assertEqual(self.eng.merge("T1", "script").code, 23)
        self.assertEqual(git(self.repo, "branch", "--list", "batch/script"), "")   # refused before any batch change

    def test_merge_revalidates_stored_reviews_against_the_task_head(self):
        wt = self.add_task("T1", ["a.txt"])
        self._put(wt, "b.txt", "later\n")                       # a new commit after the review was stored
        git(wt, "add", "-A")
        git(wt, "commit", "-q", "-m", "after the review")
        self.assertEqual(self.eng.prove("T1", wt).code, 0)
        self.assertEqual(self.eng.merge("T1", "script").code, 23)   # the stored review names the old head
        self.review("T1")
        self.assertEqual(self.eng.merge("T1", "script").code, 0)

    def test_merge_exit_34_when_pick_reviewer_says_sicurezza_or_fails(self):
        self.add_task("T1", ["secpick/x.txt"])
        r = self.eng.merge("T1", "script")
        self.assertEqual(r.code, 34, r.lines)
        self.assertEqual(git(self.repo, "rev-parse", "batch/script"), self.main_head())   # nothing merged
        self.add_task("T2", ["pickfail/x.txt"], base="main")
        self.assertEqual(self.eng.merge("T2", "script").code, 34)          # pick-reviewer failed: fail closed
        self.eng.reviewer_argv = None
        self.add_task("T3", ["c.txt"], base="main")
        self.assertEqual(self.eng.merge("T3", "script").code, 34)          # no pick-reviewer at all: fail closed
        self.eng = self.engine()
        r = self.eng.merge("T1", "sicurezza")
        self.assertEqual(r.code, 0, r.lines)

    def test_prove_refuses_router_and_gate_engine_changes_exit_33(self):
        for i, rel in enumerate(("scripts/pick-reviewer.ps1", "scripts/rz/modules/gate.py",
                                 "docs/process/SECURITY-PATHS.txt")):
            wt = self.add_task("G%d" % i, [rel], prove=False, base="main")
            self.assertEqual(self.eng.prove("G%d" % i, wt).code, 33, rel)

    def test_prove_refuses_dir_outside_repo_worktrees(self):
        other = os.path.join(self.root, "other-é")
        git(self.root, "init", "-q", "-b", "main", other)
        self._put(other, "x.txt", "x\n")
        git(other, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "add", "-A")
        git(other, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "x")
        self.store.update(lambda st: st["task"].__setitem__("T9", {"stato": "unita"}))
        r = self.eng.prove("T9", other)
        self.assertEqual(r.code, 2, r.lines)
        self.assertNotIn("proof", self.store.read()["task"]["T9"])

    def test_acquire_aborts_when_lock_taken_during_takeover(self):
        with open(self.eng.lock_path, "w", encoding="utf-8") as f:
            f.write("4000000")                                           # a dead holder

        def judged_dead_then_raced(pid):
            with open(self.eng.lock_path, "w", encoding="utf-8") as f:   # a racing closer takes the lock meanwhile
                f.write(str(os.getpid()))
            os.utime(self.eng.lock_path, (1, 1))
            return False
        with mock.patch.object(gate, "_pid_alive", judged_dead_then_raced):
            with self.assertRaises(gate._Stop) as cm:
                self.eng._acquire()
        self.assertEqual(cm.exception.code, 10)
        with open(self.eng.lock_path, encoding="utf-8") as f:
            self.assertEqual(f.read(), str(os.getpid()))                # the racer's lock is back in place
        os.remove(self.eng.lock_path)

    def test_merge_exit_22_on_overlap(self):
        self.merged_batch([("T1", ["a.txt"])])
        self.add_task("T2", ["a.txt", "b.txt"])
        r = self.eng.merge("T2", "script")
        self.assertEqual(r.code, 22, r.lines)
        self.assertNotIn("T2", self.area()["tasks"])

    def test_merge_exit_21_build_red_rolls_back(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = git(self.repo, "rev-parse", "batch/script")
        self.add_task("T2", ["RED_build_late"])
        with mock.patch.dict(os.environ, {"FAKE_LATE": "1"}):
            r = self.eng.merge("T2", "script")
        self.assertEqual(r.code, 21, r.lines)
        self.assertEqual(git(self.repo, "rev-parse", "batch/script"), before)
        self.assertNotIn("T2", self.area()["tasks"])

    def test_merge_hostile_arguments_exit_2(self):
        self.add_task("T1", ["a.txt"])
        self.assertEqual(self.eng.merge("T1", "../main").code, 2)
        self.assertEqual(self.eng.merge("..\\T1", "script").code, 2)
        self.assertEqual(self.eng.merge("T1\x00", "script").code, 2)
        self.assertEqual(self.eng.merge("T" * 200, "script").code, 2)
        self.assertEqual(self.eng.merge("T1", "script").code, 0)
        self.assertEqual(self.eng.merge("T1", "script").code, 2)  # duplicate

    def test_overlap_reads_brief_file_fields(self):
        briefs = {"A1": "Obiettivo: x\nFile:\n- scripts/close-task.ps1:1-40\n- docs/x.md\nCriteri: y\n",
                  "A2": "\ufeffFile:\r\n- scripts\\Close-Task.ps1:90-120\r\nCriteri: none\r\n",
                  "A3": "File:\n- src/other.cs:1-2\n\nCriteri: z\n"}
        for tid, text in briefs.items():
            p = os.path.join(self.root, "brief-%s-é.md" % tid)
            with open(p, "w", encoding="utf-8", newline="") as f:
                f.write(text)
            self.store.update(lambda st, t=tid, p=p: st["task"].__setitem__(t, {"stato": "in_coda", "brief": p}))
        r = self.eng.overlap(["A1", "A2", "A3"])
        self.assertEqual(r.code, 1, r.lines)
        self.assertEqual(r.data["pairs"], [["A1", "A2", "scripts/close-task.ps1"]])
        self.assertEqual(self.eng.overlap(["A1", "A3"]).code, 0)
        self.store.update(lambda st: st["task"]["A3"].__setitem__("brief", os.path.join(self.root, "missing.md")))
        self.assertEqual(self.eng.overlap(["A1", "A3"]).code, 1)   # unreadable brief: fail closed
        self.assertEqual(self.eng.overlap(["A1", "A1"]).code, 2)   # duplicate id


class CloseTests(GateCase):
    def test_close_green_merges_and_deletes_branch(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["b.txt"])])
        r = self.close("script")
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(git(self.repo, "show", "main:a.txt"), "T1 a.txt")
        self.assertEqual(git(self.repo, "show", "main:b.txt"), "T2 b.txt")
        self.assertEqual(git(self.repo, "branch", "--list", "batch/script"), "")
        self.assertEqual(self.area()["state"], "merged")
        with open(self.flog, encoding="utf-8") as f:
            stages = [ln.split("|")[0] for ln in f.read().splitlines()]
        self.assertEqual(stages[-3:], ["build", "fast", "all"])

    def test_close_red_first_round_exit_30_main_unchanged(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["RED_fast_late"])])
        before = self.main_head()
        r = self.close("script")
        self.assertEqual(r.code, 30, r.lines)
        self.assertEqual(self.main_head(), before)
        a = self.area()
        self.assertEqual((a["state"], a["round"]), ("red", 1))
        self.assertEqual(a["fix_note"]["task"], "T2")
        self.assertTrue(git(self.repo, "rev-parse", "--verify", "--quiet", "batch/script"))

    def test_close_red_second_round_parks_all_exit_31_branch_kept(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["RED_fast_late"])])
        before = self.main_head()
        self.assertEqual(self.close("script").code, 30)
        r = self.close("script")
        self.assertEqual(r.code, 31, r.lines)
        self.assertEqual(self.main_head(), before)
        st = self.store.read()
        for tid in ("T1", "T2"):
            self.assertTrue(st["task"][tid]["parked"])
            self.assertIn("gate red twice", st["task"][tid]["park_note"])
        self.assertTrue(git(self.repo, "rev-parse", "--verify", "--quiet", "batch/script"))

    def test_bisect_finds_culprit_in_batch_of_four(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["b.txt"]), ("T3", ["RED_all"]), ("T4", ["d.txt"])])
        r = self.close("script")
        self.assertEqual(r.code, 30, r.lines)
        self.assertEqual(r.data["culprits"], ["T3"])
        self.assertEqual(self.area()["fix_note"]["task"], "T3")
        with open(self.lessons, encoding="utf-8") as f:
            lesson = f.read()
        self.assertIn("-Area | script", lesson)
        self.assertNotIn("T1", self.store.read()["task"]["T1"].get("fix_note", ""))

    def test_bisect_skips_non_building_commit_exit_125(self):
        # T1 stops building only at gate time, T2 fixes it, T3 breaks the fast tier: T1 is skipped, T3 is the culprit
        self.merged_batch([("T1", ["RED_build_late"]), ("T2", ["FIX_build_late"]), ("T3", ["RED_fast_late"])])
        bad = os.path.join(self.root, "tw", "T1")
        spec = {"verify_argv": [sys.executable, "-I", self.fake], "stage": "fast", "filter": ""}
        with mock.patch.dict(os.environ, {"FAKE_LATE": "1"}):
            self.assertEqual(gate.bisect_step(spec, bad), 125)
            r = self.close("script")
        self.assertEqual(r.code, 30, r.lines)
        self.assertEqual(r.data["culprits"], ["T3"])

    def test_flaky_red_does_not_bisect(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["FLAKY_fast_late"])])
        before = self.main_head()
        r = self.close("script")
        self.assertEqual(r.code, 30, r.lines)
        self.assertTrue(r.data["flaky"])
        self.assertIsNone(r.data["culprits"])
        self.assertEqual(self.main_head(), before)
        with open(self.flog, encoding="utf-8") as f:
            stages = [ln.split("|")[0] for ln in f.read().splitlines()]
        self.assertEqual(stages[-3:], ["build", "fast", "fast"])  # rerun on the same tree, then no bisect step

    def test_global_file_change_selects_full_gate(self):
        self._put(self.repo, "src/Foo/Foo.csproj", "<Project/>\n")
        self._put(self.repo, "tests/Foo.Tests/Foo.Tests.csproj",
                  '<Project><ItemGroup><ProjectReference Include="..\\..\\src\\Foo\\Foo.csproj" /></ItemGroup></Project>\n')
        self.assertEqual(gate.select_tests(self.repo, ["src/Foo/A.cs"]), ["Foo.Tests"])
        self.assertEqual(gate.select_tests(self.repo, ["tests/Foo.Tests/X.cs", "docs/a.md"]), ["Foo.Tests"])
        for f in ("Directory.Build.props", "src/Foo/Directory.Build.targets", "global.json", "x.props",
                  "Directory.Packages.props", "src/Unknown/A.cs"):
            self.assertIsNone(gate.select_tests(self.repo, ["src/Foo/A.cs", f]), f)
        self.assertIsNone(gate.select_tests(self.repo, ["docs/only.md"]))  # nothing mapped: full gate
        self.assertEqual(gate.test_filter(["Foo.Tests"]), "FullyQualifiedName~Foo.Tests.")

    def test_parked_task_excluded_from_gate(self):
        self.merged_batch([("T1", ["a.txt"]), ("T2", ["RED_all"])])
        self.store.update(lambda st: state.park(st, "T2", "waiting for owner"))
        r = self.close("script")
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(git(self.repo, "show", "main:a.txt"), "T1 a.txt")
        self.assertEqual(git(self.repo, "ls-tree", "--name-only", "main", "RED_all"), "")
        self.assertTrue(self.store.read()["task"]["T2"]["parked"])

    def test_security_area_exit_32_without_approve(self):
        self.merged_batch([("S1", ["a.txt"])], area="sicurezza")
        before = self.main_head()
        self.assertEqual(self.close("sicurezza").code, 32)
        self.assertEqual(self.main_head(), before)
        head = git(self.repo, "rev-parse", "batch/sicurezza")
        for bad in ("APPROVE", {"verdict": "APPROVE", "head": "0" * 40}, {"verdict": "REJECT", "head": head},
                    {"verdict": "APPROVE"}):
            self.store.update(lambda st, b=bad: st["areas"]["sicurezza"].__setitem__("security_review", b))
            self.assertEqual(self.close("sicurezza").code, 32, bad)
            self.assertEqual(self.main_head(), before)
        with self.assertRaises(state.StateError):
            self.store.update(lambda st: state.set_security_review(st, "sicurezza", "APPROVE", "../x"))
        self.store.update(lambda st: state.set_security_review(st, "sicurezza", "APPROVE", head))
        self.assertEqual(self.close("sicurezza").code, 0)

    def test_security_review_invalidated_by_a_later_merge(self):
        self.merged_batch([("S1", ["a.txt"])], area="sicurezza")
        head = git(self.repo, "rev-parse", "batch/sicurezza")
        self.store.update(lambda st: state.set_security_review(st, "sicurezza", "APPROVE", head))
        self.merged_batch([("S2", ["b.txt"])], area="sicurezza")
        self.assertIsNone(self.area("sicurezza")["security_review"])
        before = self.main_head()
        self.assertEqual(self.close("sicurezza").code, 32)
        self.assertEqual(self.main_head(), before)

    def test_high_tier_batch_outside_sicurezza_exit_34(self):
        self.merged_batch([("T1", ["sec/policy.txt"])])
        before = self.main_head()
        r = self.close("script")
        self.assertEqual(r.code, 34, r.lines)
        self.assertEqual(self.main_head(), before)
        self.eng.tier_argv = [sys.executable, "-I", "-c", "import sys; sys.exit(3)"]   # tier unknown: fail closed
        self.assertEqual(self.close("script").code, 34)

    def test_close_exit_34_on_tier_full_or_pick_reviewer_sicurezza(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        self.eng.tier_argv = [sys.executable, "-I", "-c", "print('TIER full all stages')"]   # full is treated as high
        r = self.close("script")
        self.assertEqual(r.code, 34, r.lines)
        self.assertEqual(self.main_head(), before)
        self.eng.tier_argv = self.engine().tier_argv
        self.eng.reviewer_argv = [sys.executable, "-I", "-c", "print('REVIEWER: revisore-sicurezza (security path)')"]
        self.assertEqual(self.close("script").code, 34)
        self.eng.reviewer_argv = [sys.executable, "-I", "-c", "print('REVIEWER: maybe')"]      # unparseable
        self.assertEqual(self.close("script").code, 34)
        self.assertEqual(self.main_head(), before)
        self.eng.reviewer_argv = self.engine().reviewer_argv
        self.assertEqual(self.close("script").code, 0)

    def _no_tier_merge_34(self, rel):
        """Production has no tier classifier: a build/gate input outside sicurezza still needs a security review."""
        self.eng.tier_argv = None
        self.add_task("T1", [rel])
        before = self.main_head()
        r = self.eng.merge("T1", "script")
        self.assertEqual(r.code, 34, r.lines)
        self.assertEqual(self.main_head(), before)
        self.assertIn("build or gate inputs", " ".join(r.lines))

    def test_merge_exit_34_on_csproj_without_tier_classifier(self):
        self._no_tier_merge_34("tests/X.Tests/X.Tests.csproj")

    def test_merge_exit_34_on_props_without_tier_classifier(self):
        self._no_tier_merge_34("Directory.Packages.props")

    def test_diff_attribute_cannot_hide_content_from_the_reviewer_router(self):
        self._put(self.repo, ".gitattributes", "secpick/* -diff\n")
        git(self.repo, "add", ".gitattributes")
        git(self.repo, "commit", "-q", "-m", "mark secpick -diff")
        self.eng.tier_argv = None
        self.add_task("T1", ["secpick/x.txt"])
        r = self.eng.merge("T1", "script")
        self.assertEqual(r.code, 34, r.lines)

    def test_merge_exit_34_on_msbuild_rsp_without_tier_classifier(self):
        self._no_tier_merge_34("sub/Directory.Build.rsp")

    def test_merge_exit_34_on_gitattributes_without_tier_classifier(self):
        self._no_tier_merge_34(".gitattributes")

    def test_merge_exit_34_on_coverage_threshold_without_tier_classifier(self):
        self._no_tier_merge_34("scripts/coverage-threshold.txt")

    def test_default_engine_has_no_tier_classifier_but_keeps_area_check(self):
        self.merged_batch([("T1", ["a.txt"])])
        self.eng.tier_argv = None
        self.eng.reviewer_argv = [sys.executable, "-I", "-c", "print('REVIEWER: revisore-sicurezza (security path)')"]
        self.assertEqual(self.close("script").code, 34)

    def test_close_stops_before_merge_into_main_and_before_push_when_paused(self):
        self.merged_batch([("T1", ["a.txt"])])
        before, head = self.main_head(), git(self.repo, "rev-parse", "batch/script")
        self.eng.stop_check = lambda: "paused (rz resume)"
        r = self.close("script")
        self.assertEqual(r.code, 11, r.lines)
        self.assertEqual((self.main_head(), git(self.repo, "rev-parse", "batch/script")), (before, head))
        self.assertEqual(self.area()["state"], "open")
        marker = os.path.join(self.root, "pushed")
        self.eng.push_argv = [sys.executable, "-I", os.path.join(self.root, "fake_push.py"), marker]
        calls = []
        self.eng.stop_check = lambda: calls.append(1) or (None if len(calls) == 1 else "paused (rz resume)")
        r = self.close("script")
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(git(self.repo, "show", "main:a.txt"), "T1 a.txt")   # merged locally ...
        self.assertFalse(os.path.exists(marker))                             # ... but never pushed while paused
        self.assertFalse(r.data["pushed"])
        self.assertEqual(len(calls), 2)

    def test_module_pause_during_gate_job_stops_before_merge_into_main(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        ctx = Context(config=None, read_state=self.store.read, update_state=self.store.update, dry_run=False)
        ctx.paused = False
        m = gate.Module(engine_factory=lambda c: self.eng)
        m.bind(ctx)
        real = self.eng._verify

        def pause_at_all(stage, tree, flt=""):
            if stage == "all":
                ctx.paused = True                      # rz pause while the gate runs
            return real(stage, tree, flt)
        with mock.patch.object(self.eng, "_verify", pause_at_all), mock.patch.dict(os.environ, {"FAKE_LATE": "1"}):
            ans = m.handle("start", {"op": "close", "area": "script"})
            self.assertFalse(ans.get("done"), ans)
            m.join_job()
        self.assertEqual(m._job["exit"], 11, m._job["lines"])
        self.assertEqual(self.main_head(), before)

    def test_close_refuses_dirty_batch_worktree_after_the_gate(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        bwt = os.path.join(self.root, "wt", "batch-script")
        real = self.eng._verify

        def dirty_at_all(stage, tree, flt=""):
            rc = real(stage, tree, flt)
            if stage == "all":
                self._put(bwt, "untracked.txt", "left by the gate\n")
            return rc
        with mock.patch.object(self.eng, "_verify", dirty_at_all):
            r = self.close("script")
        self.assertEqual(r.code, 1, r.lines)
        self.assertEqual(self.main_head(), before)
        self.assertEqual(self.area()["state"], "open")

    def test_close_undoes_merge_when_merged_tree_is_not_the_gated_tree(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        real = gate._git

        def tampered(cwd, *args, **kw):
            out = real(cwd, *args, **kw)
            if cwd == self.repo and args[:2] == ("merge", "--no-ff") and out[0] == 0:
                self._put(self.repo, "extra.txt", "not gated\n")      # e.g. a hook adds a file to the merge commit
                real(self.repo, "add", "extra.txt")
                real(self.repo, "commit", "-q", "--amend", "--no-edit")
            return out
        with mock.patch.object(gate, "_git", tampered):
            r = self.close("script")
        self.assertEqual(r.code, 1, r.lines)
        self.assertTrue(any("not the gated tree" in ln for ln in r.lines), r.lines)
        self.assertEqual(self.main_head(), before)
        self.assertEqual(git(self.repo, "status", "--porcelain"), "")
        self.assertEqual(self.area()["state"], "red")
        self.assertTrue(git(self.repo, "rev-parse", "--verify", "--quiet", "batch/script"))

    def test_close_refuses_when_main_or_batch_moves_during_gate(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        with mock.patch.dict(os.environ, {"FAKE_MOVE": self.repo}):
            r = self.close("script")
        self.assertEqual(r.code, 1, r.lines)
        moved = self.main_head()
        self.assertNotEqual(moved, before)
        self.assertEqual(git(self.repo, "rev-parse", "main^"), before)     # only the foreign commit, no batch merge
        self.assertEqual(git(self.repo, "ls-tree", "--name-only", "main", "a.txt"), "")

    def test_close_refuses_when_batch_moves_during_gate(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = self.main_head()
        with mock.patch.dict(os.environ, {"FAKE_MOVE": "batch"}):
            r = self.close("script")
        self.assertEqual(r.code, 1, r.lines)
        self.assertEqual(self.main_head(), before)

    def test_close_refuses_gate_script_change_exit_33(self):
        wt = self.add_task("T1", ["scripts/verify.ps1"], prove=False)
        self.assertEqual(self.eng.prove("T1", wt).code, 33)
        tree = git(wt, "rev-parse", "HEAD^{tree}")   # a proof forged by hand still never gates a gate-script change
        self.store.update(lambda st: st["task"]["T1"].__setitem__("proof", {"tree": tree}))
        self.assertEqual(self.eng.merge("T1", "script").code, 33)          # never builds with the task's verify.ps1
        self.assertEqual(git(self.repo, "rev-parse", "batch/script"), self.main_head())   # nothing merged
        self.assertFalse(os.path.exists(self.flog))                         # no verify ran at all
        self.merged_batch([("T2", ["a.txt"])])
        bwt = os.path.join(self.root, "wt", "batch-script")                 # a gate script changed in the batch by hand
        self._put(bwt, "scripts/select-tests.ps1", "# forged\n")
        git(bwt, "add", "-A")
        git(bwt, "commit", "-q", "-m", "forged")
        wt3 = self.add_task("T3", ["c.txt"], prove=False)
        self.assertEqual(self.eng.prove("T3", wt3).code, 33)
        tree3 = git(wt3, "rev-parse", "HEAD^{tree}")
        self.store.update(lambda st: st["task"]["T3"].__setitem__("proof", {"tree": tree3}))
        self.assertEqual(self.eng.merge("T3", "script").code, 33)
        before = self.main_head()
        self.assertEqual(self.close("script").code, 33)
        self.assertEqual(self.main_head(), before)

    def test_close_refused_while_lock_held_and_dry_run_changes_nothing(self):
        self.merged_batch([("T1", ["a.txt"])])
        before = (self.main_head(), git(self.repo, "rev-parse", "batch/script"))
        with open(self.eng.lock_path, "w", encoding="utf-8") as f:
            f.write(str(os.getpid()))
        self.assertEqual(self.close("script").code, 10)
        os.remove(self.eng.lock_path)
        r = self.eng.close("script", dry_run=True)
        self.assertEqual(r.code, 0, r.lines)
        self.assertTrue(any(ln.startswith("WOULD") for ln in r.lines))
        self.assertEqual((self.main_head(), git(self.repo, "rev-parse", "batch/script")), before)


class SecreviewTests(GateCase):
    def setUp(self):
        super().setUp()
        self.merged_batch([("S1", ["a.txt"])], area="sicurezza")
        self.head = git(self.repo, "rev-parse", "batch/sicurezza")

    def sec(self, text="Verdict: APPROVE\r\nHead: {head}\r\n", name="review-batch-sicurezza-revisore-é.md", raw=None,
            dirname="batch-sicurezza"):
        p = os.path.join(self.reviews_dir, dirname, name)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "wb") as f:
            f.write(raw if raw is not None else text.replace("{head}", self.head).encode("utf-8"))
        return p

    def recorded(self):
        return self.store.read()["areas"]["sicurezza"]["security_review"]

    def test_secreview_records_approve(self):
        self.assertEqual(self.close("sicurezza").code, 32)
        r = self.eng.secreview("sicurezza", self.sec())
        self.assertEqual(r.code, 0, r.lines)
        sr = self.recorded()
        self.assertEqual((sr["verdict"], sr["head"]), ("APPROVE", self.head))
        self.assertEqual(self.close("sicurezza").code, 0)

    def test_secreview_stale_head_refused(self):
        p = self.sec()
        self.add_task("S2", ["b.txt"], "sicurezza")
        self.assertEqual(self.eng.merge("S2", "sicurezza").code, 0)
        r = self.eng.secreview("sicurezza", p)
        self.assertEqual(r.code, 24, r.lines)
        self.assertIsNone(self.recorded())
        r = self.eng.secreview("sicurezza", self.sec("Verdict: APPROVE\nHead: " + "0" * 40 + "\n", name="review-batch-sicurezza-x.md"))
        self.assertEqual(r.code, 24, r.lines)
        self.assertIsNone(self.recorded())

    def test_secreview_bad_file_refused(self):
        outside = os.path.join(self.root, "review-batch-sicurezza-out.md")
        with open(outside, "w", encoding="utf-8") as f:
            f.write("Verdict: APPROVE\nHead: %s\n" % self.head)
        v, h = b"Verdict: APPROVE\n", ("Head: %s\n" % self.head).encode()
        cases = {
            "two verdicts": self.sec(raw=v + v + h, name="review-batch-sicurezza-a.md"),
            "approve with fixes": self.sec(text="Verdict: APPROVE WITH FIXES\nHead: {head}\n", name="review-batch-sicurezza-b.md"),
            "nul": self.sec(raw=v + h + bytes([0]), name="review-batch-sicurezza-c.md"),
            "too large": self.sec(raw=v + h + b"x" * (256 * 1024), name="review-batch-sicurezza-d.md"),
            "two heads": self.sec(raw=v + h + h, name="review-batch-sicurezza-e.md"),
            "no head": self.sec(raw=v, name="review-batch-sicurezza-f.md"),
            "pack name": self.sec(name="review-batch-sicurezza.md"),
            "prompt file": self.sec(name="review-batch-sicurezza-g.prompt.md"),
            "wrong dir": self.sec(name="review-batch-sicurezza-h.md", dirname="batch-script"),
            "outside reviews dir": outside,
            "relative": "review-batch-sicurezza-i.md",
            "missing": os.path.join(self.reviews_dir, "batch-sicurezza", "review-batch-sicurezza-none.md"),
            "not a string": None,
        }
        for label, path in cases.items():
            r = self.eng.secreview("sicurezza", path)
            self.assertEqual(r.code, 23, (label, r.lines))
            self.assertIsNone(self.recorded(), label)

    def test_secreview_no_batch_refused(self):
        p = self.sec()
        self.assertEqual(self.eng.secreview("nope", p).code, 2)
        self.assertEqual(self.eng.secreview("backend", p).code, 2)        # known area, no batch
        self.store.update(lambda st: st["areas"]["sicurezza"].__setitem__("state", "merged"))
        self.assertEqual(self.eng.secreview("sicurezza", p).code, 2)
        self.store.update(lambda st: st["areas"]["sicurezza"].__setitem__("state", "open"))
        self.assertIsNone(self.recorded())

    def test_secreview_cleared_by_merge(self):
        self.assertEqual(self.eng.secreview("sicurezza", self.sec()).code, 0)
        self.merged_batch([("S2", ["b.txt"])], area="sicurezza")
        self.assertIsNone(self.recorded())
        self.assertEqual(self.close("sicurezza").code, 32)

    def test_secreview_block_still_stops(self):
        r = self.eng.secreview("sicurezza", self.sec("Verdict: BLOCK\nHead: {head}\n"))
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(self.recorded()["verdict"], "BLOCK")
        before = self.main_head()
        self.assertEqual(self.close("sicurezza").code, 32)
        self.assertEqual(self.main_head(), before)

    def test_Secreview_approve_after_block_same_head_is_refused(self):
        self.assertEqual(self.eng.secreview("sicurezza", self.sec("Verdict: BLOCK\nHead: {head}\n")).code, 0)
        r = self.eng.secreview("sicurezza", self.sec(name="review-batch-sicurezza-implementatore-dotnet.md"))
        self.assertEqual(r.code, 23, r.lines)
        sr = self.recorded()
        self.assertEqual((sr["verdict"], sr["head"]), ("BLOCK", self.head))
        before = self.main_head()
        self.assertEqual(self.close("sicurezza").code, 32)
        self.assertEqual(self.main_head(), before)

    def test_Secreview_approve_overwriting_the_same_file_after_a_recorded_block_is_refused(self):
        # the BLOCK file is rewritten as APPROVE: the directory scan skips it (same name), only the stored BLOCK holds
        self.assertEqual(self.eng.secreview("sicurezza", self.sec("Verdict: BLOCK\nHead: {head}\n")).code, 0)
        r = self.eng.secreview("sicurezza", self.sec())
        self.assertEqual(r.code, 23, r.lines)
        sr = self.recorded()
        self.assertEqual((sr["verdict"], sr["head"]), ("BLOCK", self.head))
        before = self.main_head()
        self.assertEqual(self.close("sicurezza").code, 32)
        self.assertEqual(self.main_head(), before)

    def test_Secreview_approve_refused_when_other_reviewer_file_blocks_same_head(self):
        self.sec("Verdict: BLOCK\nHead: {head}\n", name="review-batch-sicurezza-revisore-sicurezza.md")
        # a prompt file and a file naming another head must not count as blockers
        self.sec("Verdict: BLOCK\nHead: " + "0" * 40 + "\n", name="review-batch-sicurezza-old.md")
        r = self.eng.secreview("sicurezza", self.sec(name="review-batch-sicurezza-other.md"))
        self.assertEqual(r.code, 23, r.lines)
        self.assertIsNone(self.recorded())
        self.assertEqual(self.close("sicurezza").code, 32)

    def test_Secreview_ignored_files_do_not_block_approve(self):
        self.sec("Verdict: BLOCK\nHead: {head}\n", name="review-batch-sicurezza-x.prompt.md")
        self.sec("Verdict: BLOCK\nHead: " + "0" * 40 + "\n", name="review-batch-sicurezza-old.md")
        r = self.eng.secreview("sicurezza", self.sec(name="review-batch-sicurezza-other.md"))
        self.assertEqual(r.code, 0, r.lines)
        self.assertEqual(self.recorded()["verdict"], "APPROVE")

    def test_Secreview_new_head_allows_new_approve(self):
        self.sec("Verdict: BLOCK\nHead: {head}\n", name="review-batch-sicurezza-revisore-sicurezza.md")
        self.assertEqual(self.eng.secreview("sicurezza", self.sec("Verdict: BLOCK\nHead: {head}\n")).code, 0)
        self.add_task("S2", ["b.txt"], "sicurezza")
        self.assertEqual(self.eng.merge("S2", "sicurezza").code, 0)
        self.head = git(self.repo, "rev-parse", "batch/sicurezza")
        r = self.eng.secreview("sicurezza", self.sec(name="review-batch-sicurezza-fresh.md"))
        self.assertEqual(r.code, 0, r.lines)
        sr = self.recorded()
        self.assertEqual((sr["verdict"], sr["head"]), ("APPROVE", self.head))

    def test_Secreview_lock_held_exit10_records_nothing(self):
        p = self.sec()
        with open(self.eng.lock_path, "w", encoding="utf-8") as f:
            f.write(str(os.getpid()))
        try:
            r = self.eng.secreview("sicurezza", p)
            self.assertEqual(r.code, 10, r.lines)
        finally:
            os.remove(self.eng.lock_path)
        self.assertIsNone(self.recorded())

    def test_secreview_dry_run_refused(self):
        p = self.sec()
        for dry, paused in ((True, False), (False, True)):
            m = gate.Module(engine_factory=lambda ctx: self.eng)
            ctx = Context(config=None, read_state=self.store.read, update_state=self.store.update, dry_run=dry)
            ctx.paused = paused
            m.bind(ctx)
            ans = m.handle("start", {"op": "secreview", "area": "sicurezza", "review": p})
            self.assertEqual((ans.get("exit"), ans.get("done")), (11, True), (dry, paused, ans))
            self.assertIsNone(m._job)
            self.assertIsNone(self.recorded())
        m = gate.Module(engine_factory=lambda ctx: self.eng)
        m.bind(Context(config=None, read_state=self.store.read, update_state=self.store.update, dry_run=False))
        m.handle("start", {"op": "secreview", "area": "sicurezza", "review": p})
        m.join_job()
        self.assertEqual(m._job["exit"], 0, m._job["lines"])
        self.assertEqual(self.recorded()["verdict"], "APPROVE")


class RamThresholdTests(GateCase):
    """GATERAM3: the tick asks only for the RAM the gate needs (verify.ps1 -MinFreeRamMB), never a flat 6 GB."""

    def verify_default_mb(self):
        scripts_dir = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))   # scripts/rz/tests -> scripts
        path = os.path.join(scripts_dir, "verify.ps1")
        with open(path, encoding="utf-8-sig") as f:
            m = re.search(r"\[int\]\$MinFreeRamMB\s*=\s*(\d+)", f.read())
        self.assertIsNotNone(m, "verify.ps1 has no [int]$MinFreeRamMB default")
        return int(m.group(1))

    def test_default_threshold_equals_verify_ps1_default(self):
        mb = self.verify_default_mb()
        self.assertEqual(gate.GATE_MIN_FREE_GB, mb / 1000.0)
        self.assertEqual(self.eng.min_free_gb, gate.GATE_MIN_FREE_GB)
        self.assertEqual(gate.GATE_MIN_FREE_GB, 3.0)

    def test_free_above_the_need_passes(self):
        self.free = 3.2
        self.assertIsNone(self.eng.autostart_block(self.store.read()))

    def test_free_below_the_need_refuses(self):
        self.free = 2.9
        self.assertEqual(self.eng.autostart_block(self.store.read()), "free RAM 2.9 GB < 3.0 GB")

    def test_unreadable_ram_refuses(self):
        self.free = None
        self.assertEqual(self.eng.autostart_block(self.store.read()), "free RAM unreadable")

    def test_threshold_cannot_be_lowered_below_the_need(self):
        for bad in (2.9, 0, -1, 200, float("nan"), float("inf"), "6", True, None):
            with self.assertRaises(ValueError, msg=repr(bad)):
                gate.GateEngine(repo=self.repo, store=self.store, verify_argv=[sys.executable], worktrees=self.root,
                                min_free_gb=bad)
        self.assertEqual(gate.GateEngine(repo=self.repo, store=self.store, verify_argv=[sys.executable],
                                         worktrees=self.root, min_free_gb=4.5).min_free_gb, 4.5)


class TickTests(GateCase):
    def ctx(self, dry_run=True):
        return Context(config=None, read_state=self.store.read, update_state=self.store.update, dry_run=dry_run)

    def module(self):
        m = gate.Module(engine_factory=lambda ctx: self.eng)
        return m

    def closed_batch(self):
        self.merged_batch([("T1", ["a.txt"])])
        self.store.update(lambda st: st["areas"]["script"].__setitem__("state", "closed"))

    def kinds(self, events):
        return [(e.kind, e.data.get("reason", "")) for e in events]

    def test_tick_skips_when_gate_lock_held(self):
        self.closed_batch()
        with open(self.eng.lock_path, "w", encoding="utf-8") as f:
            f.write(str(os.getpid()))
        ev = self.module().tick(self.ctx(dry_run=False))
        self.assertEqual(self.kinds(ev), [("skip", "gate lock held")])
        self.assertEqual(self.area()["state"], "closed")

    def test_tick_skips_when_local_task_running(self):
        self.closed_batch()
        self.store.update(lambda st: st["task"].__setitem__("RUN1", {"stato": "lanciata"}))
        ev = self.module().tick(self.ctx(dry_run=False))
        self.assertEqual(self.kinds(ev), [("skip", "local task running: RUN1")])

    def test_tick_skips_on_low_or_unreadable_ram_and_dry_run_only_logs(self):
        self.closed_batch()
        self.free = None
        self.assertEqual(self.kinds(self.module().tick(self.ctx(False))), [("skip", "free RAM unreadable")])
        self.free = 1.0
        self.assertEqual(self.kinds(self.module().tick(self.ctx(False)))[0][0], "skip")
        self.free = 99.0
        before = self.main_head()
        self.assertEqual(self.kinds(self.module().tick(self.ctx(True))), [("would_close", "")])
        self.assertEqual(self.main_head(), before)
        m = self.module()
        self.assertEqual(self.kinds(m.tick(self.ctx(False))), [("started", "")])
        m.join_job()
        self.assertEqual(m._job["exit"], 0, m._job["lines"])
        self.assertEqual(git(self.repo, "show", "main:a.txt"), "T1 a.txt")
        self.assertEqual(m.tick(self.ctx(False)), [])  # merged: nothing closed is left

    def test_handle_refuses_merge_and_close_in_dry_run_or_paused(self):
        self.merged_batch([("T1", ["a.txt"])])
        self.add_task("T2", ["b.txt"])
        before = (self.main_head(), git(self.repo, "rev-parse", "batch/script"))
        for dry, paused in ((True, False), (False, True)):
            m = self.module()
            ctx = self.ctx(dry_run=dry)
            ctx.paused = paused
            m.bind(ctx)
            for req in ({"op": "close", "area": "script"}, {"op": "merge", "task": "T2", "area": "script"}):
                ans = m.handle("start", req)
                self.assertEqual((ans.get("exit"), ans.get("done")), (11, True), (dry, paused, req, ans))
            self.assertIsNone(m._job)
            ans = m.handle("start", {"op": "close", "area": "script", "dry_run": True})   # a dry-run close is allowed
            m.join_job()
            self.assertEqual(m._job["exit"], 0, m._job["lines"])
        self.assertEqual((self.main_head(), git(self.repo, "rev-parse", "batch/script")), before)


class CliTests(unittest.TestCase):
    def test_batch_and_gate_commands_parse(self):
        import runpy
        mod = runpy.run_path(os.path.join(support.RZ_DIR, "__main__.py"), run_name="rz_cli")  # rz/__main__.py
        p = mod["build_parser"]()
        a = p.parse_args(["batch", "merge", "T1", "script"])
        self.assertEqual((a.cmd, a.batchcmd, a.task, a.area), ("batch", "merge", "T1", "script"))
        a = p.parse_args(["batch", "merge", "T1", "script", "--reviews", "a.md", "b é.md"])
        self.assertEqual(a.reviews, ["a.md", "b é.md"])
        a = p.parse_args(["batch", "close", "doc", "--dry-run"])
        self.assertTrue(a.dry_run)
        a = p.parse_args(["batch", "overlap", "A", "B"])
        self.assertEqual(a.tasks, ["A", "B"])
        a = p.parse_args(["gate", "prove", "T1", "--tree", "C:/x"])
        self.assertEqual((a.gatecmd, a.task, a.tree), ("prove", "T1", "C:/x"))
        with self.assertRaises(SystemExit):
            p.parse_args(["batch", "close", "nope"])

    def test_daemon_runs_gate_commands_and_passes_exit_codes(self):
        d = support.tempdir(self)
        port = support.free_port()
        git(d, "init", "-q", "-b", "main", d)
        data = os.path.join(d, "data")
        os.makedirs(data)
        cfg = os.path.join(d, "rz.toml")
        with open(cfg, "w", encoding="utf-8", newline="\n") as f:
            f.write("data_dir = %s\nport = %d\nrepo_main = %s\nmodules = [\"gate\"]\ndry_run = true\ntick_seconds = 60\n"
                    % (json.dumps(data), port, json.dumps(d)))
        st = state.new_state()
        for tid, body in (("A1", "File:\n- a/x.cs:1-2\n"), ("A2", "File:\n- A\\X.cs\n")):
            p = os.path.join(d, tid + ".md")
            with open(p, "w", encoding="utf-8") as f:
                f.write(body)
            st["task"][tid] = {"stato": "in_coda", "brief": p}
        state.StateStore(os.path.join(data, "STATO.json")).write(st)
        env = support.env_for(cfg, data, port)
        support.start_daemon(self, env, data)
        r = support.run_rz(["batch", "overlap", "A1", "A2"], env)
        self.assertEqual(r.returncode, 1, r.stdout + r.stderr)
        self.assertIn("OVERLAP A1 A2 a/x.cs", r.stdout)
        r = support.run_rz(["batch", "close", "script", "--dry-run"], env, timeout=60)  # job + poll path
        self.assertEqual(r.returncode, 1, r.stdout + r.stderr)
        self.assertIn("no open batch for script", r.stdout)
        r = support.run_rz(["batch", "merge", "../x", "script"], env, timeout=60)   # dry_run daemon: never merges
        self.assertEqual(r.returncode, 11, r.stdout + r.stderr)
        self.assertIn("dry-run", r.stdout)

    def test_batch_command_exit_2_when_daemon_down(self):
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        r = support.run_rz(["batch", "close", "script"], support.env_for(cfg, data, port))
        self.assertEqual(r.returncode, 2, r.stderr)
        self.assertIn("rz daemon not running", r.stderr)


if __name__ == "__main__":
    unittest.main()
