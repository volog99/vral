"""Loopback IPC: Host check on every route, token, JSON-only POST, no CORS, token file, single instance."""
import http.client
import json
import os
import threading
import unittest

import support
import daemon
import ipc

TOKEN = "ab" * 32


class ServerTests(unittest.TestCase):
    def setUp(self):
        self.calls = []

        def dispatch(name, args):
            self.calls.append((name, args))
            return {"echo": name}

        self.server = ipc.make_server(0, TOKEN, dispatch)
        self.port = self.server.server_address[1]
        t = threading.Thread(target=self.server.serve_forever, daemon=True)
        t.start()
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)

    def send(self, method="POST", path="/cmd", body=None, headers=None):
        if body is None:
            body = json.dumps({"name": "status", "args": {}}).encode()
        h = {"Host": "127.0.0.1:%d" % self.port, "Content-Type": "application/json", "X-RZ-Token": TOKEN}
        for k, v in (headers or {}).items():
            if v is None:
                h.pop(k, None)
            else:
                h[k] = v
        c = http.client.HTTPConnection("127.0.0.1", self.port, timeout=10)
        try:
            c.request(method, path, body=body if method == "POST" else None, headers=h)
            r = c.getresponse()
            raw = r.read()
            return r.status, (json.loads(raw) if raw else None), dict(r.getheaders())
        finally:
            c.close()

    def test_accepts_valid_request(self):
        status, body, _ = self.send()
        self.assertEqual(200, status)
        self.assertEqual({"ok": True, "code": 0, "data": {"echo": "status"}, "error": None}, body)
        status, _, _ = self.send(headers={"Host": "localhost:%d" % self.port})
        self.assertEqual(200, status)

    def test_rejects_missing_token(self):
        for tok in (None, "", "ab" * 31, TOKEN.upper(), TOKEN + "x"):
            status, body, _ = self.send(headers={"X-RZ-Token": tok})
            self.assertEqual(401, status, tok)
            self.assertFalse(body["ok"])
        self.assertEqual([], self.calls)

    def test_rejects_foreign_host_header(self):
        for host in ("evil.example:%d" % self.port, "127.0.0.1:%d" % (self.port + 1), "127.0.0.1",
                     "localhost.evil:%d" % self.port, "[::1]:%d" % self.port):
            status, _, _ = self.send(headers={"Host": host})
            self.assertEqual(403, status, host)
            status, _, _ = self.send(method="GET", path="/", headers={"Host": host})
            self.assertEqual(403, status, host)
        self.assertEqual([], self.calls)

    def test_rejects_non_json_content_type(self):
        for ct in (None, "text/plain", "application/x-www-form-urlencoded", "multipart/form-data",
                   "application/jsonp"):
            status, _, _ = self.send(headers={"Content-Type": ct})
            self.assertEqual(415, status, ct)
        status, _, _ = self.send(headers={"Content-Type": "application/json; charset=utf-8"})
        self.assertEqual(200, status)
        self.assertEqual(1, len(self.calls))

    def test_rejects_malformed_and_oversize_bodies(self):
        for body in (b"{", b"[]", b'{"name": 5}', b'{"name": "x y"}', b'{"name": "status", "args": []}',
                     b"\xff\xfe", b'{"name": "st\\u0000atus"}'):
            status, _, _ = self.send(body=body)
            self.assertEqual(400, status, body)
        status, _, _ = self.send(body=b" " * (ipc.MAX_BODY + 1))
        self.assertEqual(413, status)
        self.assertEqual([], self.calls)

    def test_get_and_other_routes_refused_without_cors(self):
        status, _, headers = self.send(method="GET", path="/cmd")
        self.assertEqual(405, status)
        status, _, headers = self.send(path="/other")
        self.assertEqual(404, status)
        self.assertFalse(any(k.lower().startswith("access-control") for k in headers))


