"""costi: token and cost per task from Claude transcripts, cloud alarm as tools/sessions/cassiere.py (absorbs it):
cloud usd impegnato (spent + active runs' stima, stato.cloud_impegnato) >= cloud_alarm_usd; unreadable alarms too.
The transcript scan skips reparse points, is capped in files, bytes and time, and runs one at a time.

Counting and display only (spec decision 20): no spending cap, nothing is ever blocked. Every USD figure is an
estimate from the price table named by `costi_prices` (same format as cassiere-prezzi.json); without a table the
USD fields are None, never an invented 0. Only the numeric `usage` block, the model name, the message id, the
timestamp and `cwd` are read from a transcript line, never message text. A record belongs to the task whose
recorded worktree contains its normalized `cwd` (drive-letter absolute paths only); everything else is OTHER.

Extension point (Task 6b): `Module.providers` is a list of callables (ctx, since) -> dict merged into
status()["extra"]; usage windows and context tracking plug in there.
"""
import json
import math
import os
import re
import stat
import threading
import time
from datetime import date, datetime, timedelta

import ipc
import stato
import usage
from modules.base import Event, Module as BaseModule

OTHER = "_altro"
LINE_MAX = 8 * 1024 * 1024
TOK_MAX = 10 ** 10
PRICES_MAX_BYTES = 256 * 1024
DEFAULT_DAYS = 7
SCAN_MAX_FILES = 20000                 # caps of one scan: a huge or hostile tree gives a truncated result, never an
SCAN_MAX_BYTES = 4 * 1024 ** 3         # endless walk (status()["scan_troncato"] names the cap that was hit)
SCAN_MAX_S = 120.0
REPARSE_POINT = getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0x400)
FIELDS = (("in", "input_tokens"), ("out", "output_tokens"),
          ("cw", "cache_creation_input_tokens"), ("cr", "cache_read_input_tokens"))
PRICE_KEYS = ("input", "output", "cache_write", "cache_read")
DATE_RE = re.compile(r"\A\d{4}-\d{2}-\d{2}\Z")
DRIVE_RE = re.compile(r"\A[A-Za-z]:\\")


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def norm_path(p):
    """Normalized, case-folded absolute path, or None. Windows: drive-letter paths only (no \\\\?\\, \\\\.\\, UNC,
    no ':' after the drive: NTFS streams)."""
    if not isinstance(p, str) or not p or "\x00" in p or len(p) > 1024:
        return None
    if os.name == "nt":
        p = p.replace("/", "\\")
        if not DRIVE_RE.match(p) or ":" in p[2:]:
            return None
    elif not os.path.isabs(p):
        return None
    return os.path.normcase(os.path.normpath(p))


def _within(child, parent):
    return child == parent or child.startswith(parent.rstrip(os.sep) + os.sep)


def load_prices(path):
    with open(path, "rb") as f:
        raw = f.read(PRICES_MAX_BYTES + 1)
    if len(raw) > PRICES_MAX_BYTES:
        raise ValueError("price table too large")
    d = json.loads(raw.decode("utf-8-sig"))
    m = d.get("modelli") if isinstance(d, dict) else None
    if not isinstance(m, dict) or not m:
        raise ValueError("price table: 'modelli' missing or empty")
    for row in m.values():
        if not isinstance(row, dict) or any(not _num(row.get(k)) or row[k] < 0 for k in PRICE_KEYS):
            raise ValueError("price table: bad row")
    return m


def _usd(tokens, model, prices):
    ml = model.lower()
    for name, row in prices.items():
        if str(name).lower() in ml:
            return (tokens["in"] * row["input"] + tokens["out"] * row["output"] + tokens["cw"] * row["cache_write"]
                    + tokens["cr"] * row["cache_read"]) / 1e6
    return None


def _lines(path, line_max):
    with open(path, "rb") as f:
        while True:
            raw = f.readline(line_max + 1)
            if not raw:
                return
            if len(raw) > line_max and not raw.endswith(b"\n"):
                while True:  # oversize line: drop the rest of it in chunks
                    chunk = f.readline(1024 * 1024)
                    if not chunk or chunk.endswith(b"\n"):
                        break
                continue
            yield raw


def _day(v, fallback):
    if not isinstance(v, str) or len(v) > 64:
        return fallback
    try:
        return datetime.fromisoformat(v.replace("Z", "+00:00")).astimezone().date()
    except (ValueError, OverflowError, OSError):
        return fallback


def _tok(usage, key):
    v = usage.get(key)
    return v if isinstance(v, int) and not isinstance(v, bool) and 0 <= v <= TOK_MAX else 0


def _linked(path):
    """True for a symlink, junction or any other reparse point (never followed: it can lead outside the root)."""
    try:
        st = os.lstat(path)
    except OSError:
        return True
    return stat.S_ISLNK(st.st_mode) or bool(getattr(st, "st_file_attributes", 0) & REPARSE_POINT)


