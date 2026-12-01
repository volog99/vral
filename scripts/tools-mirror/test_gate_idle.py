"""Self-test of gate_idle (GATE3). Fake state, fake git, fake lock/RAM/process/spawner: NOTHING real is ever started or killed.
Run from this directory (the mirror or the sessions dir): python -I -m unittest discover -s . -p test_gate_idle.py
gate_idle uses guardiano_ram when it is next to it and a built-in equivalent otherwise, so the test needs nothing else.
"""
import io
import json
import os
import re
import shutil
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)  # python -I does not add the script dir

import gate_idle as gi  # noqa: E402

TREE = "a" * 40
BASE = "c" * 40     # the default last gated tree
NOW = 1_792_400_000.0


def state(**tasks):
    return {"versione": 1, "task": {k: {"stato": v} for k, v in tasks.items()}}


class Rig:
    """Injectable deps. git answers a clean main checkout whose tree is TREE; gated-trees file lives in a temp dir."""

    def __init__(self, root, branch="main", clean=True, tree=TREE, gated=None, held=False, free=8.0, alive=None, spawn_pid=4242,
                 git_rc=0, alive_map=None, changed=None, vtext="# stub\n", scripts=None, history=None, diff_rc=0, fp_history=None):
        self.root, self.branch, self.clean, self.tree = root, branch, clean, tree
        self.held, self.free, self.alive_v, self.spawn_pid, self.git_rc = held, free, alive, spawn_pid, git_rc
        self.alive_map = alive_map or {}
        # changed: paths that differ between the last gated tree and HEAD; vtext/scripts: the base tree's verify.ps1 and scripts/ listing;
        # history: trees of `git log` (None = git log fails = "cannot judge")
        self.changed, self.vtext, self.history, self.diff_rc = changed or [], vtext, history, diff_rc
        self.scripts = scripts if scripts is not None else ["scripts/verify.ps1", "scripts/close-task.ps1", "scripts/lint-tests.ps1", "scripts/helper.ps1"]
        self.common = os.path.join(root, "gitdir")
        os.makedirs(self.common, exist_ok=True)
        if gated is None:
            gated = [BASE]          # a recorded baseline (the last gated tree) is needed by the gate-script comparison
        self.fp_history = fp_history
        self.gated_list = [] if gated is False or isinstance(gated, bytes) else list(gated)
        if gated is not False:
            with open(os.path.join(self.common, "ryzhuk-gated-trees"), "wb") as f:
                f.write(gated if isinstance(gated, bytes) else ("\n".join(gated) + "\n").encode("utf-8"))
        self.spawned = []
        self.git_calls = []

    def git(self, repo, args):
        self.git_calls.append(list(args))
        if self.git_rc:
            return self.git_rc, ""
        if args[0] == "symbolic-ref":
            return 0, self.branch + "\n"
        if args[0] == "status":
            return 0, "" if self.clean else " M x.cs\n"
        if args[:1] == ["rev-parse"] and "HEAD^{tree}" in args:
            return 0, self.tree + "\n"
        if args[:1] == ["rev-parse"] and "--git-common-dir" in args:
            return 0, self.common + "\n"
        if "diff" in args:
            return self.diff_rc, "".join(c + "\n" for c in self.changed)
        if args[:1] == ["show"]:
            return 0, self.vtext
        if "ls-tree" in args:
            return 0, "".join(s + "\n" for s in self.scripts)
        if args[:1] == ["log"] and "--first-parent" in args:
            # first-parent history of main: by default every recorded tree and HEAD's tree are on it
            if self.fp_history == "fail":
                return 1, ""
            fp = self.fp_history if self.fp_history is not None else list(self.gated_list) + [self.tree]
            return 0, "".join(h + "\n" for h in fp)
        if args[:1] == ["log"]:
            return (1, "") if self.history is None else (0, "".join(h + "\n" for h in self.history))
        return 1, ""

    def spawner(self, repo, log):
        self.spawned.append((repo, log))
        return self.spawn_pid

    def deps(self):
        return dict(git=self.git, lock_held=lambda: self.held, free_gb=lambda: self.free,
                    alive=lambda pid: self.alive_map.get(pid, self.alive_v), spawner=self.spawner, now=NOW)


