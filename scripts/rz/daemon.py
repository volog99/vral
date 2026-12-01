"""rz daemon: single instance (port bind + named mutex), the only writer of STATO.json, tick loop of the enabled
modules, loopback IPC server, rotating log with secrets censored."""
import ctypes
import hashlib
import importlib
import logging
import os
import re
import socket
import sys
import threading
import time
from logging.handlers import RotatingFileHandler

import ipc
import state
import terminal
from modules.base import Context, Module

ACTIVE_BUSY = ("lanciata", "implementata", "in_review", "gate")
ERROR_ALREADY_EXISTS = 183
LOG_TAIL_MAX = 500


class InstanceError(Exception):
    pass


# ---- single instance --------------------------------------------------------------------------------------------

class InstanceLock:
    def __init__(self, sock, mutex):
        self.sock, self.mutex = sock, mutex

    def release(self):
        if self.mutex:
            ctypes.windll.kernel32.CloseHandle(self.mutex)
            self.mutex = None
        if self.sock is not None:
            try:
                self.sock.close()
            except OSError:
                pass
            self.sock = None


def _mutex_name(data_dir):
    digest = hashlib.sha256(os.path.normcase(os.path.abspath(data_dir)).encode("utf-8")).hexdigest()[:16]
    return "Local\\rz-" + digest


def acquire_instance(port, data_dir):
    """Primary lock: exclusive bind of the fixed port. Secondary (Windows): named mutex per data dir."""
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
        s.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
    try:
        s.bind(("127.0.0.1", port))
    except OSError:
        s.close()
        raise InstanceError("rz already running (port %d busy)" % port) from None
    mutex = None
    if os.name == "nt":
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.CreateMutexW.restype = ctypes.c_void_p
        k32.CreateMutexW.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_wchar_p]
        mutex = k32.CreateMutexW(None, 0, _mutex_name(data_dir))
        err = ctypes.get_last_error()
        if not mutex or err == ERROR_ALREADY_EXISTS:
            if mutex:
                ctypes.windll.kernel32.CloseHandle(ctypes.c_void_p(mutex))
            s.close()
            raise InstanceError("rz already running for this data dir (mutex held)")
        mutex = ctypes.c_void_p(mutex)
    return InstanceLock(s, mutex)


