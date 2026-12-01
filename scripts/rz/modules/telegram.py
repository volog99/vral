"""telegram: the only rz path that sends to Telegram (absorbs postino.py, lettore.py and the tg-panel sender).

Fixed schema (plan, Global Constraints): title, then one line each for outcome, task, duration, tokens and cost, RAM
before/after, and the warning lines. Missing fields render as a dash, every value is HTML-escaped and cleaned by
code point, secrets are redacted per value before escaping, a message never exceeds MAX_CHARS UTF-16 units: surplus
warning lines become "+N altre", the outcome line is never cut. One pinned message is edited (only when the text
changes, at most once per min_edit_s); new messages only for events that need the owner (notify(action=True), e.g.
the costi cloud alarm); a 429 sets not_before = now + retry_after (clamped, also on load) and the message waits in a
persisted outbox, so a restart loses nothing; a queued message older than telegram_outbox_ttl_s is dropped.
Network calls never run under the daemon lock nor under the channel's state lock (see Channel).

Sending is dry-run unless the config sets telegram_armed = true AND dry_run = false. The token comes from
RYZHUK_TG_TOKEN / RYZHUK_TG_CHAT (environment, then HKCU\\Environment, as tgapi.get_creds) and is only held in memory:
never logged, never persisted, never returned by a command.
"""
import hashlib
import html
import json
import logging
import math
import os
import re
import threading
import time
import unicodedata
import urllib.error
import urllib.request

import ipc
from modules.base import Module as BaseModule

MAX_CHARS = 4096
FIELD_MAX = 300           # UTF-16 units of one escaped value
RETRY_AFTER_MAX = 600.0   # a bogus or huge retry_after is clamped: retrying early only earns another 429
RETRY_AFTER_DEFAULT = 5.0
ERROR_BACKOFF_S = 30.0
MAX_TRIES = 5             # permanent 4xx (not 429) of one new message
OUTBOX_MAX = 200
OUTBOX_TTL_S = 86400.0   # a queued message older than this is dropped (config telegram_outbox_ttl_s)
STATE_NAME = "telegram.json"
STATE_MAX_BYTES = 4 * 1024 * 1024
RESPONSE_MAX_BYTES = 1024 * 1024
DASH = "—"
WARN = "⚠️"
METHOD_RE = re.compile(r"\A[A-Za-z]{3,40}\Z")
HTML_METHODS = ("sendMessage", "editMessageText")


class TgError(Exception):
    def __init__(self, code, description, retry_after=None):
        super().__init__("%s: %s" % (code, description))
        self.code, self.description, self.retry_after = code, description, retry_after


def _redact(text, secrets=()):
    from daemon import SECRET_PATTERNS
    for s in secrets:
        if s:
            text = text.replace(s, "[REDACTED]")
    for p in SECRET_PATTERNS:
        text = p.sub("[REDACTED]", text)
    return text


def _redact_markup(html_text, secrets=()):
    """Redaction safe on finished HTML: a match keeps everything from its first '<' or '&' on (our own tags and
    entities), e.g. 'password=x</b>' -> '[REDACTED]</b>'."""
    from daemon import SECRET_PATTERNS
    for s in secrets:
        if s:
            html_text = html_text.replace(s, "[REDACTED]")

    def sub(m):
        cut = [i for i in (m.group(0).find("<"), m.group(0).find("&")) if i >= 0]
        return "[REDACTED]" + (m.group(0)[min(cut):] if cut else "")
    for p in SECRET_PATTERNS:
        html_text = p.sub(sub, html_text)
    return html_text


def _u16(s):
    return len(s.encode("utf-16-le", "surrogatepass")) // 2


# ---- formatters (pure) ------------------------------------------------------------------------------------------

def _clean(v):
    if v is None or isinstance(v, bool):
        return None
    if isinstance(v, float):
        if not math.isfinite(v):
            return None
        v = "%g" % v
    elif isinstance(v, int):
        v = str(v)
    elif not isinstance(v, str):
        return None
    out = []
    for ch in v[:4 * FIELD_MAX]:
        o, cat = ord(ch), unicodedata.category(ch)
        if cat in ("Cc", "Zl", "Zp"):
            out.append(" ")
        elif cat in ("Cf", "Cs", "Co", "Cn") or 0xFE00 <= o <= 0xFE0F or 0xE0100 <= o <= 0xE01EF:
            continue
        else:
            out.append(ch)
    s = " ".join("".join(out).split())
    return s or None


