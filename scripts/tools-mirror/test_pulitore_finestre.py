"""Self-test of pulitore_finestre (PROC-AUTO1-B). Fake process table, fake killer/clock: NOTHING real is ever killed.
Run: python -I -m unittest discover -s . -p test_pulitore_finestre.py   (python -I does not put cwd on sys.path for -m)
IMPORTANT: run it from (or with on sys.path) the sessions dir (%USERPROFILE%/.claude/tools/sessions): it imports
pulitore_finestre, guardiano_ram and pulitore from there (the mirror dir alone lacks guardiano_ram.py and pulitore.py).
"""
import copy
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)  # python -I does not add the script dir

import pulitore_finestre as pf  # noqa: E402

NL = chr(10)
T0 = 1_792_367_192.06           # pid_inizio of the window cmd
GB = 2 ** 30
APPS = {
    "claude": r"C:\Program Files\WindowsApps\Claude_1.2.3.0_x64__abcdef\app\Claude.exe",
    "nv": r"C:\Program Files\NVIDIA Corporation\NVIDIA App\CEF\NVIDIA Overlay.exe",
    "nitro": r"C:\Program Files\WindowsApps\ulictekinc.nitrosensefornotebook_3.0.1_x64__xyz\NitroSense.exe",
    "cross": r"C:\Program Files\WindowsApps\MicrosoftWindows.CrossDevice_1.0_x64__abc\CrossDeviceService.exe",
}


def P(pid, ppid=1, name="cmd.exe", cpu=0.0, created=T0, cmdline="", path=None):
    return {"pid": pid, "ppid": ppid, "name": name, "path": path, "cmdline": cmdline, "created": created, "cpu": cpu}


def task(stato="unita", pid=2072, inizio=T0, **kw):
    d = {"stato": stato, "pid": pid, "pid_inizio": inizio, "finestra": "task-X", "note": "ok"}
    d.update(kw)
    return d


def state(tasks, coord=26952):
    return {"versione": 1, "coordinatore": {"pid": coord, "pid_inizio": T0 - 400, "sessione": "f1802e6c"}, "task": tasks}


def base_table(cpu=0.0, extra=()):
    """window cmd 2072 -> claude.exe 2080; unrelated coordinator 26952."""
    return [P(100, 1, "explorer.exe", created=T0 - 500),
            P(2072, 100, "cmd.exe", cpu=cpu * 0.5),
            P(2080, 2072, "claude.exe", cpu=cpu * 0.5, created=T0 + 1),
            P(26952, 100, "claude.exe", cpu=5.0, created=T0 - 400)] + list(extra)


class Rig:
    """Injectable dependencies; the lister returns table_at(call_index)."""

    def __init__(self, st, table_at=None, free=8.0, state_at=None):
        self.st = st
        self.table_at = table_at or (lambda i: base_table(0.0))
        self.calls = 0
        self.kills, self.clears, self.sleeps, self.lines = [], [], [], []
        self.free = free
        self.state_at = state_at
        self.dir = tempfile.mkdtemp(prefix="pf-test-")
        self.ledger = os.path.join(self.dir, "pulitore.log")
        self.kill_ok = True
        self.clear_raises = False
        self.on_kill = None

    def lister(self):
        i = self.calls
        self.calls += 1
        return copy.deepcopy(self.table_at(i))

    def killer(self, pid, tree):
        self.kills.append((pid, tree))
        if self.on_kill:
            self.on_kill()
        return self.kill_ok

    def clearer(self, tid, pid, ini):
        if self.clear_raises:
            raise OSError("boom")
        self.clears.append((tid, pid, ini))

    def loader(self):
        return self.state_at(self.calls) if self.state_at else self.st

    def run(self, apply=True, **kw):
        args = dict(lister=self.lister, killer=self.killer, clearer=self.clearer, free_gb=lambda: self.free,
                    sleep=self.sleeps.append, state_loader=self.loader, apply=apply, ledger=self.ledger,
                    self_pid=999, out=self.lines.append)
        args.update(kw)
        return pf.run(self.st, **args)

    def ledger_text(self):
        try:
            with open(self.ledger, encoding="utf-8") as f:
                return f.read()
        except OSError:
            return ""

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)


def busy_at(i, delta1=0.0, delta2=0.0):
    c = [0.0, delta1, delta1 + delta2]
    return base_table(c[min(i, 2)])


class Base(unittest.TestCase):
    def rig(self, *a, **k):
        r = Rig(*a, **k)
        self.addCleanup(r.close)
        return r


