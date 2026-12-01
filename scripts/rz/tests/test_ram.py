"""Tests of the ram module (process v2 stage 4). Simulated facts only: no real process is ever listed or closed."""
import json
import os
import re
import unittest
import unittest.mock
from datetime import datetime, timedelta, timezone

import support
import config
import state
from modules import ram

ME = "HOST\\owner"
T0 = datetime(2026, 10, 23, 10, 0, tzinfo=timezone.utc)
RG_DIR = os.path.join(os.path.dirname(support.RZ_DIR), "ram-guard")


def at(minutes):
    return (T0 + timedelta(minutes=minutes)).isoformat()


def fact(pid, name, start_min, ppid=4000, **kw):
    f = {"pid": pid, "ppid": ppid, "name": name, "path": "C:\\Apps\\%s.exe" % name, "start": at(start_min),
         "session": 1, "owner": ME, "window": False, "service": False, "listening": False, "foreground": False,
         "audio": False, "recent_input": False, "in_gate_tree": False, "cmdline": None, "cpu60s": None}
    f.update(kw)
    return f


class FakeOS:
    """Scripted OS: free RAM per call, process snapshots per call, kills recorded (never performed)."""

    def __init__(self, frees, snapshots, clock=(0, 30)):
        self.frees, self.snapshots, self.clock = list(frees), list(snapshots), list(clock)
        self.killed = []

    def free_mb(self):
        return self.frees.pop(0) if len(self.frees) > 1 else self.frees[0]

    def processes(self, since=None):
        return self.snapshots.pop(0) if len(self.snapshots) > 1 else self.snapshots[0]

    def now(self):
        m = self.clock.pop(0) if len(self.clock) > 1 else self.clock[0]
        return T0 + timedelta(minutes=m)

    def current_user(self):
        return ME

    def self_pids(self):
        return {9}

    def kill(self, pid, start):
        self.killed.append((pid, start))
        return True


BASE = [fact(4000, "explorer", -500, ppid=4), fact(1000, "claude", -10, ppid=4000)]
GUARD = {"protect": ["dotnet", "claude"], "kill_list": [{"name": "NitroSense", "min_age_min": 10, "condition": "no_window"}]}


