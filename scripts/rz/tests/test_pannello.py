"""Panel module: pure cache/cost functions, HTTP routes behind the ipc checks (Host, token, panel session, Origin),
level 3-4 commands refused from the panel with 403, secrets never reach the page, SSE ends on revoke + poll fallback."""
import http.client
import json
import os
import threading
import time
import types
import unittest

import support
import ipc
from modules import pannello

TOK = "cd" * 32
PRICES = {"m-known": {"input": 3.0, "cache_read": 0.3, "cache_write_5m": 3.75, "cache_write_1h": 6.0, "output": 15.0}}


def fixture_events():
    return support.read_json(os.path.join(support.FIXTURES, "usage_sample.json"))["events"]


class PureFunctionTests(unittest.TestCase):
    def test_cache_reuse_pct_on_fixture_usage(self):
        evs = fixture_events()
        c = pannello.cache_stats(evs, now=1220.0)
        self.assertEqual(41500, c["read"])
        self.assertEqual(22300, c["written"])
        self.assertEqual(10, c["fresh"])
        self.assertAlmostEqual(100.0 * 41500 / 63810, c["reuse_pct"], places=6)
        self.assertEqual("5m", c["ttl"])
        self.assertEqual(200, c["expires_in_s"])
        self.assertEqual(0, pannello.cache_stats(evs, now=99999.0)["expires_in_s"])
        empty = pannello.cache_stats([], now=1.0)
        self.assertIsNone(empty["reuse_pct"])
        self.assertIsNone(empty["ttl"])

    def test_cost_on_fixture_usage(self):
        c = pannello.cost(fixture_events(), PRICES)
        self.assertAlmostEqual(0.17598, c["total"], places=9)
        self.assertAlmostEqual(0.129, c["by_type"]["cache_write_1h"], places=9)
        self.assertAlmostEqual(0.0015, c["by_type"]["thinking"], places=9)  # billed as output when not priced apart
        self.assertAlmostEqual(41500 * 2.7 / 1e6, c["cache_saving"], places=9)
        self.assertEqual([], c["unknown_models"])

    def test_cost_unknown_model_reports_unknown(self):
        evs = fixture_events() + [{"ts": 2000.0, "kind": "message", "model": "m-other", "usage": {"input": 5}},
                                  {"ts": 2001.0, "kind": "message", "usage": {"output": 5}}]
        c = pannello.cost(evs, PRICES)
        self.assertEqual("sconosciuto", c["total"])
        self.assertEqual(["?", "m-other"], c["unknown_models"])
        self.assertAlmostEqual(0.17598, c["known_total"], places=9)
        self.assertEqual("sconosciuto", pannello.cost(fixture_events(), {})["total"])
        bad = {"m-known": {"input": -1}}
        self.assertEqual("sconosciuto", pannello.cost(fixture_events(), bad)["total"])  # a bad price is unknown, never 0

    def test_cost_has_no_cap_or_block(self):
        huge = [{"ts": 1.0, "kind": "message", "model": "m-known", "usage": {"input": 10 ** 12, "output": 10 ** 12}}]
        c = pannello.cost(huge, PRICES)
        self.assertGreater(c["total"], 1e6)
        flat = json.dumps(c).lower()
        for word in ("cap", "block", "limit", "tetto", "blocc"):
            self.assertNotIn(word, flat)