class IdleCloses(Base):
    def test_idle_closes(self):
        r = self.rig(state({"GATE2": task()}))
        res = r.run()
        self.assertEqual(r.kills, [(2072, True)])                  # exactly that cmd pid, with /T
        self.assertEqual(r.clears, [("GATE2", 2072, T0)])          # pid cleared in state
        led = r.ledger_text().splitlines()
        self.assertEqual(len(led), 1)
        self.assertIn("GATE2", led[0])
        self.assertIn("2072", led[0])
        self.assertEqual(res["closed"], [2072])
        self.assertEqual(r.sleeps, [25.0, 25.0])                   # production default spacing, two deltas

    def test_chiusa_also_closes(self):
        r = self.rig(state({"A1": task("chiusa")}))
        r.run()
        self.assertEqual(r.kills, [(2072, True)])

    def test_production_defaults(self):
        self.assertEqual((pf.SAMPLE_GAP_S, pf.CPU_DELTA_MAX_S, pf.RAM_FLOOR_GB), (25.0, 1.0, 3.0))
        self.assertEqual(set(pf.CLOSABLE), {"unita", "chiusa"})
        self.assertIn("c0ec0023", pf.PROTECTED_SESSIONS)

    def test_delta_just_under_one_second_closes(self):
        r = self.rig(state({"A": task()}), table_at=lambda i: busy_at(i, 0.999, 0.999))
        r.run()
        self.assertEqual(r.kills, [(2072, True)])


class BusyKept(Base):
    def check_kept(self, table_at, why=""):
        r = self.rig(state({"A": task()}), table_at=table_at)
        res = r.run()
        self.assertEqual(r.kills, [], why)
        self.assertEqual(r.clears, [], why)
        self.assertEqual(r.ledger_text(), "", why)
        return res

    def test_busy_first_delta(self):
        self.check_kept(lambda i: busy_at(i, 1.5, 0.0))

    def test_busy_second_delta(self):
        self.check_kept(lambda i: busy_at(i, 0.0, 1.5))

    def test_delta_exactly_one_second_is_busy(self):
        self.check_kept(lambda i: busy_at(i, 1.0, 0.0), "boundary: >= 1 s is busy")

    def test_cpu_counter_unknown_is_busy(self):
        def t(i):
            tb = busy_at(i)
            if i == 1:
                tb[1]["cpu"] = None
            return tb
        self.check_kept(t, "unknown CPU fails closed")

    def test_cpu_counter_nan_or_negative_is_busy(self):
        for bad in (float("nan"), -5.0):
            def t(i, bad=bad):
                tb = busy_at(i)
                if i == 2:
                    tb[2]["cpu"] = bad
                return tb
            self.check_kept(t, repr(bad))

    def test_new_child_in_tree_is_busy(self):
        def t(i):
            tb = busy_at(i)
            if i >= 1:
                tb.append(P(3000, 2080, "node.exe", created=T0 + 5))
            return tb
        self.check_kept(t, "tree grew between samples = activity")

    def test_process_gone_between_samples(self):
        def t(i):
            tb = busy_at(i)
            return [x for x in tb if not (i == 1 and x["pid"] == 2080)]
        self.check_kept(t)

    def test_child_cpu_counts(self):
        def t(i):
            tb = busy_at(i)
            tb[2]["cpu"] = 7.0 * min(i, 2)   # only the claude.exe child works
            return tb
        self.check_kept(t, "descendant CPU is part of the tree")


