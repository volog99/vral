"""ram module (spec section 6g): RAM baseline at task start, release at task end, check around each gate.

Lists (PROCGUARD1): closable = owner kill_list (ram-guard.json) + catalog.json; never touched = fixed deny list (copy of
scripts/ram-guard/DenyList.ps1, parity-tested) + owner protect list + the fixed protections of Protect.ps1; started by the
task = descendants of the task pid recorded in the baseline. The JSON lists are read from the ram-guard files themselves.
release() only closes processes started after the baseline that are not protected and are either the task's or closable.
Facts are dicts {pid, ppid, name, path, start (ISO), session, owner, window, service, listening, foreground, cmdline?,
cpu60s?}; a missing or malformed fact means protected (fail closed). DRY-RUN unless the config AND the call say otherwise.
"""
import ctypes
import json
import os
import re
import unicodedata
from datetime import datetime

import state
from modules.base import Module as _Base

HERE = os.path.dirname(os.path.abspath(__file__))
RAM_GUARD_DIR = os.path.join(os.path.dirname(os.path.dirname(HERE)), "ram-guard")
MAX_LIST_BYTES = 256 * 1024
MAX_ENTRIES = 500
DENY_NAMES = ("System", "System Idle Process", "Idle", "Registry", "Memory Compression", "Secure System",
              "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "fontdrvhost",
              "explorer", "sihost", "ctfmon", "taskhostw", "MsMpEng", "NisSrv", "WindowsTerminal", "OpenConsole",
              "audiodg", "nvcontainer", "NVDisplay.Container")
DENY_PREFIXES = ("SecurityHealth",)
SHELL_NAMES = ("cmd", "powershell", "pwsh", "bash", "wsl", "wslhost", "conhost", "sh", "zsh", "mintty", "ssh", "wt",
               "powershell_ise", "nu", "fish")
CATEGORIES = ("orphan_only", "updater")
CONDITIONS = ("orphan", "no_window", "session_idle")
KILL_KEYS = {"name", "path", "min_age_min", "condition", "cmdline_contains", "allow_listening"}
GUARD_KEYS = {"mode", "thresholds", "kill_list", "protect", "heuristic_enabled", "heuristic_min_mb"}
NAME_PUNCT = set(" ._-+()#@&'~!$%^=,{}")
# Protect.ps1 FactBoolFields (ParentAlive is derived from the snapshot): absent or not a bool = protected
REQUIRED_BOOLS = ("window", "service", "listening", "foreground", "audio", "recent_input", "in_gate_tree")
ANCESTOR_GUARDS = ("foreground", "listening", "audio")  # their whole parent chain is protected too
HISTORY_MAX = 20
LEAK_TOP = 5
LEAK_REPEAT_S = 6 * 3600  # one leak_suspect per (name, pid) in this window
GUARD_TASK = "RyzhukLeakGuard"
GUARD_TAIL_BYTES = 4096  # guard.log is read from its end, never more than this


class RamError(Exception):
    def __init__(self, msg, code=1):
        super().__init__(msg)
        self.code = code


class Lists:
    def __init__(self, catalog, kill_list, protect):
        self.catalog, self.kill_list, self.protect = catalog, kill_list, protect


def canon(name):
    n = name.strip()
    return n[:-4].rstrip() if len(n) > 4 and n.lower().endswith(".exe") else n


def valid_name(raw):
    if not isinstance(raw, str) or not 0 < len(raw) <= 255:
        return False
    if not all(c in NAME_PUNCT or unicodedata.category(c)[0] in "LNM" for c in raw):
        return False
    return len(canon(raw)) > 0


def same(a, b):
    return isinstance(a, str) and isinstance(b, str) and canon(a).casefold() == canon(b).casefold() and canon(a) != ""


def deny_listed(name):
    n = canon(name).casefold() if isinstance(name, str) else ""
    return n == "" or n in {d.casefold() for d in DENY_NAMES} or any(n.startswith(p.casefold()) for p in DENY_PREFIXES)


def clean_path(raw):
    if not isinstance(raw, str) or not 0 < len(raw) <= 32767 or re.search(r'[\x00-\x1f\x7f*?<>|"]', raw):
        return None
    if not re.match(r"([A-Za-z]:[\\/]|\\\\[^\\/])", raw) or ".." in re.split(r"[\\/]", raw):
        return None
    return os.path.normpath(raw)


