"""Usage windows, context fill and token sources (Task 6b). Counts and estimates only: nothing here caps or blocks.

Source: the JSON Claude Code passes to the `statusLine` command (rate_limits.five_hour / seven_day, context_window).
A missing field stays None, never 0 and never a guess; data older than `usage_stale_min` is returned with
fresh=False. The log (`usage.jsonl`) holds numbers and short names only (allowlisted keys, never prompt text,
commands or answers). One bounded rotation: `usage.jsonl` -> `usage.jsonl.1`.
"""
import json
import math
import os
import re
import time
from dataclasses import dataclass

STDIN_MAX = 64 * 1024
LINE_MAX = 64 * 1024
TAIL_BYTES = 256 * 1024
NAME_RE = re.compile(r"\A[\w.:/\- ]{1,80}\Z")
TOKEN_KEYS = ("input_tokens", "output_tokens", "cache_creation_input_tokens", "cache_read_input_tokens")
TOK_MAX = 10 ** 10
DAY = 86400.0


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def _pct(x):
    return float(x) if _num(x) and 0 <= x <= 100 else None


def _epoch(x):
    return float(x) if _num(x) and 0 < x < 4e10 else None


def _int(x, lo=0, hi=TOK_MAX):
    return x if isinstance(x, int) and not isinstance(x, bool) and lo <= x <= hi else None


def _name(x):
    return x if isinstance(x, str) and NAME_RE.fullmatch(x) else None


@dataclass
class UsageSample:
    ts: float
    session_id: str = ""
    five_hour_pct: object = None
    five_hour_resets_at: object = None
    seven_day_pct: object = None
    seven_day_resets_at: object = None
    context_pct: object = None
    context_size: object = None
    current_usage: object = None

    def row(self):
        r = {"kind": "sl", "ts": self.ts, "session_id": self.session_id}
        for k in ("five_hour_pct", "five_hour_resets_at", "seven_day_pct", "seven_day_resets_at", "context_pct",
                  "context_size", "current_usage"):
            if getattr(self, k) is not None:
                r[k] = getattr(self, k)
        return r


def parse_statusline(raw, now=None):
    """Pure. ValueError on invalid JSON, non-object or more than 64 KB."""
    if not isinstance(raw, (bytes, bytearray)) or len(raw) > STDIN_MAX:
        raise ValueError("statusline input too large or not bytes")
    try:
        d = json.loads(bytes(raw).decode("utf-8-sig"))
    except (ValueError, RecursionError):
        raise ValueError("statusline input is not valid JSON") from None
    if not isinstance(d, dict):
        raise ValueError("statusline input is not an object")

    def sub(o, k):
        v = o.get(k) if isinstance(o, dict) else None
        return v if isinstance(v, dict) else {}
    rl, cw = sub(d, "rate_limits"), sub(d, "context_window")
    fh, sd = sub(rl, "five_hour"), sub(rl, "seven_day")
    cu = cw.get("current_usage")
    cur = None
    if isinstance(cu, dict):
        cur = {k: _int(cu.get(k)) for k in TOKEN_KEYS if _int(cu.get(k)) is not None} or None
    sid = d.get("session_id")
    return UsageSample(ts=time.time() if now is None else float(now),
                       session_id=sid if isinstance(sid, str) and re.fullmatch(r"[\w\-]{1,80}", sid) else "",
                       five_hour_pct=_pct(fh.get("used_percentage")), five_hour_resets_at=_epoch(fh.get("resets_at")),
                       seven_day_pct=_pct(sd.get("used_percentage")), seven_day_resets_at=_epoch(sd.get("resets_at")),
                       context_pct=_pct(cw.get("used_percentage")), context_size=_int(cw.get("context_window_size"), 1),
                       current_usage=cur)


def brief_line(s):
    """Short Italian status line; a missing value shows a dash."""
    def f(v):
        return "—" if v is None else "%d%%" % round(v)
    return "5h %s · sett %s · ctx %s" % (f(s.five_hour_pct), f(s.seven_day_pct), f(s.context_pct))