class Protect(Base):
    def test_protect_coordinator_pid(self):
        r = self.rig(state({"A": task(pid=26952)}))
        r.run()
        self.assertEqual(r.kills, [])

    def test_protect_unrecorded_pid(self):
        # idle cmd 4000 exists but no task records it; the recorded task pid is NOT running
        tb = lambda i: base_table(0.0, [P(4000, 100, "cmd.exe")])
        r = self.rig(state({"A": task(pid=5555)}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_protect_task_without_identity(self):
        r = self.rig(state({"A": task(inizio=None)}))
        r.run()
        self.assertEqual(r.kills, [], "no pid_inizio = identity unproven")
        r = self.rig(state({"A": task(pid=None)}))
        r.run()
        self.assertEqual(r.kills, [])
        r = self.rig(state({"A": task(inizio=T0 + 300)}))
        r.run()
        self.assertEqual(r.kills, [], "pid reuse (start time differs)")

    def test_protect_names(self):
        for nm in ("explorer.exe", "WindowsTerminal.exe", "wt.exe", "MsMpEng.exe", "svchost.exe", "notepad.exe"):
            tb = lambda i, nm=nm: [P(2072, 1, nm, created=T0), P(26952, 1, "claude.exe")]
            r = self.rig(state({"A": task()}), table_at=tb)
            r.run()
            self.assertEqual(r.kills, [], nm)

    def test_protect_protected_descendant(self):
        for nm in ("explorer.exe", "MsMpEng.exe", "WindowsTerminal.exe"):
            tb = lambda i, nm=nm: base_table(0.0, [P(3001, 2080, nm, created=T0 + 9)])
            r = self.rig(state({"A": task()}), table_at=tb)
            r.run()
            self.assertEqual(r.kills, [], "taskkill /T would reach " + nm)

    def test_protect_session_c0ec0023(self):
        r = self.rig(state({"A": task(sessione="c0ec0023-65f2-4b3b-a557-4d6c217cf950")}))
        r.run()
        self.assertEqual(r.kills, [], "task record names the protected session")
        tb = lambda i: base_table(0.0, [P(3002, 2080, "claude.exe", cmdline="claude --resume C0EC0023-65f2", created=T0 + 9)])
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [], "protected session inside the tree")

    def test_protect_session_ancestor(self):
        # the protected session runs as the PARENT shell of the window: never touch the window
        tb = lambda i: [P(100, 1, "claude.exe", cmdline="claude --resume c0ec0023"), P(2072, 100, "cmd.exe"),
                        P(2080, 2072, "claude.exe", created=T0 + 1)]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_protect_pid_of_active_task_and_self(self):
        r = self.rig(state({"A": task(), "B": task("in_review", pid=2072)}))
        r.run()
        self.assertEqual(r.kills, [], "pid also recorded by an active task")
        r = self.rig(state({"A": task()}))
        r.run(self_pid=2072)
        self.assertEqual(r.kills, [])

    def test_duplicate_pid_two_ended_tasks(self):
        r = self.rig(state({"A": task(), "B": task("chiusa")}))
        r.run()
        self.assertEqual(r.kills, [], "ambiguous ownership of one pid: nobody is closed")

    def test_state_filter(self):
        for s in ("lanciata", "implementata", "in_review", "gate", "in_coda", "fallita", "annullata", "weird", None, 7):
            r = self.rig(state({"A": task(s)}))
            r.run()
            self.assertEqual(r.kills, [], str(s))
            self.assertEqual(r.sleeps, [], "no candidates: no sampling")

    def test_bad_task_ids_and_records_skipped(self):
        r = self.rig(state({"bad\nid": task(), "ok-ish": "not a dict", "": task()}))
        r.run()
        self.assertEqual(r.kills, [])


class CoordinatorFailClosed(Base):
    """APPLY kills need a PROVEN coordinator: recorded pid, running, start time matching (when recorded)."""

    def refused(self, st, table_at=None, **kw):
        r = self.rig(st, table_at=table_at, **kw)
        res = r.run()
        self.assertEqual(r.kills, [])
        self.assertEqual(r.clears, [])
        self.assertTrue(res["error"], "non-zero exit: error set")
        led = r.ledger_text().splitlines()
        self.assertEqual(len(led), 1, led)
        self.assertIn("coordinator", led[0].lower())
        return r

    def test_coordinator_pid_none(self):
        self.refused(state({"A": task()}, coord=None))
        st = state({"A": task()})
        st["coordinatore"] = None
        self.refused(st)
        del st["coordinatore"]
        self.refused(st)

    def test_coordinator_pid_invalid(self):
        for bad in (0, -5, "26952", True, 1.5):
            self.refused(state({"A": task()}, coord=bad))

    def test_stale_coordinator_pid(self):
        self.refused(state({"A": task()}, coord=31337))     # not in the process table

    def test_coordinator_start_time_mismatch(self):
        st = state({"A": task()})
        st["coordinatore"]["pid_inizio"] = T0 + 5000          # recorded, but the live pid started at T0-400
        self.refused(st)

    def test_coordinator_pid_inizio_absent_refuses_apply(self):
        """Reused coordinator pid (a live process, no recorded start time): identity unprovable -> APPLY refuses all."""
        for absent in (None, "missing"):
            st = state({"A": task()})
            if absent is None:
                st["coordinatore"]["pid_inizio"] = None
            else:
                del st["coordinatore"]["pid_inizio"]
            r = self.refused(st)
            self.assertIn("pid_inizio", r.ledger_text())

    def test_coordinator_pid_inizio_absent_dry_run_reports(self):
        st = state({"A": task()})
        st["coordinatore"]["pid_inizio"] = None
        r = self.rig(st)
        res = r.run(apply=False)
        out = NL.join(r.lines)
        self.assertEqual(r.kills, [])
        self.assertEqual(r.ledger_text(), "")
        self.assertIsNone(res["error"])
        self.assertIn("WARNING", out)
        self.assertIn("pid_inizio", out)
        self.assertIn("APPLY would refuse", out)

    def test_coordinator_pid_inizio_absent_refuses_ram_kills(self):
        st = state({})
        st["coordinatore"]["pid_inizio"] = None
        tb = lambda i: base_table(0.0, [P(7000, 100, "NVIDIA Overlay.exe", path=APPS["nv"])])
        r = self.rig(st, table_at=tb, free=1.0)
        r.run()
        self.assertEqual(r.kills, [])

    def test_coordinator_start_time_match_allows(self):
        st = state({"A": task()})
        st["coordinatore"]["pid_inizio"] = T0 - 400
        r = self.rig(st)
        r.run()
        self.assertEqual(r.kills, [(2072, True)])

    def test_coordinator_descendant_of_target(self):
        tb = lambda i: [P(100, 1, "explorer.exe", created=T0 - 500), P(2072, 100, "cmd.exe"),
                        P(2080, 2072, "claude.exe", created=T0 + 1), P(26952, 2080, "claude.exe", created=T0 + 2)]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [], "taskkill /T would reach the coordinator")

    def test_coordinator_ancestor_of_target(self):
        tb = lambda i: [P(100, 1, "explorer.exe", created=T0 - 500), P(26952, 100, "claude.exe", created=T0 - 400),
                        P(2072, 26952, "cmd.exe"), P(2080, 2072, "claude.exe", created=T0 + 1)]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [], "target lives under the coordinator")

    def test_coordinator_lost_between_plan_and_kill(self):
        # coordinator present for the first listings, gone at the re-proof right before the kill
        def tb(i):
            t = base_table(0.0)
            return t if i < 3 else [x for x in t if x["pid"] != 26952]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_dry_run_still_plans_and_warns(self):
        r = self.rig(state({"A": task()}, coord=None), free=1.0,
                     table_at=lambda i: base_table(0.0, [P(7000, 100, "NVIDIA Overlay.exe", path=APPS["nv"])]))
        res = r.run(apply=False)
        out = NL.join(r.lines)
        self.assertEqual(r.kills, [])
        self.assertEqual(r.ledger_text(), "")
        self.assertIsNone(res["error"])
        self.assertIn("would close A pid 2072", out)
        self.assertIn("WARNING", out)
        self.assertIn("coordinator", out.lower())

    def test_cli_unknown_coordinator_exit_nonzero(self):
        d = tempfile.mkdtemp(prefix="pf-coord-")
        self.addCleanup(shutil.rmtree, d, True)
        with open(os.path.join(d, "STATO.json"), "w", encoding="utf-8") as f:
            json.dump(state({"A": task()}, coord=None), f)
        rig = self.rig(None)
        rc = pf.main(["--state-dir", d], deps=dict(lister=lambda: copy.deepcopy(base_table(0.0)), killer=rig.killer,
                                                   clearer=rig.clearer, free_gb=lambda: 8.0, sleep=lambda s: None,
                                                   self_pid=999))
        self.assertNotEqual(rc, 0)
        self.assertEqual(rig.kills, [])