def _read_json(path, what):
    try:
        if os.path.getsize(path) > MAX_LIST_BYTES:
            raise RamError("%s too large" % what)
        with open(path, "rb") as f:
            raw = f.read(MAX_LIST_BYTES + 1)
        if b"\x00" in raw:
            raise RamError("%s contains NUL bytes" % what)
        obj = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=_no_dup_keys)
    except RamError:
        raise
    except (OSError, ValueError, RecursionError) as e:
        raise RamError("%s unreadable: %s" % (what, type(e).__name__)) from None
    if not isinstance(obj, dict):
        raise RamError("%s must be a JSON object" % what)
    return obj


def _no_dup_keys(pairs):
    d = {}
    for k, v in pairs:
        if k in d:
            raise ValueError("duplicate key")
        d[k] = v
    return d


def _entry_name(e, where):
    if not isinstance(e, dict) or not valid_name(e.get("name")) or deny_listed(e["name"]):
        raise RamError("%s: invalid or deny-listed name" % where)
    return canon(e["name"]).casefold()


def read_catalog(path):
    obj = _read_json(path, "catalog.json")
    if set(obj) != {"version", "entries"} or obj["version"] != 1 or isinstance(obj["version"], bool):
        raise RamError("catalog.json: needs exactly version 1 and entries")
    ents = obj["entries"]
    if not isinstance(ents, list) or len(ents) > MAX_ENTRIES:
        raise RamError("catalog.json: entries must be a list of at most %d" % MAX_ENTRIES)
    out, seen = [], set()
    for i, e in enumerate(ents):
        where = "catalog.json entries[%d]" % i
        key = _entry_name(e, where)
        r = e.get("reason")
        if set(e) != {"name", "reason", "category"} or e["category"] not in CATEGORIES or not isinstance(r, str) \
                or not r.strip() or len(r) > 500 or key in seen:
            raise RamError("%s: bad keys, reason, category or duplicate" % where)
        seen.add(key)
        out.append({"name": canon(e["name"]), "category": e["category"]})
    return out


def read_guard_config(path):
    """ram-guard.json; a missing file means the ram-guard defaults (empty kill_list and protect)."""
    if not os.path.exists(path):
        return [], []
    obj = _read_json(path, "ram-guard.json")
    if set(obj) - GUARD_KEYS:
        raise RamError("ram-guard.json: unknown keys")
    protect, kill = obj.get("protect", []), obj.get("kill_list", [])
    if not isinstance(protect, list) or not isinstance(kill, list) or len(protect) > MAX_ENTRIES or len(kill) > MAX_ENTRIES:
        raise RamError("ram-guard.json: protect and kill_list must be lists")
    if not all(valid_name(p) for p in protect):
        raise RamError("ram-guard.json: invalid protect name")
    out, seen = [], set()
    for i, e in enumerate(kill):
        where = "ram-guard.json kill_list[%d]" % i
        key = _entry_name(e, where)
        age, cond, frag = e.get("min_age_min", 0), e.get("condition"), e.get("cmdline_contains")
        ok = set(e) <= KILL_KEYS and isinstance(age, int) and not isinstance(age, bool) and 0 <= age <= 525600 \
            and (cond is None or cond in CONDITIONS) and (frag is None or _frag_ok(frag)) \
            and isinstance(e.get("allow_listening", False), bool) and ("path" not in e or clean_path(e["path"]))
        key = (key, (e.get("path") or "").casefold(), (frag or "").casefold(), cond == "session_idle")
        if not ok or key in seen:
            raise RamError("%s: bad keys or values, or duplicate" % where)
        seen.add(key)
        out.append(dict(e, name=canon(e["name"])))
    return out, list(protect)


def guard_config_path(environ=None):
    """Same file ram-guard reads (Config.ps1 Resolve-GuardConfigPath): RYZHUK_RAMGUARD_DATA (absolute) or
    %LOCALAPPDATA%\\RyzhukRamGuard, then ram-guard.json. Nothing resolvable = RamError (fail closed)."""
    env = os.environ if environ is None else environ
    d = env.get("RYZHUK_RAMGUARD_DATA")
    if d:
        if not clean_path(d):
            raise RamError("RYZHUK_RAMGUARD_DATA must be an absolute path")
    else:
        if not env.get("LOCALAPPDATA"):
            raise RamError("LOCALAPPDATA not set: ram-guard.json cannot be located")
        d = os.path.join(env["LOCALAPPDATA"], "RyzhukRamGuard")
    return os.path.join(d, "ram-guard.json")


def load_lists(catalog_path=None, guard_path=None):
    catalog = read_catalog(catalog_path or os.path.join(RAM_GUARD_DIR, "catalog.json"))
    if not guard_path:
        return Lists(catalog, [], [])
    kill, protect = read_guard_config(guard_path)
    return Lists(catalog, kill, protect)


def _frag_ok(f):
    return isinstance(f, str) and 6 <= len(f) <= 200 and not re.search(r"[\x00-\x1f\x7f-\x9f]", f) and f.strip() != ""


