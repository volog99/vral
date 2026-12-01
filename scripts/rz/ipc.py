"""Loopback IPC between the rz CLI and the daemon (spec 6b).

Server: 127.0.0.1:<port>, single route POST /cmd with JSON {name, args}. On EVERY request the Host header must be
127.0.0.1:<port> or localhost:<port> (DNS rebinding defence), the token header X-RZ-Token is compared with
hmac.compare_digest, the body must be Content-Type application/json. No CORS headers are ever sent.
Answer: {ok: bool, code: int, data: dict, error: str|null}. The token is never logged nor put in a URL.
"""
import hmac
import http.client
import json
import os
import re
import secrets
import socket
import subprocess
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

MAX_BODY = 64 * 1024
REQUEST_TIMEOUT = 10  # seconds a client may stall (headers or body) before the thread gives up
TOKEN_RE = re.compile(r"\A[0-9a-f]{64}\Z")
NAME_RE = re.compile(r"\A[a-z][a-z0-9_.-]{0,63}\Z")


class IpcError(Exception):
    pass


class DaemonDown(IpcError):
    pass


class CommandError(Exception):
    """Raised by a dispatcher: becomes {ok: false, code, error} with HTTP 200 (the request itself was valid)."""

    def __init__(self, msg, code=1):
        super().__init__(msg)
        self.code = code


# ---- token file -------------------------------------------------------------------------------------------------

def _icacls():
    root = os.environ.get("SystemRoot") or "C:\\Windows"
    return os.path.join(root, "System32", "icacls.exe")


def _run(argv):
    return subprocess.run(argv, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                          timeout=30, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)).returncode


def _restrict(path, runner, user):
    """Windows: ACL limited to the user (os.chmod is not enough). Raises IpcError when icacls fails."""
    if os.name != "nt":
        return
    who = user or os.environ.get("USERNAME") or ""
    rc = 1
    if who and not any(c in who for c in '\x00"\r\n'):
        try:
            rc = (runner or _run)([_icacls(), path, "/inheritance:r", "/grant:r", who + ":F"])
        except (OSError, subprocess.SubprocessError):
            rc = 1
    if rc != 0:
        raise IpcError("cannot restrict the token file ACL (icacls exit %s)" % rc)