CRC = 'claude.exe --remote-control "coordinatore" --name c'


class CoordinatorPatternProtected(Base):
    """Second layer: a process matching the remote-control coordinator command line is never killed, nor its tree/ancestors."""

    def table(self, extra, coord_pid=26952):
        return lambda i: base_table(0.0, extra)

    def test_regex_matches_coordkeep(self):
        src = os.path.join(HERE, "coordkeep.py")
        if not os.path.exists(src):
            self.skipTest("coordkeep.py not next to the mirror")
        with open(src, encoding="utf-8") as f:
            text = f.read()
        m = re.search(r"^COORD_RE = re.compile\(r'([^']*)'\)", text, re.M)
        self.assertIsNotNone(m)
        self.assertEqual(pf.COORD_RE.pattern, m.group(1))

    def test_target_is_coordinator_pattern(self):
        tb = lambda i: [P(100, 1, "explorer.exe", created=T0 - 500),
                        P(2072, 100, "cmd.exe", cmdline='cmd /c claude --remote-control "coordinatore"'),
                        P(2080, 2072, "claude.exe", created=T0 + 1), P(26952, 100, "claude.exe", created=T0 - 400)]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_coordinator_pattern_descendant_in_target_tree(self):
        tb = self.table([P(3000, 2080, "node.exe", created=T0 + 2, cmdline=CRC)])
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_coordinator_pattern_ancestor_of_target(self):
        tb = lambda i: [P(100, 1, "explorer.exe", created=T0 - 500), P(3000, 100, "cmd.exe", created=T0 - 300, cmdline=CRC),
                        P(2072, 3000, "cmd.exe"), P(2080, 2072, "claude.exe", created=T0 + 1),
                        P(26952, 100, "claude.exe", created=T0 - 400)]
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [])

    def test_unrelated_cmd_still_closes(self):
        tb = self.table([P(3000, 100, "cmd.exe", cmdline='cmd /c claude --remote-control "task-X"')])
        r = self.rig(state({"A": task()}), table_at=tb)
        r.run()
        self.assertEqual(r.kills, [(2072, True)])

    def test_guards_include_pattern_tree_and_ancestors(self):
        procs = pf._procs(base_table(0.0, [P(3000, 100, "cmd.exe", cmdline=CRC), P(3001, 3000, "node.exe", created=T0 + 1)]))
        _, extra = pf._guards(state({}), procs, 999)
        self.assertTrue({3000, 3001, 100} <= extra, extra)
        self.assertNotIn(2072, extra)

    def test_ram_apps_under_pattern_process_protected(self):
        tb = self.table([P(3000, 100, "cmd.exe", cmdline=CRC),
                         P(7000, 3000, "NVIDIA Overlay.exe", path=APPS["nv"], created=T0 + 1)])
        r = self.rig(state({}), table_at=tb, free=1.0)
        r.run()
        self.assertEqual(r.kills, [])


