"""liveness module: heartbeat rule, dead sessions, rz heartbeat file, doctor checks, external watchdog decision.
Fakes only: no process is killed; EndToEnd starts only its own temp daemon and runs read-only `schtasks /query`."""
import copy
import json
import os
import subprocess
import time
import unittest
from datetime import datetime, timezone
from types import SimpleNamespace

import support
import config
import daemon
from modules import liveness
from modules.base import Context

NOW = 1792400000.0


def iso(epoch):
    return datetime.fromtimestamp(epoch, timezone.utc).isoformat()


def state(beat, tasks=None):
    return {"versione": 1, "coordinatore": {"pid": 26952, "battito": beat}, "task": tasks or {}}


class Rig:
    def __init__(self, test, st, alive=(), tasks_present=("RyzhukRzWatchdog",)):
        self.st, self.now, self.queries = st, NOW, []
        self.dir = support.tempdir(test)
        self.bad = False
        cfg = SimpleNamespace(data_dir=self.dir, state_file=os.path.join(self.dir, "STATO.json"), dry_run=True)
        self.ctx = Context(config=cfg, read_state=self.read, update_state=None, dry_run=True)
        self.present = set(tasks_present)
        self.mod = liveness.Module(clock=lambda: self.now, pid_alive=lambda pid: pid in alive, schtasks=self.schtasks)
        self.mod.bind(self.ctx)

    def read(self):
        if self.bad:
            raise ValueError("unreadable")
        return copy.deepcopy(self.st)

    def schtasks(self, name):
        self.queries.append(name)
        return name in self.present

    def kinds(self):
        return [e.kind for e in self.mod.tick(self.ctx)]


class Heartbeat(unittest.TestCase):
    def test_liveness_alerts_when_heartbeat_old_and_idle(self):
        r = Rig(self, state(iso(NOW - 181), {"A": {"stato": "chiusa"}, "B": {"stato": "in_coda"}}))
        evs = r.mod.tick(r.ctx)
        self.assertEqual([e.kind for e in evs], ["heartbeat_old"])
        self.assertEqual(evs[0].module, "liveness")
        self.assertEqual(evs[0].data["age_s"], 181)
        self.assertEqual(r.kinds(), [])  # once per heartbeat value
        r.st["coordinatore"]["battito"] = NOW - 200  # epoch form, new value: alerts again
        self.assertEqual(r.kinds(), ["heartbeat_old"])

    def test_liveness_silent_when_task_active(self):
        for stato in ("lanciata", "implementata", "in_review", "gate"):
            r = Rig(self, state(iso(NOW - 3600), {"A": {"stato": stato, "pid": 4242}}), alive=(4242,))
            self.assertEqual(r.kinds(), [], stato)

    def test_liveness_silent_at_boundary_and_without_heartbeat(self):
        for beat in (iso(NOW - 180), iso(NOW - 10), None, NOW - 180):
            self.assertEqual(Rig(self, state(beat)).kinds(), [], beat)

    def test_unreadable_heartbeat_and_state_alert_once(self):
        for beat in ("garbage", "2026-13-99", float("nan"), True, "\x00" * 10, "9" * 5000):
            self.assertEqual(Rig(self, state(beat)).kinds(), ["heartbeat_unreadable"], beat)
        r = Rig(self, state(None))
        r.bad = True
        self.assertEqual(r.kinds(), ["state_unreadable"])
        self.assertEqual(r.kinds(), [])

    def test_dead_session_reported_once(self):
        r = Rig(self, state(iso(NOW), {"A": {"stato": "lanciata", "pid": 4242}, "B": {"stato": "gate", "pid": 7}}),
                alive=(7,))
        evs = r.mod.tick(r.ctx)
        self.assertEqual([(e.kind, e.task) for e in evs], [("session_dead", "A")])
        self.assertEqual(r.kinds(), [])

    def test_session_dead_when_pid_reused_by_another_process(self):
        tasks = {"A": {"stato": "lanciata", "pid": 4242, "pid_inizio": iso(NOW - 600)},
                 "B": {"stato": "gate", "pid": 7, "pid_inizio": NOW - 900},
                 "C": {"stato": "in_review", "pid": 9, "pid_inizio": NOW - 50}}
        r = Rig(self, state(iso(NOW), tasks), alive=(4242, 7, 9))
        starts = {4242: NOW - 5, 7: NOW - 900.5}  # 4242 alive but younger than the task: reused; 9 unreadable
        r.mod.start_time = starts.get
        evs = r.mod.tick(r.ctx)
        self.assertEqual([(e.kind, e.task, e.data.get("why")) for e in evs],
                         [("session_dead", "A", "pid_reused"), ("identity_unproven", "C", "identity_unproven")])
        self.assertEqual(r.kinds(), [])

    def test_tick_writes_daemon_heartbeat(self):
        r = Rig(self, state(None))
        r.mod.tick(r.ctx)
        hb = support.read_json(os.path.join(r.dir, "rz.heartbeat"))
        self.assertEqual((hb["ts"], hb["pid"]), (NOW, os.getpid()))