class Base(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="gateidle-")
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.repo = os.path.join(self.tmp, "repo")
        os.makedirs(os.path.join(self.repo, "scripts"))
        with open(os.path.join(self.repo, "scripts", "verify.ps1"), "w") as f:
            f.write("# stub\n")
        self.sd = os.path.join(self.tmp, "sessions")
        os.makedirs(self.sd)
        self.ledger = os.path.join(self.sd, "ledger.log")

    def write_state(self, st, bom=False, crlf=False):
        text = json.dumps(st, indent=2)
        if crlf:
            text = text.replace("\n", "\r\n")
        with open(os.path.join(self.sd, "STATO.json"), "wb") as f:
            f.write((b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8"))

    def run_main(self, rig, *extra, st=None, dry=False):
        if st is not None:
            self.write_state(st)
        argv = ["--repo", self.repo, "--state-dir", self.sd, "--ledger", self.ledger] + list(extra) + (["--dry-run"] if dry else [])
        out = io.StringIO()
        with redirect_stdout(out), redirect_stderr(io.StringIO()):
            rc = gi.main(argv, rig.deps())
        return rc, out.getvalue()

    def ledger_text(self):
        return open(self.ledger, encoding="utf-8").read() if os.path.exists(self.ledger) else ""


class Decisions(Base):
    def test_starts_when_unita_idle_and_not_gated(self):
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(EXEC2="unita", T3="chiusa"))
        self.assertEqual(rc, 0)
        self.assertEqual(len(rig.spawned), 1)
        self.assertIn("STARTED", out)
        self.assertIn("START full gate", self.ledger_text())
        self.assertTrue(os.path.basename(rig.spawned[0][1]).startswith("gate-idle-"))

    def test_dry_run_starts_nothing_and_writes_nothing(self):
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(EXEC2="unita"), dry=True)
        self.assertEqual((rc, rig.spawned), (0, []))
        self.assertIn("DRY-RUN would start", out)
        self.assertFalse(os.path.exists(os.path.join(self.sd, "gate-idle-state.json")))

    def test_safety_net_starts_for_an_ungated_clean_main_without_any_unita_task(self):
        """A tree left unrecorded by a low close (task already chiusa) IS gated later: the trigger is the tree, not the task state."""
        for st in (state(A="chiusa", B="in_coda"), {"versione": 1, "task": {}}):
            rig = Rig(self.tmp)
            rc, out = self.run_main(rig, st=st)
            self.assertEqual((rc, len(rig.spawned)), (0, 1), out)
            self.assertIn("STARTED", out)
            os.remove(os.path.join(self.sd, "gate-idle-state.json"))

    def test_gated_tree_without_unita_skips(self):
        rig = Rig(self.tmp, gated=[TREE])
        rc, out = self.run_main(rig, st=state(A="chiusa"))
        self.assertEqual((rc, rig.spawned), (0, []))
        self.assertIn("already gated", out)

    def test_already_gated_tree_skips(self):
        rig = Rig(self.tmp, gated=["b" * 40, TREE])
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("already gated", out)

    def test_gated_file_with_bom_and_crlf_still_matches(self):
        rig = Rig(self.tmp, gated=b"\xef\xbb\xbf" + TREE.encode() + b"\r\n")
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("already gated", out)

    def test_gated_file_oversize_or_bad_utf8_fails_closed(self):
        for blob in (b"x" * (gi.SMALL_MAX_BYTES + 5), b"\xff\xfe\xfa\n"):
            rig = Rig(self.tmp, gated=blob)
            rc, out = self.run_main(rig, st=state(X="unita"))
            self.assertEqual(rig.spawned, [], out)
            self.assertIn("unreadable", out)

    def test_busy_states_block(self):
        for busy in gi.BUSY:
            rig = Rig(self.tmp)
            rc, out = self.run_main(rig, st=state(X="unita", Y=busy))
            self.assertEqual(rig.spawned, [], busy)
            self.assertIn("task active", out)

    def test_lock_held_blocks(self):
        rig = Rig(self.tmp, held=True)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("verify lock held", out)

    def test_low_ram_blocks_and_boundary_allows(self):
        rig = Rig(self.tmp, free=2.9)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("free RAM 2.9 GB < 3.0 GB", out)
        rig = Rig(self.tmp, free=3.0)
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_free_above_the_need_starts(self):
        # GATERAM3: 3.2 GB free is enough (the old flat 6 GB refused it)
        rig = Rig(self.tmp, free=3.2)
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_default_threshold_equals_verify_ps1_default(self):
        # GATERAM3: one need-based threshold; parsed from verify.ps1 so the two cannot drift
        path = os.path.join(os.path.dirname(HERE), "verify.ps1")          # scripts/tools-mirror -> scripts/verify.ps1
        if not os.path.isfile(path):
            self.skipTest("not inside the repo (sessions dir copy): verify.ps1 not next to it")
        with open(path, encoding="utf-8-sig") as f:
            m = re.search(r"\[int\]\$MinFreeRamMB\s*=\s*(\d+)", f.read())
        self.assertIsNotNone(m, "verify.ps1 has no [int]$MinFreeRamMB default")
        self.assertEqual(gi.MIN_FREE_GB, int(m.group(1)) / 1000.0)
        self.assertEqual(gi.MIN_FREE_GB, 3.0)

    def test_unreadable_ram_blocks(self):
        for bad in (None, float("nan"), "8", True):
            rig = Rig(self.tmp, free=bad)
            rc, out = self.run_main(rig, st=state(X="unita"))
            self.assertEqual(rig.spawned, [], repr(bad))

    def test_not_main_dirty_or_git_failure_blocks(self):
        for kw, text in ((dict(branch="task/X"), "not main"), (dict(clean=False), "dirty"), (dict(git_rc=1), "unreadable"),
                         (dict(tree="zz"), "unreadable"), (dict(branch=""), "not main")):
            rig = Rig(self.tmp, **kw)
            rc, out = self.run_main(rig, st=state(X="unita"))
            self.assertEqual(rig.spawned, [], kw)
            self.assertIn(text, out)

    def test_min_free_floor_cannot_be_lowered(self):
        for low in ("1", "2.9"):
            rig = Rig(self.tmp)
            rc, out = self.run_main(rig, "--min-free-gb", low, st=state(X="unita"))
            self.assertEqual((rc, rig.spawned), (2, []), low)

    def test_min_free_floor_is_the_need_not_6(self):
        # GATERAM3: the option's minimum is the need-based floor (3 GB); a higher value still works
        rig = Rig(self.tmp, free=3.5)
        rc, out = self.run_main(rig, "--min-free-gb", "4", st=state(X="unita"))
        self.assertEqual((rc, rig.spawned), (0, []))
        self.assertIn("free RAM 3.5 GB < 4.0 GB", out)
        rig = Rig(self.tmp, free=3.5)
        rc, out = self.run_main(rig, "--min-free-gb", "3", st=state(X="unita"))
        self.assertEqual((rc, len(rig.spawned)), (0, 1))


