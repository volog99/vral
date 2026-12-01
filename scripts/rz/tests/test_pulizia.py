"""pulizia module: fakes only (process list, killer, clock). No real process or window is ever closed.
Cases ported from tools/sessions/test_pulitore_finestre.py and pulitore.py (identity, guards, idle sampling)."""
import copy
import json
import os
import re
import threading
import unittest
from types import SimpleNamespace

import support
from ipc import CommandError
from modules import pulizia
from modules.base import Context

T0 = 1792400000.0
COORD = 26952
WT = "C:\\Users\\o\\Ryzhuk Assistant\\.claude\\worktrees\\T-1"
SECRET = "rz-secret-token-9f8e7d6c5b4a"


def P(pid, ppid=1, name="cmd.exe", cpu=0.0, created=T0, cmdline=""):
    return {"pid": pid, "ppid": ppid, "name": name, "cmdline": cmdline, "created": created, "cpu": cpu}


def task(stato="unita", pid=2072, inizio=T0, **kw):
    d = {"stato": stato, "pid": pid, "pid_inizio": inizio, "finestra": "task-T-1", "worktree": WT, "note": "ok"}
    d.update(kw)
    return d


def state(tasks, coord=COORD):
    return {"versione": 1, "coordinatore": {"pid": coord, "pid_inizio": T0 - 400, "battito": None}, "task": tasks}


def table(cpu=0.0, extra=()):
    """window cmd 2072 -> claude.exe 2080; coordinator 26952 under explorer."""
    return [P(100, 1, "explorer.exe", created=T0 - 500),
            P(2072, 100, "cmd.exe", cpu=cpu * 0.5),
            P(2080, 2072, "claude.exe", cpu=cpu * 0.5, created=T0 + 1),
            P(COORD, 100, "claude.exe", cpu=5.0, created=T0 - 400)] + list(extra)


class Rig:
    def __init__(self, test, st, table_at=None, armed=True):
        self.st = st
        self.table_at = table_at or (lambda i: table())
        self.calls, self.kills, self.now = 0, [], T0 + 3600
        self.kill_ok = True
        self.dir = support.tempdir(test)
        self.unreadable = False
        cfg = SimpleNamespace(data_dir=self.dir, state_file=os.path.join(self.dir, "STATO.json"), dry_run=not armed)
        self.ctx = Context(config=cfg, read_state=self.read, update_state=self.update, dry_run=not armed)
        self.mod = pulizia.Module(lister=self.lister, killer=self.killer, clock=lambda: self.now, self_pid=999)
        self.mod.bind(self.ctx)

    def read(self):
        if self.unreadable:
            raise ValueError("STATO.json unreadable")
        return copy.deepcopy(self.st)

    def update(self, fn):
        st = copy.deepcopy(self.st)
        fn(st)
        self.st = st
        return st

    def lister(self):
        i = self.calls
        self.calls += 1
        return copy.deepcopy(self.table_at(i))

    def killer(self, pid, created):
        self.kills.append(pid)
        self.kill_created = getattr(self, "kill_created", []) + [created]
        return self.kill_ok

    def ledger(self):
        try:
            return support.read_text(os.path.join(self.dir, "pulizia.log"))
        except OSError:
            return ""

    def two_phase(self, cmd, **args):
        first = self.mod.handle(cmd, dict(args))
        if not first.get("code"):
            return first, None
        return first, self.mod.handle(cmd, dict(args, code=first["code"]))

    def sample(self, n=3, gap=pulizia.SAMPLE_GAP_S):
        for _ in range(n):
            self.mod.tick(self.ctx)
            self.now += gap


def pids(res):
    return sorted(p["pid"] for p in res["planned"])


