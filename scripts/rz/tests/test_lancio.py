"""lancio module: fake launch-rc (starter), fake RAM, fake identity, temp repo + temp STATO.json.
No real window, claude or launch-rc.ps1 is ever started; nothing outside the temp dirs is touched."""
import os
import shutil
import tempfile
import threading
import unittest
from types import SimpleNamespace

import support
import state as rzstate
from ipc import CommandError
from modules import lancio
from modules.base import Context

T0 = 1792400000.0


def ascii_tmp(test):
    d = tempfile.mkdtemp(prefix="rz-lancio-")  # the cwd rule allows ASCII only: %TEMP% itself must be ASCII here
    test.addCleanup(shutil.rmtree, d, True)
    return d


class FakeJob:
    def __init__(self):
        self.closed = self.released = 0

    def close(self):
        self.closed += 1

    def release(self):
        self.released += 1


class Rig:
    def __init__(self, test, tasks=None, areas=None, max_active=1, free=8000, armed=True, dry=False):
        self.test = test
        self.root = ascii_tmp(test)
        self.repo = os.path.join(self.root, "repo")
        os.makedirs(os.path.join(self.repo, "src"))
        self.sessions = os.path.join(self.root, "sessions")
        os.makedirs(os.path.join(self.sessions, "handoffs"))
        self.script = os.path.join(self.sessions, "launch-rc.ps1")
        with open(self.script, "w", encoding="utf-8") as f:
            f.write("# fake, never run\n")
        self.data = os.path.join(self.root, "data")
        os.makedirs(self.data)
        self.store = rzstate.StateStore(os.path.join(self.data, "STATO.json"))
        st = rzstate.new_state()
        st["task"] = tasks if tasks is not None else {"T-1": self.task()}
        if areas is not None:
            st["areas"] = areas
        self.store.write(st)
        self.free, self.starts, self.kills, self.jobs = free, [], [], []
        self.next_pid, self.fail_update, self.mx = 4242, False, threading.Lock()
        self.cfg = SimpleNamespace(data_dir=self.data, state_file=self.store.path, repo_main=self.repo,
                                   dry_run=dry, launch_script=self.script, launch_armed=armed,
                                   launch_max_active=max_active, launch_min_free_mb=2048)
        self.ctx = Context(config=self.cfg, read_state=self.store.read, update_state=self.update, dry_run=dry)
        self.mod = self.module()

    def module(self, starter=None):
        m = lancio.Module(starter=starter or self.starter, free_mb=lambda: self.free,
                          start_time=lambda pid: T0 + pid, killer=self.killer)
        m.bind(self.ctx)
        return m

    def task(self, stato="in_coda", files="src/a.cs", brief=True, **kw):
        d = {"stato": stato, "pid": None, "pid_inizio": None, "note": ""}
        if brief:
            d["brief"] = self.brief(files)
        d.update(kw)
        return d

    def brief(self, files):
        d = getattr(self, "bdir", None) or tempfile.mkdtemp(prefix="rz-brief-")
        if not getattr(self, "bdir", None):
            self.bdir = d
            self.test.addCleanup(shutil.rmtree, d, True)
        path = os.path.join(d, "brief-%d.md" % len(os.listdir(d)))
        with open(path, "w", encoding="utf-8") as f:
            f.write("# Brief\nFile: %s\nCriteri: ok\n" % files)
        return path

    def update(self, fn):
        if self.fail_update:
            raise rzstate.StateError("disk full")
        return self.store.update(fn)

    def starter(self, argv, cwd, env):
        with self.mx:
            pid = self.next_pid
            self.next_pid += 1
        self.starts.append({"argv": list(argv), "cwd": cwd, "env": dict(env), "pid": pid})
        job = FakeJob()
        self.jobs.append(job)
        return 0, "x\nlaunched %s cmd pid %d start %.3f\n" % (argv[argv.index("-Title") + 1], pid, T0 + pid), job

    def killer(self, pid, created):
        self.kills.append((pid, created))
        return True

    def handoff(self, tid):
        p = os.path.join(self.sessions, "handoffs", tid + ".md")
        with open(p, "w", encoding="utf-8") as f:
            f.write("brief\n")
        return p.replace("\\", "/")

    def launch(self, tid="T-1", **kw):
        args = {"id": tid}
        if "prompt" not in kw:
            args["prompt"] = "Leggi %s ed esegui il task." % self.handoff(tid if isinstance(tid, str) else "x")
        args.update(kw)
        return self.mod.handle("launch", args)

    def stato(self, tid="T-1"):
        return self.store.read()["task"][tid]

    def audit(self):
        p = os.path.join(self.data, "lancio.log")
        if not os.path.isfile(p):
            return ""
        with open(p, encoding="utf-8") as f:
            return f.read()

    def break_audit(self):
        p = os.path.join(self.data, "lancio.log")
        if os.path.isfile(p):
            os.remove(p)
        os.makedirs(p)  # a directory: every audit write fails

    def refused(self, code=1, **kw):
        with self.test.assertRaises(CommandError) as cm:
            self.launch(**kw)
        self.test.assertEqual(cm.exception.code, code, str(cm.exception))
        self.test.assertEqual(self.starts, [], "nothing may start on a refusal")
        return str(cm.exception)