def _field(v):
    """One value: cleaned, secrets redacted on the plain text (never on finished HTML, where a key=value pattern would
    swallow a closing tag), then HTML-escaped and cut to FIELD_MAX."""
    s = _clean(v)
    if s is None:
        return DASH
    s = _redact(s)
    out, used = [], 0
    for ch in s:
        e = html.escape(ch, quote=False)
        if used + _u16(e) > FIELD_MAX - 1:
            out.append("…")
            break
        out.append(e)
        used += _u16(e)
    return "".join(out)


def _items(v):
    return [x for x in v if _clean(x) is not None] if isinstance(v, list) else []


def _render(title, label, what, d, warnings):
    base = "\n".join([
        "<b>%s</b>" % title,
        "✅ Esito: <b>%s</b>" % _field(d.get("esito")),
        "\U0001F4E6 %s: %s" % (label, what),
        "⏱ Durata: %s" % _field(d.get("durata")),
        "\U0001F9E0 Token: %s · Costo: %s" % (_field(d.get("token")), _field(d.get("costo"))),
        "\U0001F4BE RAM: %s → %s" % (_field(d.get("ram_prima")), _field(d.get("ram_dopo"))),
    ])
    if not warnings:
        return base + "\n%s %s" % (WARN, DASH)
    more = "\n%s +%%d altre" % WARN
    used, shown = _u16(base), []
    for i, w in enumerate(warnings):
        line = "\n%s %s" % (WARN, _field(w))
        reserve = _u16(more % len(warnings)) if i + 1 < len(warnings) else 0
        if used + _u16(line) + reserve > MAX_CHARS:
            break
        shown.append(line)
        used += _u16(line)
    hidden = len(warnings) - len(shown)
    return base + "".join(shown) + (more % hidden if hidden else "")


def _parked(d):
    return ["parcheggiata: %s" % _clean(x) for x in _items(d.get("parcheggiate"))]


def format_task_closed(t):
    t = t if isinstance(t, dict) else {}
    return _render("Task chiusa", "Task", _field(t.get("task")), t, _parked(t) + _items(t.get("avvisi")))


def format_batch_closed(b):
    b = b if isinstance(b, dict) else {}
    tasks = ", ".join(_clean(x) for x in _items(b.get("tasks"))) or None
    what = "%s · task: %s" % (_field(b.get("area")), _field(tasks))
    return _render("Batch chiuso", "Batch", what, b, _parked(b) + _items(b.get("avvisi")))


def format_daily(d):
    d = d if isinstance(d, dict) else {}
    tasks = ", ".join(_clean(x) for x in _items(d.get("tasks"))) or None
    return _render("Riepilogo del giorno %s" % _field(d.get("data")), "Task", _field(tasks), d,
                   _parked(d) + _items(d.get("avvisi")))


def format_cloud_alarm(a):
    """Cloud alarm raised by costi (spent + active estimates >= threshold, or an unreadable figure)."""
    a = a if isinstance(a, dict) else {}
    usd, soglia = a.get("usd"), a.get("soglia")
    imp = ("%.2f USD impegnato" % usd) if _clean(usd) is not None else "illeggibile"
    d = {"esito": "allarme cloud", "costo": imp}
    warn = ["cloud usd impegnato %s, soglia %s" % (imp, ("%.2f" % soglia) if _clean(soglia) is not None else DASH)]
    return _render("Allarme cloud", "Cloud", _field(imp), d, warn)


FORMATS = {"task_closed": format_task_closed, "batch_closed": format_batch_closed, "daily": format_daily,
           "cloud_alarm": format_cloud_alarm}


# ---- credentials and API ----------------------------------------------------------------------------------------

def _registry_creds():
    try:
        import winreg
    except ImportError:
        return None, None
    vals = {}
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, "Environment") as k:
        for name in ("RYZHUK_TG_TOKEN", "RYZHUK_TG_CHAT"):
            try:
                vals[name] = winreg.QueryValueEx(k, name)[0]
            except OSError:
                vals[name] = None
    return vals["RYZHUK_TG_TOKEN"], vals["RYZHUK_TG_CHAT"]