def parse_ts(v):
    try:
        t = datetime.fromisoformat(v) if isinstance(v, str) else None
    except ValueError:
        return None
    return t if t is not None and t.tzinfo is not None and t.year >= 1990 else None


def _int(v, lo):
    return isinstance(v, int) and not isinstance(v, bool) and v >= lo


def fact_problem(f):
    if not isinstance(f, dict):
        return "fact_malformed"
    if not valid_name(f.get("name")):
        return "fact_invalid:name"
    for k, lo in (("pid", 5), ("ppid", 0), ("session", 0)):
        if not _int(f.get(k), lo):
            return "fact_invalid:" + k
    if parse_ts(f.get("start")) is None:
        return "fact_invalid:start"
    o = f.get("owner")
    if not isinstance(o, str) or not 0 < len(o) <= 512 or re.search(r"[\x00-\x1f\x7f]", o):
        return "fact_invalid:owner"
    for k in REQUIRED_BOOLS:
        if not isinstance(f.get(k), bool):
            return "fact_invalid:" + k
    if f.get("cmdline") is not None and not isinstance(f["cmdline"], str):
        return "fact_invalid:cmdline"
    return ""


def kill_match(e, f, age_min):
    if not same(e.get("name"), f.get("name")):
        return False
    if e.get("path") and (clean_path(f.get("path")) or "").casefold() != clean_path(e["path"]).casefold():
        return False
    if age_min is None or age_min < e.get("min_age_min", 0):
        return False
    frag = e.get("cmdline_contains")
    if frag is not None:
        cl, path = f.get("cmdline"), f.get("path") or ""
        if not isinstance(cl, str) or frag.casefold() not in cl.casefold() or frag.casefold() in path.casefold():
            return False
        if len(frag) < 12 and e.get("condition") is None:
            return False
    c = e.get("condition")
    if c == "orphan":
        return f.get("orphan") is True
    if c == "no_window":
        return f.get("window") is False
    return c is None  # session_idle needs transcript facts rz does not collect: never matches (fail closed)


def _narrow(e):
    return e.get("cmdline_contains") is not None or e.get("condition") == "session_idle"


def protection(f, lists, me, self_pids, age_min=None):
    """'' when the process may be closed, otherwise the reason it is protected (port of Protect.ps1 Test-Protected)."""
    p = fact_problem(f)
    if p:
        return p
    name = f["name"]
    if deny_listed(name):
        return "deny_list"
    path = clean_path(f.get("path"))
    leaf = canon(os.path.basename(path)) if path else ""
    if not leaf:
        return "path_unverifiable"
    if deny_listed(leaf):
        return "deny_list_path"
    if not same(leaf, name):
        return "path_name_mismatch"
    if re.search(r"~\d", name) or re.search(r"~\d", leaf):
        return "short_name"
    if any(same(s, name) for s in SHELL_NAMES) and f["window"] is not False:
        return "shell_with_window"
    age = age_min  # unknown age never satisfies a kill_list entry (kill_match fails closed on None)
    for pe in lists.protect:
        if same(pe, name) and not any(_narrow(e) and kill_match(e, f, age) for e in lists.kill_list):
            return "owner_protect_list"
    if f["pid"] in self_pids:
        return "self"
    if f["session"] == 0:
        return "session_0"
    if not me or f["owner"].casefold() != me.casefold():
        return "other_user"
    for k in ("service", "foreground", "audio", "recent_input", "in_gate_tree"):
        if f[k]:
            return k
    if f["listening"] and not any(kill_match(e, f, age) and (not _narrow(e) or e.get("allow_listening") is True)
                                  for e in lists.kill_list):
        return "listening"
    return ""


def _alive_parent(f, by_pid):
    par = by_pid.get(f.get("ppid"))
    if par is None:
        return None
    ps, cs = parse_ts(par.get("start")), parse_ts(f.get("start"))
    return par if ps is not None and cs is not None and ps <= cs else None  # a younger "parent" is a reused pid


def closable(f, lists, by_pid, now):
    """'kill_list' | 'catalog' | '' (levels A and B of Classify.ps1; the heuristic level C is not ported)."""
    start = parse_ts(f.get("start"))
    if start is None:
        return ""
    age = (now - start).total_seconds() / 60
    orphan = _alive_parent(f, by_pid) is None
    g = dict(f, orphan=orphan)
    if any(kill_match(e, g, age) for e in lists.kill_list):
        return "kill_list"
    if same("conhost", f.get("name")) or f.get("window") is not False:
        return ""
    shared = orphan and any(o is not f and o.get("ppid") == f.get("ppid") for o in by_pid.values())
    cpu = f.get("cpu60s")
    idle = isinstance(cpu, (int, float)) and not isinstance(cpu, bool) and 0 <= cpu < 1
    for e in lists.catalog:
        if same(e["name"], f["name"]) and not shared and idle and (orphan or e["category"] == "updater"):
            return "catalog"
    return ""


