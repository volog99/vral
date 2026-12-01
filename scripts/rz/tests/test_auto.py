"""auto module: registry covers every rz command and daemon-invoked script, destructive armed only with recorded
consent and a two-phase code, mode changes logged with time and reason, panel level rule (403), wrapper entries point
at existing scripts, a disabled automation never runs on tick."""
import http.client
import json
import os
import threading
import types
import unittest

import support
import ipc
from ipc import CommandError
from modules import auto, pannello

TOK = "ef" * 32
RZ_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(os.path.dirname(RZ_DIR))


cli_commands = auto.cli_commands
daemon_scripts = auto.daemon_scripts


ENTRY = """
[[automazione]]
id = "{id}"
descrizione = "prova"
modulo = "test"
comando = "rz test"
livello = {livello}
modalita = "{modalita}"
frequenza = "{frequenza}"
involucro = {involucro}
{extra}
"""


def write_registry(directory, *entries):
    path = os.path.join(directory, "automazioni.toml")
    body = ""
    for e in entries:
        e = dict({"livello": 1, "modalita": "prova", "frequenza": "manuale", "involucro": "false", "extra": ""}, **e)
        body += ENTRY.format(**e)
    with open(path, "w", encoding="utf-8") as f:
        f.write(body)
    return path


class Fixture(unittest.TestCase):
    def make(self, *entries, dry_run=False, runner=None):
        d = support.tempdir(self)
        self.path = write_registry(d, *entries)
        self.st = {"versione": 1, "task": {}}
        self.now = [1000.0]
        self.data = os.path.join(d, "data")
        os.makedirs(self.data)
        ctx = types.SimpleNamespace(config=types.SimpleNamespace(data_dir=self.data), read_state=lambda: self.st,
                                    update_state=lambda fn: fn(self.st), dry_run=dry_run, paused=False)
        self.calls = []
        self.mod = auto.Module(self.path, clock=lambda: self.now[0], runner=runner or self._runner)
        self.mod.bind(ctx)
        self.mod.set_dispatch(lambda name, args: self.calls.append(name) or {})
        self.ctx = ctx
        return self.mod

    def _runner(self, argv, **kw):
        self.calls.append(argv)
        return types.SimpleNamespace(returncode=0, stdout="", stderr="")


class RegistryTests(unittest.TestCase):
    def test_every_rz_command_has_registry_entry(self):
        reg = auto.load_registry()
        covered = {a.comando.split()[1] for a in reg}
        missing = [c for c in cli_commands() if c not in covered]
        self.assertEqual([], missing)

    def test_every_daemon_invoked_script_has_registry_entry(self):
        names = {os.path.basename(a.script).lower() for a in auto.load_registry() if a.script}
        self.assertEqual([], sorted(s for s in daemon_scripts() if s not in names))

    def test_wrapper_entry_invokes_existing_ps1(self):
        calls = []
        wrappers = [a for a in auto.load_registry() if a.involucro]
        self.assertTrue(wrappers)
        for a in wrappers:
            self.assertTrue(a.script.endswith(".ps1"), a.id)
            if not a.esterno:
                self.assertTrue(os.path.isfile(os.path.join(REPO, a.script)), a.script)
        a = next(x for x in wrappers if not x.esterno)
        a.modalita = "armata"
        m = auto.Module(runner=lambda argv, **kw: calls.append(argv) or types.SimpleNamespace(returncode=0))
        m.bind(types.SimpleNamespace(read_state=lambda: {}, update_state=lambda fn: fn({}), dry_run=False, paused=False,
                                      config=types.SimpleNamespace(data_dir=support.tempdir(self))))
        if os.path.isfile(auto.powershell_exe()):
            r = m.run(a, "test")
            self.assertTrue(r["ok"])
            self.assertEqual(os.path.join(REPO, a.script), calls[0][3])

    def test_registry_is_valid_and_unique(self):
        reg = auto.load_registry()
        self.assertEqual(len(reg), len({a.id for a in reg}))
        self.assertEqual([], [a.id for a in reg if a.distruttiva and a.modalita == "armata"])
        self.assertEqual([], auto.lint(cli_commands=cli_commands(), scripts_called=daemon_scripts()))

    def test_lint_flags_missing_entry_and_unconsented_armed(self):
        d = support.tempdir(self)
        path = write_registry(d, {"id": "a", "extra": 'script = "scripts/nonexistent.ps1"'},
                              {"id": "b", "livello": 3, "modalita": "prova"})
        probs = auto.lint(path, cli_commands=["test", "ram"], scripts_called=["verify.ps1"])
        txt = "\n".join(probs)
        self.assertIn("ram", txt)
        self.assertIn("verify.ps1", txt)
        self.assertIn("script inesistente", txt)
        with open(path, "a", encoding="utf-8") as f:
            f.write('\n[[automazione]]\nid="c"\ndescrizione="x"\nmodulo="t"\ncomando="rz t"\nlivello=3\n'
                    'modalita="armata"\nfrequenza="manuale"\ninvolucro=false\ndistruttiva=true\n')
        self.assertIn("consenso", "\n".join(auto.lint(path)))