def get_creds(environ=None, registry=None):
    """(token, chat): environment first, then HKCU\\Environment (same source as tgapi.get_creds). Never printed."""
    env = os.environ if environ is None else environ
    token, chat = env.get("RYZHUK_TG_TOKEN") or None, env.get("RYZHUK_TG_CHAT") or None
    if not (token and chat):
        try:
            rt, rc = (registry or _registry_creds)()
        except Exception:  # unreadable registry: no credentials, the module stays unarmed
            rt, rc = None, None
        token, chat = token or rt or None, chat or rc or None
    return (token if isinstance(token, str) else None), (str(chat) if chat is not None else None)


class TgApi:
    """Thin Bot API client; the token never appears in exceptions or repr."""

    def __init__(self, token, chat, opener=None):
        self._token, self._chat, self._opener = token, str(chat), opener

    def __repr__(self):
        return "TgApi(<redacted>)"

    def _scrub(self, s):
        return _redact(str(s), (self._token,))[:300]

    def call(self, method, payload):
        if not isinstance(method, str) or not METHOD_RE.fullmatch(method):
            raise TgError(0, "bad method")
        body = dict(payload or {}, chat_id=self._chat)
        if method in HTML_METHODS:
            body.update(parse_mode="HTML", disable_web_page_preview=True)
        opener = self._opener or urllib.request.urlopen
        try:
            req = urllib.request.Request("https://api.telegram.org/bot%s/%s" % (self._token, method),
                                         json.dumps(body).encode("utf-8"),
                                         {"Content-Type": "application/json; charset=utf-8"})
            with opener(req, timeout=15) as r:
                data = json.loads(r.read(RESPONSE_MAX_BYTES).decode("utf-8"))
        except urllib.error.HTTPError as e:
            try:
                d = json.loads(e.read(RESPONSE_MAX_BYTES).decode("utf-8"))
            except Exception:
                d = {}
            d = d if isinstance(d, dict) else {}
            p = d.get("parameters") if isinstance(d.get("parameters"), dict) else {}
            raise TgError(e.code, self._scrub(d.get("description") or "http error"), p.get("retry_after")) from None
        except Exception as e:
            raise TgError(0, self._scrub("%s: %s" % (type(e).__name__, e))) from None
        if not isinstance(data, dict) or not data.get("ok"):
            d = data if isinstance(data, dict) else {}
            p = d.get("parameters") if isinstance(d.get("parameters"), dict) else {}
            code = d.get("error_code") if isinstance(d.get("error_code"), int) else 0
            raise TgError(code, self._scrub(d.get("description", "api error")), p.get("retry_after"))
        return data.get("result")


def _finite(v, default):
    return float(v) if isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v) else default


def _retry_after(v):
    if isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v):
        return min(max(float(v), 1.0), RETRY_AFTER_MAX)
    return RETRY_AFTER_DEFAULT


# ---- channel ----------------------------------------------------------------------------------------------------

