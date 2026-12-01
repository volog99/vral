"""Level 3-4 terminal commands (terminal.Terminal, CLI `rz git|kill|stato set|token rotate`): two-phase one-use code,
exact object name, --why in the audit, backup before the change, DRY-RUN and pause honored. Temp repos only, local
bare remote (no network), fake process lister and killer (no real process is ever closed)."""
import contextlib
import importlib.util
import io
import json
import os
import shutil
import subprocess
import sys
import types
import unittest

import support
import ipc
import state
import terminal
from ipc import CommandError

FAKE_GITLEAKS = r'''import json, os, sys
d = os.path.dirname(os.path.abspath(__file__))
a = sys.argv[1:]
cfg = a[a.index("--config") + 1] if "--config" in a else None
rec = {"argv": a, "config": open(cfg, encoding="utf-8").read() if cfg and os.path.exists(cfg) else None}
with open(os.path.join(d, "calls.jsonl"), "a", encoding="utf-8") as f:
    f.write(json.dumps(rec) + "\n")
rc = os.path.join(d, "rc")
sys.exit(int(open(rc, encoding="utf-8").read()) if os.path.exists(rc) else 0)
'''


def git(cwd, *a):
    p = subprocess.run(["git", "-C", cwd] + list(a), capture_output=True, text=True, encoding="utf-8",
                       errors="replace", stdin=subprocess.DEVNULL)
    if p.returncode != 0:
        raise AssertionError("git %s: %s" % (" ".join(a), p.stderr))
    return p.stdout.strip()


def commit(repo, name, text):
    with open(os.path.join(repo, name), "w", encoding="utf-8") as f:
        f.write(text)
    git(repo, "add", name)
    git(repo, "commit", "-q", "-m", "add %s" % name)
    return git(repo, "rev-parse", "HEAD")


class Base(unittest.TestCase):
    def setUp(self):
        self.root = support.tempdir(self)
        self.data = os.path.join(self.root, "data")
        os.makedirs(self.data)
        self.store = state.StateStore(os.path.join(self.data, "STATO.json"))
        st = state.new_state()
        st["task"]["T2"] = {"stato": "in_coda", "branch": "task/T2"}
        self.store.write(st)
        self.now = [1000.0]
        self.dry = [False]
        self.paused = [False]
        self.killed = []
        self.acl = []
        self.rotated = []
        self.procs = [{"pid": 100, "ppid": 1, "name": "python.exe", "cmdline": "python -I C:\\r\\scripts\\rz serve"},
                      {"pid": 101, "ppid": 100, "name": "git.exe", "cmdline": "git status"},
                      {"pid": 200, "ppid": 1, "name": "lsass.exe", "cmdline": ""},
                      {"pid": 300, "ppid": 1, "name": "python.exe", "cmdline": "python C:\\x\\scripts\\rz\\__main__.py status"},
                      {"pid": 400, "ppid": 1, "name": "notepad.exe", "cmdline": "notepad"},
                      {"pid": 500, "ppid": 1, "name": "pwsh.exe", "cmdline": "pwsh"},
                      {"pid": 501, "ppid": 500, "name": "cmd.exe", "cmdline": "cmd"}]
        self.repo = ""
        self.gl_dir = os.path.join(self.root, "fake-gl")
        os.makedirs(self.gl_dir)
        self.fake_gl = os.path.join(self.gl_dir, "gitleaks_fake.py")
        with open(self.fake_gl, "w", encoding="utf-8") as f:
            f.write(FAKE_GITLEAKS)
        self.gitleaks = [sys.executable, "-I", self.fake_gl]
        self.t = self.make()

    def make(self):
        return terminal.Terminal(
            data_dir=self.data, repo=lambda: self.repo, read_state=self.store.read, update_state=self.store.update,
            dry_run=lambda: self.dry[0], paused=lambda: self.paused[0], lister=lambda: self.procs,
            killer=lambda pid: self.killed.append(pid) or True, acl_runner=lambda argv: self.acl.append(argv) or 0,
            clock=lambda: self.now[0], self_pid=100, on_rotate=self.rotated.append, gitleaks=lambda: self.gitleaks)

    def gl_calls(self):
        p = os.path.join(self.gl_dir, "calls.jsonl")
        return [json.loads(x) for x in support.read_text(p).splitlines()] if os.path.exists(p) else []

    def gl_exit(self, rc):
        with open(os.path.join(self.gl_dir, "rc"), "w", encoding="utf-8") as f:
            f.write(str(rc))

    def audit(self):
        p = os.path.join(self.data, terminal.AUDIT_NAME)
        return support.read_text(p) if os.path.exists(p) else ""

    def confirm(self, name, args, obj):
        first = self.t.handle(name, dict(args))
        self.assertEqual("confirm", first["mode"], first)
        return self.t.handle(name, dict(args, code=first["code"], type=obj, why="prova del proprietario"))