class RamTests(unittest.TestCase):
    def setUp(self):
        self.dir = support.tempdir(self)
        self.store = state.StateStore(os.path.join(self.dir, "STATO.json"))
        st = state.new_state()
        st["task"]["T1"] = {"stato": "lanciata", "pid": 1000, "pid_inizio": at(-10)}
        st["task"]["T2"] = {"stato": "in_coda"}
        self.store.write(st)
        self.catalog = os.path.join(self.dir, "catalog.json")
        support.write_json(self.catalog, {"version": 1, "entries": [
            {"name": "testhost", "category": "orphan_only", "reason": "left behind"}]})
        self.guard = os.path.join(self.dir, "ram-guard.json")
        support.write_json(self.guard, GUARD)

    def ram(self, osapi, dry_run=False, tolerance=300, armed=True, log=None):
        return ram.Ram(self.store, osapi, lambda: ram.load_lists(self.catalog, self.guard), dry_run=dry_run,
                       armed=armed, tolerance_mb=tolerance, log=log)

    def run_task(self, after, frees=(5000, 4900), dry_run=False, tolerance=300, arg_dry=False, armed=True, **kw):
        osapi = FakeOS(frees, [BASE, BASE + after])
        r = self.ram(osapi, dry_run, tolerance, armed)
        b = r.baseline_start("T1")
        return osapi, b, r.release("T1", dry_run=arg_dry, paused=False, **kw)

    def set_task(self, **fields):
        self.store.update(lambda st: st["task"]["T1"].update(fields))

    def test_baseline_saved_in_state(self):
        osapi = FakeOS([5000], [BASE])
        b = self.ram(osapi).baseline_start("T1")
        self.assertEqual(b["free_mb"], 5000)
        self.assertEqual({p["pid"] for p in b["procs"]}, {4000, 1000})
        self.assertEqual(self.store.read()["task"]["T1"]["ram_baseline"]["free_mb"], 5000)

    def test_release_closes_process_started_after_baseline(self):
        osapi, _, res = self.run_task([fact(2000, "testhost", 5, ppid=1000)])
        self.assertEqual(osapi.killed, [(2000, at(5))])
        self.assertEqual([c["pid"] for c in res["closed"]], [2000])
        self.assertEqual(self.store.read()["task"]["T1"]["ram_release"]["closed"][0]["pid"], 2000)

    def test_release_never_closes_protected_process(self):
        after = [fact(2001, "dotnet", 5, ppid=1000), fact(2002, "svchost", 5, ppid=1000),
                 fact(2003, "cmd", 5, ppid=1000, window=True), fact(2004, "srv", 5, ppid=1000, listening=True),
                 fact(2005, "noowner", 5, ppid=1000, owner=None), fact(2006, "x", 5, ppid=1000, session=0),
                 fact(2007, "y", 5, ppid=1000, service=True), fact(2008, "z", 5, ppid=1000, path="C:\\a\\other.exe"),
                 fact(2009, "w", 5, ppid=1000, foreground=True), fact(2010, "bad*name", 5, ppid=1000),
                 fact(2011, "o", 5, ppid=1000, owner="HOST\\someone"), fact(2012, "SecurityHealthX", 5, ppid=1000),
                 fact(2013, "u", 5, ppid=1000, window=None), fact(2014, "EXPLOR~1", 5, ppid=1000)]
        osapi, _, res = self.run_task(after)
        self.assertEqual(osapi.killed, [])
        self.assertEqual(res["closed"], [])
        self.assertEqual({x["pid"]: x["reason"] for x in res["left"]}, {
            2001: "protected:owner_protect_list", 2002: "protected:deny_list", 2003: "protected:shell_with_window",
            2004: "protected:listening", 2005: "protected:fact_invalid:owner", 2006: "protected:session_0",
            2007: "protected:service", 2008: "protected:path_name_mismatch", 2009: "protected:foreground",
            2010: "protected:fact_invalid:name", 2011: "protected:other_user", 2012: "protected:deny_list",
            2013: "protected:fact_invalid:window", 2014: "protected:short_name"})

    def test_lower_free_ram_from_unrelated_process_is_reported_not_fixed(self):
        osapi, _, res = self.run_task([fact(3000, "SomeApp", 5, ppid=4000)], frees=(5000, 3000))
        self.assertEqual(osapi.killed, [])
        self.assertEqual(res["closed"], [])
        self.assertEqual(res["delta_mb"], -2000)
        self.assertFalse(res["within_tolerance"])
        self.assertEqual(res["left"][0]["reason"], "not_task_not_closable")

    def test_baseline_process_never_closed_even_if_closable(self):
        osapi = FakeOS([5000], [BASE + [fact(1500, "NitroSense", -60)]])
        r = self.ram(osapi)
        r.baseline_start("T1")
        self.assertEqual(r.release("T1", dry_run=False, paused=False)["closed"], [])
        self.assertEqual(osapi.killed, [])

    def test_closable_list_process_started_after_baseline_is_closed(self):
        osapi, _, res = self.run_task([fact(2100, "NitroSense", -10 + 0, ppid=4000)], arg_dry=False)
        self.assertEqual(osapi.killed, [])  # started before the baseline ts: not new
        osapi = FakeOS([5000], [BASE, BASE + [fact(2101, "NitroSense", 5, ppid=4000)]], clock=(0, 30))
        r = self.ram(osapi)
        r.baseline_start("T1")
        self.assertEqual([c["reason"] for c in r.release("T1", dry_run=False, paused=False)["closed"]], ["kill_list"])

    def test_pid_reuse_is_not_task_owned(self):
        # pid 1000 reused by a process started after the baseline: its children are not the task's
        after = [fact(1000, "claude", 3, ppid=4000), fact(2200, "testhost", 5, ppid=1000)]
        osapi = FakeOS([5000], [BASE, [BASE[0]] + after])
        r = self.ram(osapi)
        r.baseline_start("T1")
        res = r.release("T1", dry_run=False, paused=False)
        self.assertEqual(osapi.killed, [])
        self.assertIn("not_task_not_closable", {x["reason"] for x in res["left"]})
        # the task's child 1500 died and its pid went to a younger process: testhost (started before it) is an
        # orphan, not a descendant of the task through the new 1500
        after = [fact(1500, "helper", 8, ppid=1000), fact(2201, "testhost", 5, ppid=1500)]
        osapi, _, res = self.run_task(after)
        self.assertEqual(osapi.killed, [(1500, at(8))])
        self.assertEqual(res["left"], [{"pid": 2201, "name": "testhost", "reason": "not_task_not_closable"}])

    def test_within_tolerance_true_below_threshold(self):
        for after, want in ((4800, True), (4700, True), (4699, False), (5200, True)):
            _, _, res = self.run_task([], frees=(5000, after))
            self.assertEqual(res["within_tolerance"], want, after)
        _, _, res = self.run_task([], frees=(5000, 4500), tolerance=600)
        self.assertTrue(res["within_tolerance"])

    def test_dry_run_closes_nothing(self):
        for cfg_dry, arg_dry, armed in ((True, False, True), (False, True, True), (True, True, True),
                                        (False, False, False)):
            osapi, _, res = self.run_task([fact(2000, "testhost", 5, ppid=1000)], dry_run=cfg_dry, arg_dry=arg_dry,
                                          armed=armed)
            self.assertEqual(osapi.killed, [])
            self.assertEqual(res["closed"], [])
            self.assertEqual([c["pid"] for c in res["would_close"]], [2000])
            self.assertTrue(res["dry_run"])
        # the API default is dry, even fully armed and not paused
        osapi = FakeOS([5000], [BASE, BASE + [fact(2000, "testhost", 5, ppid=1000)]])
        r = self.ram(osapi)
        r.baseline_start("T1")
        self.assertTrue(r.release("T1")["dry_run"])
        self.assertEqual(osapi.killed, [])

    def test_armed_release_refused_while_paused(self):
        osapi = FakeOS([5000], [BASE, BASE + [fact(2000, "testhost", 5, ppid=1000)]])
        r = self.ram(osapi)
        r.baseline_start("T1")
        for paused in (True, None, "no"):
            with self.assertRaises(ram.RamError):
                r.release("T1", dry_run=False, paused=paused)
        self.assertTrue(r.release("T1", dry_run=True, paused=True)["dry_run"])  # a dry run while paused is fine
        self.assertEqual(osapi.killed, [])

    def test_absent_or_true_bool_facts_protect(self):
        lists = ram.load_lists(self.catalog, self.guard)
        for k in ("window", "service", "listening", "foreground", "audio", "recent_input", "in_gate_tree"):
            f = fact(2600, "helper", 5)
            del f[k]
            self.assertEqual(ram.protection(f, lists, ME, set(), 25), "fact_invalid:" + k)
            self.assertEqual(ram.protection(dict(fact(2600, "helper", 5), **{k: None}), lists, ME, set(), 25),
                             "fact_invalid:" + k)
        for k in ("service", "foreground", "audio", "recent_input", "in_gate_tree"):
            self.assertEqual(ram.protection(dict(fact(2600, "helper", 5), **{k: True}), lists, ME, set(), 25), k)
        # parity: every bool fact of Protect.ps1 (ParentAlive is derived from the snapshot) is required here
        prot = support.read_text(os.path.join(RG_DIR, "Protect.ps1"))
        ps = re.findall(r"'([^']+)'", re.search(r"\$script:FactBoolFields = @\(([^)]*)\)", prot).group(1))
        names = {"HasVisibleWindow": "window", "InForeground": "foreground", "RecentInput": "recent_input",
                 "HasAudio": "audio", "IsService": "service", "Listening": "listening", "InGateTree": "in_gate_tree"}
        self.assertEqual(set(ps) - {"ParentAlive"}, set(names))
        self.assertEqual({names[n] for n in names}, set(ram.REQUIRED_BOOLS))

    def test_ancestors_of_foreground_listening_audio_are_protected(self):
        after = [fact(2700, "h1", 5, ppid=1000), fact(2701, "srv", 6, ppid=2700, listening=True),
                 fact(2702, "h2", 5, ppid=1000), fact(2703, "ui", 6, ppid=2702, foreground=True),
                 fact(2704, "h3", 5, ppid=1000), fact(2705, "snd", 6, ppid=2704, audio=True),
                 fact(2706, "h4", 5, ppid=1000)]
        osapi, _, res = self.run_task(after)
        self.assertEqual(osapi.killed, [(2706, at(5))])
        left = {x["pid"]: x["reason"] for x in res["left"]}
        self.assertEqual((left[2700], left[2702], left[2704]), ("protected:ancestor_of_listening",
                         "protected:ancestor_of_foreground", "protected:ancestor_of_audio"))

    def test_guard_config_default_path_like_config_ps1(self):
        self.assertEqual(ram.guard_config_path({"LOCALAPPDATA": "C:\\L"}),
                         os.path.join("C:\\L", "RyzhukRamGuard", "ram-guard.json"))
        self.assertEqual(ram.guard_config_path({"LOCALAPPDATA": "C:\\L", "RYZHUK_RAMGUARD_DATA": "D:\\t"}),
                         os.path.join("D:\\t", "ram-guard.json"))
        for env in ({}, {"RYZHUK_RAMGUARD_DATA": "rel\\dir"}):
            with self.assertRaises(ram.RamError):
                ram.guard_config_path(env)

    def test_armed_release_refuses_unreadable_guard_config(self):
        osapi = FakeOS([5000], [BASE, BASE + [fact(2000, "testhost", 5, ppid=1000)]])
        r = self.ram(osapi)
        r.baseline_start("T1")
        with open(self.guard, "wb") as f:
            f.write(b"{broken")
        with self.assertRaises(ram.RamError):
            r.release("T1", dry_run=False, paused=False)
        self.assertEqual(osapi.killed, [])

    def test_task_pid_start_must_match(self):
        child = [fact(2000, "testhost", 5, ppid=1000)]
        for fields, owned in (({"pid_inizio": None}, False), ({"pid_inizio": at(-5)}, False),
                              ({"pid_inizio": "garbage"}, False),
                              ({"pid_inizio": (T0 + timedelta(minutes=-10, seconds=0.5)).isoformat()}, True)):
            self.set_task(**fields)
            osapi, _, res = self.run_task(child)
            self.assertEqual(bool(osapi.killed), owned, fields)
        # the task pid changed after the baseline: the recorded pid no longer identifies the task
        self.set_task(pid_inizio=at(-10))
        osapi = FakeOS([5000], [BASE, BASE + child])
        r = self.ram(osapi)
        r.baseline_start("T1")
        self.set_task(pid=1001)
        r.release("T1", dry_run=False, paused=False)
        self.assertEqual(osapi.killed, [])

    def test_release_logged_and_history_kept_without_cmdline(self):
        import logging
        log = logging.getLogger("rz.test_ram")
        with self.assertLogs(log, "INFO") as cm:
            osapi = FakeOS([5000], [BASE, BASE + [fact(2000, "testhost", 5, ppid=1000, cmdline="x --secret s3cr3tvalue")]])
            r = self.ram(osapi, log=log)
            r.baseline_start("T1")
            r.release("T1", dry_run=False, paused=False)
            r.release("T1", dry_run=True, paused=False)
        self.assertTrue(any("closed pid 2000 testhost start %s reason task" % at(5) in x for x in cm.output), cm.output)
        st = self.store.read()
        self.assertEqual([h["dry_run"] for h in st["task"]["T1"]["ram_releases"]], [False, True])
        self.assertNotIn("s3cr3tvalue", json.dumps(st))

    def test_calling_cli_and_its_parents_are_self(self):
        after = [fact(2800, "helper", 5, ppid=1000), fact(2801, "python", 6, ppid=2800)]
        osapi, _, res = self.run_task(after, caller_pid=2801)
        self.assertEqual(osapi.killed, [])
        self.assertEqual({x["pid"]: x["reason"] for x in res["left"]}, {2800: "protected:self", 2801: "protected:self"})

    def test_daemon_runs_ram_outside_its_lock_and_passes_paused(self):
        import threading
        import daemon
        import ipc
        cfg_path, _ = support.write_config(self.dir, support.free_port())
        d = daemon.Daemon(config.load(cfg_path, {}), [ram.Module(ram_obj=self.ram(FakeOS([5000], [BASE])))])
        d.dispatch("ram.baseline", {"task": "T1"})
        out = []
        with d.lock:
            t = threading.Thread(target=lambda: out.append(d.dispatch("ram.status", {})), daemon=True)
            t.start()
            t.join(5)
        self.assertTrue(out, "ram.status blocked on the daemon lock")
        d.paused = True
        with self.assertRaises(ipc.CommandError):
            d.dispatch("ram.release", {"task": "T1", "dry_run": False, "_paused": False})

    def test_release_without_baseline_refused(self):
        with self.assertRaises(ram.RamError):
            self.ram(FakeOS([5000], [BASE])).release("T2")

    def test_bad_task_ids_refused(self):
        r = self.ram(FakeOS([5000], [BASE]))
        for tid in ("missing", "", "../x", "a" * 70, "T1\x00", None, 5):
            with self.assertRaises((ram.RamError, state.StateError)):
                r.baseline_start(tid)

    def test_unreadable_ram_or_process_list_fails_closed(self):
        with self.assertRaises(ram.RamError):
            self.ram(FakeOS([None], [BASE])).baseline_start("T1")
        osapi = FakeOS([5000], [BASE, None])
        r = self.ram(osapi)
        r.baseline_start("T1")
        with self.assertRaises(ram.RamError):
            r.release("T1", dry_run=False, paused=False)
        self.assertEqual(osapi.killed, [])

    def test_hostile_catalog_and_guard_config_fail_closed(self):
        bad = [b"{not json", b"\xef\xbb\xbf" + b'{"version":1,"entries":[]}\x00', b" " * (300 * 1024),
               json.dumps({"version": 1, "entries": [{"name": "a", "category": "updater", "reason": "r"}] * 2}).encode(),
               json.dumps({"version": 1, "entries": [{"name": "svchost", "category": "updater", "reason": "r"}]}).encode(),
               json.dumps({"version": 1, "entries": [{"name": "..\\x", "category": "updater", "reason": "r"}]}).encode(),
               json.dumps({"version": 2, "entries": []}).encode(), b"\xff\xfe"]
        for raw in bad:
            with open(self.catalog, "wb") as f:
                f.write(raw)
            with self.assertRaises(ram.RamError, msg=raw[:30]):
                ram.load_lists(self.catalog, self.guard)
        support.write_json(self.catalog, {"version": 1, "entries": []})
        for g in ({"kill_list": [{"name": "lsass"}]}, {"protect": "x"}, {"kill_list": [{"name": "a", "zzz": 1}]},
                  {"kill_list": [{"name": "a"}, {"name": "A"}]}):
            support.write_json(self.guard, g)
            with self.assertRaises(ram.RamError, msg=str(g)):
                ram.load_lists(self.catalog, self.guard)
        for raw in (b"{bad", b'{"protect": [], "protect": ["x"]}', b"[]", b"\x00{}"):
            with open(self.guard, "wb") as f:
                f.write(raw)
            with self.assertRaises(ram.RamError, msg=raw):
                ram.load_lists(self.catalog, self.guard)
        # BOM + CRLF are fine; a missing guard config means the ram-guard defaults (nothing extra to close)
        with open(self.catalog, "wb") as f:
            f.write(b'\xef\xbb\xbf{\r\n"version": 1,\r\n"entries": []\r\n}\r\n')
        lists = ram.load_lists(self.catalog, os.path.join(self.dir, "absent.json"))
        self.assertEqual((lists.kill_list, lists.protect), ([], []))

    def test_parity_with_ram_guard_catalog(self):
        cat_path = os.path.join(RG_DIR, "catalog.json")
        rec_path = os.path.join(RG_DIR, "ram-guard.recommended.json")
        lists = ram.load_lists(cat_path, rec_path)
        cat = support.read_json(cat_path)
        rec = support.read_json(rec_path)
        self.assertEqual([e["name"] for e in lists.catalog], [e["name"] for e in cat["entries"]])
        self.assertEqual([e["category"] for e in lists.catalog], [e["category"] for e in cat["entries"]])
        self.assertEqual(lists.protect, rec["protect"])
        self.assertEqual([e["name"] for e in lists.kill_list], [e["name"] for e in rec["kill_list"]])
        deny = support.read_text(os.path.join(RG_DIR, "DenyList.ps1"))
        names = re.search(r"\$script:DenyNames = @\((.*?)\n\)", deny, re.S).group(1)
        self.assertEqual(set(re.findall(r"'([^']+)'", names)), set(ram.DENY_NAMES))
        self.assertEqual(re.findall(r"'([^']+)'", re.search(r"DenyPrefixes = @\(([^)]*)\)", deny).group(1)),
                         list(ram.DENY_PREFIXES))
        prot = support.read_text(os.path.join(RG_DIR, "Protect.ps1"))
        shells = re.search(r"\$script:GuardShellNames = @\(([^)]*)\)", prot).group(1)
        self.assertEqual(re.findall(r"'([^']+)'", shells), list(ram.SHELL_NAMES))
        # the production lists classify like ram-guard: a no-window NitroSense older than 10 min is closable,
        # a node with the easybook command line lifts the node protection, a plain node stays protected
        nitro = fact(2300, "NitroSense", 5)
        self.assertEqual(ram.closable(nitro, lists, {}, T0 + timedelta(minutes=30)), "kill_list")
        self.assertEqual(ram.closable(nitro, lists, {}, T0 + timedelta(minutes=10)), "")
        self.assertEqual(ram.closable(dict(nitro, window=True), lists, {}, T0 + timedelta(minutes=30)), "")
        self.assertEqual(ram.protection(dict(nitro, name="svchost", path="C:\\Apps\\svchost.exe"), lists, ME, set()),
                         "deny_list")
        node = fact(2301, "node", 5, cmdline="node C:\\w\\easybook\\node_modules\\next\\dist\\bin\\next dev")
        self.assertEqual(ram.protection(node, lists, ME, set(), 25), "")
        self.assertEqual(ram.protection(node, lists, ME, set(), None), "owner_protect_list")  # age unknown
        self.assertEqual(ram.protection(fact(2302, "node", 5), lists, ME, set(), 25), "owner_protect_list")

    def test_module_handle_and_tolerance_config(self):
        osapi = FakeOS([5000], [BASE])
        m = ram.Module(ram_obj=self.ram(osapi, dry_run=True))
        self.assertEqual(m.handle("baseline", {"task": "T1"})["free_mb"], 5000)
        self.assertTrue(m.handle("release", {"task": "T1", "dry_run": True})["dry_run"])
        self.assertIn("T1", m.handle("status", {})["baselines"])
        with self.assertRaises(NotImplementedError):
            m.handle("kill", {})
        cfg, data = support.write_config(self.dir, 1234, "baseline_tolerance_mb = 450\n")
        self.assertEqual(config.load(cfg, {}).baseline_tolerance_mb, 450)
        self.assertEqual(config.load(support.write_config(self.dir, 1234)[0], {}).baseline_tolerance_mb, 300)
        self.assertIs(config.load(support.write_config(self.dir, 1234)[0], {}).ram_armed, False)
        self.assertIs(config.load(support.write_config(self.dir, 1234, "ram_armed = true\n")[0], {}).ram_armed, True)
        with self.assertRaises(config.ConfigError):
            config.load(support.write_config(self.dir, 1234, "ram_armed = 1\n")[0], {})
        for bad in ("-1", "true", "\"300\"", "99999999"):
            cfg, _ = support.write_config(self.dir, 1234, "baseline_tolerance_mb = %s\n" % bad)
            with self.assertRaises(config.ConfigError):
                config.load(cfg, {})

    def test_cli_ram_leaks_daemon_down_exit_2(self):
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        r = support.run_rz(["ram", "leaks"], support.env_for(cfg, data, port))
        self.assertEqual(r.returncode, 2, r.stderr)
        self.assertIn("rz daemon not running", r.stderr)

    def test_cli_ram_status_daemon_down_exit_2(self):
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        r = support.run_rz(["ram", "status"], support.env_for(cfg, data, port))
        self.assertEqual(r.returncode, 2, r.stderr)
        self.assertIn("rz daemon not running", r.stderr)
        r = support.run_rz(["ram", "release"], support.env_for(cfg, data, port))
        self.assertEqual(r.returncode, 2)