def ensure_token(data_dir, runner=None, user=None):
    """Return the daemon token. An existing file gets the restrictive ACL again on every start; a new token is
    written to a temp name, restricted, then renamed to <data_dir>/token (never visible with inherited ACLs)."""
    path = os.path.join(data_dir, "token")
    if os.path.exists(path):
        try:
            with open(path, "rb") as f:
                tok = f.read(200).decode("ascii").strip()
        except (OSError, UnicodeDecodeError):
            raise IpcError("token file unreadable") from None
        if not TOKEN_RE.fullmatch(tok):
            raise IpcError("token file malformed (expected 64 hex chars); delete it to regenerate")
        _restrict(path, runner, user)
        return tok
    os.makedirs(data_dir, exist_ok=True)
    tok = secrets.token_hex(32)
    tmp = "%s.tmp-%d-%s" % (path, os.getpid(), os.urandom(4).hex())
    fd = os.open(tmp, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    try:
        with os.fdopen(fd, "w", encoding="ascii") as f:
            f.write(tok)
        _restrict(tmp, runner, user)
        os.rename(tmp, path)  # Windows: fails if the token appeared meanwhile (never overwritten)
    except BaseException:
        try:
            os.remove(tmp)
        except OSError:
            pass
        raise
    return tok


def read_token(data_dir):
    path = os.path.join(data_dir, "token")
    try:
        with open(path, "rb") as f:
            tok = f.read(200).decode("ascii").strip()
    except FileNotFoundError:
        raise DaemonDown("rz daemon not running (no token file)") from None
    except (OSError, UnicodeDecodeError):
        raise IpcError("token file unreadable") from None
    if not TOKEN_RE.fullmatch(tok):
        raise IpcError("token file malformed")
    return tok


# ---- server -----------------------------------------------------------------------------------------------------

class _Server(ThreadingHTTPServer):
    allow_reuse_address = False  # on Windows SO_REUSEADDR would let a second process share the port
    daemon_threads = True

    def server_bind(self):
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()


def set_token(srv, token):
    """Switch the accepted token at once (token rotate): the old one is refused from the next request."""
    if not TOKEN_RE.fullmatch(token or ""):
        raise IpcError("bad token")
    srv.rz_token = token.encode("ascii")


def make_server(port, token, dispatch, sock=None, web=None):
    """dispatch(name, args) -> dict, may raise CommandError. port 0 picks a free port (tests).
    With sock (an already bound socket, the instance lock) the server adopts it instead of binding again.
    web (the pannello module, optional): route(handler, method) -> bool serves /panel*; session_ok(sid) -> bool
    accepts a panel session on POST /cmd; panel_allowed(name, args) -> bool is the level 1-2 allowlist. A panel
    session, or any request with an Origin header (a browser), may only run allowlisted commands: others get 403."""
    if not TOKEN_RE.fullmatch(token or ""):
        raise IpcError("bad token")

    class Handler(BaseHTTPRequestHandler):
        server_version = "rz"
        timeout = REQUEST_TIMEOUT  # a body announced and never sent cannot pin a thread
        sys_version = ""

        def log_message(self, *args):  # never print request lines (headers stay out of logs)
            pass

        def _reply(self, status, ok, code, data=None, error=None):
            body = json.dumps({"ok": ok, "code": code, "data": data or {}, "error": error},
                              ensure_ascii=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)

        def send_bytes(self, status, ctype, body, headers=()):
            self.send_response(status)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            for k, v in headers:
                self.send_header(k, v)
            self.end_headers()
            self.wfile.write(body)

        def reply(self, status, ok, code, data=None, error=None):
            return self._reply(status, ok, code, data, error)

        def own_origin(self, origin):
            p = self.server.server_address[1]
            return origin in ("http://127.0.0.1:%d" % p, "http://localhost:%d" % p)

        def read_json(self):
            """(obj, None) or (None, (status, error)) with the same limits as /cmd."""
            ctype = (self.headers.get("Content-Type") or "").split(";")[0].strip().lower()
            if ctype != "application/json":
                return None, (415, "content type must be application/json")
            try:
                length = int(self.headers.get("Content-Length", ""))
            except ValueError:
                return None, (411, "content length required")
            if length < 0 or length > MAX_BODY:
                self.close_connection = True
                return None, (413, "body too large")
            try:
                return json.loads(self.rfile.read(length).decode("utf-8")), None
            except (ValueError, UnicodeDecodeError, RecursionError):
                return None, (400, "body is not JSON")

        def _host_ok(self):
            p = self.server.server_address[1]
            host = self.headers.get("Host", "")
            return host in ("127.0.0.1:%d" % p, "localhost:%d" % p) and len(self.headers.get_all("Host", [])) == 1

        def _refuse_other(self):
            if not self._host_ok():
                return self._reply(403, False, 403, error="forbidden host")
            return self._reply(405, False, 405, error="method not allowed")

        do_PUT = do_DELETE = do_PATCH = do_OPTIONS = do_HEAD = _refuse_other

        def do_GET(self):
            if self._host_ok() and web is not None and web.route(self, "GET"):
                return None
            return self._refuse_other()

        def do_POST(self):
            if not self._host_ok():
                return self._reply(403, False, 403, error="forbidden host")
            if self.path != "/cmd":
                if web is not None and web.route(self, "POST"):
                    return None
                return self._reply(404, False, 404, error="not found")
            origin = self.headers.get("Origin")
            browser = origin is not None or self.headers.get("Sec-Fetch-Mode") is not None
            if origin is not None and not self.own_origin(origin):
                return self._reply(403, False, 403, error="forbidden origin")
            if (self.headers.get("Sec-Fetch-Site") or "same-origin") not in ("same-origin", "none"):
                return self._reply(403, False, 403, error="forbidden origin")
            ctype = (self.headers.get("Content-Type") or "").split(";")[0].strip().lower()
            if ctype != "application/json":
                return self._reply(415, False, 415, error="content type must be application/json")
            try:
                length = int(self.headers.get("Content-Length", ""))
            except ValueError:
                return self._reply(411, False, 411, error="content length required")
            if length < 0 or length > MAX_BODY:
                if 0 < length <= 16 * MAX_BODY:
                    self.rfile.read(length)  # drain a moderately large body so the client sees the 413, not a reset
                self.close_connection = True
                return self._reply(413, False, 413, error="body too large")
            given = (self.headers.get("X-RZ-Token") or "").encode("utf-8", "replace")
            sid = self.headers.get("X-RZ-Panel")
            raw = self.rfile.read(length)
            if hmac.compare_digest(given, self.server.rz_token):
                from_panel = browser
            elif web is not None and sid and web.session_ok(sid):
                from_panel = True
            else:
                return self._reply(401, False, 401, error="bad token")
            try:
                msg = json.loads(raw.decode("utf-8"))
            except (ValueError, UnicodeDecodeError, RecursionError):
                return self._reply(400, False, 400, error="body is not JSON")
            if not isinstance(msg, dict) or not isinstance(msg.get("name"), str) or not NAME_RE.fullmatch(msg["name"]):
                return self._reply(400, False, 400, error="name must be a command name")
            args = msg.get("args", {})
            if not isinstance(args, dict):
                return self._reply(400, False, 400, error="args must be an object")
            if from_panel and (web is None or not web.panel_allowed(msg["name"], args)):
                return self._reply(403, False, 403, error="solo da terminale: comando non consentito dal pannello")
            try:
                data = dispatch(msg["name"], args)
            except CommandError as e:
                return self._reply(200, False, e.code, error=str(e))
            except Exception as e:  # a bad command must not kill the server
                return self._reply(500, False, 1, error="internal error: %s" % type(e).__name__)
            return self._reply(200, True, 0, data=data)

    if sock is not None:
        srv = _Server(("127.0.0.1", port), Handler, bind_and_activate=False)
        srv.socket.close()
        srv.socket = sock
        srv.server_address = sock.getsockname()
        srv.server_activate()
    else:
        srv = _Server(("127.0.0.1", port), Handler)
    set_token(srv, token)
    return srv


# ---- client -----------------------------------------------------------------------------------------------------

def call(port, token, name, args=None, timeout=15.0):
    """Send one command; return the decoded answer dict. DaemonDown when nobody listens on the port."""
    body = json.dumps({"name": name, "args": args or {}}, ensure_ascii=False).encode("utf-8")
    conn = http.client.HTTPConnection("127.0.0.1", port, timeout=timeout)
    try:
        conn.request("POST", "/cmd", body=body, headers={
            "Host": "127.0.0.1:%d" % port, "Content-Type": "application/json", "X-RZ-Token": token})
        r = conn.getresponse()
        raw = r.read(4 * 1024 * 1024)
    except (ConnectionRefusedError, ConnectionResetError, socket.timeout, OSError) as e:
        if isinstance(e, (ConnectionRefusedError,)) or getattr(e, "winerror", None) == 10061:
            raise DaemonDown("rz daemon not running") from None
        raise IpcError("rz daemon unreachable: %s" % type(e).__name__) from None
    finally:
        conn.close()
    try:
        ans = json.loads(raw.decode("utf-8"))
    except (ValueError, UnicodeDecodeError):
        raise IpcError("daemon answer is not JSON (HTTP %d)" % r.status) from None
    if not isinstance(ans, dict) or "ok" not in ans:
        raise IpcError("daemon answer malformed")
    return ans


if __name__ == "__main__":
    sys.exit("ipc.py is a library")