class Repeats(Base):
    def test_running_gate_of_this_bot_blocks_a_second(self):
        rig = Rig(self.tmp)
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)
        rig2 = Rig(self.tmp, alive=1234)   # alive(pid) must equal the recorded start; recorded one is None (fake) -> store explicit
        with open(os.path.join(self.sd, "gate-idle-state.json"), "w") as f:
            json.dump({"tree": TREE, "attempts": 1, "last": NOW, "pid": 4242, "pid_start": 1234}, f)
        rc, out = self.run_main(rig2, st=state(X="unita"))
        self.assertEqual(rig2.spawned, [])
        self.assertIn("still running", out)

    def test_recycled_pid_does_not_block(self):
        with open(os.path.join(self.sd, "gate-idle-state.json"), "w") as f:
            json.dump({"tree": "c" * 40, "attempts": 1, "last": NOW - 99999, "pid": 4242, "pid_start": 1234}, f)
        rig = Rig(self.tmp, alive=9999)    # same pid, different start time = another process
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_same_tree_retry_gap_and_attempt_cap(self):
        sp = os.path.join(self.sd, "gate-idle-state.json")
        with open(sp, "w") as f:
            json.dump({"tree": TREE, "attempts": 1, "last": NOW - 60, "pid": 1, "pid_start": 1}, f)
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("ago", out)
        with open(sp, "w") as f:
            json.dump({"tree": TREE, "attempts": 1, "last": NOW - 7200, "pid": 1, "pid_start": 1}, f)
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)
        # second attempt recorded -> cap reached
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_attempt_cap_blocks_even_after_long_time(self):
        with open(os.path.join(self.sd, "gate-idle-state.json"), "w") as f:
            json.dump({"tree": TREE, "attempts": 2, "last": NOW - 10 ** 6, "pid": 1, "pid_start": 1}, f)
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("gate by hand", out)

    def test_duplicate_run_in_the_same_tick_starts_one(self):
        rig = Rig(self.tmp)
        self.run_main(rig, st=state(X="unita"))
        self.run_main(rig, st=state(X="unita"))   # same tree, last == NOW -> retry gap
        self.assertEqual(len(rig.spawned), 1)

    def test_lock_file_blocks_second_instance_and_stale_lock_is_taken(self):
        lock = os.path.join(self.sd, "gate-idle.lock")
        with open(lock, "w") as f:
            f.write("1")
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual((rc, rig.spawned), (0, []))
        self.assertIn("another gate_idle run", out)
        old = gi.time.time() - gi.LOCK_STALE_S - 60
        os.utime(lock, (old, old))
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(rig.spawned), 1)
        self.assertFalse(os.path.exists(lock))

    def test_corrupt_bot_state_skips_without_start(self):
        with open(os.path.join(self.sd, "gate-idle-state.json"), "w") as f:
            f.write("{not json")
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(X="unita"))
        self.assertEqual((rc, rig.spawned), (0, []))
        self.assertIn("bot state file unreadable", out)