class DryRun(Base):
    def test_dry_run(self):
        r = self.rig(state({"GATE2": task()}), free=1.0, table_at=lambda i: base_table(0.0, [P(7000, 100, "NVIDIA Overlay.exe", path=APPS["nv"])]))
        r.run(apply=False)
        self.assertEqual(r.kills, [])
        self.assertEqual(r.clears, [])
        self.assertEqual(r.ledger_text(), "")
        out = "\n".join(r.lines)
        self.assertIn("DRY-RUN", out)
        self.assertIn("GATE2", out)
        self.assertIn("2072", out)
        self.assertIn("7000", out)   # optional app that would be closed on low RAM


class Ram(Base):
    def apps(self, i):
        return base_table(0.0, [P(7000 + n, 100, os.path.basename(p), path=p) for n, p in enumerate(APPS.values())] +
                          [P(7100, 100, "Claude.exe", path=r"C:\evil\Claude.exe"),
                           P(7101, 100, "NVIDIA Overlay.exe", path=APPS["nv"] + ".bak"),
                           P(7102, 100, "NVIDIA Overlay.exe", path=None)])

    def test_ram_low(self):
        r = self.rig(state({}), table_at=self.apps, free=2.0)
        r.run()
        self.assertEqual(sorted(k[0] for k in r.kills), [7000, 7001, 7002, 7003])
        self.assertTrue(all(tree is False for _, tree in r.kills), "apps: no /T")
        self.assertEqual(len(r.ledger_text().splitlines()), 4)

    def test_ram_app_is_ancestor_of_coordinator(self):
        tb = lambda i: [P(100, 1, "explorer.exe", created=T0 - 500), P(7000, 100, "Claude.exe", path=APPS["claude"]),
                        P(26952, 7000, "claude.exe", created=T0 - 400)]
        r = self.rig(state({}), table_at=tb, free=1.0)
        r.run()
        self.assertEqual(r.kills, [], "app is a parent of the coordinator")
        tb2 = lambda i: [P(7000, 1, "Claude.exe", path=APPS["claude"]), P(7001, 7000, "cmd.exe"),
                         P(26952, 7001, "claude.exe", created=T0 - 400)]
        r = self.rig(state({}), table_at=tb2, free=1.0)
        r.run()
        self.assertEqual(r.kills, [], "app is a grandparent of the coordinator")

    def test_ram_app_is_ancestor_of_active_task_pid(self):
        tb = lambda i: base_table(0.0, [P(7000, 100, "NVIDIA Overlay.exe", path=APPS["nv"]),
                                        P(4000, 7000, "cmd.exe", created=T0 + 3)])
        r = self.rig(state({"B": task("in_review", pid=4000)}), table_at=tb, free=1.0)
        r.run()
        self.assertEqual(r.kills, [], "app is the parent of a running active task window")
        tb2 = lambda i: base_table(0.0, [P(7000, 100, "NVIDIA Overlay.exe", path=APPS["nv"]),
                                         P(4001, 7000, "cmd.exe", created=T0 + 3), P(4000, 4001, "claude.exe", created=T0 + 4)])
        r = self.rig(state({"B": task("gate", pid=4000)}), table_at=tb2, free=1.0)
        r.run()
        self.assertEqual(r.kills, [], "app is a grandparent of an active task pid")

    def test_ram_low_coordinator_unknown_kills_no_app(self):
        for coord in (None, 31337):
            r = self.rig(state({}, coord=coord), table_at=self.apps, free=1.0)
            res = r.run()
            self.assertEqual(r.kills, [], repr(coord))
            self.assertTrue(res["error"])

    def test_ram_dry_run_coordinator_unknown_warns(self):
        r = self.rig(state({}, coord=None), table_at=self.apps, free=1.0)
        res = r.run(apply=False)
        self.assertEqual(r.kills, [])
        self.assertIsNone(res["error"])
        self.assertIn("WARNING", NL.join(r.lines))

    def test_ram_boundary(self):
        r = self.rig(state({}), table_at=self.apps, free=3.0 - 1.0 / GB)   # one byte under 3 GB
        r.run()
        self.assertEqual(len(r.kills), 4)

    def test_ram_ok(self):
        for free in (3.0, 3.5, 64.0):
            r = self.rig(state({}), table_at=self.apps, free=free)
            r.run()
            self.assertEqual(r.kills, [], str(free))

    def test_ram_unknown_or_garbage_closes_nothing(self):
        for free in (None, float("nan"), "lots", True):
            r = self.rig(state({}), table_at=self.apps, free=free)
            r.run()
            self.assertEqual(r.kills, [], repr(free))

    def test_ram_low_never_protected_or_own_chain(self):
        tb = lambda i: [P(100, 1, "Claude.exe", path=APPS["claude"]), P(2072, 100, "cmd.exe"),
                        P(26952, 100, "claude.exe"), P(999, 100, "python.exe")]
        r = self.rig(state({}), table_at=tb, free=1.0)
        r.run()
        self.assertEqual(r.kills, [], "optional app that is the parent of this process is spared")
        tb2 = lambda i: [P(26952, 1, "Claude.exe", path=APPS["claude"])]   # coordinator pid happens to be an app path
        r = self.rig(state({}), table_at=tb2, free=1.0)
        r.run()
        self.assertEqual(r.kills, [])

    def test_ram_checked_after_windows_closed(self):
        r = self.rig(state({"A": task()}), table_at=lambda i: self.apps(i), free=2.0)
        r.run(free_gb=lambda: 2.0 if not r.kills else 5.0)
        self.assertEqual([k[0] for k in r.kills], [2072], "closing the window freed enough RAM; apps untouched")

    def test_ram_low_audit_failure_blocks_kill(self):
        r = self.rig(state({}), table_at=self.apps, free=1.0)
        os.mkdir(r.ledger)
        res = r.run()
        self.assertEqual(r.kills, [])
        self.assertTrue(res["error"])