def task_owned(f, by_pid, task_pid, task_start):
    cur, n = f, 0
    while cur is not None and n < 64:
        if cur.get("pid") == task_pid and cur.get("start") == task_start:
            return cur is not f
        cur, n = _alive_parent(cur, by_pid), n + 1
    return False


def _chain(pid, by_pid):
    """pid and its parent chain in the snapshot (no start check: extra protection is always safe)."""
    out, n = set(), 0
    while _int(pid, 0) and pid not in out and n < 64:
        out.add(pid)
        pid, n = (by_pid.get(pid) or {}).get("ppid"), n + 1
    return out


def guard_dir(environ=None):
    env = os.environ if environ is None else environ
    return os.path.join(env.get("ProgramData") or os.path.join(os.sep, "ProgramData"), "RyzhukLeakGuard")


def _printable(text):
    """Drops every category-C code point: controls, bidi/format marks, BOM, lone surrogates (OS names, log text)."""
    return "".join(c for c in text if not unicodedata.category(c).startswith("C"))


def _tail_line(path):
    """Last complete line of a file, reading at most GUARD_TAIL_BYTES from its end (None when there is none)."""
    with open(path, "rb") as f:
        size = f.seek(0, os.SEEK_END)
        f.seek(max(0, size - GUARD_TAIL_BYTES))
        data = f.read(GUARD_TAIL_BYTES)
    lines = data.split(b"\n")[:-1]  # the piece after the last newline is still being written
    if size > GUARD_TAIL_BYTES:
        lines = lines[1:]  # the first piece started before the window
    for raw in reversed(lines):
        text = _printable(raw.decode("utf-8", "replace"))
        if text:
            return text
    return None


def guard_info(directory, task_exists):
    """installed: guard.log exists or the scheduled task does; last: last complete line of the log (bounded read)."""
    log = os.path.join(directory, "guard.log")
    if os.path.isfile(log):
        try:
            return {"installed": True, "last": _tail_line(log)}
        except OSError:
            return {"installed": True, "last": None}
    try:
        return {"installed": bool(task_exists()), "last": None}
    except (OSError, ValueError):
        return {"installed": None, "last": None}  # unknown, not "absent"