class CleanTask(unittest.TestCase):
    def test_clean_task_closes_session_tree_with_matching_identity(self):
        r = Rig(self, state({"T-1": task()}))
        first, done = r.two_phase("task", task="T-1")
        self.assertEqual(first["mode"], "confirm")
        self.assertEqual(pids(first), [2072])
        self.assertEqual(done["closed"], [2072])
        self.assertEqual(r.kills, [2072])
        self.assertIsNone(r.st["task"]["T-1"]["pid"])  # cleared through ctx.update_state (single writer)
        self.assertIn("CLOSE task T-1 pid=2072", r.ledger())

    def test_kill_is_bound_to_the_creation_time_seen_in_the_plan(self):
        # L3 window: between the confirmation and the kill the pid may be reused; the killer gets the planned creation
        # time and the default killer pins the pid by handle and re-proves it before taskkill (winproc.pinned_taskkill)
        r = Rig(self, state({"T-1": task()}))
        r.two_phase("task", task="T-1")
        self.assertEqual(r.kill_created, [T0])
        self.assertIs(pulizia.Module().killer, pulizia.pinned_taskkill)
        calls = []
        runner = lambda argv, **kw: calls.append(argv)
        self.assertFalse(pulizia.pinned_taskkill(2 ** 31 - 3, T0, runner=runner))  # not running: never taskkill
        self.assertFalse(pulizia.pinned_taskkill(os.getpid(), None, runner=runner))  # absent start: not proven
        self.assertEqual(calls, [])

    def test_clean_task_skips_process_not_started_by_task(self):
        extra = [P(3001, 7777, "testhost.exe", created=T0 + 60, cmdline='"%s\\bin\\testhost.dll"' % WT),
                 P(3002, 7777, "testhost.exe", created=T0 - 60, cmdline='"%s\\bin\\testhost.dll"' % WT),
                 P(3003, 7777, "testhost.exe", created=T0 + 60, cmdline='"%s0\\bin\\x.dll"' % WT),
                 P(3004, 7777, "testhost.exe", created=T0 + 60, cmdline='"C:\\other\\bin\\x.dll"'),
                 P(3005, 7777, "dotnet.exe", created=T0 + 60, cmdline='dotnet test "%s"' % WT),
                 P(3006, 7777, "testhost.exe", created=None, cmdline='"%s\\x.dll"' % WT)]
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table(extra=extra))
        first = r.mod.handle("task", {"task": "T-1", "dry_run": True})
        self.assertEqual(pids(first), [2072, 3001])  # before start, other worktree, protected dotnet, no time: skipped

    def test_test_host_planned_only_when_orphan(self):
        dll = '"%s\\bin\\testhost.dll"' % WT
        extra = [P(3001, 100, "testhost.exe", created=T0 + 60, cmdline=dll),            # parent explorer alive
                 P(3005, 100, "dotnet.exe", created=T0 + 50, cmdline='dotnet test "%s"' % WT),
                 P(3007, 3005, "vstest.console.exe", created=T0 + 55, cmdline=dll),      # parent dotnet alive
                 P(3012, 3021, "testhost.exe", created=T0 + 60, cmdline=dll),            # parent time unknown
                 P(3021, 100, "notepad.exe", created=None),
                 P(3010, 7777, "testhost.exe", created=T0 + 60, cmdline=dll),            # parent gone: orphan
                 P(3011, 3020, "vstest.console.exe", created=T0 + 60, cmdline=dll),      # parent pid reused later
                 P(3020, 100, "notepad.exe", created=T0 + 90)]
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table(extra=extra))
        self.assertEqual(pids(r.mod.handle("task", {"task": "T-1", "dry_run": True})), [2072, 3010, 3011])

    def test_test_host_with_live_parent_never_planned(self):
        extra = [P(3001, 100, "testhost.exe", created=T0 + 60, cmdline='"%s\\bin\\testhost.dll"' % WT)]
        r = Rig(self, state({"T-1": task(pid=None)}), table_at=lambda i: table(extra=extra))
        first, done = r.two_phase("task", task="T-1")
        self.assertEqual(first["planned"], [])
        self.assertEqual(r.kills, [])

    def test_protect_list_name_in_kill_tree_refused(self):
        orphan = P(3010, 7777, "testhost.exe", created=T0 + 60, cmdline='"%s\\bin\\t.dll"' % WT)
        for name in ("chrome.exe", "ollama.exe", "Ryzhuk.Assistant.Host.exe", "RYZHUK.ASSISTANT.HOST", "msedgewebview2.exe"):
            r = Rig(self, state({"T-1": task()}), table_at=lambda i, n=name: table(extra=[P(2090, 2080, n, created=T0 + 9)]))
            self.assertEqual(r.mod.handle("task", {"task": "T-1", "dry_run": True})["planned"], [], name)
            r.sample()
            self.assertEqual(r.mod.handle("windows", {"dry_run": True})["planned"], [], name)
            r = Rig(self, state({"T-1": task(pid=None)}),
                    table_at=lambda i, n=name: table(extra=[orphan, P(3030, 3010, n, created=T0 + 70)]))
            self.assertEqual(r.mod.handle("task", {"task": "T-1", "dry_run": True})["planned"], [], name)
        for name in ("node.exe", "git.exe", "python.exe", "dotnet.exe", "conhost.exe", "bash.exe", "powershell.exe"):
            r = Rig(self, state({"T-1": task()}), table_at=lambda i, n=name: table(extra=[P(2090, 2080, n, created=T0 + 9)]))
            self.assertEqual(pids(r.mod.handle("task", {"task": "T-1", "dry_run": True})), [2072], name)

    def test_test_hosts_skipped_when_worktree_shared_or_not_a_worktree(self):
        orphan = [P(3010, 7777, "testhost.exe", created=T0 + 60, cmdline='"%s\\bin\\t.dll"' % WT)]
        root = "C:\\Users\\o\\Ryzhuk Assistant"
        active = lambda wt: task(stato="lanciata", pid=None, worktree=wt)
        cases = [{"T-1": task(), "T-2": active(WT.upper() + "\\")},
                 {"T-1": task(), "T-2": active(WT.replace("\\", "/") + "/")},
                 {"T-1": task(), "T-2": active(root)},                 # active task works in the parent (repo root)
                 {"T-1": task(), "T-2": active(WT + "\\sub")},         # active task works in a child dir
                 {"T-1": task(), "T-2": active(7)},                    # unreadable worktree: assume shared
                 {"T-1": task(worktree=root)},                         # ended task recorded the repo root
                 {"T-1": task(worktree=root + "\\src")},
                 {"T-1": task(worktree=WT + "\\")}]
        for tasks in cases[:-1]:
            r = Rig(self, state(tasks), table_at=lambda i: table(extra=orphan))
            self.assertEqual(pids(r.mod.handle("task", {"task": "T-1", "dry_run": True})), [2072], tasks)
        r = Rig(self, state(cases[-1]), table_at=lambda i: table(extra=orphan))
        self.assertEqual(pids(r.mod.handle("task", {"task": "T-1", "dry_run": True})), [2072, 3010])

    def test_empty_or_missing_name_is_denied(self):
        for n in ("", None, "   "):
            self.assertTrue(pulizia.denied(n), repr(n))
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table(extra=[P(2090, 2080, None, created=T0 + 9)]))
        self.assertEqual(r.mod.handle("task", {"task": "T-1", "dry_run": True})["planned"], [])
        self.assertEqual(r.kills, [])

    def test_clean_task_refuses_pid_reuse_and_missing_identity(self):
        for rec in (task(inizio=T0 + 30), task(inizio=None), task(inizio="garbage")):
            r = Rig(self, state({"T-1": rec}))
            self.assertEqual(r.mod.handle("task", {"task": "T-1"})["planned"], [])

    def test_clean_task_refuses_not_ended_unknown_and_bad_ids(self):
        r = Rig(self, state({"T-1": task(stato="lanciata")}))
        self.assertEqual(r.mod.handle("task", {"task": "T-1"})["planned"], [])
        for bad in ("NOPE", "a\x00b", "x" * 5000, "../T-1", "T-1 ", "\u00fcber/..", 7, None):
            with self.assertRaises(CommandError):
                r.mod.handle("task", {"task": bad})

    def test_clean_task_protects_coordinator_self_and_active_task(self):
        cases = [table(extra=[P(4000, 2080, "claude.exe", created=T0 + 5)]),  # active task pid inside the tree
                 [P(100, 1, "explorer.exe", created=T0 - 500), P(2072, COORD, "cmd.exe"),
                  P(COORD, 100, "claude.exe", created=T0 - 400)],                  # coordinator is an ancestor
                 table(extra=[P(999, 2080, "python.exe", created=T0 + 5)])]        # this daemon is a descendant
        for t in cases:
            st = state({"T-1": task(), "T-2": task(stato="lanciata", pid=4000, inizio=T0 + 5)})
            r = Rig(self, st, table_at=lambda i, t=t: t)
            self.assertEqual(r.mod.handle("task", {"task": "T-1"})["planned"], [], t)

    def test_clean_task_protected_name_or_ambiguous_tree_refused(self):
        for extra in ([P(2090, 2080, "MsMpEng.exe", created=T0 + 9)],
                      [P(2090, 2080, "SecurityHealthService.exe", created=T0 + 9)],
                      [P(2090, 2080, "node.exe", created=T0 - 999)],
                      [P(2090, 2080, "node.exe", created=None)]):
            r = Rig(self, state({"T-1": task()}), table_at=lambda i, e=extra: table(extra=e))
            self.assertEqual(r.mod.handle("task", {"task": "T-1"})["planned"], [], extra)

    def test_clean_dry_run_closes_nothing(self):
        for armed, args in ((True, {"dry_run": True}), (False, {}), (False, {"code": "abc"})):
            r = Rig(self, state({"T-1": task()}), armed=armed)
            res = r.mod.handle("task", dict(args, task="T-1"))
            self.assertEqual(res["mode"], "dry-run")
            self.assertIsNone(res.get("code"))
            self.assertEqual(pids(res), [2072])
            self.assertEqual(r.kills, [])
            self.assertEqual(r.st["task"]["T-1"]["pid"], 2072)

    def test_production_defaults(self):
        m = pulizia.Module()
        self.assertEqual(m.code_ttl, 60)
        self.assertTrue(pulizia.taskkill_exe().lower().endswith("\\system32\\taskkill.exe"))
        self.assertEqual(pulizia.SAMPLE_GAP_S, 25.0)
        self.assertEqual(pulizia.CPU_DELTA_MAX_S, 1.0)
        with self.assertRaises(CommandError):  # unbound (no daemon context): fails closed
            m.handle("task", {"task": "T-1"})