class PanelHttpTests(unittest.TestCase):
    def setUp(self):
        d = support.tempdir(self)
        self.data = os.path.join(d, "data")
        os.makedirs(self.data)
        with open(os.path.join(self.data, "token"), "w", encoding="ascii") as f:
            f.write(TOK)
        self.now = [1000.0]
        cfg = types.SimpleNamespace(data_dir=self.data, port=0, token_file=os.path.join(self.data, "token"),
                                    prezzi=PRICES, dry_run=True)
        st = {"versione": 1, "task": {"T1": {"stato": "in_coda", "nota": "segreto sk-%s" % ("q" * 24)}}}
        ctx = types.SimpleNamespace(config=cfg, read_state=lambda: st, update_state=None, dry_run=True, paused=False)
        self.mod = pannello.Module(clock=lambda: self.now[0], stream_tick=0.05)
        self.mod.bind(ctx)
        self.calls = []

        def dispatch(name, args):
            self.calls.append(name)
            if name.startswith("pannello."):
                return self.mod.handle(name[9:], args)
            return {"name": name, "paused": True}
        self.srv = ipc.make_server(0, TOK, dispatch, web=self.mod)
        self.port = self.srv.server_address[1]
        self.mod.port = self.port
        threading.Thread(target=self.srv.serve_forever, kwargs={"poll_interval": 0.05}, daemon=True).start()
        self.addCleanup(self.srv.server_close)
        self.addCleanup(self.srv.shutdown)

    def req(self, method, path, body=None, headers=None, host=None, timeout=5):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=timeout)
        h = {"Host": host or "127.0.0.1:%d" % self.port}
        if body is not None:
            body = json.dumps(body).encode("utf-8")
            h["Content-Type"] = "application/json"
        h.update(headers or {})
        conn.request(method, path, body=body, headers=h)
        r = conn.getresponse()
        data = r.read()
        conn.close()
        return r, data

    def session(self):
        code = self.mod.open_code()
        r, data = self.req("POST", "/panel/session", {"code": code}, {"Origin": "http://127.0.0.1:%d" % self.port})
        self.assertEqual(200, r.status, data)
        sid = json.loads(data)["data"]["session"]
        r2, _ = self.req("POST", "/panel/session", {"code": code})
        self.assertEqual(401, r2.status)  # one-use code
        return sid

    def test_panel_rejects_foreign_host(self):
        for host in ("evil.example:%d" % self.port, "127.0.0.1.evil.example:%d" % self.port, "127.0.0.1:1"):
            for path in ("/panel", "/panel/state", "/panel/stream", "/panel/task/T1"):
                r, _ = self.req("GET", path, host=host)
                self.assertEqual(403, r.status, (host, path))
        r, _ = self.req("GET", "/panel/state")
        self.assertEqual(401, r.status)  # no panel session
        r, _ = self.req("GET", "/panel/state", headers={"X-RZ-Panel": "f" * 64})
        self.assertEqual(401, r.status)
        r, page = self.req("GET", "/panel")
        self.assertEqual(200, r.status)
        self.assertTrue(r.getheader("Content-Type").startswith("text/html"))
        self.assertIn("default-src 'none'", r.getheader("Content-Security-Policy"))
        self.assertEqual("DENY", r.getheader("X-Frame-Options"))
        self.assertIsNone(r.getheader("Access-Control-Allow-Origin"))
        text = page.decode("utf-8")
        self.assertIn("Pannello", text)
        self.assertNotIn("innerHTML", text)  # data reaches the page only through textContent
        self.assertNotIn(TOK, text)
        r, _ = self.req("POST", "/panel/session", {"code": "nope"})
        self.assertEqual(401, r.status)

    def test_code_expires_after_60s(self):
        self.assertEqual(60, pannello.CODE_TTL_S)
        code = self.mod.open_code()
        self.now[0] += 61
        r, _ = self.req("POST", "/panel/session", {"code": code})
        self.assertEqual(401, r.status)  # 61 s: expired
        code = self.mod.open_code()
        self.now[0] += 59
        r, data = self.req("POST", "/panel/session", {"code": code})
        self.assertEqual(200, r.status, data)  # 59 s: still valid

    def test_session_idle_and_absolute_caps(self):
        self.assertEqual((3600, 12 * 3600), (pannello.IDLE_S, pannello.SESSION_MAX_S))
        sid = self.session()
        self.now[0] += pannello.IDLE_S - 1
        self.assertEqual(200, self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0].status)
        self.now[0] += pannello.IDLE_S + 1
        self.assertEqual(401, self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0].status)  # idle
        sid = self.session()
        start = self.now[0]
        while self.now[0] + pannello.IDLE_S - 1 < start + pannello.SESSION_MAX_S - 1:
            self.now[0] += pannello.IDLE_S - 1  # always active, never idle
            self.assertEqual(200, self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0].status)
        self.now[0] = start + pannello.SESSION_MAX_S - 1
        self.assertEqual(200, self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0].status)
        self.now[0] = start + pannello.SESSION_MAX_S + 1
        self.assertEqual(401, self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0].status)  # 12 h cap

    def test_page_keeps_session_in_memory_only(self):
        text = self.req("GET", "/panel")[1].decode("utf-8")
        for store in ("sessionStorage", "localStorage", "document.cookie", "indexedDB"):
            self.assertNotIn(store, text)

    def test_panel_cmd_rejects_level3_with_403(self):
        sid = self.session()
        own = {"X-RZ-Panel": sid, "Origin": "http://127.0.0.1:%d" % self.port}
        for name in ("stop", "token.rotate", "kill", "git.force-push", "git.branch-delete", "stato.set", "state.read",
                     "pulizia.task", "ram.release", "batch.merge"):
            r, data = self.req("POST", "/cmd", {"name": name, "args": {}}, own)
            self.assertEqual(403, r.status, name)
            self.assertIn("solo da terminale", json.loads(data)["error"])
        r, data = self.req("POST", "/cmd", {"name": "gate.start", "args": {"op": "merge", "task": "T1"}}, own)
        self.assertEqual(403, r.status)  # only batch close is a panel action of the gate
        self.assertEqual([], self.calls)
        r, data = self.req("POST", "/cmd", {"name": "pause", "args": {}}, own)
        self.assertEqual(200, r.status)
        self.assertEqual(["pause"], self.calls)

        # the master token sent by a browser (Origin present) is a panel call too
        r, _ = self.req("POST", "/cmd", {"name": "stop", "args": {}},
                        {"X-RZ-Token": TOK, "Origin": "http://127.0.0.1:%d" % self.port})
        self.assertEqual(403, r.status)
        r, _ = self.req("POST", "/cmd", {"name": "pause", "args": {}}, {"X-RZ-Panel": sid, "Origin": "http://evil.example"})
        self.assertEqual(403, r.status)
        self.assertEqual(["pause"], self.calls)
        r, _ = self.req("POST", "/cmd", {"name": "stop", "args": {}}, {"X-RZ-Token": TOK})
        self.assertEqual(200, r.status)  # the terminal keeps every level

    def test_panel_403_on_auto_command_is_audited(self):
        sid = self.session()
        own = {"X-RZ-Panel": sid, "Origin": "http://127.0.0.1:%d" % self.port}
        r, _ = self.req("POST", "/cmd", {"name": "auto.mode", "args": {"id": "nessuna", "modalita": "armata"}}, own)
        self.assertEqual(403, r.status)
        with open(os.path.join(self.data, "rz-registro.log"), encoding="utf-8") as f:
            self.assertRegex(f.read(), "AUTO DENIED panel auto.mode")
        self.mod.revoke_all()
        r, _ = self.req("POST", "/cmd", {"name": "pause", "args": {}}, own)
        self.assertEqual(401, r.status)

    def test_secret_never_reaches_state_or_timeline(self):
        sid = self.session()
        r, data = self.req("POST", "/cmd", {"name": "pannello.event", "args": {
            "hook_event_name": "PostToolUse", "session_id": "s1", "cwd": "C:\\x\\.claude\\worktrees\\T1",
            "tool_name": "Bash", "tool_input": {"command": "echo %s ghp_%s" % (TOK, "z" * 36)}}}, {"X-RZ-Token": TOK})
        self.assertEqual(200, r.status, data)
        for path in ("/panel/state", "/panel/task/T1"):
            r, body = self.req("GET", path, headers={"X-RZ-Panel": sid})
            self.assertEqual(200, r.status, path)
            text = body.decode("utf-8")
            self.assertNotIn(TOK, text)
            self.assertNotIn("z" * 36, text)
            self.assertNotIn("q" * 24, text)  # secrets in STATO.json notes are censored for the page too
            self.assertIn("T1", text)
        st = json.loads(self.req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[1])["data"]
        self.assertIn("cache", st)
        self.assertIn("cost", st)
        r, _ = self.req("GET", "/panel/task/..%2F..%2Fetc", headers={"X-RZ-Panel": sid})
        self.assertEqual(400, r.status)

    def test_stream_falls_back_to_poll(self):
        page = pannello.page_html()
        self.assertIn("POLL_MS = 3000", page)
        self.assertIn("startPolling()", page)  # called when the stream fails or ends
        sid = self.session()
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        conn.request("GET", "/panel/stream", headers={"Host": "127.0.0.1:%d" % self.port, "X-RZ-Panel": sid})
        r = conn.getresponse()
        self.assertEqual(200, r.status)
        self.assertTrue(r.getheader("Content-Type").startswith("text/event-stream"))
        t0 = time.time()
        self.mod.handle("event", {"hook_event_name": "Stop", "session_id": "s9", "cwd": "C:\\w\\.claude\\worktrees\\T7"})
        line = b""
        while b"T7" not in line and time.time() - t0 < 3:
            line = r.fp.readline()
        self.assertIn(b"T7", line)
        self.assertLess(time.time() - t0, 3.0)
        self.mod.revoke_all()  # a revoked session ends the open stream, not only new requests
        t1 = time.time()
        rest = r.read()
        self.assertLess(time.time() - t1, 3.0)
        self.assertNotIn(TOK.encode(), rest)
        conn.close()