class Race(Base):
    """GATE3 review fix: a tick during a close-task (low tier: build/fast hold no machine lock) must not start a second gate."""

    def close_lock(self, content="777"):
        os.makedirs(os.path.join(self.tmp, "gitdir"), exist_ok=True)
        with open(os.path.join(self.tmp, "gitdir", "ryzhuk-close-task.lock"), "w") as f:
            f.write(content)

    def test_task_in_gate_state_during_a_low_close_blocks(self):
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(CT1="gate"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("task active", out)

    def test_live_close_task_lock_blocks_even_without_a_busy_task(self):
        self.close_lock("777")
        rig = Rig(self.tmp, alive_map={777: 1234})
        rc, out = self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("close-task", out)

    def test_dead_close_task_lock_does_not_block(self):
        self.close_lock("777")
        old = gi.time.time() - 7200
        os.utime(os.path.join(self.tmp, "gitdir", "ryzhuk-close-task.lock"), (old, old))
        rig = Rig(self.tmp)   # pid 777 not alive
        self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_unreadable_fresh_close_task_lock_blocks(self):
        self.close_lock("not a pid")
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("close-task", out)


class ManualGate(Base):
    """GATE3 review fix L1: close-task exit 13 'gate scripts changed' writes <git-common-dir>/ryzhuk-manual-gate; never gated unattended."""

    def marker(self, content):
        os.makedirs(os.path.join(self.tmp, "gitdir"), exist_ok=True)
        with open(os.path.join(self.tmp, "gitdir", "ryzhuk-manual-gate"), "wb") as f:
            f.write(content if isinstance(content, bytes) else content.encode("utf-8"))

    def test_marked_tree_that_is_not_gated_blocks(self):
        self.marker(TREE + "\n")
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(rig.spawned, [])
        self.assertIn("manual gate", out)

    def test_older_marked_tree_still_blocks_a_newer_tree_until_it_is_gated_by_hand(self):
        self.marker("b" * 40 + "\r\n")
        rig = Rig(self.tmp)   # HEAD tree is TREE, marker tree b.. is not in gated-trees
        rc, out = self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(rig.spawned, [])

    def test_marker_cleared_by_a_manual_gate_of_the_marked_tree(self):
        self.marker("b" * 40 + "\n")
        rig = Rig(self.tmp, gated=["b" * 40])
        self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(len(rig.spawned), 1)

    def test_oversize_or_bad_utf8_marker_fails_closed(self):
        for blob in (b"x" * (gi.SMALL_MAX_BYTES + 5), b"\xff\xfe\n"):
            self.marker(blob)
            rig = Rig(self.tmp)
            rc, out = self.run_main(rig, st=state(CT1="unita"))
            self.assertEqual(rig.spawned, [], blob[:12])

    def test_bom_marker_is_read(self):
        self.marker(b"\xef\xbb\xbf" + TREE.encode() + b"\r\n")
        rig = Rig(self.tmp)
        self.run_main(rig, st=state(CT1="unita"))
        self.assertEqual(rig.spawned, [])


class MarkerLifecycle(ManualGate):
    """GATE3 review fix round 2: expiry, pruning of hand-gated entries, unreachable trees; the marker never blocks the bot forever."""
    DAY = 86400

    def mpath(self):
        return os.path.join(self.tmp, "gitdir", "ryzhuk-manual-gate")

    def mtext(self):
        return open(self.mpath(), encoding="utf-8").read() if os.path.exists(self.mpath()) else None

    def armed(self, rig, **kw):
        return self.run_main(rig, st=state(CT1="unita"), **kw)

    def test_marker_older_than_7_days_is_dropped_logged_and_the_bot_starts(self):
        self.marker("b" * 40 + " %d\n" % (NOW - 8 * self.DAY))
        rig = Rig(self.tmp)
        rc, out = self.armed(rig)
        self.assertEqual(len(rig.spawned), 1, out)
        self.assertIsNone(self.mtext())
        self.assertIn("dropped: expired after 7 days", self.ledger_text())

    def test_marker_younger_than_7_days_still_blocks_and_stays(self):
        self.marker("b" * 40 + " %d\n" % (NOW - 6 * self.DAY))
        rig = Rig(self.tmp)
        rc, out = self.armed(rig)
        self.assertEqual(rig.spawned, [])
        self.assertIn("manual gate required", out)
        self.assertIn("b" * 40, self.mtext())

    def test_marker_line_without_a_time_ages_by_the_file_mtime(self):
        self.marker("b" * 40 + "\n")
        old = NOW - 8 * self.DAY
        os.utime(self.mpath(), (old, old))
        rig = Rig(self.tmp)
        self.armed(rig)
        self.assertEqual(len(rig.spawned), 1)

    def test_hand_gated_entry_is_pruned_atomically_and_pending_one_kept(self):
        g1, p1 = "d" * 40, "e" * 40
        self.marker("%s %d\n%s %d\n" % (g1, NOW - 100, p1, NOW - 50))
        rig = Rig(self.tmp, gated=[BASE, g1])
        rc, out = self.armed(rig)
        self.assertEqual(rig.spawned, [])
        self.assertEqual(self.mtext().split(), [p1, str(int(NOW - 50))])
        self.assertIn("dropped: gated by hand", self.ledger_text())
        self.assertEqual([f for f in os.listdir(os.path.join(self.tmp, "gitdir")) if ".tmp-" in f], [])

    def test_fully_pruned_marker_file_is_removed_and_the_bot_proceeds(self):
        g1 = "d" * 40
        self.marker(g1 + " %d\n" % (NOW - 100))
        rig = Rig(self.tmp, gated=[g1, BASE])
        self.armed(rig)
        self.assertIsNone(self.mtext())
        self.assertEqual(len(rig.spawned), 1)

    def test_dry_run_prunes_nothing(self):
        self.marker("b" * 40 + " %d\n" % (NOW - 8 * self.DAY))
        before = self.mtext()
        rig = Rig(self.tmp)
        rc, out = self.armed(rig, dry=True)
        self.assertEqual(self.mtext(), before)
        self.assertEqual(rig.spawned, [])
        self.assertNotIn("dropped", self.ledger_text())

    def test_marked_tree_that_left_the_history_of_main_is_dropped(self):
        self.marker("b" * 40 + " %d\n" % (NOW - 100))
        rig = Rig(self.tmp, history=[TREE, BASE])
        self.armed(rig)
        self.assertIsNone(self.mtext())
        self.assertIn("no longer in the history", self.ledger_text())
        self.assertEqual(len(rig.spawned), 1)

    def test_marked_tree_in_history_or_git_log_failing_keeps_blocking(self):
        for hist in (["b" * 40, TREE], None):
            self.marker("b" * 40 + " %d\n" % (NOW - 100))
            rig = Rig(self.tmp, history=hist)
            self.armed(rig)
            self.assertEqual(rig.spawned, [], hist)
            self.assertIn("b" * 40, self.mtext())

    def test_malformed_marker_lines_fail_closed_and_are_not_rewritten(self):
        for text in ("b" * 40 + " abc\n", "b" * 40 + " 1 2\n", "not-a-tree\n", "b" * 40 + " -5\n"):
            self.marker(text)
            rig = Rig(self.tmp)
            rc, out = self.armed(rig)
            self.assertEqual(rig.spawned, [], text)
            self.assertIn("unreadable", out)
            self.assertEqual(self.mtext(), text)


class GateScripts(Base):
    """GATE3 review fix round 2: the bot refuses when the diff last-gated-tree..HEAD touches a gate script, whatever merge path did it
    (cloud-merge, a hand merge): branch-authored gate scripts are never run unattended."""

    def go(self, **kw):
        rig = Rig(self.tmp, **kw)
        rc, out = self.run_main(rig, st=state(CT1="chiusa"))
        return rig, out

    def test_changed_core_gate_script_blocks(self):
        for p in ("scripts/verify.ps1", "scripts/pick-reviewer.ps1", "Scripts/PICK-REVIEWER.PS1", "scripts/verify.ps1.", "scripts/verify.ps1 "):
            rig, out = self.go(changed=["docs/a.md", p])
            self.assertEqual(rig.spawned, [], p)
            self.assertIn("gate scripts changed since the last gated tree", out)
            os.path.exists(os.path.join(self.sd, "gate-idle-state.json")) and os.remove(os.path.join(self.sd, "gate-idle-state.json"))

    def test_script_named_by_the_base_verify_ps1_blocks_an_unnamed_one_does_not(self):
        rig, out = self.go(changed=["scripts/helper.ps1"], vtext=". (Join-Path $PSScriptRoot 'helper.ps1')\n")
        self.assertEqual(rig.spawned, [])
        rig, out = self.go(changed=["scripts/helper.ps1"], vtext="# nothing\n")
        self.assertEqual(len(rig.spawned), 1)

    def test_8dot3_or_stream_alias_under_scripts_blocks(self):
        for p in ("scripts/VERIFY~1.PS1", "scripts/verify.ps1:evil"):
            rig, out = self.go(changed=[p])
            self.assertEqual(rig.spawned, [], p)

    def test_non_gate_changes_do_not_block_including_docs_only_flaky(self):
        rig, out = self.go(changed=["src/Ryzhuk.Assistant.Api/Panels/GoalsPanel.cs", "docs/process/FLAKY.txt", "scripts/other.ps1"])
        self.assertEqual(len(rig.spawned), 1, out)

    def test_git_cannot_compare_fails_closed(self):
        rig, out = self.go(diff_rc=1)
        self.assertEqual(rig.spawned, [])
        self.assertIn("cannot compare", out)

    def test_no_gated_baseline_refuses(self):
        for gated in (False, []):
            rig, out = self.go(gated=gated)
            self.assertEqual(rig.spawned, [], gated)
            self.assertIn("no gated baseline", out)

    def test_baseline_is_the_last_recorded_tree(self):
        calls = []
        rig = Rig(self.tmp, gated=["d" * 40, BASE])
        orig = rig.git
        rig.git = lambda repo, args: (calls.append(list(args)), orig(repo, args))[1]
        self.run_main(rig, st=state(CT1="chiusa"))
        diffs = [c for c in calls if "diff" in c]
        self.assertEqual(diffs[0][-2:], [BASE, TREE])

    def test_baseline_recorded_from_a_branch_worktree_is_not_a_baseline(self):
        # round 3: verify.ps1 records a green gate from ANY worktree; the newest line is a branch tree that is not on main's first-parent history
        calls = []
        branch_tree = "e" * 40
        rig = Rig(self.tmp, gated=[BASE, branch_tree], fp_history=[BASE, TREE])
        orig = rig.git
        rig.git = lambda repo, args: (calls.append(list(args)), orig(repo, args))[1]
        self.run_main(rig, st=state(CT1="chiusa"))
        diffs = [c for c in calls if "diff" in c]
        self.assertEqual(diffs[0][-2:], [BASE, TREE])       # compared with the newest tree that is ON main, not with the branch tree
        self.assertEqual(len(rig.spawned), 1)

    def test_only_branch_trees_recorded_refuses(self):
        rig, out = self.go(gated=["e" * 40], fp_history=[BASE, TREE])
        self.assertEqual(rig.spawned, [])
        self.assertIn("no gated baseline tree on main", out)

    def test_branch_baseline_with_changed_verify_does_not_run_branch_script(self):
        # the branch changed verify.ps1 and was gated there (recorded), then merged: base == branch tree would look unchanged; main's own baseline shows it
        rig, out = self.go(gated=[BASE, "e" * 40], fp_history=[BASE, TREE], changed=["scripts/verify.ps1"])
        self.assertEqual(rig.spawned, [])
        self.assertIn("gate scripts changed since the last gated tree", out)

    def test_first_parent_log_failing_refuses(self):
        rig, out = self.go(fp_history="fail")
        self.assertEqual(rig.spawned, [])
        self.assertIn("no gated baseline tree on main", out)

    def test_expired_marker_does_not_lift_the_gate_script_refusal(self):
        os.makedirs(os.path.join(self.tmp, "gitdir"), exist_ok=True)
        with open(os.path.join(self.tmp, "gitdir", "ryzhuk-manual-gate"), "w") as f:
            f.write("b" * 40 + " %d\n" % (NOW - 30 * 86400))
        rig, out = self.go(changed=["scripts/verify.ps1"])
        self.assertEqual(rig.spawned, [])
        self.assertIn("gate scripts changed since", out)


class Logging(Base):
    """GATE3 review fix: pythonw has no stdout, so every decision (SKIP and DRY-RUN too) goes to the ledger/log file."""

    def test_skip_reason_is_in_the_ledger(self):
        rig = Rig(self.tmp, held=True)
        self.run_main(rig, st=state(X="unita"))
        self.assertIn("SKIP verify lock held", self.ledger_text())

    def test_dry_run_decision_is_in_the_ledger_but_nothing_starts(self):
        rig = Rig(self.tmp)
        self.run_main(rig, st=state(X="unita"), dry=True)
        self.assertIn("DRY-RUN would start", self.ledger_text())
        self.assertEqual(rig.spawned, [])

    def test_identical_consecutive_skip_is_logged_once(self):
        rig = Rig(self.tmp, held=True)
        for _ in range(3):
            self.run_main(rig, st=state(X="unita"))
        self.assertEqual(self.ledger_text().count("verify lock held"), 1)
        rig.held = False
        rig.free = 1.0
        self.run_main(rig, st=state(X="unita"))
        self.assertEqual(len(self.ledger_text().splitlines()), 2)

    def test_skip_log_failure_is_not_fatal(self):
        os.makedirs(os.path.join(self.sd, "ledger-is-a-dir"))
        self.write_state(state(X="unita"))
        argv = ["--repo", self.repo, "--state-dir", self.sd, "--ledger", os.path.join(self.sd, "ledger-is-a-dir")]
        rig = Rig(self.tmp, held=True)
        with redirect_stdout(io.StringIO()):
            self.assertEqual(gi.main(argv, rig.deps()), 0)

    def test_no_stdout_still_works(self):
        """pythonw: sys.stdout / sys.stderr are None."""
        rig = Rig(self.tmp, held=True)
        self.write_state(state(X="unita"))
        old = sys.stdout, sys.stderr
        sys.stdout = sys.stderr = None
        try:
            rc = gi.main(["--repo", self.repo, "--state-dir", self.sd, "--ledger", self.ledger], rig.deps())
        finally:
            sys.stdout, sys.stderr = old
        self.assertEqual(rc, 0)
        self.assertIn("SKIP", self.ledger_text())

    def test_busy_list_and_ram_probe_exist_without_guardiano_ram_next_to_it(self):
        self.assertEqual(set(gi.BUSY), {"lanciata", "implementata", "in_review", "gate"})
        v = gi.free_ram_gb()
        self.assertTrue(v is None or v > 0)


class Hostile(Base):
    def test_malformed_stato_json_is_error_not_start(self):
        for blob in (b"{not json", b"[]", b'{"task": []}', b'{"task": "x"}', b"", b"\xff\xfe\x00"):
            with open(os.path.join(self.sd, "STATO.json"), "wb") as f:
                f.write(blob)
            rig = Rig(self.tmp)
            rc, out = self.run_main(rig)
            self.assertEqual((rc, rig.spawned), (4, []), blob)

    def test_oversize_stato_json_is_error(self):
        with open(os.path.join(self.sd, "STATO.json"), "wb") as f:
            f.write(b'{"task": {}, "pad": "' + b"x" * (gi.STATE_MAX_BYTES + 10) + b'"}')
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig)
        self.assertEqual((rc, rig.spawned), (4, []))

    def test_missing_stato_json_is_error(self):
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig)
        self.assertEqual((rc, rig.spawned), (4, []))

    def test_bom_crlf_stato_json_is_accepted(self):
        self.write_state(state(X="unita"), bom=True, crlf=True)
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig)
        self.assertEqual(len(rig.spawned), 1)

    def test_non_dict_task_rows_and_odd_names_are_ignored(self):
        st = {"versione": 1, "task": {"A": "unita", "B": None, "C\x00\n": {"stato": "unita"}}}
        rig = Rig(self.tmp)
        rc, out = self.run_main(rig, st=st)
        self.assertEqual(rc, 0)
        self.assertNotIn("\x00", self.ledger_text())
        # control chars in names cannot forge extra ledger lines: every line is one of our own (timestamp first)
        self.assertTrue(all(ln[:4].isdigit() and ln[4] == "-" for ln in self.ledger_text().splitlines()))

    def test_very_long_task_name_is_capped_in_ledger(self):
        rig = Rig(self.tmp)
        self.run_main(rig, st=state(**{"T" * 100000: "unita"}))
        self.assertLess(len(self.ledger_text()), 1000)

    def test_wrong_arguments_exit_2(self):
        rig = Rig(self.tmp)
        for argv in ([], ["--repo"], ["--repo", "relative"], ["--repo", self.repo, "--state-dir", "..\\x"],
                     ["--repo", self.repo, "--state-dir", self.sd, "--bogus"],
                     ["--repo", self.repo, "--state-dir", self.sd, "--min-free-gb", "abc"],
                     ["--repo", self.repo, "--state-dir", self.sd, "--min-free-gb", "nan"],
                     ["--repo", self.tmp, "--state-dir", self.sd]):   # repo without scripts/verify.ps1
            with redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
                rc = gi.main(argv, rig.deps())
            self.assertEqual(rc, 2, argv)
        self.assertEqual(rig.spawned, [])

    def test_path_abuse_in_dir_args(self):
        for bad in ("C:\\a\\..\\b", "\\\\server\\share", "C:\\x~1", "C:\\a\x00b", "C:foo", "C:\\nonexistent-dir-gateidle"):
            with self.assertRaises(Exception):
                gi._dir_arg(bad)

    def test_audit_failure_refuses_the_start(self):
        rig = Rig(self.tmp)
        os.makedirs(os.path.join(self.sd, "ledger-is-a-dir"))
        self.write_state(state(X="unita"))
        argv = ["--repo", self.repo, "--state-dir", self.sd, "--ledger", os.path.join(self.sd, "ledger-is-a-dir")]
        with redirect_stdout(io.StringIO()) as out:
            rc = gi.main(argv, rig.deps())
        self.assertEqual((rc, rig.spawned), (4, []))
        self.assertIn("REFUSED", out.getvalue())

    def test_spawn_failure_is_reported_and_not_recorded(self):
        rig = Rig(self.tmp)

        def boom(repo, log):
            raise OSError("no powershell")
        d = rig.deps()
        d["spawner"] = boom
        self.write_state(state(X="unita"))
        out = io.StringIO()
        with redirect_stdout(out):
            rc = gi.main(["--repo", self.repo, "--state-dir", self.sd, "--ledger", self.ledger], d)
        self.assertEqual(rc, 4)
        self.assertIn("FAILED to start", out.getvalue())
        self.assertFalse(os.path.exists(os.path.join(self.sd, "gate-idle-state.json")))

    def test_non_ascii_state_dir_and_repo(self):
        base = os.path.join(self.tmp, "perché ñ 日本")
        repo = os.path.join(base, "rèpo")
        sd = os.path.join(base, "stato")
        os.makedirs(os.path.join(repo, "scripts"))
        os.makedirs(sd)
        with open(os.path.join(repo, "scripts", "verify.ps1"), "w") as f:
            f.write("#\n")
        with open(os.path.join(sd, "STATO.json"), "wb") as f:
            f.write(json.dumps(state(X="unita")).encode("utf-8"))
        rig = Rig(self.tmp)
        out = io.StringIO()
        with redirect_stdout(out):
            rc = gi.main(["--repo", repo, "--state-dir", sd], rig.deps())
        self.assertEqual((rc, len(rig.spawned)), (0, 1))
        self.assertTrue(os.path.exists(os.path.join(sd, "gate-idle.log")))