class TwoPhase(unittest.TestCase):
    def test_clean_requires_second_phase_code(self):
        r = Rig(self, state({"T-1": task()}))
        first = r.mod.handle("task", {"task": "T-1"})
        self.assertEqual(first["mode"], "confirm")
        self.assertRegex(first["code"], r"\A[A-Za-z0-9_-]{8,}\Z")
        self.assertEqual(r.kills, [])
        self.assertEqual(r.ledger(), "")
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-1", "code": "wrong-code"})
        with self.assertRaises(CommandError):  # a wrong attempt burns the pending code
            r.mod.handle("task", {"task": "T-1", "code": first["code"]})
        self.assertEqual(r.kills, [])
        again = r.mod.handle("task", {"task": "T-1"})
        self.assertEqual(r.mod.handle("task", {"task": "T-1", "code": again["code"]})["closed"], [2072])
        with self.assertRaises(CommandError):  # single use
            r.mod.handle("task", {"task": "T-1", "code": again["code"]})
        self.assertEqual(r.kills, [2072])

    def test_clean_code_expires(self):
        r = Rig(self, state({"T-1": task()}))
        first = r.mod.handle("task", {"task": "T-1"})
        r.now += r.mod.code_ttl + 0.001
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-1", "code": first["code"]})
        self.assertEqual(r.kills, [])

    def test_code_bound_to_target_and_plan(self):
        r = Rig(self, state({"T-1": task(), "T-3": task(pid=2080, inizio=T0 + 1)}))
        first = r.mod.handle("task", {"task": "T-1"})
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-3", "code": first["code"]})
        with self.assertRaises(CommandError):
            r.mod.handle("windows", {"code": r.mod.handle("task", {"task": "T-1"})["code"]})
        r2 = Rig(self, state({"T-1": task()}), table_at=lambda i: table(
            extra=[P(3001, 7777, "testhost.exe", created=T0 + 60, cmdline=WT)] if i else []))
        first = r2.mod.handle("task", {"task": "T-1"})
        with self.assertRaises(CommandError):  # the plan grew after the preview: refused, nothing closed
            r2.mod.handle("task", {"task": "T-1", "code": first["code"]})
        self.assertEqual(r.kills + r2.kills, [])

    def test_concurrent_confirms_execute_once(self):
        r = Rig(self, state({"T-1": task()}))
        code = r.mod.handle("task", {"task": "T-1"})["code"]
        gate, errors = threading.Barrier(2), []

        def go():
            gate.wait()
            try:
                r.mod.handle("task", {"task": "T-1", "code": code})
            except CommandError as e:
                errors.append(e)
        ts = [threading.Thread(target=go) for _ in range(2)]
        for t in ts:
            t.start()
        for t in ts:
            t.join(10)
        self.assertEqual((r.kills, len(errors)), ([2072], 1))