class DaemonPanelTests(unittest.TestCase):
    """Production path: `rz serve` with the pannello module, `rz panel`, the hook, level 4 CLI and token rotate."""

    def test_daemon_serves_panel_end_to_end(self):
        import re
        import subprocess
        import sys
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        with open(cfg, encoding="utf-8") as f:
            text = f.read().replace("modules = []", 'modules = ["pannello"]')
        with open(cfg, "w", encoding="utf-8", newline="\n") as f:
            f.write(text + '[prezzi."m-known"]\ninput = 3.0\noutput = 15.0\ncache_read = 0.3\n')
        import state
        support.write_json(os.path.join(data, "STATO.json"), state.new_state())
        env = support.env_for(cfg, data, port)
        support.start_daemon(self, env, data)
        r = support.run_rz(["panel"], env)
        self.assertEqual(0, r.returncode, r.stderr)
        code = re.search(r"/panel#c=([A-Za-z0-9_-]+)", r.stdout).group(1)
        host = {"Host": "127.0.0.1:%d" % port}

        def req(method, path, body=None, headers=None):
            conn = http.client.HTTPConnection("127.0.0.1", port, timeout=10)
            h = dict(host, **(headers or {}))
            if body is not None:
                h["Content-Type"] = "application/json"
            conn.request(method, path, body=json.dumps(body).encode() if body is not None else None, headers=h)
            resp = conn.getresponse()
            raw = resp.read()
            conn.close()
            return resp.status, raw
        status, raw = req("POST", "/panel/session", {"code": code})
        self.assertEqual(200, status, raw)
        sid = json.loads(raw)["data"]["session"]
        self.assertEqual(200, req("GET", "/panel")[0])
        hook = os.path.join(support.RZ_DIR, "hooks", "rz_hook.py")
        t0 = time.time()
        subprocess.run([sys.executable, "-I", hook], input=json.dumps({"hook_event_name": "PostToolUse", "session_id": "s5",
                       "cwd": "C:\\r\\.claude\\worktrees\\T55", "tool_name": "Bash"}).encode(), env=env, timeout=10)
        seen = False
        while time.time() - t0 < 3 and not seen:
            seen = b"T55" in req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[1]
        self.assertTrue(seen, "hook event not on the panel within 3 s")
        for name in ("stop", "token.rotate", "stato.set"):
            self.assertEqual(403, req("POST", "/cmd", {"name": name, "args": {}}, {"X-RZ-Panel": sid})[0], name)
        r = support.run_rz(["stato", "set", "risorse.max_task", "2"], env)
        self.assertEqual(0, r.returncode, r.stderr)
        c = re.search(r"--confirm (\w+)", r.stdout).group(1)
        r = support.run_rz(["stato", "set", "risorse.max_task", "2", "--confirm", c, "--type", "risorse.max_task",
                            "--why", "prova"], env)
        self.assertEqual(0, r.returncode, r.stderr)
        r = support.run_rz(["kill", "4"], env)
        self.assertEqual(2, r.returncode)  # pid below the minimum: usage error, nothing closed
        old = ipc.read_token(data)
        r = support.run_rz(["token", "rotate"], env)
        c = re.search(r"--confirm (\w+)", r.stdout).group(1)
        r = support.run_rz(["token", "rotate", "--confirm", c, "--type", "token", "--why", "prova"], env)
        self.assertEqual(0, r.returncode, r.stderr)
        new = ipc.read_token(data)
        self.assertNotEqual(old, new)
        self.assertEqual(1, r.stdout.count(new))
        self.assertEqual(401, req("POST", "/cmd", {"name": "status", "args": {}}, {"X-RZ-Token": old})[0])
        self.assertEqual(401, req("GET", "/panel/state", headers={"X-RZ-Panel": sid})[0])  # sessions die with the token
        self.assertEqual(0, support.run_rz(["status"], env).returncode)
        log = support.read_text(os.path.join(data, "rz.log"))
        self.assertNotIn(new, log)


if __name__ == "__main__":
    unittest.main()