class Ram:
    """lists: a Lists or a callable returning one (re-read on every release, so a broken file refuses it).
    A real close needs armed=True (rz.toml ram_armed), dry_run=False (rz.toml) AND release(dry_run=False)."""

    def __init__(self, store, osapi, lists, dry_run=True, armed=False, tolerance_mb=300, log=None,
                 leak_handles=100000, pool_alarm_mb=3000, guard_dir=None):
        self.store, self.os, self.lists, self.dry_run, self.armed, self.tolerance_mb, self.log = \
            store, osapi, lists, dry_run, armed, tolerance_mb, log
        self.leak_handles, self.pool_alarm_mb, self.guard_dir = leak_handles, pool_alarm_mb, guard_dir
        self._leak_seen = {}  # (name, pid) -> last leak_suspect time

    def _leak_facts(self):
        """Read-only: kernel pool sizes and handle counts. RamError when either read fails or is malformed."""
        try:
            paged, nonpaged = self.os.kernel_pool_mb()
            rows = self.os.handle_counts()
        except (OSError, TypeError, ValueError, ctypes.ArgumentError) as e:
            raise RamError("kernel pool or handle counts unreadable (%s)" % type(e).__name__) from None
        if not (_int(paged, 0) and _int(nonpaged, 0)) or not isinstance(rows, list):
            raise RamError("kernel pool or handle counts unreadable (bad data)")
        procs = [{"name": _printable(r["name"])[:260] or "?", "pid": r["pid"], "handles": r["handles"]} for r in rows
                 if isinstance(r, dict) and isinstance(r.get("name"), str) and _int(r.get("pid"), 0)
                 and _int(r.get("handles"), 0)]
        procs.sort(key=lambda p: (-p["handles"], p["pid"]))
        return paged, nonpaged, procs

    def leaks(self):
        paged, nonpaged, procs = self._leak_facts()
        directory = self.guard_dir or guard_dir()
        return {"paged_pool_mb": paged, "nonpaged_pool_mb": nonpaged,
                "total_handles": sum(p["handles"] for p in procs), "top": procs[:LEAK_TOP],
                "suspects": [p for p in procs if p["handles"] > self.leak_handles],
                "guard": guard_info(directory, lambda: self.os.scheduled_task_exists(GUARD_TASK))}

    def leak_events(self):
        """leak_suspect events (name, pid and counts only), at most one per (name, pid) every LEAK_REPEAT_S."""
        from modules.base import Event
        paged, nonpaged, procs = self._leak_facts()
        now = self.os.now()
        found = [((p["name"], p["pid"]), p) for p in procs if p["handles"] > self.leak_handles]
        if paged + nonpaged > self.pool_alarm_mb:
            found.append((("kernel_pool", 0), {"name": "kernel_pool", "pid": 0, "paged_pool_mb": paged,
                                               "nonpaged_pool_mb": nonpaged}))
        self._leak_seen = {k: t for k, t in self._leak_seen.items()
                           if (now - t).total_seconds() < LEAK_REPEAT_S}
        events = []
        for key, data in found:
            if key not in self._leak_seen:
                self._leak_seen[key] = now
                events.append(Event("ram", "leak_suspect", data=dict(data)))
        return events

    def _lists(self):
        return self.lists() if callable(self.lists) else self.lists

    def _free(self):
        v = self.os.free_mb()
        if not _int(v, 0):
            raise RamError("free RAM unreadable")
        return v

    def _procs(self, since=None):
        procs = self.os.processes(since)
        if not isinstance(procs, list):
            raise RamError("process list unreadable")
        return procs

    @staticmethod
    def _tid(st, tid):
        if not isinstance(tid, str) or not state.ID_RE.match(tid) or tid not in st["task"]:
            raise RamError("unknown task: %r" % (tid,), 2)
        return st["task"][tid]

    def baseline_start(self, tid):
        self._tid(self.store.read(), tid)
        free, procs, ts = self._free(), self._procs(), self.os.now().isoformat()
        rec = {"free_mb": free, "ts": ts, "procs": [{"pid": p.get("pid"), "name": p.get("name"), "start": p.get("start")}
                                                   for p in procs if isinstance(p, dict)]}

        def fn(st):
            t = self._tid(st, tid)
            # the task process is trusted only when its pid AND start (pid_inizio, within 1 s) match the snapshot
            tp, want = t.get("pid"), parse_ts(t.get("pid_inizio"))
            snap = next((p["start"] for p in rec["procs"] if _int(tp, 1) and p["pid"] == tp), None)
            have = parse_ts(snap)
            ok = want is not None and have is not None and abs((have - want).total_seconds()) <= 1
            rec["task_pid"], rec["task_start"] = (tp, snap) if ok else (None, None)
            t["ram_baseline"] = rec
        self.store.update(fn)
        return rec

    def release(self, tid, dry_run=True, paused=None, caller_pid=None):
        """paused: the daemon's pause flag (None = unknown); caller_pid: the CLI process asking (protected)."""
        t = self._tid(self.store.read(), tid)
        b = t.get("ram_baseline")
        ts = parse_ts(b.get("ts")) if isinstance(b, dict) else None
        if ts is None or not _int(b.get("free_mb"), 0):
            raise RamError("task %s has no valid RAM baseline" % tid, 2)
        dry = not (self.armed is True and self.dry_run is False and dry_run is False)
        if not dry and paused is not False:
            raise RamError("armed release refused: the daemon is paused (or its state is unknown)", 2)
        lists = self._lists()  # RamError on an unreadable catalog or ram-guard.json: nothing is closed
        task_pid = b.get("task_pid") if t.get("pid") == b.get("task_pid") else None
        procs, now = self._procs(b["ts"]), self.os.now()
        by_pid = {p["pid"]: p for p in procs if isinstance(p, dict) and _int(p.get("pid"), 0)}
        known = {(p.get("pid"), p.get("start")) for p in b.get("procs", []) if isinstance(p, dict)}
        me = self.os.current_user()
        self_pids = set()
        for p in set(self.os.self_pids()) | {caller_pid}:
            self_pids |= _chain(p, by_pid)
        guarded = {}
        for f in by_pid.values():
            for k in ANCESTOR_GUARDS:
                if f.get(k) is not False:
                    for a in _chain(f.get("ppid"), by_pid):
                        guarded.setdefault(a, "ancestor_of_" + k)
        would, left = [], []
        for f in procs:
            start = parse_ts(f.get("start")) if isinstance(f, dict) else None
            if start is not None and (start <= ts or (f.get("pid"), f.get("start")) in known):
                continue
            item = {"pid": f.get("pid") if isinstance(f, dict) else None, "name": f.get("name") if isinstance(f, dict) else None}
            age = (now - start).total_seconds() / 60 if start else None
            why = protection(f, lists, me, self_pids, age) or guarded.get(item["pid"], "")
            if why:
                left.append(dict(item, reason="protected:" + why))
                continue
            kind = "task" if task_owned(f, by_pid, task_pid, b.get("task_start")) else closable(f, lists, by_pid, now)
            if kind:
                would.append(dict(item, start=f["start"], reason=kind))
            else:
                left.append(dict(item, reason="not_task_not_closable"))
        closed = []
        if not dry:
            for w in would:  # the OS adapter re-checks pid + start time on the same handle before terminating
                if self.os.kill(w["pid"], w["start"]):
                    closed.append(w)
                    if self.log:
                        self.log.info("ram: task %s closed pid %s %s start %s reason %s", tid, w["pid"], w["name"],
                                      w["start"], w["reason"])
                else:
                    left.append(dict(w, reason="kill_failed"))
        after = self._free()
        res = {"before_mb": b["free_mb"], "after_mb": after, "delta_mb": after - b["free_mb"],
               "within_tolerance": b["free_mb"] - after <= self.tolerance_mb, "closed": closed,
               "would_close": would, "left": left, "dry_run": dry}
        if not res["within_tolerance"] and self.log:
            self.log.warning("ram: task %s missing %d MB after release; left %s", tid, -res["delta_mb"],
                             ", ".join("%s(%s)" % (x["name"], x["reason"]) for x in left) or "none")

        res["ts"] = now.isoformat()

        def fn(st):  # facts never reach the state: only pid, name, start and reason (no command lines)
            tt = self._tid(st, tid)
            tt["ram_release"] = res
            hist = tt.get("ram_releases") if isinstance(tt.get("ram_releases"), list) else []
            tt["ram_releases"] = (hist + [res])[-HISTORY_MAX:]
        self.store.update(fn)
        return res

    def check(self, phase):
        return {"phase": phase, "free_mb": self._free(), "ts": self.os.now().isoformat()}

    def status(self):
        st = self.store.read()
        return {"free_mb": self.os.free_mb(), "tolerance_mb": self.tolerance_mb, "dry_run": self.dry_run,
                "baselines": {tid: {"free_mb": t["ram_baseline"].get("free_mb"), "ts": t["ram_baseline"].get("ts")}
                              for tid, t in st["task"].items() if isinstance(t.get("ram_baseline"), dict)}}