class LeakOS:
    """Scripted kernel pool and handle counts; `fail` makes both reads raise OSError. Clock in minutes from T0."""

    def __init__(self, pools=(400, 300), procs=(), fail=False, task=False):
        self.pools, self.procs, self.fail, self.task, self.minute = pools, list(procs), fail, task, 0

    def now(self):
        return T0 + timedelta(minutes=self.minute)

    def kernel_pool_mb(self):
        if self.fail:
            raise OSError("pool unreadable")
        return self.pools

    def handle_counts(self):
        if self.fail:
            raise OSError("process list unreadable")
        return [dict(p) if isinstance(p, dict) else p for p in self.procs]

    def scheduled_task_exists(self, name):
        return self.task


class Log:
    def __init__(self):
        self.lines = []

    def warning(self, msg, *a):
        self.lines.append(msg % a)

    info = warning


PROCS = [{"name": "AcerSvc.exe", "pid": 812, "handles": 750000}, {"name": "explorer.exe", "pid": 4000, "handles": 3200},
         {"name": "claude.exe", "pid": 1000, "handles": 900}, {"name": "svchost.exe", "pid": 7, "handles": 2100},
         {"name": "Agent.exe", "pid": 50, "handles": 120000}, {"name": "dwm.exe", "pid": 60, "handles": 1500},
         {"name": "idle.exe", "pid": 61, "handles": 10}]