def scan(root, since, worktrees, line_max=LINE_MAX, max_files=SCAN_MAX_FILES, max_bytes=SCAN_MAX_BYTES,
         max_s=SCAN_MAX_S, info=None, clock=time.monotonic):
    """{owner: [record]} with record = {in,out,cw,cr,model}; owner is a task id or OTHER. Streamed duplicates of one
    message id keep the final (largest output) record. Reparse-point directories and files are skipped; past
    max_files, max_bytes or max_s the scan stops and info["troncato"] names the cap ("files", "bytes", "time")."""
    try:
        start = datetime(since.year, since.month, since.day).timestamp()
    except (OSError, OverflowError, ValueError):  # early dates on Windows: the local-time conversion refuses them
        raise ipc.CommandError("since out of range", 2) from None
    info = {} if info is None else info
    info["troncato"] = None
    deadline, nfiles, nbytes = clock() + max_s, 0, 0
    byid, anon = {}, []
    for dp, dn, fns in os.walk(root):
        dn[:] = sorted(d for d in dn if not _linked(os.path.join(dp, d)))
        for fn in sorted(fns):
            if not fn.endswith(".jsonl"):
                continue
            p = os.path.join(dp, fn)
            if clock() > deadline:
                info["troncato"] = "time"
            elif nfiles >= max_files:
                info["troncato"] = "files"
            if info["troncato"] is not None:
                break
            try:
                if _linked(p):
                    continue
                mt = os.path.getmtime(p)
                if mt < start:
                    continue
                size = os.path.getsize(p)
                if nbytes + size > max_bytes:
                    info["troncato"] = "bytes"
                    break
                nfiles, nbytes = nfiles + 1, nbytes + size
                mday, cwd = datetime.fromtimestamp(mt).date(), None
                for n, raw in enumerate(_lines(p, line_max)):
                    if n % 1000 == 999 and clock() > deadline:
                        info["troncato"] = "time"
                        break
                    if b'"usage"' not in raw and b'"cwd"' not in raw:
                        continue
                    try:
                        d = json.loads(raw.decode("utf-8", "replace").lstrip("﻿").strip())
                    except (ValueError, RecursionError):
                        continue
                    if not isinstance(d, dict):
                        continue
                    if "cwd" in d:
                        cwd = norm_path(d.get("cwd"))
                    msg = d.get("message")
                    usage = msg.get("usage") if isinstance(msg, dict) else None
                    if not isinstance(usage, dict) or _day(d.get("timestamp"), mday) < since:
                        continue
                    r = {k: _tok(usage, src) for k, src in FIELDS}
                    r["model"] = msg.get("model") if isinstance(msg.get("model"), str) else ""
                    owner = OTHER
                    if cwd is not None:
                        hits = [(len(w), t) for t, w in worktrees.items() if _within(cwd, w)]
                        owner = max(hits)[1] if hits else OTHER
                    mid = msg.get("id")
                    if isinstance(mid, str) and mid:
                        old = byid.get(mid)
                        if old is None or r["out"] >= old[1]["out"]:
                            byid[mid] = (owner, r)
                    else:
                        anon.append((owner, r))
            except (OSError, OverflowError, ValueError):  # unreadable file or absurd mtime: skipped
                continue
        if info["troncato"] is not None:
            break
    out = {}
    for owner, r in anon + list(byid.values()):
        out.setdefault(owner, []).append(r)
    return out


def summarize(recs, prices):
    t = {"in": 0, "out": 0, "cw": 0, "cr": 0, "usd_stima": None if prices is None else 0.0, "token_senza_prezzo": 0}
    for r in recs:
        for k, _ in FIELDS:
            t[k] += r[k]
        if prices is not None:
            u = _usd(r, r["model"], prices)
            if u is None:
                t["token_senza_prezzo"] += sum(r[k] for k, _ in FIELDS)
            else:
                t["usd_stima"] += u
    return t


