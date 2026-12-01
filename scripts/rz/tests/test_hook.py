"""hooks/rz_hook.py: always exit 0 within 1 s and print nothing, whatever the daemon or the input does; with the
daemon up the event reaches pannello.event without the bulky tool output."""
import json
import os
import socket
import subprocess
import sys
import threading
import time
import unittest

import support
import ipc

HOOK = os.path.join(support.RZ_DIR, "hooks", "rz_hook.py")
TOK = "ef" * 32
PAYLOAD = {"hook_event_name": "PostToolUse", "session_id": "s1", "cwd": "C:\\r\\.claude\\worktrees\\T1",
           "tool_name": "Bash", "tool_input": {"command": "dir", "description": "Elenca file"},
           "tool_response": {"stdout": "x" * 200000}}


class HookTests(unittest.TestCase):
    def setUp(self):
        d = support.tempdir(self)
        self.port = support.free_port()
        cfg, self.data = support.write_config(d, self.port)
        self.env = support.env_for(cfg, self.data, self.port)

    def run_hook(self, stdin_bytes):
        t0 = time.time()
        p = subprocess.run([sys.executable, "-I", HOOK], input=stdin_bytes, capture_output=True, env=self.env,
                           timeout=10)
        return p, time.time() - t0

    def write_token(self):
        with open(os.path.join(self.data, "token"), "w", encoding="ascii") as f:
            f.write(TOK)

    def test_exit_0_when_daemon_down_within_1s(self):
        self.write_token()
        for stdin in (json.dumps(PAYLOAD).encode("utf-8"), b"", b"{not json", b"\xef\xbb\xbf" + json.dumps(PAYLOAD).encode(),
                      b"\x00" * 1000, b"[" * 100000, ("é" * 300000).encode("utf-8")):
            p, took = self.run_hook(stdin)
            self.assertEqual(0, p.returncode, stdin[:20])
            self.assertEqual(b"", p.stdout)
            self.assertEqual(b"", p.stderr)
            self.assertLess(took, 1.0, stdin[:20])
        os.remove(os.path.join(self.data, "token"))
        p, took = self.run_hook(json.dumps(PAYLOAD).encode())
        self.assertEqual(0, p.returncode)
        self.assertLess(took, 1.0)
        env = dict(self.env, RZ_CONFIG=os.path.join(self.data, "missing.toml"))
        env.pop("RZ_PORT")
        p = subprocess.run([sys.executable, "-I", HOOK], input=b"{}", capture_output=True, env=env, timeout=10)
        self.assertEqual(0, p.returncode)

    def test_exit_0_within_1s_when_daemon_stalls(self):
        self.write_token()
        s = socket.socket()
        s.bind(("127.0.0.1", self.port))
        s.listen(5)  # accepts the connection and never answers
        self.addCleanup(s.close)
        p, took = self.run_hook(json.dumps(PAYLOAD).encode())
        self.assertEqual(0, p.returncode)
        self.assertLess(took, 1.0)

    def test_event_delivered_without_tool_output(self):
        self.write_token()
        got = []
        srv = ipc.make_server(self.port, TOK, lambda n, a: got.append((n, a)) or {})
        threading.Thread(target=srv.serve_forever, kwargs={"poll_interval": 0.05}, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        p, took = self.run_hook(json.dumps(PAYLOAD).encode())
        self.assertEqual(0, p.returncode)
        self.assertEqual(1, len(got))
        name, args = got[0]
        self.assertEqual("pannello.event", name)
        self.assertEqual("PostToolUse", args["hook_event_name"])
        self.assertEqual("Elenca file", args["tool_input"]["description"])
        self.assertNotIn("tool_response", args)


if __name__ == "__main__":
    unittest.main()
