"""Event archive of the panel (spec 6c): one JSONL file, one event per line, appended by the daemon only.

Every string is censored (rz token, Telegram/GitHub/API keys, password=..., Authorization) and cleaned (NUL, control
chars, BOM, CR/LF folded) BEFORE it is written: a secret never reaches the disk, the page or an export. Unknown keys
are dropped, sizes are capped, bad kinds/usage/ts raise ValueError (the caller answers 4xx). Corrupt lines (a crash
mid-write, a hand edit) are skipped on read. prune() moves old details into per-task summaries kept forever.
"""
import json
import math
import os
import re
import threading
import time
from datetime import datetime

KINDS = ("tool", "message", "subagent_start", "subagent_stop", "gate", "merge", "review", "system")
USAGE_KEYS = ("input", "cache_read", "cache_write_5m", "cache_write_1h", "output", "thinking")
STR_FIELDS = {"session_id": 80, "task": 64, "agent": 80, "area": 32, "command": 500, "outcome": 80, "model": 80}
MAX_TEXT = 4000
MAX_COMMAND = STR_FIELDS["command"]
MAX_LINE = 64 * 1024
MAX_FILE = 256 * 1024 * 1024
MAX_PRUNE_DAYS = 36500
TASK_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\Z")
REDACTED = "[REDACTED]"
WATERMARK = "_pruned_before"  # summaries key: events older than this are already counted (never a valid task id)
SECRET_PATTERNS = [
    re.compile(r"\b\d{6,12}:AA[A-Za-z0-9_-]{30,}"),                       # Telegram bot token
    re.compile(r"\bgh[pousr]_[A-Za-z0-9]{30,}"),                           # GitHub tokens
    re.compile(r"\bgithub_pat_[A-Za-z0-9_]{30,}"),
    re.compile(r"\bsk-[A-Za-z0-9_-]{20,}"),                                # API keys
    re.compile(r"\bAKIA[0-9A-Z]{16}\b"),
    re.compile(r"(?i)\bbearer\s+[A-Za-z0-9._~+/=-]+"),
    # key, optional closing quote (also JSON-escaped), separator, optional auth scheme, optional opening quote, value
    re.compile(r"(?i)(x-rz-token|x-rz-panel|authorization|password|passwd|pwd|secret|api[_-]?key|token)"
               r"(?:\\?['\"])?\s*[:=]\s*(?:(?:basic|bearer|token|digest)\s+)?(?:\\?['\"])?[^\s'\"\\]+"),
    re.compile(r"\b[0-9a-f]{64}\b"),                                       # rz token shape
]
CONTROL_RE = re.compile(r"[\x00-\x08\x0b-\x1f\x7f​-‏ -‮⁠-⁤﻿]")


def redact(text, secrets=()):
    for s in secrets:
        if s:
            text = text.replace(s, REDACTED)
    for p in SECRET_PATTERNS:
        text = p.sub(REDACTED, text)
    return text


def clean(value, cap, secrets=()):
    """Censored, single-line, capped text. Censoring runs before and after folding so a split secret is caught."""
    text = str(value)[: cap * 4]
    text = redact(text, secrets)
    text = CONTROL_RE.sub("", text.replace("\r\n", " ").replace("\r", " ").replace("\n", " ").replace("\t", " "))
    return redact(text, secrets)[:cap]


def to_epoch(ts):
    if isinstance(ts, bool):
        raise ValueError("bad ts")
    if isinstance(ts, (int, float)):
        if not math.isfinite(ts) or ts < 0:
            raise ValueError("bad ts")
        return float(ts)
    if isinstance(ts, str) and len(ts) <= 40:
        try:
            dt = datetime.fromisoformat(ts.replace("Z", "+00:00"))
        except ValueError:
            raise ValueError("bad ts") from None
        if dt.tzinfo is None:
            dt = dt.astimezone()
        return dt.timestamp()
    raise ValueError("bad ts")


def _usage(u):
    if u is None:
        return None
    if not isinstance(u, dict):
        raise ValueError("usage must be an object")
    out = {}
    for k in USAGE_KEYS:
        v = u.get(k, 0)
        if isinstance(v, bool) or not isinstance(v, int) or v < 0 or v > 10 ** 15:
            raise ValueError("usage.%s must be a non-negative integer" % k)
        out[k] = v
    return out