class AuditAndFailure(unittest.TestCase):
    def test_audit_failure_refuses_kill(self):
        r = Rig(self, state({"T-1": task()}))
        os.makedirs(os.path.join(r.dir, "pulizia.log"))  # a directory: the audit write fails
        first = r.mod.handle("task", {"task": "T-1"})
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-1", "code": first["code"]})
        self.assertEqual(r.kills, [])

    def test_killer_failure_keeps_pid_and_records(self):
        r = Rig(self, state({"T-1": task()}))
        r.kill_ok = False
        _, done = r.two_phase("task", task="T-1")
        self.assertEqual(done["closed"], [])
        self.assertEqual(r.st["task"]["T-1"]["pid"], 2072)
        self.assertIn("FAILED task T-1 pid=2072", r.ledger())

    def test_recheck_before_kill_pid_reused(self):
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table() if i < 2 else
                [P(100, 1, "explorer.exe", created=T0 - 500), P(2072, 100, "cmd.exe", created=T0 + 99)])
        _, done = r.two_phase("task", task="T-1")
        self.assertEqual((done["closed"], r.kills), ([], []))

    def test_ledger_has_no_secrets_and_no_control_chars(self):
        extra = [P(3001, 7777, "testhost.exe", created=T0 + 60, cmdline="%s --token %s\x00\r\n" % (WT, SECRET))]
        r = Rig(self, state({"T-1": task(note=SECRET)}), table_at=lambda i: table(extra=extra))
        r.two_phase("task", task="T-1")
        text = r.ledger()
        self.assertIn("pid=3001", text)
        self.assertNotIn(SECRET, text)
        self.assertNotIn("\x00", text)

    def test_lists_unreadable_fail_closed(self):
        r = Rig(self, state({"T-1": task()}))
        bad = support.tempdir(self)
        with open(os.path.join(bad, "catalog.json"), "wb") as f:
            f.write(b"\xef\xbb\xbf{not json")
        r.mod.lists_dir = bad
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-1"})

    def test_lists_match_ram_guard(self):
        here = os.path.join(support.RZ_DIR, "..", "ram-guard")
        with open(os.path.join(here, "catalog.json"), encoding="utf-8-sig") as f:
            cat = json.load(f)
        with open(os.path.join(here, "ram-guard.recommended.json"), encoding="utf-8-sig") as f:
            rec = json.load(f)
        protect = {n.lower() for n in rec["protect"]}
        want = {e["name"].lower() for e in cat["entries"] if e["category"] == "orphan_only"} - protect
        lists = pulizia.load_lists(here)
        self.assertEqual(lists["test_hosts"], want)
        self.assertEqual(lists["protect"], protect)
        ps = support.read_text(os.path.join(here, "DenyList.ps1"))
        block = re.search(r"\$script:DenyNames = @\((.*?)\n\)", ps, re.S).group(1)
        deny = {n.lower() for n in re.findall(r"'([^']+)'", block)}
        self.assertTrue(deny <= pulizia.DENY_NAMES, deny - pulizia.DENY_NAMES)