class BadState(Base):
    def test_lister_unreadable(self):
        r = self.rig(state({"A": task()}))
        res = r.run(lister=lambda: None)
        self.assertEqual(r.kills, [])
        self.assertTrue(res["error"])
        r2 = self.rig(state({"A": task()}))

        def boom():
            raise OSError("x")
        res = r2.run(lister=boom)
        self.assertEqual(r2.kills, [])
        self.assertTrue(res["error"])

    def test_non_dict_state(self):
        for st in (None, [], {"task": []}, {"task": None}, "x"):
            r = self.rig(st)
            res = r.run()
            self.assertEqual(r.kills, [])
            self.assertTrue(res["error"], repr(st))

    def write(self, data, name="STATO.json", d=None):
        d = d or tempfile.mkdtemp(prefix="pf-st-\u00e0\u65e5-")
        self.addCleanup(shutil.rmtree, d, True)
        with open(os.path.join(d, name), "wb") as f:
            f.write(data)
        return d

    def main(self, d, *extra, **deps):
        rig = Rig(None)
        self.addCleanup(rig.close)
        buf, err = io.StringIO(), io.StringIO()
        full = dict(lister=rig.lister, killer=rig.killer, clearer=rig.clearer, free_gb=lambda: 8.0,
                    sleep=rig.sleeps.append)
        full.update(deps)
        old = sys.stdout, sys.stderr
        sys.stdout, sys.stderr = buf, err
        try:
            rc = pf.main(["--state-dir", d] + list(extra), deps=full)
        finally:
            sys.stdout, sys.stderr = old
        return rc, rig, buf.getvalue() + err.getvalue()

    def test_bad_state_files_exit_4(self):
        good = json.dumps(state({"A": task()}))
        cases = {
            "missing": None,
            "malformed": b"{not json",
            "empty": b"",
            "nul": good.encode().replace(b"unita", b"un\x00ita"),
            "list": b"[]",
            "no-task-key": b"{}",
            "oversize": b'{"task":{},"x":"' + b"a" * (pf.STATE_MAX_BYTES + 10) + b'"}',
            "bad-utf8": b'{"task":{},"x":"\xff\xfe"}',
        }
        for name, data in cases.items():
            d = self.write(data) if data is not None else tempfile.mkdtemp(prefix="pf-empty-")
            if data is None:
                self.addCleanup(shutil.rmtree, d, True)
            rc, rig, _ = self.main(d)
            self.assertEqual(rc, 4, name)
            self.assertEqual(rig.kills, [], name)

    def test_bom_crlf_nonascii_ok(self):
        txt = json.dumps(state({"A": task(note="caff\u00e8 \u65e5\u672c")}), indent=2).replace("\n", "\r\n")
        d = self.write(b"\xef\xbb\xbf" + txt.encode("utf-8"))
        rc, rig, _ = self.main(d, "--ledger", os.path.join(d, "là.log"), lister=lambda: copy.deepcopy(base_table(0.0)),
                               self_pid=999)
        self.assertEqual(rc, 0)
        self.assertEqual(rig.kills, [(2072, True)])
        with open(os.path.join(d, "là.log"), encoding="utf-8") as f:
            self.assertIn("A", f.read())

    def test_very_long_cmdline_and_note(self):
        st = state({"A": task(note="n" * 500_000)})
        tb = lambda i: base_table(0.0, [P(3003, 2080, "node.exe", cmdline="x" * 200_000, created=T0 + 2)])
        r = self.rig(st, table_at=tb)
        res = r.run()
        self.assertIsNone(res["error"])