class UsageLog:
    def __init__(self, path, max_bytes=1024 * 1024):
        self.path, self.max_bytes = path, max(1024, int(max_bytes))

    def _write(self, row):
        try:
            if os.path.getsize(self.path) >= self.max_bytes:
                os.replace(self.path, self.path + ".1")
        except OSError:
            pass
        with open(self.path, "ab") as f:
            f.write((json.dumps(row, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8"))

    def append(self, sample):
        self._write(sample.row())

    def append_call(self, ts, session_id="", model=None, query_source=None, agent=None, tool=None, tokens=None):
        """One model call or tool use: numbers and allowlisted names only."""
        r = {"kind": "call", "ts": float(ts), "session_id": session_id if _name(session_id) else ""}
        for k, v in (("model", model), ("query_source", query_source), ("agent", agent), ("tool", tool)):
            if _name(v):
                r[k] = v
        r["tokens"] = {k: _int((tokens or {}).get(k)) or 0 for k in TOKEN_KEYS}
        self._write(r)

    def rows(self):
        """All readable rows, oldest first; corrupt or huge lines are skipped, a missing file gives []."""
        out = []
        for p in (self.path + ".1", self.path):
            try:
                with open(p, "rb") as f:
                    f.seek(0, os.SEEK_END)
                    size = f.tell()
                    f.seek(max(0, size - 4 * TAIL_BYTES))
                    for raw in f:
                        if len(raw) > LINE_MAX:
                            continue
                        try:
                            d = json.loads(raw.decode("utf-8", "replace"))
                        except (ValueError, RecursionError):
                            continue
                        if isinstance(d, dict) and _num(d.get("ts")):
                            out.append(d)
            except OSError:
                continue
        return out


def _window(rows, pct_k, reset_k, now, stale_s):
    for d in reversed(rows):
        if d.get("kind") != "sl" or _pct(d.get(pct_k)) is None or _epoch(d.get(reset_k)) is None:
            continue
        if d[reset_k] <= now:
            return None  # the window has renewed since: the old figure no longer says anything
        return {"pct": d[pct_k], "resets_at": d[reset_k], "minutes_to_reset": int((d[reset_k] - now) // 60),
                "fresh": now - d["ts"] <= stale_s}
    return None


def remaining(log, now, stale_min=10):
    rows = log.rows()
    s = max(1, stale_min) * 60
    return {"five_hour": _window(rows, "five_hour_pct", "five_hour_resets_at", now, s),
            "seven_day": _window(rows, "seven_day_pct", "seven_day_resets_at", now, s)}


def context_by_session(log):
    last = {}
    for d in log.rows():
        if d.get("kind") == "sl" and d.get("session_id"):
            last[d["session_id"]] = {"context_pct": _pct(d.get("context_pct")), "context_size": d.get("context_size"),
                                     "ts": d["ts"]}
    return last


def by_source(log, since):
    """[Row]: tokens by type per (model, query_source, agent, tool) plus number of calls. since = epoch seconds."""
    acc = {}
    names = ("model", "query_source", "agent", "tool")
    for d in log.rows():
        if d.get("kind") != "call" or d["ts"] < since or not isinstance(d.get("tokens"), dict):
            continue
        key = tuple(d.get(k) if _name(d.get(k)) else None for k in names)
        row = acc.setdefault(key, dict(zip(names, key), calls=0, **{k: 0 for k in TOKEN_KEYS}))
        row["calls"] += 1
        for k in TOKEN_KEYS:
            row[k] += _int(d["tokens"].get(k)) or 0
    return sorted(acc.values(), key=lambda r: (-r["calls"], str(r["model"]), str(r["agent"]), str(r["tool"])))


@dataclass
class Proposal:
    text: str
    days: float = 0.0
    weekly_resets: int = 0
    id: str = "USO-RICERCA"


def research_proposal(log, now, min_days=7, min_weekly_resets=2):
    """None until the log spans min_days and saw min_weekly_resets distinct weekly renewals; never creates a task."""
    sl = [d for d in log.rows() if d.get("kind") == "sl"]
    if not sl:
        return None
    days = (max(d["ts"] for d in sl) - min(d["ts"] for d in sl)) / DAY
    resets = len({d["seven_day_resets_at"] for d in sl if _epoch(d.get("seven_day_resets_at")) is not None
                  and d["seven_day_resets_at"] <= now})
    if days < min_days or resets < min_weekly_resets:
        return None
    text = ("Ricerca: come usare meglio le finestre di utilizzo. Dati: %.1f giorni, %d rinnovi settimanali nel registro "
            "usage.jsonl. Confrontare consumo per sorgente (rz cost sources) con la percentuale delle finestre "
            "(rz cost usage); proporre solo stime, mai un tetto o un blocco." % (days, resets))
    return Proposal(text=text, days=round(days, 2), weekly_resets=resets)