class EventStore:
    def __init__(self, path, secrets=(), clock=time.time):
        self.path = path
        self.summary_path = path + ".summaries.json"
        self.secrets = [s for s in secrets if s]
        self.clock = clock
        self.lock = threading.Lock()
        self.version = 0  # bumped on every append: the SSE stream watches it

    def set_secrets(self, secrets):
        self.secrets = [s for s in secrets if s]

    def normalize(self, ev):
        if not isinstance(ev, dict):
            raise ValueError("event must be an object")
        kind = ev.get("kind")
        if kind not in KINDS:
            raise ValueError("bad kind")
        out = {"ts": to_epoch(ev["ts"]) if ev.get("ts") is not None else float(self.clock()), "kind": kind}
        for k, cap in STR_FIELDS.items():
            v = ev.get(k)
            if v is None or v == "":
                continue
            if not isinstance(v, (str, int, float)) or isinstance(v, bool):
                raise ValueError("%s must be text" % k)
            out[k] = clean(v, cap, self.secrets)
        if "task" in out and not TASK_RE.fullmatch(out["task"]):
            raise ValueError("bad task id")
        if ev.get("text") not in (None, ""):
            out["text"] = clean(ev["text"], MAX_TEXT, self.secrets)
        u = _usage(ev.get("usage"))
        if u is not None:
            out["usage"] = u
        return out

    def append(self, ev):
        rec = self.normalize(ev)
        line = json.dumps(rec, ensure_ascii=False, separators=(",", ":"))
        if len(line.encode("utf-8")) > MAX_LINE:
            raise ValueError("event too large")
        with self.lock:
            os.makedirs(os.path.dirname(os.path.abspath(self.path)), exist_ok=True)
            with open(self.path, "a", encoding="utf-8", newline="\n") as f:
                f.write(line + "\n")
            self.version += 1
        return rec

    def _read_all(self):
        try:
            if os.path.getsize(self.path) > MAX_FILE:
                raise ValueError("event archive too large; run prune")
            with open(self.path, "rb") as f:
                raw = f.read()
        except FileNotFoundError:
            return []
        out = []
        for line in raw.split(b"\n"):
            line = line.strip().lstrip(b"\xef\xbb\xbf")
            if not line:
                continue
            try:
                ev = json.loads(line.decode("utf-8"))
            except (ValueError, UnicodeDecodeError, RecursionError):
                continue
            if isinstance(ev, dict) and ev.get("kind") in KINDS and isinstance(ev.get("ts"), (int, float)):
                out.append(ev)
        out.sort(key=lambda e: e["ts"])  # stable: equal times keep the append order
        return out

    def query(self, task=None, area=None, agent=None, since=None, text=None, limit=200):
        if isinstance(limit, bool) or not isinstance(limit, int) or not 1 <= limit <= 10000:
            raise ValueError("limit must be 1..10000")
        since = to_epoch(since) if since is not None else None
        needle = str(text).casefold() if text else None
        with self.lock:
            evs = self._read_all()
        res = [e for e in evs if (task is None or e.get("task") == task) and (area is None or e.get("area") == area)
               and (agent is None or e.get("agent") == agent) and (since is None or e["ts"] >= since)
               and (needle is None or needle in (e.get("text", "") + " " + e.get("command", "")).casefold())]
        return res[-limit:]

    def task_timeline(self, task_id):
        if not isinstance(task_id, str) or not TASK_RE.fullmatch(task_id):
            raise ValueError("bad task id")
        with self.lock:
            return [e for e in self._read_all() if e.get("task") == task_id]

    def summaries(self):
        """Per-task summaries (the prune watermark is internal and not returned)."""
        return {k: v for k, v in self._summaries_raw().items() if k != WATERMARK}

    def _summaries_raw(self):
        try:
            with open(self.summary_path, encoding="utf-8-sig") as f:
                s = json.load(f)
            return s if isinstance(s, dict) else {}
        except FileNotFoundError:
            return {}
        except (OSError, ValueError, RecursionError):
            raise ValueError("summary file unreadable") from None

    def prune(self, older_than_days):
        """Drop detail lines older than N days; their counts and usage are added to the task summaries first."""
        if isinstance(older_than_days, bool) or not isinstance(older_than_days, int) \
                or not 1 <= older_than_days <= MAX_PRUNE_DAYS:
            raise ValueError("older_than_days must be 1..%d" % MAX_PRUNE_DAYS)
        cut = self.clock() - older_than_days * 86400.0
        with self.lock:
            evs = self._read_all()
            old = [e for e in evs if e["ts"] < cut]
            if not old:
                return 0
            summ = self._summaries_raw()
            # The summaries are replaced first, with the watermark of what they already count: a crash before the archive
            # is rewritten leaves the old lines in place, and the re-run skips the ones below the watermark (no double count).
            mark = summ.get(WATERMARK)
            mark = float(mark) if isinstance(mark, (int, float)) and not isinstance(mark, bool) else float("-inf")
            for e in old:
                if e["ts"] < mark:
                    continue
                tk = e.get("task")
                tk = tk if isinstance(tk, str) and TASK_RE.fullmatch(tk) else "-"  # a hand-edited line never hits the watermark
                s = summ.setdefault(tk, {"events": 0, "first_ts": e["ts"], "last_ts": e["ts"],
                                                           "usage": {k: 0 for k in USAGE_KEYS}, "outcomes": {}})
                s["events"] += 1
                s["first_ts"] = min(s["first_ts"], e["ts"])
                s["last_ts"] = max(s["last_ts"], e["ts"])
                for k in USAGE_KEYS:
                    s["usage"][k] += (e.get("usage") or {}).get(k, 0)
                if e.get("outcome"):
                    s["outcomes"][e["outcome"]] = s["outcomes"].get(e["outcome"], 0) + 1
            summ[WATERMARK] = max(mark, cut)
            self._write_atomic(self.summary_path, json.dumps(summ, ensure_ascii=False, indent=1) + "\n")
            keep = [e for e in evs if e["ts"] >= cut]
            self._write_atomic(self.path, "".join(json.dumps(e, ensure_ascii=False, separators=(",", ":")) + "\n"
                                                  for e in keep))
            self.version += 1
            return len(old)

    @staticmethod
    def _write_atomic(path, text):
        tmp = "%s.tmp-%d" % (path, os.getpid())
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp, path)