class BehaviourTests(Fixture):
    def test_destructive_cannot_be_armed_without_recorded_consent(self):
        m = self.make({"id": "kill", "livello": 3, "extra": "distruttiva = true"})
        with self.assertRaises(CommandError) as cm:
            m.handle("mode", {"id": "kill", "modalita": "armata", "why": "voglio"})
        self.assertIn("consenso", str(cm.exception))
        self.assertNotIn("automazioni", self.st)

    def test_destructive_with_consent_needs_two_phase_code(self):
        m = self.make({"id": "kill", "livello": 3, "extra": 'distruttiva = true\nconsenso = "2026-10-23 proprietario"'})
        first = m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok"})
        self.assertFalse(first["armata"])
        self.assertNotIn("automazioni", self.st)  # phase 1 changes nothing
        with self.assertRaises(CommandError):
            m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok", "code": "sbagliato"})
        done = m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok", "code": first["conferma"]})
        self.assertTrue(done["armata"])
        with self.assertRaises(CommandError):  # one use
            m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok", "code": first["conferma"]})

    def test_mode_change_logged_with_time_and_why(self):
        m = self.make({"id": "x"})
        m.handle("mode", {"id": "x", "modalita": "spenta", "why": "rumore"})
        h = self.st["automazioni"]["x"]["storia"][-1]
        self.assertEqual((1000.0, "modalita", "prova", "spenta", "rumore"), (h["ts"], h["evento"], h["da"], h["a"], h["why"]))
        with self.assertRaises(CommandError):
            m.handle("mode", {"id": "x", "modalita": "prova", "why": "  "})
        self.assertEqual("spenta", m.handle("status", {"id": "x"})["modalita"])

    def test_disabled_automation_never_runs_on_tick(self):
        m = self.make({"id": "off", "modalita": "spenta", "frequenza": "ogni 1s", "extra": 'azione = "status"'},
                      {"id": "on", "modalita": "armata", "frequenza": "ogni 1s", "extra": 'azione = "status"'})
        evs = m.tick(self.ctx)
        self.assertEqual(["on"], [e.data["id"] for e in evs])
        self.assertEqual(["status"], self.calls)
        self.assertNotIn("off", self.st["automazioni"])
        with self.assertRaises(CommandError):
            m.handle("run", {"id": "off"})
        self.now[0] += 0.5
        self.assertEqual([], m.tick(self.ctx))  # not due yet
        self.now[0] += 2
        self.assertEqual(1, len(m.tick(self.ctx)))
        self.assertEqual(2, m.handle("status", {"id": "on"})["n_esecuzioni"])

    def test_prova_and_global_dry_run_execute_nothing(self):
        m = self.make({"id": "p", "extra": 'azione = "status"'}, {"id": "q", "modalita": "armata", "extra": 'azione = "status"'},
                      dry_run=True)
        self.assertTrue(m.handle("run", {"id": "p", "why": "t"})["dry"])
        self.assertTrue(m.handle("run", {"id": "q"})["dry"])
        self.assertEqual([], self.calls)
        self.assertEqual("prova", self.st["automazioni"]["p"]["esito"])

    def test_failed_run_counts_error(self):
        m = self.make({"id": "bad", "modalita": "armata"})
        r = m.handle("run", {"id": "bad"})  # no action: cannot run from here
        self.assertFalse(r["ok"])
        s = m.handle("status", {"id": "bad"})
        self.assertEqual((1, 1, "errore"), (s["n_esecuzioni"], s["n_errori"], s["esito"]))

    def test_candidates_need_repeats_in_several_tasks(self):
        evs = []
        for t in ("A", "B", "C"):
            evs += [{"kind": "tool", "task": t, "command": "git status"}, {"kind": "tool", "task": t, "command": "git diff"}]
        evs += [{"kind": "tool", "task": "A", "command": "solo A"}]
        c = auto.candidates(evs)
        self.assertEqual([["git status", "git diff"]], [x["comandi"] for x in c])
        self.assertEqual([], auto.candidates(evs, min_tasks=4))