class Refusals(unittest.TestCase):
    def test_launch_refuses_invalid_id(self):
        r = Rig(self)
        for bad in ("", "-x", "a/b", "a\\b", "x" * 65, "é", "a b", None, 7, "T-1\n"):
            msg = r.refused(code=2, tid=bad, prompt="Leggi C:/h/handoffs/x.md")
            self.assertIn("bad task id", msg)

    def test_launch_refuses_when_not_in_coda(self):
        r = Rig(self)
        r.store.update(lambda st: st["task"]["T-1"].update(stato="lanciata"))
        self.assertIn("REFUSED T-1: stato lanciata", r.refused())
        self.assertIn("not found", Rig(self).refused(tid="T-9"))

    def test_launch_refuses_when_capacity_full(self):
        r = Rig(self)
        r.store.update(lambda st: st["task"].update({"T-0": r.task("in_review", files="src/z.cs")}))
        self.assertIn("capacity", r.refused())

    def test_launch_refuses_low_ram(self):
        r = Rig(self, free=1000)
        self.assertIn("free RAM", r.refused())
        r.free = None  # unreadable RAM fails closed
        self.assertIn("free RAM unreadable", r.refused())

    def test_launch_refuses_while_paused_and_title_without_task_prefix(self):
        r = Rig(self)
        r.ctx.paused = True
        self.assertIn("paused", r.refused())
        r.ctx.paused = False
        self.assertIn("task-", r.refused(title="coordinatore"))

    def test_prompt_rejects_each_forbidden_char_naming_position(self):
        r = Rig(self)
        base = "Leggi %s ok" % r.handoff("T-1")
        for ch in ("\\", '"', "%", "^", "&", "|", "<", ">", "`", "\x00", "\r", "\n", "\u200b", "\u202e", "\x7f"):
            msg = r.refused(code=2, prompt=base + ch + "z")
            self.assertIn("U+%04X" % ord(ch), msg)
            self.assertIn("posizione %d" % len(base), msg)
        # L1: variation selectors and default-ignorable / invisible code points
        for ch in ("\U000E0100", "️", "︀", "͏", "ᅟ", "ᅠ", "ㅤ", "ﾠ", "᠋",
                   "­", "﻿", "⁠", "\U000E0001", "\U0001D173", "\U0001BCA0", "឴"):
            msg = r.refused(code=2, prompt=base + ch + "z")
            self.assertIn("U+%04X" % ord(ch), msg)
            self.assertIn("posizione %d" % len(base), msg)
        self.assertIn("2000", r.refused(code=2, prompt=base + "a" * 2001))
        self.assertIn("vuoto", r.refused(code=2, prompt="   "))
        self.assertIn("vuoto", r.refused(code=2, prompt=7))

    def test_prompt_must_cite_handoff_file(self):
        r = Rig(self)
        self.assertIn("handoffs/", r.refused(code=2, prompt="Leggi il brief ed esegui"))
        self.assertIn("handoffs/", r.refused(code=2, prompt="Leggi handoffs/../x.txt"))
        # default prompt: handoffs/<id>.md next to launch-rc.ps1, must exist
        self.assertIn("handoff", r.refused(code=2, prompt=None))
        r.handoff("T-1")
        res = r.mod.handle("launch", {"id": "T-1"})
        self.assertEqual(res["mode"], "launched")
        self.assertIn("handoffs/T-1.md", r.starts[0]["argv"][r.starts[0]["argv"].index("-Prompt") + 1])

    def test_cwd_outside_repo_or_reparse_point_refused(self):
        r = Rig(self)
        outside = ascii_tmp(self)
        self.assertIn("radice", r.refused(code=2, cwd=outside))
        self.assertIn("radice", r.refused(code=2, cwd=r.repo + "-evil"))
        self.assertIn("radice", r.refused(code=2, cwd=os.path.join(r.repo, "src", "..", "..", "x")))
        self.assertIn("inesistente", r.refused(code=2, cwd=os.path.join(r.repo, "nope")))
        self.assertIn("caratteri", r.refused(code=2, cwd=os.path.join(r.repo, "s\u00e9")))
        self.assertIn("caratteri", r.refused(code=2, cwd="src"))
        self.assertIn("finisce", r.refused(code=2, cwd=r.repo + "\\src."))
        import _winapi
        link = os.path.join(r.repo, "jn")
        _winapi.CreateJunction(outside, link)
        self.addCleanup(lambda: os.path.isdir(link) and os.rmdir(link))
        self.assertIn("reparse", r.refused(code=2, cwd=link))
        res = r.launch(cwd=os.path.join(r.repo, "SRC"))  # case-insensitive containment, existing dir: allowed
        self.assertEqual(res["mode"], "launched")

    def test_bad_argument_types_are_usage_errors(self):
        r = Rig(self)
        for kw in ({"title": 5}, {"model": "a b"}, {"model": "x" * 41}, {"cwd": ["C:\\"]}, {"next": "yes"},
                   {"dry_run": "true"}):
            r.refused(code=2, **kw)

    def test_parked_task_refused(self):
        r = Rig(self)
        r.store.update(lambda st: st["task"]["T-1"].update(parked=True))
        self.assertIn("parked", r.refused())

    def test_audit_unwritable_refuses_launch(self):
        r = Rig(self)
        r.break_audit()
        msg = r.refused()
        self.assertIn("audit", msg)
        self.assertEqual(r.stato()["stato"], "in_coda")

    def test_unconfigured_or_relative_launch_script_refused(self):
        r = Rig(self)
        r.cfg.launch_script = ""
        self.assertIn("launch_script", r.refused())
        r.cfg.launch_script = "launch-rc.ps1"
        self.assertIn("launch_script", r.refused())