def pid_alive(pid):
    if not isinstance(pid, int) or isinstance(pid, bool) or pid <= 0:
        return False
    if os.name == "nt":
        k32 = ctypes.windll.kernel32
        h = k32.OpenProcess(0x1000, 0, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not h:
            return False
        code = ctypes.c_ulong()
        ok = k32.GetExitCodeProcess(h, ctypes.byref(code))
        k32.CloseHandle(h)
        return bool(ok) and code.value == 259  # STILL_ACTIVE
    try:
        os.kill(pid, 0)
        return True
    except ProcessLookupError:
        return False
    except PermissionError:
        return True


# ---- logging ----------------------------------------------------------------------------------------------------

SECRET_PATTERNS = [
    re.compile(r"\b\d{6,12}:AA[A-Za-z0-9_-]{30,}"),       # Telegram bot token
    re.compile(r"\bgh[pousr]_[A-Za-z0-9]{30,}"),          # GitHub tokens
    re.compile(r"\bsk-[A-Za-z0-9_-]{20,}"),               # API keys
    re.compile(r"(?i)(x-rz-token|authorization|password|secret)\s*[:=]\s*\S+"),
]


class RedactFilter(logging.Filter):
    def __init__(self, secrets_=()):
        super().__init__()
        self.secrets = [s for s in secrets_ if s]

    def redact(self, text):
        for s in self.secrets:
            text = text.replace(s, "[REDACTED]")
        for p in SECRET_PATTERNS:
            text = p.sub("[REDACTED]", text)
        return text

    def filter(self, record):
        record.msg = self.redact(record.getMessage())
        record.args = ()
        return True


def make_logger(path, secrets_=()):
    log = logging.getLogger("rz")
    log.handlers.clear()
    log.setLevel(logging.INFO)
    log.propagate = False
    os.makedirs(os.path.dirname(path), exist_ok=True)
    h = RotatingFileHandler(path, maxBytes=1024 * 1024, backupCount=3, encoding="utf-8")
    h.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(message)s"))
    flt = RedactFilter(secrets_)
    h.addFilter(flt)
    log.addHandler(h)
    return log, flt


# ---- daemon -----------------------------------------------------------------------------------------------------

def load_modules(names):
    out = []
    for n in names:
        try:
            mod = importlib.import_module("modules." + n)
        except ImportError:
            raise InstanceError("unknown module in config: %s" % n) from None
        cls = getattr(mod, "Module", None)
        if not (isinstance(cls, type) and issubclass(cls, Module)) or cls is Module:
            raise InstanceError("module %s defines no Module subclass" % n)
        out.append(cls())
    return out


class Daemon:
    def __init__(self, cfg, modules=(), log=None, redact=None):
        self.cfg = cfg
        self.store = state.StateStore(cfg.state_file)
        self.modules = {m.name: m for m in modules}
        self.log = log or logging.getLogger("rz")
        self.redact = redact or RedactFilter()
        self.paused = False
        self.started = time.time()
        self.stop_event = threading.Event()
        self.lock = threading.Lock()  # one command / tick at a time: single writer inside the process
        self.orphans = []
        self.server = None
        self.terminal = terminal.Terminal(
            data_dir=cfg.data_dir, repo=lambda: self.cfg.repo_main, read_state=self.store.read,
            update_state=self.store.update, dry_run=lambda: self.cfg.dry_run, paused=lambda: self.paused,
            on_rotate=self._token_rotated)
        self.ctx = Context(config=cfg, read_state=self.store.read, update_state=self.store.update,
                           dry_run=cfg.dry_run, log=self.log)
        for m in self.modules.values():  # modules whose commands need the state get the context before any tick
            if callable(getattr(m, "bind", None)):
                m.bind(self.ctx)
            if callable(getattr(m, "set_dispatch", None)):
                m.set_dispatch(self.dispatch)

    def _token_rotated(self, token):
        """New token live at once: the server refuses the old one, logs censor the new one, panel sessions end."""
        self.redact.secrets.append(token)
        if self.server is not None:
            ipc.set_token(self.server, token)
        if "pannello" in self.modules:
            self.modules["pannello"].token_rotated(token)
        self.log.info("token rotated")

    def status_info(self):
        st = self.store.read()
        counts = {}
        for t in st["task"].values():
            counts[t.get("stato", "?")] = counts.get(t.get("stato", "?"), 0) + 1
        return {"paused": self.paused, "dry_run": self.cfg.dry_run, "modules": sorted(self.modules),
                "port": self.cfg.port, "pid": os.getpid(), "uptime_s": int(time.time() - self.started),
                "tasks": counts, "orphans": self.orphans}

    def reconcile(self):
        """Tasks marked running whose process is gone are reported (DRY-RUN: the state is not changed)."""
        try:
            st = self.store.read()
        except state.StateError as e:
            self.log.warning("reconcile: state unreadable: %s", e)
            return []
        self.orphans = sorted(tid for tid, t in st["task"].items()
                              if t.get("stato") in ACTIVE_BUSY and t.get("pid") is not None and not pid_alive(t["pid"]))
        for tid in self.orphans:
            self.log.warning("reconcile: task %s is %s but pid is gone", tid, st["task"][tid].get("stato"))
        return self.orphans

    def tick(self):
        if self.paused:
            return []
        events = []
        for m in self.modules.values():
            try:
                if getattr(m, "lock_free", False) is True:  # network I/O: the module has its own locks
                    events.extend(m.tick(self.ctx) or [])
                else:
                    with self.lock:
                        events.extend(m.tick(self.ctx) or [])
            except Exception as e:  # one broken module never stops the others
                self.log.error("module %s tick failed: %s", m.name, type(e).__name__)
        tg = self.modules.get("telegram")
        for ev in events:
            self.log.info("event %s %s %s", ev.module, ev.kind, ev.task)
            if ev.kind == "cloud_alarm" and tg is not None and callable(getattr(tg, "alert", None)):
                try:  # outside the daemon lock: Telegram may be slow
                    tg.alert("cloud_alarm", ev.data)
                except Exception as e:  # never stops the tick; the event is already in the log
                    self.log.error("telegram alert %s failed: %s", ev.kind, type(e).__name__)
        return events

    # commands
    def dispatch(self, name, args):
        if isinstance(name, str) and name.startswith("ram.") and "ram" in self.modules:
            # the facts query can take minutes: never under the daemon lock; the daemon, not the caller, says paused
            try:
                return self.modules["ram"].handle(name[4:], dict(args or {}, _paused=bool(self.paused)))
            except state.StateError as e:
                raise ipc.CommandError(str(e), getattr(e, "code", 1)) from None
        if isinstance(name, str) and name.startswith("costi.") and "costi" in self.modules:
            # read-only transcript scan, can take long: never under the daemon lock
            return self.modules["costi"].handle(name[6:], dict(args or {}))
        if isinstance(name, str) and name.startswith("auto.") and "auto" in self.modules:
            # a run may call other daemon commands (they take the lock themselves): never under the daemon lock
            return self.modules["auto"].handle(name[5:], dict(args or {}))
        if isinstance(name, str) and name.startswith("telegram.") and "telegram" in self.modules:
            # network calls (up to the HTTP timeout per message): never under the daemon lock; the channel has its own
            return self.modules["telegram"].handle(name[9:], dict(args or {}))
        with self.lock:
            try:
                return self._dispatch(name, args)
            except state.StateError as e:
                raise ipc.CommandError(str(e), 1) from None

    def _dispatch(self, name, args):
        if name == "status":
            return self.status_info()
        if name in terminal.COMMANDS:
            return self.terminal.handle(name, args)
        if name in ("pause", "resume"):
            want = name == "pause"
            changed = self.paused != want
            self.paused = want
            self.ctx.paused = want
            if changed:
                self.log.info("%s", "paused" if want else "resumed")
            return {"paused": self.paused, "changed": changed}
        if name == "queue":
            st = self.store.read()
            return {"queue": [tid for tid, t in st["task"].items()
                              if t.get("stato") == "in_coda" and not t.get("parked")]}
        if name in ("park", "unpark"):
            tid = args.get("task")
            if name == "park":
                note = args.get("note")
                self.store.update(lambda st: state.park(st, tid, note))
            else:
                self.store.update(lambda st: state.unpark(st, tid))
            self.log.info("%s %s", name, tid)
            return {"task": tid, "parked": name == "park"}
        if name == "log.tail":
            n = args.get("lines", 50)
            if not isinstance(n, int) or isinstance(n, bool) or not 1 <= n <= LOG_TAIL_MAX:
                raise ipc.CommandError("lines must be 1..%d" % LOG_TAIL_MAX, 2)
            try:
                with open(self.cfg.log_file, encoding="utf-8", errors="replace") as f:
                    lines = f.readlines()[-n:]
            except OSError:
                lines = []
            return {"lines": [self.redact.redact(x.rstrip("\n")) for x in lines]}
        if name == "doctor":
            checks = []
            try:
                self.store.read(restore=False)
                checks.append("state: ok")
            except state.StateError as e:
                checks.append("state: FAIL %s" % e)
            checks.append("token: %s" % ("ok" if os.path.exists(self.cfg.token_file) else "FAIL missing"))
            checks.append("dry_run: %s" % self.cfg.dry_run)
            checks.append("modules: %s" % (", ".join(sorted(self.modules)) or "none"))
            checks.append("orphans: %s" % (", ".join(self.orphans) or "none"))
            for m in self.modules.values():
                if hasattr(m, "doctor_checks"):
                    try:
                        checks.extend(m.doctor_checks())
                    except Exception as e:  # a broken check is itself an anomaly
                        checks.append("%s: FAIL doctor check crashed (%s)" % (m.name, type(e).__name__))
            return {"checks": checks, "ok": not any("FAIL" in c for c in checks)}
        if name == "stop":
            self.log.info("stop requested")
            if "pannello" in self.modules:
                self.modules["pannello"].revoke_all()
            threading.Timer(0.2, self.stop_event.set).start()
            return {"stopping": True}
        if name == "state.read":
            return {"state": self.store.read()}
        if "." in name:
            mod, _, cmd = name.partition(".")
            if mod in self.modules:
                return self.modules[mod].handle(cmd, args)
        raise ipc.CommandError("unknown command: %s" % name, 2)


def serve(cfg, out=sys.stderr):
    """Run the daemon in the foreground. Exit codes: 0 stopped, 2 config/token, 3 another instance holds the lock."""
    try:
        inst = acquire_instance(cfg.port, cfg.data_dir)
    except InstanceError as e:
        print("rz: %s" % e, file=out)
        return 3
    try:
        try:
            token = ipc.ensure_token(cfg.data_dir)
        except (ipc.IpcError, OSError) as e:
            print("rz: %s" % e, file=out)
            return 2
        log, flt = make_logger(cfg.log_file, [token])
        try:
            mods = load_modules(cfg.modules)
        except InstanceError as e:
            print("rz: %s" % e, file=out)
            return 2
        d = Daemon(cfg, mods, log, flt)
        d.reconcile()
        panel = d.modules.get("pannello")
        srv = ipc.make_server(cfg.port, token, d.dispatch, sock=inst.sock, web=panel)
        inst.sock = None  # owned by the server now
        d.server = srv
        if panel is not None:
            panel.attach(d.status_info)
        threading.Thread(target=srv.serve_forever, kwargs={"poll_interval": 0.2}, daemon=True).start()
        log.info("rz started pid %d port %d dry_run %s modules %s", os.getpid(), cfg.port, cfg.dry_run,
                 ",".join(cfg.modules) or "none")
        try:
            while not d.stop_event.wait(cfg.tick_seconds):
                d.tick()
        except KeyboardInterrupt:
            pass
        srv.shutdown()
        srv.server_close()
        log.info("rz stopped")
        return 0
    finally:
        inst.release()