_PS_FACTS = r"""
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$since = $null
if ($env:RZ_RAM_SINCE) { $since = [datetime]::Parse($env:RZ_RAM_SINCE, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() }
$svc = @{}; Get-CimInstance Win32_Service -Filter 'ProcessId > 0' | ForEach-Object { $svc[[int]$_.ProcessId] = $true }
$lis = @{}; $lisOk = $true
try { Get-NetTCPConnection -State Listen | ForEach-Object { $lis[[int]$_.OwningProcess] = $true } } catch { $lisOk = $false }
$win = @{}; Get-Process | Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { $win[$_.Id] = $true }
$out = foreach ($p in Get-CimInstance Win32_Process) {
  if ($null -eq $p.CreationDate) { continue }
  $id = [int]$p.ProcessId; $start = $p.CreationDate.ToUniversalTime(); $owner = $null; $cmd = $null
  if ($null -ne $since -and $start -gt $since) {
    try { $o = Invoke-CimMethod -InputObject $p -MethodName GetOwner; if ($o.ReturnValue -eq 0) { $owner = '{0}\{1}' -f $o.Domain, $o.User } } catch { }
    $cmd = $p.CommandLine
  }
  $l = $null; if ($lisOk) { $l = [bool]$lis[$id] }
  [ordered]@{ pid = $id; ppid = [int]$p.ParentProcessId; name = [string]$p.Name; path = $p.ExecutablePath;
    start = $start.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'"); session = [int]$p.SessionId; owner = $owner;
    window = [bool]$win[$id]; service = [bool]$svc[$id]; listening = $l; cmdline = $cmd }
}
ConvertTo-Json -InputObject @($out) -Depth 3 -Compress
"""