class Channel:
    """Pinned message + outbox. Locking: `_lock` guards the in-memory state and the state file and is never held
    during a network call; `_send_lock` lets one sender at a time talk to the API (no double send). A sender copies
    what to send under `_lock`, calls the API outside it and writes the result back under it, so status, doctor and
    the daemon (which never takes these locks around a network call) are never blocked by a slow Telegram."""

    def __init__(self, api, armed, clock, data_dir, min_edit_s=5.0, log=None, secrets=(), outbox_ttl_s=OUTBOX_TTL_S):
        self.api, self.armed, self.clock, self.min_edit_s = api, bool(armed and api is not None), clock, min_edit_s
        self.log, self.secrets = log or logging.getLogger("rz"), tuple(s for s in secrets if s)
        self.outbox_ttl_s = float(outbox_ttl_s)
        self.path = os.path.join(data_dir, STATE_NAME)
        self.pin_id, self.pin_hash, self.pending_pin, self.outbox = None, "", None, []
        self.not_before, self.last_edit, self.pin_tries = 0.0, 0.0, 0
        self._lock = threading.RLock()
        self._send_lock = threading.Lock()
        self._load()

    def _load(self):
        try:
            with open(self.path, "rb") as f:
                raw = f.read(STATE_MAX_BYTES + 1)
            if len(raw) > STATE_MAX_BYTES:
                raise ValueError("too large")
            d = json.loads(raw.decode("utf-8-sig"))
            if not isinstance(d, dict):
                raise ValueError("not an object")
        except FileNotFoundError:
            return
        except (OSError, ValueError, RecursionError) as e:
            self.log.warning("telegram: state file unreadable (%s), starting empty", type(e).__name__)
            return
        now = self.clock()
        pid = d.get("pin_id")
        self.pin_id = pid if isinstance(pid, int) and not isinstance(pid, bool) and pid > 0 else None
        h = d.get("pin_hash")
        self.pin_hash = h if isinstance(h, str) and re.fullmatch(r"[0-9a-f]{64}", h) else ""
        pp = d.get("pending_pin")
        self.pending_pin = pp if isinstance(pp, str) and _u16(pp) <= MAX_CHARS else None
        box = d.get("outbox") if isinstance(d.get("outbox"), list) else []
        # enqueue time: a missing or bogus one (older file) counts as now, a future one is clamped to now
        self.outbox = [{"text": e["text"], "tries": 0, "t": min(_finite(e.get("t"), now), now)} for e in box[-OUTBOX_MAX:]
                       if isinstance(e, dict) and isinstance(e.get("text"), str) and _u16(e["text"]) <= MAX_CHARS]
        # a bogus future timer in the file never blocks sending for longer than one maximal retry_after
        self.not_before = min(_finite(d.get("not_before"), 0.0), now + RETRY_AFTER_MAX)
        self.last_edit = min(_finite(d.get("last_edit"), 0.0), now)

    def _save(self):
        with self._lock:
            d = {"pin_id": self.pin_id, "pin_hash": self.pin_hash, "pending_pin": self.pending_pin,
                 "outbox": [{"text": e["text"], "t": e["t"]} for e in self.outbox], "not_before": self.not_before,
                 "last_edit": self.last_edit}
            tmp = "%s.%d.tmp" % (self.path, os.getpid())
            try:
                with open(tmp, "w", encoding="utf-8", newline="\n") as f:
                    json.dump(d, f, ensure_ascii=False)
                os.replace(tmp, self.path)
            except OSError as e:  # the outbox stays in memory; the next save retries
                self.log.warning("telegram: state file not written (%s)", type(e).__name__)

    def _prep(self, text):
        """Finished HTML. The secret patterns already ran per value inside _field, before escaping; here only a
        backstop for raw text: literal credentials, and pattern matches cut at the first markup character, so a
        closing tag is never swallowed."""
        text = _redact_markup(text if isinstance(text, str) else "", self.secrets)
        if _u16(text) > MAX_CHARS:
            while _u16(text) > MAX_CHARS - 1:
                text = text[:-max(1, (_u16(text) - MAX_CHARS) // 2)]
            text += "…"
        return text

    def _call(self, method, payload):
        """Network call: never under _lock (the back-off it sets is written under it)."""
        try:
            return self.api.call(method, payload), None
        except Exception as e:
            err = e if isinstance(e, TgError) else TgError(0, type(e).__name__)
        self.log.warning("telegram %s failed: code %s", method, err.code)
        with self._lock:
            now = self.clock()
            if err.code == 429:
                self.not_before = now + _retry_after(err.retry_after)
            elif not isinstance(err.code, int) or err.code == 0 or err.code >= 500:
                self.not_before = now + ERROR_BACKOFF_S
        return None, err

    def status(self):
        with self._lock:
            return {"armed": self.armed, "pending": len(self.outbox) + (self.pending_pin is not None),
                    "pin": self.pin_id is not None, "not_before": self.not_before}

    def blocked_for(self):
        """Seconds until sending is allowed again (0 when it is)."""
        with self._lock:
            return max(0.0, self.not_before - self.clock())

    def pin_update(self, text):
        text = self._prep(text)
        if not self.armed:
            self.log.info("telegram dry-run: pinned message not edited (%d chars)", len(text))
            return {"result": "dry_run"}
        with self._lock:
            if hashlib.sha256(text.encode("utf-8", "surrogatepass")).hexdigest() == self.pin_hash:
                self.pending_pin = None
                self._save()
                return {"result": "unchanged"}
            self.pending_pin = text
            due = self._pin_due(self.clock())
            had = self.pin_id is not None
            self._save()
        if not due or not self._send_lock.acquire(blocking=False):
            return {"result": "deferred"}  # another sender is busy: the next flush sends it
        try:
            ok = self._send_pin()
        finally:
            self._send_lock.release()
        self._save()
        return {"result": ("edited" if had else "pinned") if ok else "queued"}

    def _pin_due(self, now):
        return now >= self.not_before and (self.pin_id is None or now - self.last_edit >= self.min_edit_s)

    def _pin_failed(self, err):
        """Permanent 4xx (not 429): back off, and drop the pending text after MAX_TRIES (logged), never loop."""
        with self._lock:
            if isinstance(err.code, int) and 400 <= err.code < 500 and err.code != 429:
                self.pin_tries += 1
                self.not_before = max(self.not_before, self.clock() + ERROR_BACKOFF_S)
                if self.pin_tries >= MAX_TRIES:
                    self.pending_pin, self.pin_tries = None, 0
                    self.log.error("telegram: pinned text dropped after %d tries (code %s)", MAX_TRIES, err.code)
        return False

    def _send_pin(self):
        """Caller holds _send_lock (one sender), never _lock."""
        with self._lock:
            text, pin_id = self.pending_pin, self.pin_id
        if text is None:
            return False
        if pin_id is None:
            res, err = self._call("sendMessage", {"text": text, "disable_notification": True})
            if err is not None:
                return self._pin_failed(err)
            mid = res.get("message_id") if isinstance(res, dict) else None
            if not isinstance(mid, int) or isinstance(mid, bool):
                return False
            with self._lock:
                self.pin_id = mid
                self._save()
            self._call("pinChatMessage", {"message_id": mid, "disable_notification": True})
        else:
            res, err = self._call("editMessageText", {"message_id": pin_id, "text": text})
            if err is not None and not (err.code == 400 and "not modified" in str(err.description)):
                if err.code == 400 and "message to edit not found" in str(err.description).lower():
                    with self._lock:  # the pinned message is gone: the next flush sends and pins a new one
                        if self.pin_id == pin_id:
                            self.pin_id = None
                return self._pin_failed(err)
        with self._lock:
            self.pin_hash = hashlib.sha256(text.encode("utf-8", "surrogatepass")).hexdigest()
            if self.pending_pin == text:  # a newer text set meanwhile stays pending
                self.pending_pin = None
            self.last_edit, self.pin_tries = self.clock(), 0
        return True

    def notify(self, text, action=True):
        """A new message for an event that needs the owner; anything else only updates the pinned message."""
        if not action:
            return self.pin_update(text)
        text = self._prep(text)
        if not self.armed:
            self.log.info("telegram dry-run: new message not sent (%d chars)", len(text))
            return {"result": "dry_run"}
        entry = {"text": text, "tries": 0, "t": self.clock()}
        with self._lock:
            self.outbox.append(entry)
            if len(self.outbox) > OUTBOX_MAX:
                self.outbox.pop(0)
                self.log.error("telegram: outbox full, oldest message dropped")
            self._save()
        self.flush()
        with self._lock:
            return {"result": "queued" if any(e is entry for e in self.outbox) else "sent"}

    def _expire(self, now):
        """Caller holds _lock. Messages older than outbox_ttl_s are dropped (logged): a stale alert is noise."""
        keep = [e for e in self.outbox if now - e["t"] <= self.outbox_ttl_s]
        if len(keep) != len(self.outbox):
            self.log.error("telegram: %d queued message(s) dropped after %d s", len(self.outbox) - len(keep),
                           int(self.outbox_ttl_s))
            self.outbox = keep

    def flush(self):
        if not self.armed:
            return
        if not self._send_lock.acquire(blocking=False):
            return  # another sender is at work; it (or the next tick) sends what is queued
        try:
            now = self.clock()
            while True:
                with self._lock:
                    self._expire(now)
                    if not self.outbox or now < self.not_before:
                        break
                    e = self.outbox[0]
                    text = e["text"]
                _res, err = self._call("sendMessage", {"text": text})  # outside _lock
                with self._lock:
                    if err is None:
                        self.outbox = [x for x in self.outbox if x is not e]
                        self._save()
                        continue
                    if err.code not in (429, 0) and isinstance(err.code, int) and 400 <= err.code < 500:
                        e["tries"] += 1
                        self.not_before = now + ERROR_BACKOFF_S
                        if e["tries"] >= MAX_TRIES:
                            self.outbox = [x for x in self.outbox if x is not e]
                            self.log.error("telegram: message dropped after %d tries (code %s)", MAX_TRIES, err.code)
                    break
            with self._lock:
                due = self.pending_pin is not None and self._pin_due(now)
            if due:
                self._send_pin()
        finally:
            self._send_lock.release()
        self._save()


# ---- module -----------------------------------------------------------------------------------------------------

class Module(BaseModule):
    name = "telegram"

    def __init__(self, api_factory=None, creds=None, clock=None):
        self.api_factory = api_factory or (lambda tok, chat: TgApi(tok, chat))
        self.creds, self.clock = creds or get_creds, clock or time.time
        self.ctx = self.channel = None
        self.armed = self.has_creds = False

    def bind(self, ctx):
        self.ctx, cfg = ctx, ctx.config
        self.armed = getattr(cfg, "telegram_armed", False) is True and getattr(cfg, "dry_run", True) is False
        tok = chat = None
        if self.armed:
            try:
                tok, chat = self.creds()
            except Exception:
                tok = chat = None
        self.has_creds = bool(tok and chat)
        api = self.api_factory(tok, chat) if self.has_creds else None
        self.channel = Channel(api, armed=self.armed, clock=self.clock, data_dir=cfg.data_dir,
                               min_edit_s=float(getattr(cfg, "telegram_min_edit_s", 5.0)),
                               log=ctx.log or logging.getLogger("rz"), secrets=(tok,),
                               outbox_ttl_s=float(getattr(cfg, "telegram_outbox_ttl_s", OUTBOX_TTL_S)))

    # The daemon calls tick/handle/alert WITHOUT its own lock (network I/O): the channel has its own locks.
    lock_free = True

    def tick(self, ctx):
        self.channel.flush()
        return []

    def alert(self, kind, data):
        """An event that needs the owner (a new message, action=True), e.g. costi's cloud_alarm from the tick."""
        return self.handle("send", {"kind": kind, "data": data if isinstance(data, dict) else {}, "action": True})

    def doctor_checks(self):
        if self.armed and not self.has_creds:
            return ["telegram: FAIL armed but credentials missing (RYZHUK_TG_TOKEN / RYZHUK_TG_CHAT)"]
        st = self.channel.status()
        out = ["telegram: %s, %d pending" % ("armed" if st["armed"] else "dry-run", st["pending"])]
        wait = self.channel.blocked_for()
        if wait > RETRY_AFTER_MAX:
            out.append("telegram: FAIL sending blocked for %d s (more than %d)" % (int(wait), int(RETRY_AFTER_MAX)))
        return out

    def handle(self, cmd, args):
        args = args if isinstance(args, dict) else {}
        if cmd == "status":
            return dict(self.channel.status(), creds=self.has_creds, dry_run=not self.channel.armed)
        if cmd not in ("preview", "send"):
            raise ipc.CommandError("unknown command: telegram.%s" % cmd, 2)
        kind, data, action = args.get("kind"), args.get("data", {}), args.get("action", False)
        if not isinstance(kind, str) or kind not in FORMATS or not isinstance(data, dict) \
                or not isinstance(action, bool):
            raise ipc.CommandError("usage: kind one of %s, data an object, action true/false"
                                   % ", ".join(sorted(FORMATS)), 2)
        text = self.channel._prep(FORMATS[kind](data))
        if cmd == "preview":
            return {"text": text}
        if self.ctx is not None and self.ctx.paused:
            raise ipc.CommandError("rz is paused: telegram send refused", 1)
        if self.armed and not self.has_creds:
            raise ipc.CommandError("telegram armed but credentials missing", 1)
        res = self.channel.notify(text, action=action)
        return {"result": res["result"], "dry_run": not self.channel.armed, "text": text}
