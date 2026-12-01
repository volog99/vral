"""rz metrics --since <date>: minutes and tokens per task, share of `normale` tasks (speed baseline, spec section 1).

Minutes come from eventi.jsonl (first `lanciata` to first `unita`); without events a finished task falls back to
avvio -> aggiornato, printed with `~`. Missing values print `-`, never invented."""
import json
import os
from datetime import datetime

import state

MAX_EVENTS_BYTES = 64 * 1024 * 1024


def safe(x):
    """One printable line: control chars and Unicode line breaks escaped."""
    return "".join(c if (c >= " " and c != "\x7f" and not "\x80" <= c <= "\x9f" and c not in "  ")
                   else ("\\x%02x" % ord(c) if ord(c) < 256 else "\\u%04x" % ord(c)) for c in str(x))


def _ts(v):
    if not isinstance(v, str):
        return None
    try:
        t = datetime.fromisoformat(v)
    except ValueError:
        return None
    return t if t.tzinfo else t.astimezone()


def load_events(directory):
    path = os.path.join(directory, "eventi.jsonl")
    out = {}
    try:
        if os.path.getsize(path) > MAX_EVENTS_BYTES:
            return out
        with open(path, encoding="utf-8", errors="replace") as f:
            for line in f:
                try:
                    ev = json.loads(line)
                except ValueError:
                    continue
                if not isinstance(ev, dict) or not isinstance(ev.get("task"), str):
                    continue
                ts = _ts(ev.get("ts"))
                if ts is None:
                    continue
                slot = out.setdefault(ev["task"], {})
                if ev.get("a") in ("lanciata", "unita") and ev["a"] not in slot:
                    slot[ev["a"]] = ts
    except OSError:
        pass
    return out


def _tokens(t):
    v = t.get("tokens")
    if isinstance(v, int) and not isinstance(v, bool) and v >= 0:
        return v
    parts = [t.get(k) for k in ("token_in", "token_out")]
    if all(isinstance(p, int) and not isinstance(p, bool) and p >= 0 for p in parts):
        return sum(parts)
    return None


def rows(st, events, since):
    out = []
    for tid, t in st["task"].items():
        start = _ts(t.get("avvio"))
        if start is None or start.date() < since:
            continue
        ev = events.get(tid, {})
        minutes = "-"
        if "unita" in ev:
            minutes = str(round((ev["unita"] - ev.get("lanciata", start)).total_seconds() / 60))
        elif t.get("stato") in ("unita", "chiusa") and _ts(t.get("aggiornato")):
            minutes = "~%d" % round((_ts(t["aggiornato"]) - start).total_seconds() / 60)
        tok = _tokens(t)
        out.append((safe(tid), minutes, "-" if tok is None else str(tok), safe(t.get("type") or "-"),
                    safe(t.get("stato", "-"))))
    return out


def report(st, directory, since, out=print):
    data = rows(st, load_events(directory), since)
    out("METRICS since %s: %d tasks" % (since.isoformat(), len(data)))
    out("%-20s %7s %9s %-10s %s" % ("TASK", "MINUTES", "TOKENS", "TYPE", "STATE"))
    for r in data:
        out("%-20s %7s %9s %-10s %s" % r)
    typed = [r for r in data if r[3] != "-"]
    normal = sum(1 for r in typed if r[3] == "normale")
    if typed:
        out("normal tasks: %d%% (%d/%d typed)" % (round(100.0 * normal / len(typed)), normal, len(typed)))
    else:
        out("normal tasks: - (no type recorded)")
    done = sorted(int(r[1].lstrip("~")) for r in data if r[1] != "-")
    out("median minutes: %s" % (done[len(done) // 2] if done else "-"))
    toks = [int(r[2]) for r in data if r[2] != "-"]
    out("tokens recorded: %s" % (sum(toks) if toks else "-"))
    _candidates(directory, out)
    return 0


def _candidates(directory, out):
    """Section Salute: command pairs repeated in several tasks, candidates to become automations (owner decides)."""
    try:
        from modules import auto
        evs = []
        path = os.path.join(directory, "eventi.jsonl")
        if os.path.getsize(path) > MAX_EVENTS_BYTES:
            return
        with open(path, encoding="utf-8", errors="replace") as f:
            for line in f:
                try:
                    ev = json.loads(line)
                except ValueError:
                    continue
                if isinstance(ev, dict):
                    evs.append(ev)
        found = auto.candidates(evs)
    except (OSError, ImportError):
        return
    out("automation candidates: %s" % ("none" if not found else ""))
    for c in found[:10]:
        out("  %d tasks: %s" % (len(c["task"]), " -> ".join(safe(x) for x in c["comandi"])))


def run(path, since, out=print):
    try:
        st = state.StateStore(path).read(restore=False)
    except state.StateError as e:
        out("rz metrics: %s" % e)
        return 1
    return report(st, os.path.dirname(os.path.abspath(path)), since, out)