class LeakTests(unittest.TestCase):
    def setUp(self):
        self.dir = support.tempdir(self)
        self.log = Log()

    def ram(self, osapi, **kw):
        return ram.Ram(None, osapi, None, guard_dir=self.dir, log=self.log, **kw)

    def test_leaks_reports_pools_top_suspects_and_guard(self):
        m = ram.Module(ram_obj=self.ram(LeakOS(pools=(5200, 1400), procs=PROCS)))
        r = m.handle("leaks", {})
        self.assertEqual((r["paged_pool_mb"], r["nonpaged_pool_mb"]), (5200, 1400))
        self.assertEqual(r["total_handles"], sum(p["handles"] for p in PROCS))
        self.assertEqual([p["pid"] for p in r["top"]], [812, 50, 4000, 7, 60])
        self.assertEqual(r["top"][0], {"name": "AcerSvc.exe", "pid": 812, "handles": 750000})
        self.assertEqual([p["pid"] for p in r["suspects"]], [812, 50])
        self.assertEqual(r["guard"], {"installed": False, "last": None})

    def test_suspects_strictly_above_threshold(self):
        procs = [{"name": "a.exe", "pid": 1, "handles": 100000}, {"name": "b.exe", "pid": 2, "handles": 99999}]
        self.assertEqual(self.ram(LeakOS(procs=procs)).leaks()["suspects"], [])
        procs[0]["handles"] = 100001
        self.assertEqual([p["pid"] for p in self.ram(LeakOS(procs=procs)).leaks()["suspects"]], [1])
        self.assertEqual(self.ram(LeakOS(procs=procs), leak_handles=200000).leaks()["suspects"], [])

    def test_production_defaults(self):
        cfg = config.load(support.write_config(self.dir, 1234)[0], {})
        self.assertEqual((cfg.ram_leak_handles, cfg.ram_pool_alarm_mb), (100000, 3000))
        r = ram.Ram(None, LeakOS(), None)
        self.assertEqual((r.leak_handles, r.pool_alarm_mb), (100000, 3000))

    def tick(self, m, osapi):
        return [e for e in m.tick(None) if e.module == "ram" and e.kind == "leak_suspect"]

    def test_tick_emits_once_per_name_pid_within_six_hours(self):
        osapi = LeakOS(procs=PROCS)
        m = ram.Module(ram_obj=self.ram(osapi))
        first = self.tick(m, osapi)
        self.assertEqual(sorted((e.data["name"], e.data["pid"]) for e in first), [("AcerSvc.exe", 812), ("Agent.exe", 50)])
        self.assertEqual(first[0].data, {"name": "AcerSvc.exe", "pid": 812, "handles": 750000})
        osapi.minute = 359
        self.assertEqual(self.tick(m, osapi), [])
        osapi.procs.append({"name": "AcerSvc.exe", "pid": 813, "handles": 200000})  # same name, new pid
        self.assertEqual([e.data["pid"] for e in self.tick(m, osapi)], [813])
        osapi.minute = 360
        self.assertEqual(sorted(e.data["pid"] for e in self.tick(m, osapi)), [50, 812])

    def test_tick_pool_alarm_and_nothing_below_thresholds(self):
        quiet = LeakOS(pools=(1500, 1500), procs=[{"name": "a.exe", "pid": 1, "handles": 100000}])
        self.assertEqual(self.tick(ram.Module(ram_obj=self.ram(quiet)), quiet), [])
        hot = LeakOS(pools=(2000, 1001), procs=[])
        m = ram.Module(ram_obj=self.ram(hot))
        ev = self.tick(m, hot)
        self.assertEqual([e.data for e in ev], [{"name": "kernel_pool", "pid": 0, "paged_pool_mb": 2000,
                                                 "nonpaged_pool_mb": 1001}])
        self.assertEqual(self.tick(m, hot), [])

    def test_os_failure_is_readable_error_and_silent_tick(self):
        m = ram.Module(ram_obj=self.ram(LeakOS(fail=True)))
        with self.assertRaises(state.StateError) as c:
            m.handle("leaks", {})
        self.assertIn("unreadable", str(c.exception))
        self.assertEqual(m.tick(None), [])
        self.assertEqual(len(self.log.lines), 1)
        self.assertIn("OSError", self.log.lines[0])

    def test_bad_handle_rows_are_ignored(self):
        procs = [{"name": "a.exe", "pid": 1, "handles": True}, {"name": 5, "pid": 2, "handles": 9},
                 "junk", {"name": "ok.exe", "pid": 3, "handles": -1}, {"name": "b.exe", "pid": 4, "handles": 7}]
        r = self.ram(LeakOS(procs=procs)).leaks()
        self.assertEqual(r["top"], [{"name": "b.exe", "pid": 4, "handles": 7}])

    def test_os_names_are_cleaned_before_output(self):
        procs = [{"name": "ev\ud800il‮\u009bexe.​exe", "pid": 1, "handles": 200000},
                 {"name": "\ud800‮", "pid": 2, "handles": 5}]
        r = self.ram(LeakOS(procs=procs)).leaks()
        self.assertEqual([p["name"] for p in r["top"]], ["evilexe.exe", "?"])
        json.dumps(r, ensure_ascii=False).encode("utf-8")  # a lone surrogate would raise here

    def test_guard_task_check_failure_is_unknown_not_absent(self):
        def boom():
            raise OSError("schtasks failed")
        self.assertEqual(ram.guard_info(os.path.join(self.dir, "none"), boom), {"installed": None, "last": None})

    def test_config_bounds(self):
        for key, bad in (("ram_leak_handles", "5"), ("ram_leak_handles", "10000001"), ("ram_leak_handles", "true"),
                         ("ram_pool_alarm_mb", "499"), ("ram_pool_alarm_mb", "65537"), ("ram_pool_alarm_mb", "\"3000\"")):
            cfg, _ = support.write_config(self.dir, 1234, "%s = %s\n" % (key, bad))
            with self.assertRaises(config.ConfigError):
                config.load(cfg, {})
        cfg, _ = support.write_config(self.dir, 1234, "ram_leak_handles = 10000\nram_pool_alarm_mb = 65536\n")
        self.assertEqual((config.load(cfg, {}).ram_leak_handles, config.load(cfg, {}).ram_pool_alarm_mb), (10000, 65536))

    def test_guard_last_reads_at_most_4k_of_a_big_log(self):
        line = "2026-10-28T09:00:00Z|AcerSvc|812|750000|restart|1200\n"
        with open(os.path.join(self.dir, "guard.log"), "w", encoding="utf-8", newline="\n") as f:
            f.write("x" * (5 * 1024 * 1024) + "\n" + "old|line\n" + line + "partial|no-newline")
        reads = []
        real_open = open

        def spy(path, mode="r", *a, **kw):
            fh = real_open(path, mode, *a, **kw)
            orig = fh.read
            fh.read = lambda n=-1: reads.append(n) or orig(n)
            return fh
        with unittest.mock.patch("builtins.open", spy):
            g = ram.guard_info(self.dir, lambda: False)
        self.assertEqual(g, {"installed": True, "last": line.strip()})
        self.assertTrue(reads and all(0 < n <= ram.GUARD_TAIL_BYTES == 4096 for n in reads), reads)

    def test_guard_missing_log_and_task_only(self):
        self.assertEqual(ram.guard_info(os.path.join(self.dir, "none"), lambda: False), {"installed": False, "last": None})
        self.assertEqual(ram.guard_info(os.path.join(self.dir, "none"), lambda: True), {"installed": True, "last": None})
        with open(os.path.join(self.dir, "guard.log"), "wb") as f:
            f.write("﻿ä|1\r\nb\x00\x07|2\r\n".encode("utf-8"))
        self.assertEqual(ram.guard_info(self.dir, lambda: False)["last"], "b|2")


if __name__ == "__main__":
    unittest.main()