class Doctor(unittest.TestCase):
    def test_doctor_flags_empty_lock_file(self):
        r = Rig(self, state(None))
        open(os.path.join(r.dir, "ryzhuk-close-task.lock"), "wb").close()
        checks = r.mod.doctor_checks()
        self.assertTrue(any(c.startswith("lock: FAIL empty lock file ryzhuk-close-task.lock") for c in checks), checks)
        self.assertFalse(r.mod.handle("doctor", {})["ok"])

    def test_doctor_flags_stale_lock_and_passes_fresh(self):
        r = Rig(self, state(None))
        p = os.path.join(r.dir, "STATO.json.lock")
        with open(p, "w", encoding="utf-8") as f:
            f.write("1234")
        os.utime(p, (NOW - 100, NOW - 100))
        self.assertTrue(r.mod.handle("doctor", {})["ok"])
        os.utime(p, (NOW - liveness.LOCK_STALE_S - 1, NOW - liveness.LOCK_STALE_S - 1))
        res = r.mod.handle("doctor", {})
        self.assertFalse(res["ok"])
        self.assertTrue(any("stale lock STATO.json.lock" in c for c in res["checks"]))

    def test_doctor_reports_missing_scheduled_task(self):
        r = Rig(self, state(None), tasks_present=())
        checks = r.mod.doctor_checks()
        self.assertIn("schedule: WARN scheduled task missing: RyzhukRzWatchdog", checks)
        self.assertEqual(r.queries, ["RyzhukRzWatchdog"])

        def broken(name):
            raise OSError("no schtasks")
        r.mod.schtasks = broken
        self.assertTrue(any(c.startswith("schedule: FAIL") for c in r.mod.doctor_checks()))

    def test_production_defaults(self):
        m = liveness.Module()
        self.assertEqual((liveness.HEARTBEAT_MAX_S, liveness.LOCK_STALE_S), (180, 600))
        self.assertEqual(m.expected_tasks, ("RyzhukRzWatchdog",))
        self.assertTrue(liveness.schtasks_exe().lower().endswith("\\system32\\schtasks.exe"))
        calls = []
        ok = liveness.query_task("RyzhukRzWatchdog", runner=lambda cmd, **kw: calls.append(cmd) or
                                 subprocess.CompletedProcess(cmd, 1))
        self.assertFalse(ok)
        self.assertEqual(calls[0][1:], ["/query", "/tn", "RyzhukRzWatchdog"])
        with self.assertRaises(ValueError):
            liveness.query_task("bad name; del", runner=lambda *a, **k: None)

    def test_daemon_doctor_includes_module_checks(self):
        d = support.tempdir(self)
        cfg = config.Config(data_dir=d, port=40001, state_file=os.path.join(d, "STATO.json"))
        support.write_json(cfg.state_file, state(None))
        open(os.path.join(d, "x.lock"), "wb").close()
        m = liveness.Module(schtasks=lambda n: True)
        dmn = daemon.Daemon(cfg, [m])
        res = dmn.dispatch("doctor", {})
        self.assertFalse(res["ok"])
        self.assertTrue(any("empty lock file x.lock" in c for c in res["checks"]), res["checks"])