class FailurePaths(Base):
    def test_audit_write_failure_refuses_kill(self):
        r = self.rig(state({"A": task()}))
        os.mkdir(r.ledger)   # appending to a directory fails
        res = r.run()
        self.assertEqual(r.kills, [], "no audit record = no kill")
        self.assertTrue(res["error"])
        self.assertEqual(r.clears, [])

    def test_killer_failure_leaves_failed_record_and_keeps_pid(self):
        r = self.rig(state({"A": task()}))
        r.kill_ok = False
        res = r.run()
        self.assertEqual(r.clears, [])
        self.assertIn("FAILED", r.ledger_text())
        self.assertEqual(res["closed"], [])

    def test_killer_raises(self):
        r = self.rig(state({"A": task()}))

        def bad(pid, tree):
            raise OSError("no taskkill")
        res = r.run(killer=bad)
        self.assertIn("FAILED", r.ledger_text())
        self.assertEqual(res["closed"], [])

    def test_clear_failure_logged_and_next_task_still_handled(self):
        tb = lambda i: base_table(0.0, [P(2200, 100, "cmd.exe", created=T0 + 50), P(2210, 2200, "claude.exe", created=T0 + 51)])
        r = self.rig(state({"A": task(), "B": task("chiusa", pid=2200, inizio=T0 + 50)}), table_at=tb)
        r.clear_raises = True
        res = r.run()
        self.assertEqual(sorted(res["closed"]), [2072, 2200])
        self.assertIn("CLEAR-FAILED", r.ledger_text())

    def test_cancel_during_sampling_kills_nothing(self):
        r = self.rig(state({"A": task()}))

        def stop(_s):
            raise KeyboardInterrupt
        with self.assertRaises(KeyboardInterrupt):
            r.run(sleep=stop)
        self.assertEqual(r.kills, [])

    def test_recheck_state_before_kill(self):
        st = state({"A": task()})
        moved = state({"A": task("in_review")})
        r = self.rig(st, state_at=lambda calls: moved if calls >= 3 else st)
        r.run()
        self.assertEqual(r.kills, [], "task became active between planning and kill")
        changed = state({"A": task(pid=2072, inizio=T0 + 99)})
        r = self.rig(st, state_at=lambda calls: changed if calls >= 3 else st)
        r.run()
        self.assertEqual(r.kills, [], "task re-launched with a new identity")

    def test_recheck_process_before_kill(self):
        def t(i):
            tb = base_table(0.0)
            if i >= 3:    # fresh listing right before the kill: pid 2072 now belongs to a different process
                tb[1]["created"] = T0 + 5000
            return tb
        r = self.rig(state({"A": task()}), table_at=t)
        r.run()
        self.assertEqual(r.kills, [])

    def test_recheck_busy_at_kill_time(self):
        def t(i):
            return base_table(0.0 if i < 3 else 9.0, [P(3999, 2080, "node.exe", created=T0 + 8)] if i >= 3 else [])
        r = self.rig(state({"A": task()}), table_at=t)
        r.run()
        self.assertEqual(r.kills, [], "tree changed after the last sample")

    def test_ledger_has_no_secrets(self):
        tb = lambda i: base_table(0.0, [P(3004, 2080, "node.exe", cmdline="node x --token=SUPERSECRET123 OwnerToken=abc", created=T0 + 3)])
        st = state({"A": task(note="password=SUPERSECRET123")})
        r = self.rig(st, table_at=tb)
        r.run()
        blob = r.ledger_text() + "\n".join(r.lines)
        self.assertNotIn("SUPERSECRET123", blob)
        self.assertNotIn("OwnerToken", blob)