class Launch(unittest.TestCase):
    def test_launch_records_pid_and_start_time_under_lock(self):
        r = Rig(self)
        res = r.launch()
        self.assertEqual((res["mode"], res["pid"]), ("launched", 4242))
        t = r.stato()
        self.assertEqual((t["stato"], t["pid"], t["pid_inizio"], t["finestra"]), ("lanciata", 4242, T0 + 4242, "task-T-1"))
        argv = r.starts[0]["argv"]
        self.assertTrue(os.path.isabs(argv[0]) and argv[0].lower().endswith("powershell.exe"))
        self.assertEqual(argv[1:4], ["-NoProfile", "-File", r.script])
        self.assertEqual(argv[argv.index("-WorkingDirectory") + 1], r.repo)
        self.assertEqual(r.kills, [])
        # H1: once recorded, the job no longer kills on close (rz stop/crash/logoff must not end the task window)
        self.assertEqual((r.jobs[0].released, r.jobs[0].closed), (1, 0))
        self.assertNotIn("T-1", r.mod.jobs, "no job handle kept in daemon memory")

    def test_launch_env_is_stripped_of_secrets(self):
        r = Rig(self)
        os.environ["RZ_TEST_SECRET"], os.environ["CLAUDE_X"] = "s3cret", "1"
        self.addCleanup(os.environ.pop, "RZ_TEST_SECRET", None)
        self.addCleanup(os.environ.pop, "CLAUDE_X", None)
        r.launch()
        env = r.starts[0]["env"]
        self.assertNotIn("RZ_TEST_SECRET", env)
        self.assertNotIn("CLAUDE_X", env)

    def test_dry_run_starts_nothing(self):
        for rig in (lambda: Rig(self, dry=True), lambda: Rig(self, armed=False)):
            r = rig()
            res = r.launch()
            self.assertEqual(res["mode"], "dry-run")
            self.assertEqual(r.starts, [])
            self.assertEqual(r.stato()["stato"], "in_coda")
        r = Rig(self)
        self.assertEqual(r.launch(dry_run=True)["mode"], "dry-run")
        self.assertEqual(r.starts, [])

    def test_failure_after_start_kills_only_verified_pid_and_keeps_in_coda(self):
        r = Rig(self)
        r.fail_update = True
        with self.assertRaises(CommandError) as cm:
            r.launch()
        self.assertIn("REFUSED T-1", str(cm.exception))
        self.assertEqual(r.kills, [(4242, T0 + 4242)])
        self.assertEqual((r.jobs[0].closed, r.jobs[0].released), (1, 0), "failure path keeps kill-on-close")
        r.fail_update = False
        self.assertEqual((r.stato()["stato"], r.stato()["pid"]), ("in_coda", None))
        log = r.audit()
        self.assertIn("LAUNCH T-1 title=task-T-1", log)
        self.assertIn("KILL T-1 pid=4242", log)
        self.assertLess(log.index("LAUNCH T-1"), log.index("KILL T-1"))

    def test_unparsable_launcher_output_or_identity_mismatch_kills_nothing_unproven(self):
        r = Rig(self)
        r.mod = r.module(starter=lambda a, c, e: (0, "launched but no pid\n", r.jobs.append(FakeJob()) or r.jobs[-1]))
        with self.assertRaises(CommandError):
            r.launch()
        self.assertEqual(r.kills, [], "no proven pid: never kill by guess")
        self.assertEqual(r.jobs[0].closed, 1, "only our own job is closed")
        r2 = Rig(self)
        r2.mod = lancio.Module(starter=r2.starter, free_mb=lambda: 8000, start_time=lambda pid: T0, killer=r2.killer)
        r2.mod.bind(r2.ctx)
        with self.assertRaises(CommandError) as cm:
            r2.launch()
        self.assertIn("identity", str(cm.exception))
        self.assertEqual(r2.kills, [])
        self.assertEqual(r2.jobs[0].closed, 1)
        self.assertEqual(r2.stato()["stato"], "in_coda")

    def test_every_launch_is_audited_before_start_and_after_record(self):
        r = Rig(self)
        r.launch()
        log = r.audit()
        self.assertIn("LAUNCH T-1 title=task-T-1", log)
        self.assertIn("LAUNCHED T-1 pid=4242", log)
        self.assertLess(log.index("LAUNCH T-1"), log.index("LAUNCHED T-1"))

    def test_kill_still_happens_when_kill_audit_fails_and_says_so(self):
        r = Rig(self)
        base = r.starter

        def starter(argv, cwd, env):  # the LAUNCH line is written, then the ledger breaks before the failure path
            out = base(argv, cwd, env)
            r.break_audit()
            r.fail_update = True
            return out
        r.mod = r.module(starter=starter)
        with self.assertRaises(CommandError) as cm:
            r.launch()
        self.assertEqual(r.kills, [(4242, T0 + 4242)], "our own just-started process is never left running")
        self.assertEqual(r.jobs[0].closed, 1)
        self.assertIn("audit KILL non scritto", str(cm.exception))
        self.assertIn("pid=4242", str(cm.exception), "the refusal names the pid since the KILL line is missing")

    def test_release_failure_keeps_recorded_task_and_warns(self):
        r = Rig(self)
        job = FakeJob()

        def boom():
            raise OSError("SetInformationJobObject failed")
        job.release = boom
        r.mod = r.module(starter=lambda a, c, e: (0, "launched task-T-1 cmd pid 4242 start %.3f\n" % (T0 + 4242), job))
        res = r.launch()
        self.assertEqual((res["mode"], r.stato()["stato"]), ("launched", "lanciata"))
        self.assertIn("job non rilasciato", res["warning"])
        self.assertIs(r.mod.jobs["T-1"], job)
        self.assertEqual((job.closed, r.kills), (0, []), "a recorded task is never killed because release failed")
        self.assertIn("LAUNCHED T-1 pid=4242", r.audit())

    def test_launcher_timeout_audits_kill_then_closes_job(self):
        r = Rig(self)
        job = FakeJob()

        def starter(argv, cwd, env):
            e = OSError("launch-rc timed out")
            e.job = job
            raise e
        r.mod = r.module(starter=starter)
        with self.assertRaises(CommandError) as cm:
            r.launch()
        self.assertIn("avvio fallito", str(cm.exception))
        self.assertEqual(job.closed, 1)
        self.assertIn("KILL T-1 pid=- job closed: launch-rc timed out", r.audit())
        self.assertEqual(r.stato()["stato"], "in_coda")

    def test_task_parked_during_start_is_not_recorded_and_is_killed(self):
        r = Rig(self)
        base = r.starter

        def starter(argv, cwd, env):
            out = base(argv, cwd, env)
            r.store.update(lambda st: st["task"]["T-1"].update(parked=True))
            return out
        r.mod = r.module(starter=starter)
        with self.assertRaises(CommandError) as cm:
            r.launch()
        self.assertIn("parked", str(cm.exception))
        self.assertEqual(r.kills, [(4242, T0 + 4242)])
        self.assertEqual((r.stato()["stato"], r.stato()["pid"]), ("in_coda", None))

    def test_next_skips_parked_tasks_and_bad_ids(self):
        r = Rig(self, tasks={})
        tasks = {"Q-1": r.task(files="src/a.cs", parked=True), "bad id": r.task(files="src/b.cs"),
                 "Q-2": r.task(files="src/c.cs")}
        r.store.update(lambda st: st.update(task=tasks, areas={
            "backend": {"state": "open", "tasks": ["Q-1", "bad id", "Q-2"]}}))
        r.handoff("Q-2")
        res = r.mod.handle("launch", {"next": True})
        self.assertEqual(res["id"], "Q-2")
        self.assertTrue(any("Q-1" in s and "parked" in s for s in res["skipped"]), res["skipped"])
        self.assertTrue(any("id non valido" in s for s in res["skipped"]), res["skipped"])
        self.assertEqual(r.stato("Q-1")["stato"], "in_coda")
        r2 = Rig(self, tasks={})
        r2.store.update(lambda st: st.update(task={"bad id": r2.task()}, areas={
            "backend": {"state": "open", "tasks": ["bad id"]}}))
        self.assertIn("nessuna task", r2.refused(tid=None, next=True, prompt=None))

    def test_launcher_nonzero_exit_refused(self):
        r = Rig(self)
        r.mod = r.module(starter=lambda a, c, e: (3, "refused task-T-1 : busy\n", FakeJob()))
        with self.assertRaises(CommandError) as cm:
            r.launch()
        self.assertIn("launch-rc rc=3", str(cm.exception))
        self.assertEqual(r.stato()["stato"], "in_coda")

    def test_next_skips_task_overlapping_running_one(self):
        r = Rig(self, max_active=2, tasks={})
        tasks = {"R-1": r.task("lanciata", files="src/a.cs, src/b.cs", pid=11, pid_inizio=T0),
                 "Q-1": r.task(files="src/B.cs"), "Q-2": r.task(files="src/c.cs"), "Q-3": r.task(files="src/d.cs")}
        r.store.update(lambda st: st.update(task=tasks, areas={
            "backend": {"state": "open", "tasks": ["Q-1", "Q-2", "Q-3"]}}))
        r.handoff("Q-2")
        res = r.mod.handle("launch", {"next": True})
        self.assertEqual(res["id"], "Q-2")
        self.assertTrue(any("Q-1" in s and "overlap" in s for s in res["skipped"]))
        self.assertEqual(r.stato("Q-1")["stato"], "in_coda")

    def test_next_fails_closed_without_single_open_area_or_with_unreadable_brief(self):
        r = Rig(self)
        self.assertIn("area", r.refused(tid=None, next=True, prompt=None))
        r.store.update(lambda st: st.update(areas={"backend": {"state": "open", "tasks": ["T-1"]},
                                                   "doc": {"state": "open", "tasks": []}}))
        self.assertIn("area", r.refused(tid=None, next=True, prompt=None))
        r2 = Rig(self, max_active=2)
        r2.store.update(lambda st: st["task"].update({"R-1": {"stato": "gate", "brief": "C:\\nope\\x.md"}}))
        self.assertIn("overlap unknown", r2.refused())

    def test_two_simultaneous_launches_one_wins_capacity(self):
        r = Rig(self, tasks={})
        r.store.update(lambda st: st.update(task={"A-1": r.task(files="src/a.cs"), "B-1": r.task(files="src/b.cs")}))
        gate = threading.Barrier(2)

        def starter(argv, cwd, env):
            gate.wait(10)  # both passed the pre-checks before either records
            return r.starter(argv, cwd, env)
        mods = [r.module(starter=starter), r.module(starter=starter)]
        out = {}

        def go(i, tid):
            try:
                out[tid] = mods[i].handle("launch", {"id": tid, "prompt": "Leggi %s" % r.handoff(tid)})
            except CommandError as e:
                out[tid] = e
        ts = [threading.Thread(target=go, args=(0, "A-1")), threading.Thread(target=go, args=(1, "B-1"))]
        for t in ts:
            t.start()
        for t in ts:
            t.join(30)
        won = [k for k, v in out.items() if isinstance(v, dict)]
        lost = [k for k, v in out.items() if isinstance(v, CommandError)]
        self.assertEqual((len(won), len(lost)), (1, 1), out)
        self.assertIn("capacity", str(out[lost[0]]))
        st = r.store.read()["task"]
        self.assertEqual(st[won[0]]["stato"], "lanciata")
        self.assertEqual((st[lost[0]]["stato"], st[lost[0]]["pid"]), ("in_coda", None))
        loser_pid = next(s["pid"] for s in r.starts if s["argv"][s["argv"].index("-Title") + 1] == "task-" + lost[0])
        self.assertEqual(r.kills, [(loser_pid, T0 + loser_pid)])