class CleanWindows(unittest.TestCase):
    def test_idle_window_closes_after_samples(self):
        r = Rig(self, state({"T-1": task(), "T-2": task(stato="chiusa", pid=5000, inizio=T0)}),
                table_at=lambda i: table(extra=[P(5000, 100, "claude.exe")]))
        r.sample()
        first, done = r.two_phase("windows")
        self.assertEqual(pids(first), [2072, 5000])
        self.assertEqual(sorted(done["closed"]), [2072, 5000])

    def test_not_enough_samples_closes_nothing(self):
        r = Rig(self, state({"T-1": task()}))
        r.sample(n=1)
        self.assertEqual(r.mod.handle("windows", {})["planned"], [])

    def test_busy_or_unknown_cpu_kept(self):
        for tab in (lambda i: table(cpu=float(i)),                                   # delta 1 s = busy
                    lambda i: table(extra=[P(2095, 2080, "node.exe", created=T0 + 9)] if i == 1 else []),
                    lambda i: [dict(p, cpu=None) for p in table()],
                    lambda i: [dict(p, cpu=float("nan")) for p in table()]):
            r = Rig(self, state({"T-1": task()}), table_at=tab)
            r.sample()
            self.assertEqual(r.mod.handle("windows", {})["planned"], [])

    def test_delta_just_under_one_second_closes(self):
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table(cpu=0.99 * i))
        r.sample(n=2)
        self.assertEqual(pids(r.mod.handle("windows", {"dry_run": True})), [2072])

    def test_window_guards(self):
        cases = [(state({"T-1": task(stato="fallita")}), table()),
                 (state({"T-1": task(sessione="c0ec0023-x")}), table()),
                 (state({"T-1": task(), "T-9": task(stato="chiusa")}), table()),           # duplicate pid
                 (state({"T-1": task()}), [dict(p, name="powershell.exe") if p["pid"] == 2072 else p
                                           for p in table()]),
                 (state({"T-1": task()}), table(extra=[P(2099, 2080, "x.exe", created=T0 + 9,
                                                         cmdline='claude remote-control "coordinatore"')]))]
        for st, tab in cases:
            r = Rig(self, st, table_at=lambda i, t=tab: t)
            r.sample()
            self.assertEqual(r.mod.handle("windows", {})["planned"], [], st)

    def test_coordinator_unproven_refuses_apply(self):
        for coord in ({"pid": None}, {"pid": COORD}, {"pid": COORD, "pid_inizio": T0}, {"pid": 31337,
                                                                                       "pid_inizio": T0}):
            st = state({"T-1": task()})
            st["coordinatore"] = coord
            r = Rig(self, st)
            r.sample()
            with self.assertRaises(CommandError):
                r.mod.handle("windows", {})
            self.assertTrue(r.mod.handle("windows", {"dry_run": True})["warnings"])
            self.assertEqual(r.kills, [])

    def test_clean_windows_fail_closed_on_unreadable_state(self):
        r = Rig(self, state({"T-1": task()}))
        r.sample()
        code = r.mod.handle("windows", {})["code"]
        r.unreadable = True
        for args in ({}, {"dry_run": True}, {"code": code}):
            with self.assertRaises(CommandError):
                r.mod.handle("windows", args)
        r.mod.tick(r.ctx)  # tick never raises on a bad state
        self.assertEqual(r.kills, [])

    def test_process_list_unreadable_fail_closed(self):
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: None)
        r.sample()
        with self.assertRaises(CommandError):
            r.mod.handle("windows", {})
        with self.assertRaises(CommandError):
            r.mod.handle("task", {"task": "T-1"})

    def test_busy_at_kill_time_skipped(self):
        r = Rig(self, state({"T-1": task()}), table_at=lambda i: table(cpu=0.0 if i < 5 else 5.0))
        r.sample()
        _, done = r.two_phase("windows")
        self.assertEqual((done["closed"], r.kills), ([], []))

    def test_non_ascii_bom_long_cmdline_ok(self):
        long_cmd = "\ufeff\u00e0\u4e2d " + "x" * 100000 + "\r\n"
        r = Rig(self, state({"T-1": task(note="\u00e0" * 5000)}),
                table_at=lambda i: [dict(p, cmdline=long_cmd) for p in table()])
        r.sample()
        self.assertEqual(pids(r.mod.handle("windows", {"dry_run": True})), [2072])


class NoConsoleWindow(unittest.TestCase):
    """rz serve runs detached: a console child without CREATE_NO_WINDOW flashes a terminal window."""

    def test_child_processes_get_no_window_flag(self):
        seen = []

        def runner(argv, **kw):
            seen.append(kw.get("creationflags"))
            return SimpleNamespace(returncode=0, stdout="[]")

        pulizia.list_processes(runner=runner)
        pulizia.taskkill(4321, runner=runner)
        flag = getattr(pulizia.subprocess, "CREATE_NO_WINDOW", 0)
        self.assertEqual(seen, [flag, flag])


if __name__ == "__main__":
    unittest.main()