class CliAndConcurrency(Base):
    def make_dir(self, st=None):
        d = tempfile.mkdtemp(prefix="pf-cli-\u00e0\u65e5-")
        self.addCleanup(shutil.rmtree, d, True)
        with open(os.path.join(d, "STATO.json"), "w", encoding="utf-8") as f:
            json.dump(st or state({}), f)
        return d

    def cli(self, *args):
        return subprocess.run([sys.executable, "-I", os.path.join(HERE, "pulitore_finestre.py")] + list(args),
                              capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=120)

    def test_usage_errors_exit_2(self):
        d = self.make_dir()
        for args in (["--bogus"], ["positional"], ["--state-dir"], ["--state-dir", os.path.join(d, "nope")],
                     ["--state-dir", d, "--interval", "abc"], ["--state-dir", d, "--interval", "-1"],
                     ["--state-dir", d, "--interval", "nan"], ["--state-dir", d, "--interval", "9999"],
                     ["--state-dir", d, "--ledger"], ["--state-dir", r"\\?\C:\x"], ["--state-dir", "rel\\path"]):
            r = self.cli(*args)
            self.assertEqual(r.returncode, 2, "%s -> %r" % (args, r.stderr[-200:]))
        old = sys.stderr
        sys.stderr = io.StringIO()
        try:
            self.assertEqual(pf.main(["--state-dir", d + "\x00x"]), 2)
        finally:
            sys.stderr = old

    def test_cli_bad_state_exit_4(self):
        d = tempfile.mkdtemp(prefix="pf-cli-bad-")
        self.addCleanup(shutil.rmtree, d, True)
        with open(os.path.join(d, "STATO.json"), "wb") as f:
            f.write(b"{broken")
        r = self.cli("--dry-run", "--state-dir", d)
        self.assertEqual(r.returncode, 4, r.stdout + r.stderr)

    def test_cli_dry_run_real_listing_kills_nothing(self):
        d = self.make_dir()   # no tasks: only the (dry-run) RAM branch can speak
        r = self.cli("--dry-run", "--state-dir", d)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertFalse(os.path.exists(os.path.join(d, "pulitore.log")), "dry-run writes no ledger")

    def test_default_ledger_in_state_dir_and_production_default_main(self):
        d = self.make_dir(state({"GATE2": task()}))
        rig = self.rig(None)
        rc = pf.main(["--state-dir", d], deps=dict(lister=lambda: copy.deepcopy(base_table(0.0)), killer=rig.killer,
                                                   clearer=rig.clearer, free_gb=lambda: 8.0, sleep=rig.sleeps.append,
                                                   self_pid=999))
        self.assertEqual(rc, 0)
        self.assertEqual(rig.kills, [(2072, True)])
        self.assertEqual(rig.sleeps, [25.0, 25.0])
        with open(os.path.join(d, "pulitore.log"), encoding="utf-8") as f:
            self.assertIn("GATE2", f.read())

    def test_concurrent_second_caller_blocked_by_lock(self):
        d = self.make_dir(state({"GATE2": task()}))
        rig = self.rig(None)
        second = {}

        def killer(pid, tree):
            rig.kills.append((pid, tree))
            second["rc"] = pf.main(["--state-dir", d], deps=dict(lister=lambda: copy.deepcopy(base_table(0.0)),
                                                                 killer=killer, clearer=rig.clearer,
                                                                 free_gb=lambda: 8.0, sleep=lambda s: None, self_pid=999))
            return True
        rc = pf.main(["--state-dir", d], deps=dict(lister=lambda: copy.deepcopy(base_table(0.0)), killer=killer,
                                                   clearer=rig.clearer, free_gb=lambda: 8.0, sleep=lambda s: None,
                                                   self_pid=999))
        self.assertEqual(rc, 0)
        self.assertEqual(second["rc"], 0)
        self.assertEqual(rig.kills, [(2072, True)], "the second caller must not close it again")
        self.assertFalse(os.path.exists(os.path.join(d, "pulitore-finestre.lock")), "lock released")

    def test_stale_lock_is_taken_over_and_cancel_releases_lock(self):
        d = self.make_dir(state({"GATE2": task()}))
        lock = os.path.join(d, "pulitore-finestre.lock")
        with open(lock, "w") as f:
            f.write("1")
        old = os.path.getmtime(lock) - 3600
        os.utime(lock, (old, old))
        rig = self.rig(None)
        deps = dict(lister=lambda: copy.deepcopy(base_table(0.0)), killer=rig.killer, clearer=rig.clearer,
                    free_gb=lambda: 8.0, sleep=lambda s: None, self_pid=999)
        self.assertEqual(pf.main(["--state-dir", d], deps=deps), 0)
        self.assertEqual(len(rig.kills), 1)

        def stop(_s):
            raise KeyboardInterrupt
        deps2 = dict(deps, sleep=stop)
        with self.assertRaises(KeyboardInterrupt):
            pf.main(["--state-dir", d], deps=deps2)
        self.assertFalse(os.path.exists(lock), "lock released on cancel")

    def test_fresh_lock_blocks(self):
        d = self.make_dir(state({"GATE2": task()}))
        with open(os.path.join(d, "pulitore-finestre.lock"), "w") as f:
            f.write("1")
        rig = self.rig(None)
        rc = pf.main(["--state-dir", d], deps=dict(lister=lambda: copy.deepcopy(base_table(0.0)), killer=rig.killer,
                                                   clearer=rig.clearer, free_gb=lambda: 8.0, sleep=lambda s: None,
                                                   self_pid=999))
        self.assertEqual(rc, 0)
        self.assertEqual(rig.kills, [])


if __name__ == "__main__":
    unittest.main()