class EndToEnd(unittest.TestCase):
    """Production path: the real daemon loads both modules (dry_run = true); only read-only OS queries run."""

    def test_daemon_cli_doctor_and_clean_dry_run(self):
        d = support.tempdir(self)
        port = support.free_port()
        data = os.path.join(d, "data")
        os.makedirs(data)
        cfg = os.path.join(d, "rz.toml")
        with open(cfg, "w", encoding="utf-8", newline="\n") as f:
            f.write('data_dir = %s\nport = %d\nmodules = ["pulizia", "liveness"]\ndry_run = true\ntick_seconds = 0.5\n'
                    % (json.dumps(data), port))
        support.write_json(os.path.join(data, "STATO.json"), state(None, {"T-1": {"stato": "unita", "pid": None}}))
        env = support.env_for(cfg, data, port)
        down = support.run_rz(["clean", "task", "T-1"], env)
        self.assertEqual((down.returncode, down.stderr.strip()), (2, "rz: rz daemon not running"))
        self.assertEqual(support.run_rz(["clean", "task"], env).returncode, 2)
        support.start_daemon(self, env, data)
        doc = support.run_rz(["doctor"], env)
        # the schedule line depends on the real scheduler (absent once RyzhukRzWatchdog is registered); covered with a fake above
        self.assertIn("state: ok", doc.stdout)
        res = support.run_rz(["clean", "task", "T-1"], env, timeout=90)
        self.assertEqual(res.returncode, 0, res.stderr)
        self.assertIn("clean.task T-1: dry-run", res.stdout)
        self.assertIn("module not armed", res.stdout)
        self.assertNotIn("--code", res.stdout)
        miss = support.run_rz(["clean", "task", "NOPE", "--dry-run"], env, timeout=90)
        self.assertEqual(miss.returncode, 1)
        deadline = time.time() + 15
        while not os.path.exists(os.path.join(data, "rz.heartbeat")) and time.time() < deadline:
            time.sleep(0.1)
        self.assertTrue(os.path.exists(os.path.join(data, "rz.heartbeat")))


class Watchdog(unittest.TestCase):
    def run_once(self, d, alive, now=NOW, started=True):
        calls = []
        out = liveness.watchdog_once(lambda: alive, lambda: calls.append(1) or started,
                                     os.path.join(d, "watchdog.json"), now)
        return out, len(calls)

    def test_watchdog_restarts_only_when_unresponsive_and_limits(self):
        d = support.tempdir(self)
        self.assertEqual(self.run_once(d, True), ("ok", 0))
        for i in range(3):
            self.assertEqual(self.run_once(d, False, NOW + i), ("restarted", 1))
        self.assertEqual(self.run_once(d, False, NOW + 10), ("limited", 0))
        self.assertEqual(self.run_once(d, False, NOW + 3601), ("restarted", 1))
        self.assertEqual(self.run_once(d, False, NOW + 3700, started=False), ("failed", 1))

    def test_watchdog_corrupt_history_does_not_loop(self):
        d = support.tempdir(self)
        with open(os.path.join(d, "watchdog.json"), "wb") as f:
            f.write(b"\xef\xbb\xbf\x00not json" + b"x" * 100000)
        self.assertEqual(self.run_once(d, False), ("limited", 0))

    def test_watchdog_history_is_json_list(self):
        d = support.tempdir(self)
        self.run_once(d, False)
        self.assertEqual(support.read_json(os.path.join(d, "watchdog.json")), [NOW])


if __name__ == "__main__":
    unittest.main()