def _toml(d, extra):
    data = os.path.join(d, "data")
    os.makedirs(data, exist_ok=True)
    cfg = os.path.join(d, "rz.toml")
    with open(cfg, "w", encoding="utf-8", newline="\n") as f:
        f.write('data_dir = "%s"\nrepo_main = "%s"\n%s\n' % (data.replace("\\", "/"), d.replace("\\", "/"), extra))
    return cfg, data


class ConfigAndCli(unittest.TestCase):
    def test_config_launch_keys_validated_and_default_unarmed(self):
        import config
        d = support.tempdir(self)
        cfg, _ = _toml(d, "port = 47123")
        c = config.load(cfg, environ={})
        self.assertEqual((c.launch_script, c.launch_armed, c.launch_max_active, c.launch_min_free_mb), ("", False, 1, 2048))
        for bad in ("launch_armed = 1", "launch_max_active = 0", "launch_max_active = true", "launch_max_active = 17",
                    "launch_min_free_mb = -1", 'launch_script = 5', "launch_armed = false\nlaunch_armed = true"):
            cfg, _ = _toml(d, "port = 47123\n" + bad)
            with self.assertRaises(config.ConfigError, msg=bad):
                config.load(cfg, environ={})

    @unittest.skipUnless(os.name == "nt", "Windows only")
    def test_cli_production_default_is_dry_run_and_usage_errors_exit_2(self):
        d = ascii_tmp(self)
        script = os.path.join(d, "launch-rc.ps1")
        with open(script, "w", encoding="utf-8") as f:
            f.write("exit 9\n")  # never run: the default invocation is DRY-RUN
        os.makedirs(os.path.join(d, "handoffs"))
        with open(os.path.join(d, "handoffs", "T-1.md"), "w", encoding="utf-8") as f:
            f.write("x\n")
        port = support.free_port()
        cfg, data = _toml(d, 'port = %d\nmodules = ["lancio"]\nlaunch_script = "%s"\nlaunch_min_free_mb = 0'
                          % (port, script.replace("\\", "/")))
        env = support.env_for(cfg, data, port)
        st = rzstate.new_state()
        st["task"]["T-1"] = {"stato": "in_coda", "pid": None, "brief": script}
        rzstate.StateStore(os.path.join(data, "STATO.json")).write(st)
        support.start_daemon(self, env, data)
        r = support.run_rz(["launch", "T-1"], env, timeout=60)
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("dry-run T-1", r.stdout)
        self.assertIn("not armed", r.stdout)
        self.assertEqual(rzstate.StateStore(os.path.join(data, "STATO.json")).read()["task"]["T-1"]["stato"], "in_coda")
        for args in (["launch"], ["launch", "T-1", "--next"], ["launch", "bad/id"]):
            self.assertEqual(support.run_rz(args, env).returncode, 2, args)
        r = support.run_rz(["launch", "T-1", "--prompt", "Leggi handoffs/T-1.md & del"], env)
        self.assertEqual(r.returncode, 2)
        self.assertIn("U+0026", r.stderr + r.stdout)


class Tick(unittest.TestCase):
    def test_tick_reports_launched_task_whose_pid_was_reused(self):
        r = Rig(self)
        r.store.update(lambda st: st["task"].update({"L-1": {"stato": "lanciata", "pid": 77, "pid_inizio": T0}}))
        ev = r.mod.tick(r.ctx)
        self.assertEqual([(e.kind, e.task) for e in ev], [("launched_process_gone", "L-1")])
        self.assertEqual(r.mod.tick(r.ctx), [], "once per task+pid")
        self.assertEqual(r.stato("L-1")["stato"], "lanciata", "tick never changes the state")


if __name__ == "__main__":
    unittest.main()