class Module(BaseModule):
    name = "costi"

    def __init__(self, line_max=LINE_MAX, today=None, clock=None):
        self.line_max, self.today = line_max, today or date.today
        self.clock = clock or time.time
        self.ctx, self.alarmed, self.usage_log = None, False, None
        self.providers = [lambda ctx, since: {"usage": self.usage_view()}]
        self.scan_max_files, self.scan_max_bytes, self.scan_max_s = SCAN_MAX_FILES, SCAN_MAX_BYTES, SCAN_MAX_S
        self._scan_lock = threading.Lock()  # one transcript scan at a time: a second caller gets "busy"

    def bind(self, ctx):
        self.ctx = ctx

    def cloud(self):
        """(spent or None, impegnato or None, alarm). impegnato = spent + the active runs' estimates, the figure
        cassiere compares (stato.cloud_impegnato is the single source). Anything unreadable alarms (fail closed);
        nothing is ever blocked."""
        try:
            _m, spent, _att, imp = stato.cloud_impegnato(self.ctx.read_state())
            spent, imp = float(spent), float(imp)
            if not (math.isfinite(spent) and math.isfinite(imp)):
                raise ValueError("not finite")
        except Exception:
            spent = imp = None
        return spent, imp, imp is None or imp >= float(getattr(self.ctx.config, "cloud_alarm_usd", 200.0))

    def tick(self, ctx):
        self.bind(ctx)
        spent, imp, alarm = self.cloud()
        soglia = float(getattr(ctx.config, "cloud_alarm_usd", 200.0))
        events = [Event("costi", "cloud_alarm", data={"usd": imp, "spent": spent, "soglia": soglia})] \
            if alarm and not self.alarmed else []
        self.alarmed = alarm
        return events

    def status(self, args):
        cfg = self.ctx.config
        since = args.get("since")
        if since is None:
            since = self.today() - timedelta(days=DEFAULT_DAYS)
        elif isinstance(since, str) and DATE_RE.fullmatch(since):
            try:
                since = date.fromisoformat(since)
            except ValueError:
                raise ipc.CommandError("since must be YYYY-MM-DD", 2) from None
        else:
            raise ipc.CommandError("since must be YYYY-MM-DD", 2)
        root = getattr(cfg, "costi_root", "")
        if not root or not os.path.isdir(root):
            raise ipc.CommandError("costi_root not set or not a directory (rz.toml)", 2)
        prices = None
        if getattr(cfg, "costi_prices", ""):
            try:
                prices = load_prices(cfg.costi_prices)
            except (OSError, ValueError, RecursionError) as e:
                raise ipc.CommandError("price table unreadable (%s)" % type(e).__name__, 2) from None
        try:
            tasks = self.ctx.read_state().get("task") or {}
        except Exception:
            tasks = {}
        worktrees = {tid: norm_path(t.get("worktree")) for tid, t in tasks.items() if isinstance(t, dict)}
        worktrees = {tid: w for tid, w in worktrees.items() if w}
        if not self._scan_lock.acquire(blocking=False):
            raise ipc.CommandError("costi: busy, another scan is running", 1)
        info = {}
        try:
            per = scan(root, since, worktrees, self.line_max, self.scan_max_files, self.scan_max_bytes,
                       self.scan_max_s, info)
        finally:
            self._scan_lock.release()
        v, imp, alarm = self.cloud()
        extra = {}
        for fn in self.providers:
            try:
                extra.update(fn(self.ctx, since) or {})
            except Exception as e:  # a broken provider never hides the counts
                extra.setdefault("errors", []).append(type(e).__name__)
        return {"since": since.isoformat(), "tasks": {k: summarize(r, prices) for k, r in sorted(per.items())},
                "total": summarize([x for r in per.values() for x in r], prices), "cloud_usd_stima": v,
                "cloud_usd_impegnato": imp, "scan_troncato": info.get("troncato"),
                "cloud_alarm_usd": float(getattr(cfg, "cloud_alarm_usd", 200.0)), "allarme_cloud": alarm,
                "extra": extra, "nota": "ogni USD e una stima (transcript e tabella prezzi), non la fattura"}

    def _ulog(self):
        cfg = self.ctx.config
        return usage.UsageLog(os.path.join(cfg.data_dir, "usage.jsonl"),
                              max_bytes=int(getattr(cfg, "usage_log_max_kb", 1024)) * 1024)

    def usage_view(self):
        """Windows (5h, week) with minutes to reset and fresh flag, plus context fill per session. Estimates from
        the statusLine samples only; a missing or stale figure is flagged, never invented."""
        log = self.usage_log if self.usage_log is not None else self._ulog()
        out = usage.remaining(log, self.clock(), int(getattr(self.ctx.config, "usage_stale_min", 10)))
        out["contesto"] = usage.context_by_session(log)
        return out

    def _proposal(self):
        cfg = self.ctx.config
        return usage.research_proposal(self._ulog(), self.clock(), int(getattr(cfg, "usage_min_days", 7)),
                                       int(getattr(cfg, "usage_min_weekly_resets", 2)))

    def propose(self, args):
        p = self._proposal()
        if p is None:
            return {"proposta": None, "creata": None, "nota": "dati insufficienti: nessuna proposta"}
        out = {"proposta": {"id": p.id, "testo": p.text, "giorni": p.days, "rinnovi_settimanali": p.weekly_resets},
               "creata": None}
        if args.get("accept") is True:  # only after the owner's L3 button; the proposal itself creates nothing
            def add(st):
                st.setdefault("task", {}).setdefault(p.id, {"stato": "in_coda", "titolo": "Ricerca utilizzo"})
            self.ctx.update_state(add)
            out["creata"] = p.id
        return out

    def handle(self, cmd, args):
        args = args if isinstance(args, dict) else {}
        if cmd == "status":
            return self.status(args)
        if cmd == "usage":
            return self.usage_view()
        if cmd == "sources":
            since = args.get("since")
            if not isinstance(since, str) or not DATE_RE.fullmatch(since):
                raise ipc.CommandError("since must be YYYY-MM-DD", 2)
            try:
                ts = datetime.fromisoformat(since).timestamp()
            except (ValueError, OverflowError, OSError):
                raise ipc.CommandError("since out of range", 2) from None
            return {"righe": usage.by_source(self._ulog(), ts), "nota": "conteggi, non fattura"}
        if cmd == "propose":
            return self.propose(args)
        raise ipc.CommandError("unknown command: costi.%s" % cmd, 2)
