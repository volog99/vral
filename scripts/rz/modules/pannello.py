"""Module pannello (spec 6c): event archive fed by the Claude Code hooks, cache/cost figures, the control page.

HTTP lives on the same loopback server as the CLI (ipc.make_server(..., web=Module)), so Host and token checks are the
ipc ones. The page never holds the rz token: `rz panel` asks the daemon for a one-use code (CODE_TTL_S) and prints
http://127.0.0.1:<port>/panel#c=<code>; the fragment never reaches the server, a log or a Referer. The page trades
the code for a panel session (random 256 bit, idle IDLE_S, at most SESSION_MAX_S) sent in the X-RZ-Panel header.
Sessions die on revoke_all() (token rotate, stop) and an open stream ends at the next tick. A panel session (or any
browser request) may only run the level 1-2 commands of PANEL_CMDS; everything else answers 403 "solo da terminale".
All data reaches the page censored (events.redact) and is rendered with textContent only. Costs are estimates from
[prezzi.<model>] in rz.toml (USD per million tokens), "sconosciuto" when a model is missing: no cap, no block.
"""
import hashlib
import base64
import hmac
import json
import os
import re
import secrets
import threading
import time
from urllib.parse import unquote

import events as ev_store
from ipc import CommandError
from modules import auto
from modules.base import Module as BaseModule

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PAGE = os.path.join(HERE, "panel", "index.html")
CODE_TTL_S = 60
IDLE_S = 3600
SESSION_MAX_S = 12 * 3600
STREAM_MAX_S = 600
KEEPALIVE_S = 15
TTL_S = {"5m": 300, "1h": 3600}
PANEL_CMDS = {"pause": 1, "resume": 1, "status": 1, "queue": 1, "gate.job": 1, "pannello.refresh": 1,
              "pannello.export": 1, "pannello.ack": 1, "pannello.queue_move": 1, "park": 2, "unpark": 2}
PANEL_GATE_OPS = ("close",)  # "Chiudi batch ora"; merge/prove stay in the terminal
WORKTREE_RE = re.compile(r"[\\/]\.claude[\\/]worktrees[\\/]([A-Za-z0-9][A-Za-z0-9._-]{0,63})(?:[\\/]|$)")
HOOK_KINDS = {"PreToolUse": "tool", "PostToolUse": "tool", "SubagentStart": "subagent_start",
              "SubagentStop": "subagent_stop", "UserPromptSubmit": "message", "Notification": "message"}
PRICE_KEYS = ("input", "cache_read", "cache_write_5m", "cache_write_1h", "output", "thinking")


# ---- pure figures ---------------------------------------------------------------------------------------------

def _u(e):
    u = e.get("usage") if isinstance(e, dict) else None
    return u if isinstance(u, dict) else None


def cache_stats(events, now=None):
    """reuse_pct = read / (read + written + fresh) * 100; None when nothing was read or written."""
    read = written = fresh = 0
    last = None
    for e in events:
        u = _u(e)
        if not u:
            continue
        read += u.get("cache_read", 0)
        written += u.get("cache_write_5m", 0) + u.get("cache_write_1h", 0)
        fresh += u.get("input", 0)
        if u.get("cache_write_5m", 0) or u.get("cache_write_1h", 0):
            last = e
    total = read + written + fresh
    ttl = expires = None
    if last is not None:
        ttl = "1h" if _u(last).get("cache_write_1h", 0) else "5m"
        now = time.time() if now is None else now
        expires = max(0, int(TTL_S[ttl] - (now - float(last.get("ts", 0)))))
    return {"reuse_pct": (100.0 * read / total) if total else None, "read": read, "written": written,
            "fresh": fresh, "ttl": ttl, "expires_in_s": expires}


def _price(table, model):
    p = table.get(model) if isinstance(table, dict) and isinstance(model, str) else None
    if not isinstance(p, dict):
        return None
    out = {}
    for k in PRICE_KEYS:
        v = p.get(k, p.get("output") if k == "thinking" else None)
        if isinstance(v, bool) or not isinstance(v, (int, float)) or v < 0 or v != v:
            return None
        out[k] = float(v)
    return out