class Source(unittest.TestCase):
    def test_never_kills_and_no_shell(self):
        src = open(os.path.join(HERE, "gate_idle.py"), encoding="utf-8").read()
        code = "\n".join(ln for ln in src.splitlines() if not ln.lstrip().startswith("#"))
        for forbidden in ("shell=True", "os.system", "TerminateProcess", ".kill(", ".terminate(", "taskkill", "os.kill", "Stop-Process"):
            self.assertNotIn(forbidden, code, forbidden)

    def test_spawn_command_is_an_argument_array_with_stage_all(self):
        src = open(os.path.join(HERE, "gate_idle.py"), encoding="utf-8").read()
        self.assertIn('"-Stage", "all", "-SkipIfGated"', src)


class Production(Base):
    def test_default_invocation_dry_run_against_real_machine_starts_nothing(self):
        """Real git/lock/RAM probes, --dry-run: must exit 0 and print one decision line, never start anything."""
        here_repo = os.path.abspath(os.path.join(HERE, "..", ".."))
        if not os.path.isfile(os.path.join(here_repo, "scripts", "verify.ps1")):
            here_repo = self.repo   # mirror dir is not inside a repo: use the stub (git then fails closed = SKIP)
        self.write_state(state(X="unita"))
        out = io.StringIO()
        with redirect_stdout(out), redirect_stderr(io.StringIO()):
            rc = gi.main(["--repo", here_repo, "--state-dir", self.sd, "--ledger", self.ledger, "--dry-run"])
        self.assertEqual(rc, 0, out.getvalue())
        self.assertRegex(out.getvalue(), r"\A(SKIP|DRY-RUN) ")
        self.assertNotIn("START full gate", self.ledger_text())

    def test_real_probes_return_sane_types(self):
        self.assertIn(gi.verify_lock_held(), (True, False))
        self.assertIsNone(gi.process_start(0x7FFFFFF0))
        self.assertIsInstance(gi.process_start(os.getpid()), int)


if __name__ == "__main__":
    unittest.main()