class HardeningTests(Fixture):
    def audit(self):
        p = os.path.join(self.data, "rz-registro.log")
        if not os.path.isfile(p):
            return ""
        with open(p, encoding="utf-8") as f:
            return f.read()

    def test_manual_run_refused_while_paused_but_dry_run_allowed(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'},
                      {"id": "p", "modalita": "prova", "extra": 'script = "scripts/status.ps1"'})
        self.ctx.paused = True
        with self.assertRaises(CommandError) as cm:
            m.handle("run", {"id": "s"})
        self.assertIn("in pausa", str(cm.exception))
        self.assertEqual([], self.calls)
        self.assertTrue(m.handle("run", {"id": "p"})["dry"])

    def test_armed_run_writes_start_before_and_done_after(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'})
        seen = []
        m.runner = lambda argv, **kw: seen.append(self.audit()) or types.SimpleNamespace(returncode=0)
        m.handle("run", {"id": "s"})
        self.assertRegex(seen[0], r"AUTO START run s via=")
        self.assertNotIn("DONE", seen[0])
        self.assertRegex(self.audit(), r"AUTO DONE run s via=")

    def test_failed_run_is_audited_failed(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'},
                      runner=lambda argv, **kw: types.SimpleNamespace(returncode=3))
        m.handle("run", {"id": "s"})
        self.assertRegex(self.audit(), r"AUTO START run s")
        self.assertRegex(self.audit(), r"AUTO FAILED run s via=\w+ uscita 3")

    def test_tick_run_is_audited_and_refused_when_audit_unwritable(self):
        m = self.make({"id": "s", "modalita": "armata", "frequenza": "ogni 1s", "extra": 'script = "scripts/status.ps1"'})
        self.assertEqual(1, len(m.tick(self.ctx)))
        self.assertRegex(self.audit(), r"AUTO START run s via=tick")
        self.calls.clear()
        self.now[0] += 5
        self.ctx.config.data_dir = os.path.join(self.data, "missing", "dir")
        self.assertEqual([], m.tick(self.ctx))
        self.assertEqual([], self.calls)
        with self.assertRaises(CommandError):
            m.handle("run", {"id": "s"})
        self.assertEqual([], self.calls)

    def test_spenta_and_paused_refusals_are_audited(self):
        m = self.make({"id": "off", "modalita": "spenta", "extra": 'script = "scripts/status.ps1"'},
                      {"id": "on", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'})
        with self.assertRaises(CommandError):
            m.handle("run", {"id": "off"})
        self.assertRegex(self.audit(), r"AUTO REFUSED run off via=\w+: spenta")
        self.ctx.paused = True
        with self.assertRaises(CommandError):
            m.handle("run", {"id": "on"})
        self.assertRegex(self.audit(), r"AUTO REFUSED run on via=\w+: rz in pausa")
        self.assertNotIn("START", self.audit())

    def test_audit_lines_strip_cr_lf_from_messages(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'azione = "status"'})

        def boom(name, args):
            raise ValueError("boom\r\nFORGED AUTO DONE run z\nx")
        m.set_dispatch(boom)
        m.handle("run", {"id": "s"})
        lines = [x for x in self.audit().split("\n") if x]
        self.assertEqual(2, len(lines), lines)
        self.assertNotIn("\r", self.audit())
        self.assertFalse(any(x.startswith("FORGED") for x in lines))


    def test_manual_run_fails_closed_when_pause_state_unreadable(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'})

        m.ctx = types.SimpleNamespace(read_state=self.ctx.read_state, update_state=self.ctx.update_state, dry_run=False,
                                      config=self.ctx.config)
        # no `paused` attribute at all = unreadable
        with self.assertRaises(CommandError):
            m.handle("run", {"id": "s"})
        self.assertEqual([], self.calls)

    def test_interpreter_is_absolute_not_cwd_planted(self):
        m = self.make({"id": "s", "modalita": "armata", "extra": 'script = "scripts/status.ps1"'})
        d = support.tempdir(self)
        for n in ("powershell.cmd", "powershell.exe", "powershell.bat", "pwsh.cmd"):
            open(os.path.join(d, n), "w").close()
        old = os.getcwd()
        os.chdir(d)
        self.addCleanup(os.chdir, old)
        m.handle("run", {"id": "s"})
        exe = self.calls[0][0]
        self.assertTrue(os.path.isabs(exe))
        self.assertEqual(os.path.normcase(auto.powershell_exe()), os.path.normcase(exe))

    def test_external_script_needs_absolute_path(self):
        m = self.make({"id": "e", "modalita": "armata", "extra": 'script = "launch-rc.ps1"\nesterno = true'})
        r = m.handle("run", {"id": "e"})
        self.assertFalse(r["ok"])
        self.assertIn("assoluto", r["message"])
        self.assertEqual([], self.calls)

    def test_default_runner_kills_tree_on_timeout_and_caps_output(self):
        import sys
        import time
        t = time.time()
        r = auto.run_tree([sys.executable, "-c", "import time; time.sleep(60)"], timeout=1)
        self.assertLess(time.time() - t, 30)
        self.assertNotEqual(0, r.returncode)
        r = auto.run_tree([sys.executable, "-c", "print('x' * 10**7)"], timeout=30)
        self.assertEqual(0, r.returncode)

    def test_mode_change_is_audited_and_refused_when_audit_fails(self):
        m = self.make({"id": "x"})
        m.handle("mode", {"id": "x", "modalita": "spenta", "why": "rumore"})
        self.assertRegex(self.audit(), r"AUTO MODE x prova->spenta .*rumore")
        self.ctx.config.data_dir = os.path.join(self.data, "missing", "dir")
        with self.assertRaises(CommandError) as cm:
            m.handle("mode", {"id": "x", "modalita": "armata", "why": "ancora"})
        self.assertIn("audit", str(cm.exception))
        self.assertEqual("spenta", m.handle("status", {"id": "x"})["modalita"])

    def test_wrong_confirmation_code_is_audited(self):
        m = self.make({"id": "kill", "livello": 3, "extra": 'distruttiva = true\nconsenso = "2026-10-23 proprietario"'})
        m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok"})
        with self.assertRaises(CommandError):
            m.handle("mode", {"id": "kill", "modalita": "armata", "why": "ok", "code": "sbagliato"})
        self.assertRegex(self.audit(), r"AUTO DENIED mode kill .*codice")
        self.assertNotIn("sbagliato", self.audit())


class PanelTests(Fixture):
    def setUp(self):
        self.make({"id": "uno", "livello": 1, "extra": 'azione = "status"'},
                  {"id": "tre", "livello": 3, "modalita": "armata", "extra": 'azione = "status"'})
        d = support.tempdir(self)
        self.data = os.path.join(d, "data")
        os.makedirs(self.data)
        with open(os.path.join(self.data, "token"), "w", encoding="ascii") as f:
            f.write(TOK)
        self.old_path = auto.REGISTRY_PATH
        auto.REGISTRY_PATH = self.path
        self.addCleanup(setattr, auto, "REGISTRY_PATH", self.old_path)
        cfg = types.SimpleNamespace(data_dir=self.data, port=0, token_file=os.path.join(self.data, "token"), prezzi={},
                                    dry_run=True)
        ctx = types.SimpleNamespace(config=cfg, read_state=lambda: self.st, update_state=None, dry_run=True, paused=False)
        self.pan = pannello.Module(clock=lambda: 1000.0, stream_tick=0.05)
        self.pan.bind(ctx)

        def dispatch(name, args):
            if name.startswith("auto."):
                return self.mod.handle(name[5:], args)
            return {}
        self.srv = ipc.make_server(0, TOK, dispatch, web=self.pan)
        self.port = self.srv.server_address[1]
        self.pan.port = self.port
        threading.Thread(target=self.srv.serve_forever, kwargs={"poll_interval": 0.05}, daemon=True).start()
        self.addCleanup(self.srv.server_close)
        self.addCleanup(self.srv.shutdown)

    def req(self, method, path, body=None, headers=None):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        h = {"Host": "127.0.0.1:%d" % self.port}
        if body is not None:
            body = json.dumps(body).encode()
            h["Content-Type"] = "application/json"
        h.update(headers or {})
        conn.request(method, path, body=body, headers=h)
        r = conn.getresponse()
        data = r.read()
        conn.close()
        return r.status, data

    def sid(self):
        s, data = self.req("POST", "/panel/session", {"code": self.pan.open_code()},
                           {"Origin": "http://127.0.0.1:%d" % self.port})
        self.assertEqual(200, s)
        return json.loads(data)["data"]["session"]

    def test_run_level3_from_panel_returns_403(self):
        h = {"X-RZ-Panel": self.sid(), "Origin": "http://127.0.0.1:%d" % self.port}
        self.assertEqual(403, self.req("POST", "/cmd", {"name": "auto.run", "args": {"id": "tre"}}, h)[0])
        self.assertEqual(200, self.req("POST", "/cmd", {"name": "auto.run", "args": {"id": "uno"}}, h)[0])
        self.assertEqual(403, self.req("POST", "/cmd", {"name": "auto.mode", "args": {"id": "uno", "modalita": "armata",
                                                                                    "why": "x"}}, h)[0])
        self.assertEqual(200, self.req("POST", "/cmd", {"name": "auto.mode", "args": {"id": "uno", "modalita": "spenta",
                                                                                    "why": "x"}}, h)[0])
        self.assertEqual(403, self.req("POST", "/cmd", {"name": "auto.mode", "args": {"id": "nope", "modalita": "spenta",
                                                                                    "why": "x"}}, h)[0])

    def test_panel_auto_matches_cli_list(self):
        h = {"X-RZ-Panel": self.sid()}
        s, data = self.req("GET", "/panel/auto", headers=h)
        self.assertEqual(200, s)
        rows = json.loads(data)["data"]["automazioni"]
        self.assertEqual([r["id"] for r in self.mod.handle("list", {})["automazioni"]], [r["id"] for r in rows])
        self.assertEqual([True, False], [r["da_pannello"] for r in rows])
        self.assertEqual(401, self.req("GET", "/panel/auto")[0])
        s, data = self.req("GET", "/panel/state", headers=h)
        self.assertEqual(2, len(json.loads(data)["data"]["auto"]["automazioni"]))


if __name__ == "__main__":
    unittest.main()