def cost(events, price_table):
    """Estimated cost; total is "sconosciuto" when any event with usage has a model missing from the table."""
    by_type = {k: 0.0 for k in PRICE_KEYS}
    saving = 0.0
    unknown = set()
    for e in events:
        u = _u(e)
        if not u:
            continue
        p = _price(price_table, e.get("model"))
        if p is None:
            unknown.add(e.get("model") if isinstance(e.get("model"), str) and e.get("model") else "?")
            continue
        for k in PRICE_KEYS:
            by_type[k] += u.get(k, 0) * p[k] / 1e6
        saving += u.get("cache_read", 0) * (p["input"] - p["cache_read"]) / 1e6
    known = sum(by_type.values())
    return {"total": "sconosciuto" if unknown else known, "known_total": known, "by_type": by_type,
            "cache_saving": saving, "unknown_models": sorted(unknown), "currency": "USD", "source": "stima"}


def page_html():
    with open(PAGE, encoding="utf-8") as f:
        return f.read()


def _csp(page):
    def h(tag):
        m = re.search(r"<%s>(.*?)</%s>" % (tag, tag), page, re.S)
        return "'sha256-%s'" % base64.b64encode(hashlib.sha256(m.group(1).encode("utf-8")).digest()).decode() \
            if m else "'none'"
    return ("default-src 'none'; script-src %s; style-src %s; connect-src 'self'; img-src 'self'; "
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'" % (h("script"), h("style")))


def censor(obj, secrets_=(), depth=0):
    if depth > 30:
        return "[troppo annidato]"
    if isinstance(obj, str):
        return ev_store.redact(obj, secrets_)
    if isinstance(obj, dict):
        return {ev_store.redact(str(k), secrets_): censor(v, secrets_, depth + 1) for k, v in obj.items()}
    if isinstance(obj, list):
        return [censor(v, secrets_, depth + 1) for v in obj]
    return obj


def from_hook(p, now):
    """Claude Code hook payload -> archive event (only the fields the hook forwards; text is censored later)."""
    name = p.get("hook_event_name")
    ti = p.get("tool_input") if isinstance(p.get("tool_input"), dict) else {}
    ev = {"ts": now, "kind": HOOK_KINDS.get(name, "system"), "session_id": p.get("session_id"),
          "agent": p.get("agent_type"), "model": p.get("model")}
    m = WORKTREE_RE.search(str(p.get("cwd") or ""))
    if m:
        ev["task"] = m.group(1)
    tool = p.get("tool_name")
    if tool:
        what = ti.get("description") or ti.get("command") or ti.get("file_path") or ti.get("subagent_type") or ""
        ev["command"] = "%s: %s" % (tool, what) if what else str(tool)
    elif name:
        ev["command"] = str(name)
    if name == "PostToolUse":
        ev["outcome"] = "errore" if p.get("error") else "ok"
    text = p.get("prompt") or p.get("message")
    if text:
        ev["text"] = text
    return {k: v for k, v in ev.items() if v not in (None, "")}


class Module(BaseModule):
    name = "pannello"

    def __init__(self, clock=time.time, stream_tick=1.0, events_path=None, code_ttl=CODE_TTL_S):
        self.clock, self.stream_tick, self.events_path, self.code_ttl = clock, stream_tick, events_path, code_ttl
        self.lock = threading.Lock()
        self.codes, self.sessions, self.acks = {}, {}, set()
        self.generation = 0
        self.ctx = self.store = self.status_fn = None
        self.port = 0
        self.secrets = []

    # wiring
    def bind(self, ctx):
        self.ctx = ctx
        cfg = ctx.config
        self.port = getattr(cfg, "port", 0)
        try:
            with open(cfg.token_file, encoding="ascii") as f:
                self.secrets = [f.read(200).strip()]
        except (OSError, UnicodeDecodeError, AttributeError):
            self.secrets = []
        self.store = ev_store.EventStore(self.events_path or os.path.join(cfg.data_dir, "eventi.jsonl"),
                                         secrets=self.secrets, clock=self.clock)

    def attach(self, status_fn):
        """status_fn() -> the daemon status dict, without the daemon lock (a /cmd may hold it)."""
        self.status_fn = status_fn

    def token_rotated(self, token):
        """The old token stops being censored only after the new one is: both stay in the list."""
        self.secrets = [token] + self.secrets[:4]
        self.store.set_secrets(self.secrets)
        self.revoke_all()

    # sessions
    def open_code(self):
        code = secrets.token_urlsafe(24)
        with self.lock:
            now = self.clock()
            self.codes = {c: t for c, t in self.codes.items() if t > now}
            self.codes[code] = now + self.code_ttl
        return code

    def _take_code(self, code):
        if not isinstance(code, str) or not 8 <= len(code) <= 64:
            return False
        with self.lock:
            now = self.clock()
            for c, exp in list(self.codes.items()):
                if hmac.compare_digest(c.encode(), code.encode()):
                    del self.codes[c]  # one use, even when expired
                    return exp > now
        return False

    def session_ok(self, sid):
        if not isinstance(sid, str) or len(sid) != 64:
            return False
        with self.lock:
            now = self.clock()
            for s, rec in list(self.sessions.items()):
                if hmac.compare_digest(s.encode(), sid.encode()):
                    if now - rec["created"] > SESSION_MAX_S or now - rec["last"] > IDLE_S:
                        del self.sessions[s]
                        return False
                    rec["last"] = now
                    return True
        return False

    def revoke_all(self):
        with self.lock:
            self.sessions.clear()
            self.codes.clear()
            self.generation += 1

    def panel_allowed(self, name, args):
        if name == "gate.start":
            return isinstance(args, dict) and args.get("op") in PANEL_GATE_OPS
        if isinstance(name, str) and name.startswith("auto."):
            ok = isinstance(args, dict) and auto.panel_ok(name, args)  # level 1-2 only; armata is terminal-only
            if not ok:
                d = getattr(getattr(self.ctx, "config", None), "data_dir", None)
                if isinstance(d, str) and d:
                    auto.audit_denied(d, "AUTO DENIED panel %s id=%s" % (
                        name, args.get("id") if isinstance(args, dict) else "-"))
            return ok
        return name in PANEL_CMDS

    def auto_view(self):
        try:
            return censor(auto.snapshot(self.ctx.read_state()), self.secrets)
        except (auto.RegistryError, Exception) as e:  # the page shows the failure instead of stale data
            return {"automazioni": [], "errore": "registro illeggibile: %s" % type(e).__name__}

    # commands
    def handle(self, cmd, args):
        if cmd == "event":
            try:
                rec = self.store.append(args if "kind" in args else from_hook(args, self.clock()))
            except ValueError as e:
                raise CommandError("bad event: %s" % e, 2) from None
            return {"stored": True, "kind": rec["kind"]}
        if cmd == "open":
            code = self.open_code()
            return {"url": "http://127.0.0.1:%d/panel#c=%s" % (self.port, code), "expires_in": self.code_ttl}
        if cmd == "export":
            return {"task": args.get("task"), "events": self._timeline(args.get("task"))}
        if cmd == "ack":
            a = args.get("avviso")
            if not isinstance(a, str) or not 1 <= len(a) <= 120:
                raise CommandError("avviso must be a short text", 2)
            with self.lock:
                self.acks.add(ev_store.clean(a, 120, self.secrets))
            return {"acked": True}
        if cmd == "refresh":
            return {"refreshed": True}
        if cmd == "queue_move":
            raise CommandError("spostamento in coda non ancora disponibile (tappa lancio)", 1)
        if cmd == "prune":
            days = args.get("days")
            try:
                return {"pruned": self.store.prune(days)}
            except ValueError as e:
                raise CommandError(str(e), 2) from None
        if cmd == "state":
            return self.panel_state()
        raise CommandError("unknown command: pannello.%s" % cmd, 2)

    def _timeline(self, task):
        try:
            return self.store.task_timeline(task)
        except ValueError as e:
            raise CommandError(str(e), 2) from None

    def panel_state(self):
        try:
            st = self.ctx.read_state()
        except Exception as e:  # the page shows the failure instead of stale data
            st = {"errore": "stato illeggibile: %s" % type(e).__name__}
        status = {}
        if self.status_fn is not None:
            try:
                status = self.status_fn()
            except Exception as e:
                status = {"errore": type(e).__name__}
        evs = self.store.query(limit=2000)
        prices = getattr(self.ctx.config, "prezzi", {}) or {}
        groups = {}
        for e in evs:
            for key in ("session_id", "task", "agent", "model"):
                if e.get(key):
                    groups.setdefault(key, {}).setdefault(e[key], []).append(e)
        sessions = []
        for sid, lst in sorted(groups.get("session_id", {}).items(), key=lambda kv: -kv[1][-1]["ts"]):
            last = lst[-1]
            sessions.append({"session_id": sid, "task": last.get("task"), "agent": last.get("agent"),
                             "model": next((e["model"] for e in reversed(lst) if e.get("model")), None),
                             "start": lst[0]["ts"], "last": last["ts"], "last_command": last.get("command"),
                             "last_outcome": last.get("outcome"), "cache": cache_stats(lst, self.clock()),
                             "cost": cost(lst, prices)["total"]})
        try:
            summaries = self.store.summaries()
        except ValueError:
            summaries = {"errore": "riepiloghi illeggibili"}
        with self.lock:
            acks = sorted(self.acks)
        return censor({"status": status, "state": st, "events": evs[-200:], "sessions": sessions[:20],
                       "cache": cache_stats(evs, self.clock()), "cost": cost(evs, prices),
                       "cost_by": {k: {n: cost(v, prices)["total"] for n, v in groups.get(k, {}).items()}
                                   for k in ("task", "agent", "model")},
                       "summaries": summaries, "acks": acks, "now": self.clock(), "version": self.store.version,
                       "auto": self.auto_view()},
                      self.secrets)

    # HTTP (called by ipc after the Host check)
    def route(self, h, method):
        path = h.path.split("?", 1)[0]
        if method == "GET" and path == "/panel":
            page = page_html()
            h.send_bytes(200, "text/html; charset=utf-8", page.encode("utf-8"), [
                ("Content-Security-Policy", _csp(page)), ("X-Frame-Options", "DENY"),
                ("Referrer-Policy", "no-referrer"), ("Cross-Origin-Opener-Policy", "same-origin")])
            return True
        if method == "POST" and path == "/panel/session":
            origin = h.headers.get("Origin")
            if origin is not None and not h.own_origin(origin):
                h.reply(403, False, 403, error="forbidden origin")
                return True
            body, err = h.read_json()
            if err:
                h.reply(err[0], False, err[0], error=err[1])
                return True
            if not isinstance(body, dict) or not self._take_code(body.get("code")):
                h.reply(401, False, 401, error="codice errato, scaduto o già usato: rilancia `rz panel`")
                return True
            sid = secrets.token_hex(32)
            with self.lock:
                now = self.clock()
                self.sessions[sid] = {"created": now, "last": now}
            h.reply(200, True, 0, data={"session": sid})
            return True
        if method != "GET" or not path.startswith("/panel/"):
            return False
        if not self.session_ok(h.headers.get("X-RZ-Panel")):
            h.reply(401, False, 401, error="sessione del pannello non valida")
            return True
        if path == "/panel/state":
            h.reply(200, True, 0, data=self.panel_state())
        elif path.startswith("/panel/task/"):
            tid = unquote(path[len("/panel/task/"):])
            try:
                tl = self.store.task_timeline(tid)
            except ValueError:
                h.reply(400, False, 400, error="task id non valido")
                return True
            prices = getattr(self.ctx.config, "prezzi", {}) or {}
            h.reply(200, True, 0, data=censor({"task": tid, "events": tl, "cache": cache_stats(tl, self.clock()),
                                               "cost": cost(tl, prices)}, self.secrets))
        elif path == "/panel/auto":
            h.reply(200, True, 0, data=self.auto_view())
        elif path == "/panel/stream":
            self._stream(h)
        else:
            h.reply(404, False, 404, error="not found")
        return True

    def _stream(self, h):
        sid = h.headers.get("X-RZ-Panel")
        gen = self.generation
        h.close_connection = True
        h.send_response(200)
        h.send_header("Content-Type", "text/event-stream; charset=utf-8")
        h.send_header("Cache-Control", "no-store")
        h.send_header("X-Content-Type-Options", "nosniff")
        h.end_headers()
        start = last_beat = time.monotonic()
        seen = -1
        try:
            while time.monotonic() - start < STREAM_MAX_S:
                if self.generation != gen or not self.session_ok(sid):
                    break  # revoked: the open stream ends too, not only new requests
                if self.store.version != seen:
                    seen = self.store.version
                    tail = censor(self.store.query(limit=20), self.secrets)
                    h.wfile.write(("data: %s\n\n" % json.dumps({"version": seen, "events": tail},
                                                               ensure_ascii=False)).encode("utf-8"))
                    h.wfile.flush()
                elif time.monotonic() - last_beat > KEEPALIVE_S:
                    h.wfile.write(b": keepalive\n\n")
                    h.wfile.flush()
                    last_beat = time.monotonic()
                time.sleep(self.stream_tick)
        except (OSError, ValueError):
            pass