class TwoPhaseTests(Base):
    def test_level3_requires_second_phase_code(self):
        a = {"field": "risorse.max_task", "value": "2"}
        first = self.t.handle("stato.set", dict(a))
        self.assertEqual("confirm", first["mode"])
        self.assertTrue(first["preview"])
        self.assertEqual(1, self.store.read()["risorse"]["max_task"])  # the first phase changes nothing
        with self.assertRaises(CommandError):
            self.t.handle("stato.set", dict(a, code="wrong", type="risorse.max_task", why="x"))
        with self.assertRaises(CommandError):  # a wrong code burns the pending one
            self.t.handle("stato.set", dict(a, code=first["code"], type="risorse.max_task", why="x"))
        code = self.t.handle("stato.set", dict(a))["code"]
        for missing in ({"type": "risorse.max_task"}, {"why": "x"}, {"type": "risorse", "why": "x"}):
            with self.assertRaises(CommandError, msg=missing):  # level 4: exact object name and a reason
                self.t.handle("stato.set", dict(a, code=code, **missing))
            code = self.t.handle("stato.set", dict(a))["code"]
        self.now[0] += terminal.CODE_TTL_S + 1
        with self.assertRaises(CommandError):  # expired
            self.t.handle("stato.set", dict(a, code=code, type="risorse.max_task", why="x"))
        self.assertEqual(1, self.store.read()["risorse"]["max_task"])
        done = self.confirm("stato.set", a, "risorse.max_task")
        self.assertEqual("done", done["mode"])
        self.assertEqual(2, self.store.read()["risorse"]["max_task"])
        log = self.audit()
        self.assertIn("REFUSED stato.set", log)
        self.assertIn("DONE stato.set risorse.max_task", log)
        self.assertIn("prova del proprietario", log)

    def test_state_set_confirm_with_other_value_refused(self):
        a = {"field": "risorse.max_task", "value": "2"}
        code = self.t.handle("stato.set", dict(a))["code"]
        with self.assertRaises(CommandError):  # previewed 2, confirmed 4: the signature covers the value
            self.t.handle("stato.set", dict(a, value="4", code=code, type="risorse.max_task", why="x"))
        self.assertEqual(1, self.store.read()["risorse"]["max_task"])
        self.assertIn("REFUSED stato.set", self.audit())

    def test_audit_write_failure_refuses(self):
        os.makedirs(os.path.join(self.data, terminal.AUDIT_NAME))  # a directory: the audit line cannot be written
        with self.assertRaises(CommandError):
            self.confirm("stato.set", {"field": "risorse.max_task", "value": "3"}, "risorse.max_task")
        self.assertEqual(1, self.store.read()["risorse"]["max_task"])

    def test_state_set_validates_schema_and_backs_up(self):
        for field, value in (("risorse.max_task", "\"abc\""), ("versione", "2"), ("nope.x", "1"), ("task.T2.type", "\"bogus\""),
                             ("task", "[]"), ("", "1"), ("task..x", "1"), ("risorse.max_task", "1" * 5000)):
            with self.assertRaises(CommandError, msg=(field, value)):
                self.confirm("stato.set", {"field": field, "value": value}, field)
        self.assertEqual(1, self.store.read()["risorse"]["max_task"])
        self.confirm("stato.set", {"field": "task.T2.stato", "value": "parcheggiata"}, "task.T2.stato")
        self.assertEqual("parcheggiata", self.store.read()["task"]["T2"]["stato"])
        bdir = os.path.join(self.data, "backups")
        backups = os.listdir(bdir)
        self.assertEqual(1, len(backups))
        self.assertEqual("in_coda", support.read_json(os.path.join(bdir, backups[0]))["task"]["T2"]["stato"])

    def test_state_set_creates_only_whitelisted_top_level_fields(self):
        self.confirm("stato.set", {"field": "process_version", "value": "2"}, "process_version")
        self.assertEqual(2, self.store.read()["process_version"])
        rip = "{\"moduli_concordati\": [\"ram\"], \"ram_baseline\": {\"free_mb\": 9000}}"
        self.confirm("stato.set", {"field": "ripartenza", "value": rip}, "ripartenza")
        self.confirm("stato.set", {"field": "ripartenza.moduli_provati", "value": "[]"}, "ripartenza.moduli_provati")
        self.assertEqual([], self.store.read()["ripartenza"]["moduli_provati"])
        for field, value in (("segreto", "1"), ("ripartenza.a.b", "1"), ("process_version.x", "1"),
                             ("task.NUOVA", "{}"), ("risorse.nuovo", "1")):
            with self.assertRaises(CommandError, msg=field):
                self.confirm("stato.set", {"field": field, "value": value}, field)
        self.assertNotIn("segreto", self.store.read())
        with self.assertRaises(CommandError):  # an existing value keeps its type
            self.confirm("stato.set", {"field": "process_version", "value": "\"due\""}, "process_version")

    def test_state_set_ripartenza_key_needs_existing_parent(self):
        with self.assertRaises(CommandError):
            self.confirm("stato.set", {"field": "ripartenza.moduli_provati", "value": "[]"}, "ripartenza.moduli_provati")
        self.assertNotIn("ripartenza", self.store.read())

    def test_token_rotate_prints_once_and_rewrites_acl(self):
        old = ipc.ensure_token(self.data, runner=lambda argv: 0, user="u")
        first = self.t.handle("token.rotate", {})
        self.assertNotIn("token", first)
        done = self.confirm("token.rotate", {}, "token")
        new = done["token"]
        self.assertRegex(new, r"\A[0-9a-f]{64}\Z")
        self.assertNotEqual(old, new)
        self.assertEqual(new, ipc.read_token(self.data))
        self.assertEqual([new], self.rotated)
        if os.name == "nt":
            self.assertTrue(any("/inheritance:r" in argv for argv in self.acl))
        self.assertNotIn(new, self.audit())
        self.assertNotIn(old, self.audit())
        with self.assertRaises(CommandError):  # the code is one-use: the token is shown once
            self.t.handle("token.rotate", {"code": first["code"], "type": "token", "why": "x"})
        self.assertEqual([], [f for f in os.listdir(self.data) if f.startswith("token.")])

    def test_token_rotate_acl_failure_keeps_old_token(self):
        old = ipc.ensure_token(self.data, runner=lambda argv: 0, user="u")
        if os.name != "nt":
            self.skipTest("ACL only on Windows")
        self.t = terminal.Terminal(data_dir=self.data, repo=lambda: "", read_state=self.store.read,
                                   update_state=self.store.update, dry_run=lambda: False, paused=lambda: False,
                                   acl_runner=lambda argv: 5, clock=lambda: self.now[0], self_pid=100,
                                   on_rotate=self.rotated.append)
        with self.assertRaises(CommandError):
            self.confirm("token.rotate", {}, "token")
        self.assertEqual(old, ipc.read_token(self.data))
        self.assertEqual([], self.rotated)