class WindowsOS:
    """Real facts (read-only CIM query, owner and command line only for processes newer than `since`) and the only
    code path that terminates a process: OpenProcess + start-time check + TerminateProcess on the same handle."""

    def __init__(self):
        import ctypes
        from ctypes import wintypes
        self.ct, self.wt = ctypes, wintypes
        self.k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        self.k32.OpenProcess.restype = wintypes.HANDLE
        self.k32.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
        self.k32.GetProcessTimes.argtypes = (wintypes.HANDLE,) + (ctypes.POINTER(wintypes.FILETIME),) * 4
        self.k32.TerminateProcess.argtypes = (wintypes.HANDLE, wintypes.UINT)
        self.k32.CloseHandle.argtypes = (wintypes.HANDLE,)
        self.u32 = ctypes.WinDLL("user32", use_last_error=True)
        self.u32.GetForegroundWindow.restype = wintypes.HWND

    def now(self):
        from datetime import timezone
        return datetime.now(timezone.utc)

    def free_mb(self):
        ct = self.ct

        class MemStatus(ct.Structure):
            _fields_ = [("dwLength", ct.c_ulong), ("dwMemoryLoad", ct.c_ulong)] + \
                       [(n, ct.c_ulonglong) for n in ("tp", "ap", "tpf", "apf", "tv", "av", "aev")]
        m = MemStatus()
        m.dwLength = ct.sizeof(MemStatus)
        return int(m.ap // (1024 * 1024)) if self.k32.GlobalMemoryStatusEx(ct.byref(m)) else None

    def current_user(self):
        d, u = os.environ.get("USERDOMAIN", ""), os.environ.get("USERNAME", "")
        return "%s\\%s" % (d, u) if d and u else ""

    def self_pids(self):
        return {os.getpid(), os.getppid()}

    def _foreground_pid(self):
        h = self.u32.GetForegroundWindow()
        pid = self.wt.DWORD(0)
        if h:
            self.u32.GetWindowThreadProcessId(h, self.ct.byref(pid))
        return pid.value or None

    def processes(self, since=None):
        import subprocess
        env = {k: v for k, v in os.environ.items() if k != "RZ_RAM_SINCE"}
        if since is not None:
            if parse_ts(since) is None:
                return None
            env["RZ_RAM_SINCE"] = since
        exe = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "WindowsPowerShell", "v1.0",
                           "powershell.exe")
        try:
            r = subprocess.run([exe, "-NoProfile", "-NonInteractive", "-Command", _PS_FACTS], capture_output=True,
                               env=env, timeout=180, stdin=subprocess.DEVNULL,
                               creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            procs = json.loads(r.stdout.decode("utf-8-sig")) if r.returncode == 0 else None
        except (OSError, ValueError, subprocess.SubprocessError):
            return None
        fg = self._foreground_pid()
        for p in procs if isinstance(procs, list) else []:
            if isinstance(p, dict):
                p["foreground"] = None if fg is None else p.get("pid") == fg  # unknown foreground protects all
        return procs if isinstance(procs, list) else None

    def kernel_pool_mb(self):
        """(paged, nonpaged) kernel pool in MB from psapi GetPerformanceInfo; OSError on failure."""
        ct = self.ct

        class PerfInfo(ct.Structure):
            _fields_ = [("cb", ct.c_ulong)] + [(n, ct.c_size_t) for n in (
                "CommitTotal", "CommitLimit", "CommitPeak", "PhysicalTotal", "PhysicalAvailable", "SystemCache",
                "KernelTotal", "KernelPaged", "KernelNonpaged", "PageSize")] + \
                       [(n, ct.c_ulong) for n in ("HandleCount", "ProcessCount", "ThreadCount")]
        psapi = ct.WinDLL("psapi", use_last_error=True)
        psapi.GetPerformanceInfo.argtypes = (ct.POINTER(PerfInfo), ct.c_ulong)
        p = PerfInfo()
        p.cb = ct.sizeof(PerfInfo)
        if not psapi.GetPerformanceInfo(ct.byref(p), p.cb):
            raise ct.WinError(ct.get_last_error())
        mb = 1024 * 1024
        return int(p.KernelPaged * p.PageSize // mb), int(p.KernelNonpaged * p.PageSize // mb)

    def handle_counts(self):
        """[{name, pid, handles}] from NtQuerySystemInformation(SystemProcessInformation): no process is opened,
        so it works without admin rights. OSError on failure."""
        ct = self.ct

        class UnicodeString(ct.Structure):
            _fields_ = [("Length", ct.c_ushort), ("MaximumLength", ct.c_ushort), ("Buffer", ct.c_void_p)]

        class ProcInfo(ct.Structure):  # SYSTEM_PROCESS_INFORMATION, fields up to HandleCount
            _fields_ = [("NextEntryOffset", ct.c_ulong), ("NumberOfThreads", ct.c_ulong),
                        ("WorkingSetPrivateSize", ct.c_longlong), ("HardFaultCount", ct.c_ulong),
                        ("NumberOfThreadsHighWatermark", ct.c_ulong), ("CycleTime", ct.c_ulonglong),
                        ("CreateTime", ct.c_longlong), ("UserTime", ct.c_longlong), ("KernelTime", ct.c_longlong),
                        ("ImageName", UnicodeString), ("BasePriority", ct.c_long),
                        ("UniqueProcessId", ct.c_void_p), ("InheritedFromUniqueProcessId", ct.c_void_p),
                        ("HandleCount", ct.c_ulong)]
        ntdll = ct.WinDLL("ntdll")
        ntdll.NtQuerySystemInformation.restype = ct.c_long
        ntdll.NtQuerySystemInformation.argtypes = (ct.c_ulong, ct.c_void_p, ct.c_ulong, ct.POINTER(ct.c_ulong))
        size, need = 1 << 20, ct.c_ulong(0)
        for _ in range(6):
            buf = ct.create_string_buffer(size)
            status = ntdll.NtQuerySystemInformation(5, buf, size, ct.byref(need)) & 0xFFFFFFFF
            if status != 0xC0000004:  # STATUS_INFO_LENGTH_MISMATCH: grow and retry
                break
            size = min(max(size * 2, need.value + (1 << 16)), 64 << 20)
        if status != 0:
            raise OSError("NtQuerySystemInformation failed: 0x%08X" % status)
        base, out, off = ct.addressof(buf), [], 0
        for _ in range(65536):
            if off + ct.sizeof(ProcInfo) > size:
                break
            e = ProcInfo.from_buffer(buf, off)
            name, b, n = "System Idle Process", e.ImageName.Buffer, e.ImageName.Length
            if b:
                if not (base <= b and b + n <= base + size):
                    raise OSError("NtQuerySystemInformation: image name outside the buffer")
                name = ct.wstring_at(b, n // 2)
            out.append({"name": name, "pid": int(e.UniqueProcessId or 0), "handles": int(e.HandleCount)})
            if not e.NextEntryOffset:
                break
            off += e.NextEntryOffset
        return out

    def scheduled_task_exists(self, name):
        from modules.liveness import query_task
        return query_task(name)

    def kill(self, pid, start):
        from datetime import timedelta, timezone
        want = parse_ts(start)
        h = self.k32.OpenProcess(0x0001 | 0x1000, False, pid)  # PROCESS_TERMINATE | QUERY_LIMITED_INFORMATION
        if not h or want is None:
            return False
        try:
            ft = [self.wt.FILETIME() for _ in range(4)]
            if not self.k32.GetProcessTimes(h, *[self.ct.byref(x) for x in ft]):
                return False
            ticks = (ft[0].dwHighDateTime << 32) | ft[0].dwLowDateTime
            created = datetime(1601, 1, 1, tzinfo=timezone.utc) + timedelta(microseconds=ticks // 10)
            if abs((created - want).total_seconds()) > 1:  # pid reused by another process
                return False
            return bool(self.k32.TerminateProcess(h, 1))
        finally:
            self.k32.CloseHandle(h)


class Module(_Base):
    name = "ram"

    def __init__(self, ram_obj=None):
        self.ram = ram_obj

    def _get(self):
        if self.ram is None:
            import config
            cfg = config.load()
            import logging
            self.ram = Ram(state.StateStore(cfg.state_file), WindowsOS(),
                           lambda: load_lists(cfg.ram_catalog or None, cfg.ram_guard_config or guard_config_path()),
                           dry_run=cfg.dry_run, armed=cfg.ram_armed, tolerance_mb=cfg.baseline_tolerance_mb,
                           log=logging.getLogger("rz"), leak_handles=cfg.ram_leak_handles,
                           pool_alarm_mb=cfg.ram_pool_alarm_mb)
        return self.ram

    def tick(self, ctx):
        """Read-only leak watch: never raises, a failed read is one log line and no event."""
        try:
            return self._get().leak_events()
        except Exception as e:  # noqa: BLE001 - a tick never breaks the daemon loop
            log = getattr(ctx, "log", None) or getattr(self.ram, "log", None)
            if log:
                log.warning("ram: leak check failed: %s", str(e)[:200] if isinstance(e, RamError) else type(e).__name__)
            return []

    def handle(self, cmd, args):
        try:
            if cmd == "status":
                return self._get().status()
            if cmd == "leaks":
                return self._get().leaks()
            if cmd == "baseline":
                return self._get().baseline_start(args.get("task"))
            if cmd == "release":
                cp = args.get("_caller_pid")
                return self._get().release(args.get("task"), dry_run=args.get("dry_run") is not False,
                                           paused=args.get("_paused"),
                                           caller_pid=cp if _int(cp, 1) else None)
            if cmd == "check":
                return self._get().check(str(args.get("phase", ""))[:32])
        except RamError as e:
            raise state.StateError(str(e), e.code) from None
        return super().handle(cmd, args)