class TokenFileTests(unittest.TestCase):
    def test_token_created_once_with_restricted_acl(self):
        d = support.tempdir(self)
        seen = []
        tok = ipc.ensure_token(d, runner=lambda argv: seen.append(argv) or 0, user="tester")
        self.assertRegex(tok, r"\A[0-9a-f]{64}\Z")
        if os.name == "nt":
            self.assertEqual(1, len(seen))
            self.assertEqual(["/inheritance:r", "/grant:r", "tester:F"], seen[0][2:])
            self.assertTrue(seen[0][0].lower().endswith("icacls.exe"))
        self.assertEqual(tok, ipc.ensure_token(d, runner=lambda argv: seen.append(argv) or 0, user="tester"))

    def test_icacls_failure_fails_closed(self):
        if os.name != "nt":
            self.skipTest("icacls only on Windows")
        d = support.tempdir(self)
        with self.assertRaises(ipc.IpcError):
            ipc.ensure_token(d, runner=lambda argv: 5, user="tester")
        self.assertFalse(os.path.exists(os.path.join(d, "token")))

    def test_malformed_token_file_fails_closed(self):
        d = support.tempdir(self)
        with open(os.path.join(d, "token"), "w", encoding="utf-8") as f:
            f.write("short\x00")
        with self.assertRaises(ipc.IpcError):
            ipc.ensure_token(d, runner=lambda argv: 0, user="tester")


class InstanceTests(unittest.TestCase):
    def test_second_instance_exits_on_lock(self):
        d = support.tempdir(self)
        port = support.free_port()
        cfg, data = support.write_config(d, port)
        support.write_json(os.path.join(data, "STATO.json"), support.legacy_state())
        env = support.env_for(cfg, data, port)
        support.start_daemon(self, env, data)
        second = support.run_rz(["serve"], env, timeout=30)
        self.assertEqual(3, second.returncode, second.stderr)
        self.assertIn("already running", second.stderr)
        self.assertEqual(0, support.run_rz(["status"], env).returncode)  # the first one still answers

    def test_in_process_lock_refuses_second_bind(self):
        d = support.tempdir(self)
        port = support.free_port()
        first = daemon.acquire_instance(port, d)
        self.addCleanup(first.release)
        with self.assertRaises(daemon.InstanceError):
            daemon.acquire_instance(port, d)


class SlowClientTests(unittest.TestCase):
    def test_stalled_body_does_not_hang_handler(self):
        import socket
        import time
        from unittest import mock
        with mock.patch.object(ipc, "REQUEST_TIMEOUT", 0.5):
            srv = ipc.make_server(0, TOKEN, lambda n, a: {})
        port = srv.server_address[1]
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        s = socket.create_connection(("127.0.0.1", port), timeout=5)
        self.addCleanup(s.close)
        s.sendall(("POST /cmd HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nContent-Type: application/json\r\n"
                   "Content-Length: 100\r\n\r\n" % port).encode("ascii"))
        t0 = time.time()
        try:
            s.recv(1024)  # the server must give up on the missing body and close
        except socket.timeout:
            self.fail("handler still waiting for the body after 5 s")
        self.assertLess(time.time() - t0, 4)


@unittest.skipUnless(os.name == "nt", "icacls only on Windows")
class TokenAclTests(unittest.TestCase):
    def test_existing_token_acl_reapplied(self):
        d = support.tempdir(self)
        path = os.path.join(d, "token")
        with open(path, "w", encoding="ascii") as f:
            f.write("ab" * 32)
        seen = []
        self.assertEqual("ab" * 32, ipc.ensure_token(d, runner=lambda a: seen.append(a) or 0, user="tester"))
        self.assertEqual(1, len(seen))
        self.assertEqual(path, seen[0][1])
        with self.assertRaises(ipc.IpcError):
            ipc.ensure_token(d, runner=lambda a: 5, user="tester")

    def test_new_token_restricted_before_visible(self):
        d = support.tempdir(self)
        path = os.path.join(d, "token")
        observed = []

        def runner(argv):
            observed.append((argv[1], os.path.exists(path)))
            return 0

        ipc.ensure_token(d, runner=runner, user="tester")
        self.assertEqual(1, len(observed))
        self.assertNotEqual(path, observed[0][0])
        self.assertFalse(observed[0][1])  # the final name appears only after the ACL is set
        self.assertEqual(["token"], os.listdir(d))


if __name__ == "__main__":
    unittest.main()