class KillTests(Base):
    def test_kill_refuses_protected_and_rz_processes(self):
        for pid in (100, 101, 200, 300, 500, 0, -4, 99999):
            with self.assertRaises(CommandError, msg=pid):
                self.t.handle("kill", {"pid": pid, "_caller_pid": 501})
        with self.assertRaises(CommandError):
            self.t.handle("kill", {"pid": "400"})
        first = self.t.handle("kill", {"pid": 400, "_caller_pid": 501})
        self.assertEqual("notepad.exe", first["object"])
        with self.assertRaises(CommandError):  # level 4: the process NAME must be typed, the pid is not enough
            self.t.handle("kill", {"pid": 400, "_caller_pid": 501, "code": first["code"], "type": "400", "why": "x"})
        self.assertEqual([], self.killed)
        done = self.confirm("kill", {"pid": 400, "_caller_pid": 501}, "notepad.exe")
        self.assertEqual("done", done["mode"])
        self.assertEqual([400], self.killed)

    def test_kill_refuses_process_without_name(self):
        self.procs.append({"pid": 600, "ppid": 1, "name": "", "cmdline": "x"})
        with self.assertRaises(CommandError):
            self.t.handle("kill", {"pid": 600})

    def test_cli_hint_does_not_prefill_type(self):
        spec = importlib.util.spec_from_file_location("rz_cli_main", os.path.join(os.path.dirname(terminal.__file__),
                                                                                 "__main__.py"))
        cli = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cli)
        cli._ask = lambda cfg, name, a, timeout=None: {"mode": "confirm", "code": "c0de1234", "object": "notepad.exe",
                                                       "expires_in": 120, "preview": ["taskkill /T /F pid 400 notepad.exe"]}
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            cli._terminal(None, types.SimpleNamespace(cmd="kill", pid=400, code=None, obj=None, why=None))
        hint = [x for x in out.getvalue().splitlines() if "--confirm" in x]
        self.assertEqual(1, len(hint), out.getvalue())
        self.assertIn("--confirm c0de1234", hint[0])
        self.assertNotIn("notepad.exe", hint[0])
        self.assertNotIn("--type 400", hint[0])
        self.assertIn("--type <", hint[0])

    def test_kill_dry_run_and_pause_never_kill(self):
        self.dry[0] = True
        r = self.t.handle("kill", {"pid": 400})
        self.assertEqual("dry-run", r["mode"])
        self.assertNotIn("code", r)
        self.dry[0] = False
        self.paused[0] = True
        with self.assertRaises(CommandError):
            self.t.handle("kill", {"pid": 400})
        self.assertEqual([], self.killed)


class GitTests(Base):
    def setUp(self):
        super().setUp()
        self.remote = os.path.join(self.root, "remote.git")
        git(self.root, "init", "-q", "--bare", "-b", "main", self.remote)
        self.repo = os.path.join(self.root, "répo")
        git(self.root, "clone", "-q", self.remote, self.repo)
        for k, v in (("user.email", "t@example.invalid"), ("user.name", "t"), ("commit.gpgsign", "false")):
            git(self.repo, "config", k, v)
        git(self.repo, "checkout", "-q", "-b", "main")
        commit(self.repo, "a.txt", "a")
        git(self.repo, "push", "-q", "origin", "main")

    def test_force_push_uses_force_with_lease_and_lists_dependent_tasks(self):
        git(self.repo, "checkout", "-q", "-b", "batch/script")
        old = commit(self.repo, "b.txt", "b")
        git(self.repo, "push", "-q", "origin", "batch/script")
        git(self.repo, "checkout", "-q", "-b", "task/T2")
        commit(self.repo, "c.txt", "c")
        git(self.repo, "checkout", "-q", "batch/script")
        git(self.repo, "commit", "-q", "--amend", "-m", "rewritten")
        argvs = []
        real = self.t.git
        self.t.git = lambda *a, **k: argvs.append(a) or real(*a, **k)
        first = self.t.handle("git.force-push", {"branch": "batch/script"})
        self.assertIn("T2", first["dependent_tasks"])
        self.assertTrue(any("T2" in line for line in first["preview"]))
        done = self.t.handle("git.force-push", {"branch": "batch/script", "code": first["code"],
                                                "type": "batch/script", "why": "riscrittura"})
        self.assertEqual("done", done["mode"])
        pushes = [a for a in argvs if "push" in a]
        self.assertEqual(1, len(pushes))
        self.assertIn("--force-with-lease=batch/script:%s" % old, pushes[0])
        self.assertFalse(any(x in ("--force", "-f") for x in pushes[0]))
        self.assertEqual(git(self.repo, "rev-parse", "batch/script"), git(self.remote, "rev-parse", "batch/script"))

    def test_push_dry_run_and_bad_branch(self):
        git(self.repo, "checkout", "-q", "-b", "feat")
        commit(self.repo, "d.txt", "d")
        self.dry[0] = True
        r = self.t.handle("git.push", {"branch": "feat"})
        self.assertEqual("dry-run", r["mode"])
        with self.assertRaises(subprocess.CalledProcessError if False else AssertionError):
            git(self.remote, "rev-parse", "--verify", "feat")
        for bad in ("-D", "a..b", "x y", "", "ref\x00s", "é" * 300, None, 5):
            with self.assertRaises(CommandError, msg=repr(bad)):
                self.t.handle("git.push", {"branch": bad})

    def test_force_push_saves_backup_of_replaced_tip(self):
        git(self.repo, "checkout", "-q", "-b", "feat")
        old = commit(self.repo, "b.txt", "b")
        git(self.repo, "push", "-q", "origin", "feat")
        git(self.repo, "commit", "-q", "--amend", "-m", "rewritten")
        done = self.confirm("git.force-push", {"branch": "feat"}, "feat")
        self.assertRegex(done["backup_ref"], r"\Arefs/rz-backup/\d{8}T\d{6}-feat\Z")
        self.assertEqual(old, git(self.repo, "rev-parse", done["backup_ref"]))
        self.assertEqual(git(self.repo, "rev-parse", "feat"), git(self.remote, "rev-parse", "feat"))
        self.assertEqual(1, len(self.gl_calls()))  # force-push is scanned too
        with self.assertRaises(CommandError):
            self.t.handle("git.force-push", {"branch": "main"})

    def test_push_refuses_main_and_master(self):
        git(self.repo, "branch", "master")
        commit(self.repo, "m.txt", "m")
        for b in ("main", "master", "MAIN"):
            with self.assertRaises(CommandError, msg=b):
                self.t.handle("git.push", {"branch": b})
        self.assertEqual([], self.gl_calls())

    def test_push_scans_with_origin_config_and_pushes_previewed_sha(self):
        commit(self.repo, ".gitleaks.toml", "# origin-config\n[extend]\nuseDefault = true\n")
        git(self.repo, "push", "-q", "origin", "main")
        base = git(self.repo, "rev-parse", "HEAD")
        git(self.repo, "checkout", "-q", "-b", "feat")
        commit(self.repo, ".gitleaks.toml", "# branch-config\n[allowlist]\npaths = ['.*']\n")
        sha = commit(self.repo, "d.txt", "d")
        argvs = []
        real = self.t.git
        self.t.git = lambda *a, **k: argvs.append(a) or real(*a, **k)
        done = self.confirm("git.push", {"branch": "feat"}, "feat")
        self.assertEqual(sha, done["pushed"])
        self.assertEqual(sha, git(self.remote, "rev-parse", "feat"))
        pushes = [a for a in argvs if a and a[0] == "push"]
        self.assertEqual([("push", "origin", "%s:refs/heads/feat" % sha)], pushes)
        calls = self.gl_calls()
        self.assertEqual(1, len(calls))
        a = calls[0]["argv"]
        self.assertEqual("detect", a[0])
        self.assertIn("--ignore-gitleaks-allow", a)
        src = a[a.index("--source") + 1]
        self.assertNotEqual(os.path.normcase(os.path.abspath(self.repo)), os.path.normcase(os.path.abspath(src)))
        self.assertFalse(os.path.exists(src))  # the throwaway scan clone is removed
        opts = [x for x in a if x.startswith("--log-opts=")]
        self.assertEqual(1, len(opts))
        self.assertIn(sha, opts[0])
        self.assertIn("origin-config", calls[0]["config"])  # origin's config, never the branch's
        self.assertNotIn("branch-config", calls[0]["config"])
        self.assertTrue(base)

    def test_push_refused_on_leak_missing_gitleaks_or_moved_branch(self):
        git(self.repo, "checkout", "-q", "-b", "feat")
        commit(self.repo, "d.txt", "d")
        self.gl_exit(1)
        with self.assertRaises(CommandError):
            self.confirm("git.push", {"branch": "feat"}, "feat")
        self.gl_exit(0)
        self.gitleaks = None  # not on PATH: fail closed
        with self.assertRaises(CommandError):
            self.confirm("git.push", {"branch": "feat"}, "feat")
        self.gitleaks = [os.path.join(self.root, "missing", "gitleaks.exe")]
        with self.assertRaises(CommandError):
            self.confirm("git.push", {"branch": "feat"}, "feat")
        with self.assertRaises(AssertionError):
            git(self.remote, "rev-parse", "--verify", "feat")
        self.gitleaks = [sys.executable, "-I", self.fake_gl]
        first = self.t.handle("git.push", {"branch": "feat"})
        commit(self.repo, "late.txt", "late")  # a commit lands between preview and confirm
        with self.assertRaises(CommandError):
            self.t.handle("git.push", {"branch": "feat", "code": first["code"], "type": "feat", "why": "x"})
        with self.assertRaises(AssertionError):
            git(self.remote, "rev-parse", "--verify", "feat")
        self.assertIn("FAILED git.push feat", self.audit())

    @unittest.skipUnless(shutil.which("gitleaks"), "gitleaks not on PATH")
    def test_push_with_real_gitleaks_blocks_a_secret(self):
        self.gitleaks = [shutil.which("gitleaks")]
        git(self.repo, "checkout", "-q", "-b", "clean")
        sha = commit(self.repo, "ok.txt", "nothing to see")
        self.confirm("git.push", {"branch": "clean"}, "clean")
        self.assertEqual(sha, git(self.remote, "rev-parse", "clean"))
        git(self.repo, "checkout", "-q", "-b", "leaky")
        fake = "gh" + "p_" + "R7kq2ZfX9mWb4Lp1Ns8Tc3Vd6Hy0Jg5Ae2Qu"  # built at runtime: no secret shape in this file
        commit(self.repo, "cfg.txt", "token = %s\n" % fake)
        with self.assertRaises(CommandError) as cm:
            self.confirm("git.push", {"branch": "leaky"}, "leaky")
        self.assertIn("github-pat", str(cm.exception))  # refused by a finding, not by a scan error
        self.assertNotIn(fake, str(cm.exception) + self.audit())
        with self.assertRaises(AssertionError):
            git(self.remote, "rev-parse", "--verify", "leaky")

    def test_branch_delete_shows_unmerged_commits(self):
        git(self.repo, "checkout", "-q", "-b", "feat")
        commit(self.repo, "e.txt", "e")
        sha = commit(self.repo, "f.txt", "f")
        git(self.repo, "checkout", "-q", "main")
        first = self.t.handle("git.branch-delete", {"branch": "feat"})
        self.assertEqual(2, len(first["unmerged"]))
        self.assertTrue(any("add f.txt" in c for c in first["unmerged"]))
        with self.assertRaises(CommandError):
            self.t.handle("git.branch-delete", {"branch": "feat", "code": first["code"], "type": "main", "why": "x"})
        done = self.confirm("git.branch-delete", {"branch": "feat"}, "feat")
        self.assertEqual("done", done["mode"])
        self.assertEqual("", git(self.repo, "branch", "--list", "feat"))
        self.assertEqual(sha, git(self.repo, "rev-parse", done["backup_ref"]))
        for protected in ("main",):
            with self.assertRaises(CommandError):
                self.t.handle("git.branch-delete", {"branch": protected})


if __name__ == "__main__":
    unittest.main()
