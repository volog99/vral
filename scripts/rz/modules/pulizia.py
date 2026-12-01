"""pulizia: closes what a FINISHED task left behind, and idle task windows (ports tools/sessions pulitore.py,
pulitore_finestre.py and watch_cleanup.py; the old scripts stay on until the owner switches them off).

Commands (`rz clean task <id>` -> pulizia.task, `rz clean windows` -> pulizia.windows), args {task, dry_run, code}:
- dry_run, or the module not armed (config dry_run = true): plan only, nothing is closed, no code is issued.
- armed, no code: plan + a one-use confirmation code (CODE_TTL_S) bound to the command, the target and the planned
  pids; nothing is closed. Armed with that code: re-plan, refuse if the plan changed, then per pid re-check, audit line
  BEFORE the kill (a failing audit write refuses it), `taskkill /PID n /T /F` by absolute path while a handle on the pid
  is held and its creation time re-proven (winproc.pinned_taskkill: the pid cannot be reused inside the L3 window). A wrong, expired or reused
  code is refused and burns the pending one.
Targets of `task`: the recorded pid of an ended task (identity = pid_inizio vs creation time) and the test hosts of the
three PROCGUARD1 lists (ram-guard catalog.json orphan_only minus ram-guard.recommended.json protect) whose command line
names the task worktree and that started after the task. Targets of `windows`: the cmd.exe/claude.exe pid of an
unita/chiusa task whose process tree stayed idle (CPU delta < 1 s, same tree) over samples taken by tick() at least
SAMPLE_GAP_S apart and spanning 2 gaps; APPLY also needs a proven coordinator. Never a process of the fixed deny list
(ram-guard DenyList.ps1 + Windows/terminal/Defender), never self, the coordinator, an active task, session c0ec0023 or
the remote-control coordinator, nor their ancestors or descendants. State, process list or lists unreadable: refused.
"""
import hmac
import json
import math
import os
import re
import secrets
import subprocess
import threading
import time
from datetime import datetime

import state as rzstate
from ipc import CommandError
from winproc import pinned_taskkill
from modules.base import Module as BaseModule

HERE = os.path.dirname(os.path.abspath(__file__))
LISTS_DIR = os.path.join(os.path.dirname(os.path.dirname(HERE)), "ram-guard")
ENDED = ("unita", "chiusa", "fallita", "annullata")
WINDOW_STATES = ("unita", "chiusa")
WINDOW_NAMES = {"cmd", "claude"}
# protect-list names a task session tree may hold; any other protect-list name in a /T tree refuses the kill
SESSION_ALLOW = frozenset({"claude", "node", "git", "python", "dotnet", "cmd", "conhost", "bash", "powershell"})
MIN_PID = 5
START_TOLERANCE_S = 2.0
SAMPLE_GAP_S = 25.0
CPU_DELTA_MAX_S = 1.0
CODE_TTL_S = 60
LISTS_MAX_BYTES = 1024 * 1024
LEDGER_MAX = 1024 * 1024
PROTECTED_SESSIONS = ("c0ec0023",)
COORD_RE = re.compile(r'remote-control .?"?coordinatore')  # same as coordkeep.COORD_RE
DENY_NAMES = {
    "system", "system idle process", "idle", "registry", "memory compression", "secure system", "smss", "csrss",
    "wininit", "winlogon", "services", "lsass", "svchost", "dwm", "fontdrvhost", "explorer", "sihost", "ctfmon",
    "taskhostw", "msmpeng", "nissrv", "windowsterminal", "openconsole", "wt", "audiodg", "nvcontainer",
    "nvdisplay.container", "startmenuexperiencehost", "runtimebroker", "searchhost", "shellexperiencehost"}
DENY_PREFIXES = ("securityhealth",)
ID_RE = rzstate.ID_RE


def _clean(text, cap=80):
    return re.sub(r"[\x00-\x1f\x7f]", " ", str(text))[:cap]


def norm(name):
    n = str(name or "").strip().lower()
    return n[:-4].rstrip() if n.endswith(".exe") and len(n) > 4 else n


def denied(name):
    """Fixed deny list; an empty or missing name is denied (fail closed, as Test-DenyListed)."""
    n = norm(name)
    return not n or n in DENY_NAMES or n.startswith(DENY_PREFIXES)


def _valid_pid(x):
    return isinstance(x, int) and not isinstance(x, bool) and x >= MIN_PID


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def _epoch(v):
    if _num(v):
        return float(v)
    if isinstance(v, str) and len(v) < 64:
        try:
            return datetime.fromisoformat(v).timestamp()
        except (ValueError, OverflowError, OSError):
            return None
    return None


def _ancestors(pid, procs):
    parent = {x["pid"]: x["ppid"] for x in procs}
    out, cur = set(), pid
    while cur in parent and parent[cur] not in out and parent[cur] != pid:
        cur = parent[cur]
        out.add(cur)
    return out


def _descendants(pid, procs):
    kids = {}
    for x in procs:
        kids.setdefault(x["ppid"], []).append(x["pid"])
    out, todo = set(), [pid]
    while todo:
        for c in kids.get(todo.pop(), ()):
            if c not in out and c != pid:
                out.add(c)
                todo.append(c)
    return out


def _ambiguous(pid, procs):
    """True when a parent/child creation order under pid cannot be proven (pid reuse or a missing time)."""
    created = {x["pid"]: x.get("created") for x in procs}
    for c in _descendants(pid, procs):
        par = next(x["ppid"] for x in procs if x["pid"] == c)
        a, b = created.get(par), created.get(c)
        if not (_num(a) and _num(b)) or b < a:
            return True
    return False


def _procs(raw):
    if not isinstance(raw, list) or not raw:
        return None
    return [x for x in raw if isinstance(x, dict) and _valid_pid(x.get("pid")) and isinstance(x.get("ppid"), int)
            and not isinstance(x.get("ppid"), bool)]


def _session_hit(text):
    return any(s in str(text or "").lower() for s in PROTECTED_SESSIONS)


def _coord_hit(text):
    return bool(COORD_RE.search(str(text or "")))


def load_lists(directory):
    """PROCGUARD1 lists read from the ram-guard files themselves (never a copy). Raises ValueError/OSError."""
    def read(name):
        with open(os.path.join(directory, name), "rb") as f:
            raw = f.read(LISTS_MAX_BYTES + 1)
        if len(raw) > LISTS_MAX_BYTES:
            raise ValueError("%s too large" % name)
        return json.loads(raw.decode("utf-8-sig"))
    cat, rec = read("catalog.json"), read("ram-guard.recommended.json")
    protect = {norm(n) for n in rec["protect"] if isinstance(n, str)}
    hosts = {norm(e["name"]) for e in cat["entries"] if e.get("category") == "orphan_only" and isinstance(e["name"], str)}
    return {"test_hosts": hosts - protect - {n for n in hosts if denied(n)}, "protect": protect}


def coordinator_status(st, procs):
    """(pid, None) when the coordinator is proven (recorded pid running with matching pid_inizio), else (None, why)."""
    c = st.get("coordinatore")
    if not isinstance(c, dict) or not _valid_pid(c.get("pid")):
        return None, "coordinator pid unknown"
    live = next((x for x in procs if x["pid"] == c["pid"]), None)
    if live is None:
        return None, "coordinator pid %d not running" % c["pid"]
    want, got = _epoch(c.get("pid_inizio")), live.get("created")
    if want is None or not _num(got) or abs(got - want) > START_TOLERANCE_S:
        return None, "coordinator pid %d start time not recorded or not matching" % c["pid"]
    return c["pid"], None


def keep_set(st, procs, self_pid):
    """Roots never to be closed, with their ancestors and descendants (checked by _refusal)."""
    keep = {self_pid}
    c = st.get("coordinatore")
    if isinstance(c, dict) and _valid_pid(c.get("pid")):
        keep.add(c["pid"])
    keep |= {t["pid"] for t in st["task"].values() if isinstance(t, dict) and t.get("stato") not in ENDED
             and _valid_pid(t.get("pid"))}
    keep |= {x["pid"] for x in procs if _session_hit(x.get("cmdline")) or _coord_hit(x.get("cmdline"))}
    return keep


def _refusal(pid, procs, keep, protect):
    """Reason the /T tree of pid must not be killed, else None. protect: the ram-guard protect list."""
    if pid in keep:
        return "pid %d is protected (self, coordinator, active task or protected session)" % pid
    tree = {pid} | _descendants(pid, procs)
    if tree & keep or _ancestors(pid, procs) & keep:
        return "pid %d shares a tree with a protected process" % pid
    if _ambiguous(pid, procs):
        return "ambiguous tree under pid %d" % pid
    names = [norm(x.get("name")) for x in procs if x["pid"] in tree]
    if any(denied(n) for n in names):
        return "deny-listed process in the tree of pid %d" % pid
    if any(n in protect and n not in SESSION_ALLOW for n in names):
        return "protect-list process in the tree of pid %d" % pid
    return None


def _orphan(x, procs):
    """Classify.ps1 rule: parent missing from the list, or the parent pid was reused (parent younger than the child).
    A parent with no creation time is treated as alive (fail closed)."""
    par = next((p for p in procs if p["pid"] == x["ppid"] and p["pid"] != x["pid"]), None)
    if par is None:
        return True
    return _num(par.get("created")) and _num(x.get("created")) and par["created"] > x["created"]


def _owned(rec, live):
    want, got = _epoch(rec.get("pid_inizio")), live.get("created")
    return want is not None and _num(got) and abs(got - want) <= START_TOLERANCE_S


def _target(x, kind, tid):
    return {"pid": x["pid"], "name": _clean(norm(x.get("name")), 40), "created": x.get("created"), "kind": kind,
            "task": tid}


def _wt_norm(wt):
    """Lowercase, backslashes, no trailing separators or spaces; None when not a usable string."""
    if not isinstance(wt, str) or "\x00" in wt or len(wt) > 1024:
        return None
    w = wt.replace("/", "\\").strip().rstrip("\\").lower()
    return w or None


def _worktree_re(wt):
    """Matcher for cmdlines inside the task worktree; None unless it is <drive>:\\...\\.claude\\worktrees\\<name>."""
    w = _wt_norm(wt)
    if w is None or not re.fullmatch(r"[a-z]:\\(?:[^\\]+\\)+\.claude\\worktrees\\[^\\]+", w):
        return None
    if any(p in (".", "..") or p != p.strip() for p in w.split("\\")[1:]):
        return None
    return re.compile(r"(?<![^\s\"'=])" + re.escape(w) + r"(?=[\\\"'\s]|\Z)")


def _shared(rec, st):
    """True when another not-ended task works in the same dir, a parent or a child of it (or its path is unreadable)."""
    w = _wt_norm(rec.get("worktree"))
    for t in st["task"].values():
        if t is rec or not isinstance(t, dict) or t.get("stato") in ENDED or t.get("worktree") in (None, ""):
            continue
        o = _wt_norm(t.get("worktree"))
        if o is None or w is None or o == w or w.startswith(o + "\\") or o.startswith(w + "\\"):
            return True
    return False


def plan_task(tid, st, procs, self_pid, lists):
    """(targets, reasons) for one ended task. Pure."""
    rec = st["task"].get(tid)
    if not isinstance(rec, dict) or rec.get("stato") not in ENDED:
        return [], ["task %s is not ended: refused" % tid]
    keep, out, why, protect = keep_set(st, procs, self_pid), [], [], lists["protect"]
    pid = rec.get("pid")
    live = next((x for x in procs if x["pid"] == pid), None) if _valid_pid(pid) else None
    if live is None:
        why.append("no running recorded pid")
    elif not _owned(rec, live):
        why.append("pid %d start time does not match pid_inizio (pid reuse?)" % pid)
    else:
        r = _refusal(pid, procs, keep, protect)
        out.append(_target(live, "session", tid)) if r is None else why.append(r)
    start = _epoch(rec.get("pid_inizio")) or _epoch(rec.get("avvio"))
    wt_re = _worktree_re(rec.get("worktree"))
    if start is None or wt_re is None or _shared(rec, st):
        return out, why + ["test hosts skipped: no task start, no task worktree or worktree shared with an active task"]
    covered = set().union(*[{t["pid"]} | _descendants(t["pid"], procs) for t in out]) if out else set()
    for x in procs:
        if norm(x.get("name")) not in lists["test_hosts"] or x["pid"] in covered:
            continue
        if not _num(x.get("created")) or x["created"] < start - START_TOLERANCE_S:
            continue  # not started by this task
        if not wt_re.search(str(x.get("cmdline") or "").replace("/", "\\").lower()):
            continue
        if not _orphan(x, procs):
            continue  # parent still alive: not an orphan (Classify.ps1 orphan_only)
        r = _refusal(x["pid"], procs, keep, protect)
        out.append(_target(x, "test_host", tid)) if r is None else why.append(r)
    return out, why


def tree_cpu(procs, pid):
    if not any(x["pid"] == pid for x in procs):
        return None
    ids = {pid} | _descendants(pid, procs)
    cpus = [x.get("cpu") for x in procs if x["pid"] in ids]
    if not all(_num(c) and c >= 0 for c in cpus):
        return None
    return frozenset(ids), sum(cpus)


def idle(samples, pid):
    t = [tree_cpu(s, pid) for s in samples]
    if len(t) < 2 or any(x is None for x in t) or len({x[0] for x in t}) != 1:
        return False
    return all(0 <= b[1] - a[1] < CPU_DELTA_MAX_S for a, b in zip(t, t[1:]))


def plan_window(tid, rec, st, procs, self_pid, protect):
    """(target, why); target None when refused. Pure."""
    if not isinstance(tid, str) or not ID_RE.fullmatch(tid) or not isinstance(rec, dict):
        return None, "bad record"
    if rec.get("stato") not in WINDOW_STATES:
        return None, "%s: state not closable" % tid
    pid = rec.get("pid")
    if not _valid_pid(pid) or _session_hit(rec.get("sessione")) or _session_hit(rec.get("finestra")):
        return None, "%s: no valid pid or protected session" % tid
    if sum(1 for t in st["task"].values() if isinstance(t, dict) and t.get("pid") == pid) != 1:
        return None, "%s: pid recorded by more than one task" % tid
    live = next((x for x in procs if x["pid"] == pid), None)
    if live is None or norm(live.get("name")) not in WINDOW_NAMES or not _owned(rec, live):
        return None, "%s: pid not running, name not allowed or identity not proven" % tid
    r = _refusal(pid, procs, keep_set(st, procs, self_pid), protect)
    return (None, "%s: %s" % (tid, r)) if r else (_target(live, "window", tid), None)


def system_root():
    try:
        import ctypes
        buf = ctypes.create_unicode_buffer(260)
        if ctypes.windll.kernel32.GetSystemWindowsDirectoryW(buf, 260):
            return buf.value
    except (ImportError, AttributeError, OSError):
        pass
    return os.environ.get("SystemRoot") or "C:\\Windows"


def taskkill_exe():
    return os.path.join(system_root(), "System32", "taskkill.exe")


def taskkill(pid, runner=subprocess.run):
    """taskkill /PID n /T /F: argument array, absolute exe, no shell. True on exit code 0."""
    if not _valid_pid(pid):
        raise ValueError("invalid pid")
    return runner([taskkill_exe(), "/PID", str(pid), "/T", "/F"], capture_output=True, timeout=30,
                  creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)).returncode == 0


def list_processes(runner=subprocess.run):
    ps = ("[Console]::OutputEncoding=[Text.Encoding]::UTF8; @(Get-CimInstance Win32_Process | ForEach-Object { "
          "[pscustomobject]@{pid=[int]$_.ProcessId; ppid=[int]$_.ParentProcessId; name=$_.Name; "
          "cmdline=$_.CommandLine; created=$(if($_.CreationDate){[DateTimeOffset]::new($_.CreationDate)."
          "ToUnixTimeMilliseconds()/1000.0}else{$null}); cpu=([double]$_.KernelModeTime+[double]$_.UserModeTime)/1e7} }) "
          "| ConvertTo-Json -Compress")
    exe = os.path.join(system_root(), "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
    try:
        r = runner([exe, "-NoProfile", "-Command", ps], capture_output=True, text=True, encoding="utf-8",
                   errors="replace", timeout=60, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        data = json.loads(r.stdout) if r.returncode == 0 else None
    except (OSError, ValueError, subprocess.SubprocessError):
        return None
    return [data] if isinstance(data, dict) else data


class AuditError(OSError):
    pass


class Module(BaseModule):
    name = "pulizia"

    def __init__(self, lister=None, killer=None, clock=None, self_pid=None, code_ttl=CODE_TTL_S, lists_dir=None):
        self.lister, self.killer = lister or list_processes, killer or pinned_taskkill
        self.clock = clock or time.time
        self.self_pid = os.getpid() if self_pid is None else self_pid
        self.code_ttl, self.lists_dir = code_ttl, lists_dir or LISTS_DIR
        self.ctx, self.pending, self.history = None, {}, []
        self.mx = threading.Lock()

    def bind(self, ctx):
        self.ctx = ctx

    # ---- inputs, all fail closed --------------------------------------------------------------------------------
    def _state(self):
        try:
            st = self.ctx.read_state()
        except Exception as e:  # any read failure refuses every kill
            raise CommandError("state unreadable (%s): nothing is closed" % type(e).__name__, 1) from None
        if not isinstance(st, dict) or not isinstance(st.get("task"), dict):
            raise CommandError("state unreadable: nothing is closed", 1)
        return st

    def _list(self):
        try:
            procs = _procs(self.lister())
        except (OSError, ValueError, subprocess.SubprocessError):
            procs = None
        if procs is None:
            raise CommandError("process list unreadable: nothing is closed", 1)
        return procs

    def _lists(self):
        try:
            return load_lists(self.lists_dir)
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            raise CommandError("PROCGUARD1 lists unreadable: nothing is closed", 1) from None

    def _audit(self, msg):
        path = os.path.join(self.ctx.config.data_dir, "pulizia.log")
        try:
            if os.path.isfile(path) and os.path.getsize(path) > LEDGER_MAX:
                os.replace(path, path + ".1")
            with open(path, "a", encoding="utf-8", newline="\n") as f:
                f.write("%s %s\n" % (datetime.now().isoformat(timespec="seconds"), _clean(msg, 300)))
        except (OSError, ValueError) as e:
            raise AuditError("audit write failed: %s" % type(e).__name__) from None

    def _audit_soft(self, msg):
        try:
            self._audit(msg)
        except AuditError:
            pass

    # ---- tick: activity samples for `windows` (never closes anything) -------------------------------------------
    def tick(self, ctx):
        self.bind(ctx)
        try:
            st = ctx.read_state()
            wanted = any(isinstance(t, dict) and t.get("stato") in WINDOW_STATES and _valid_pid(t.get("pid"))
                         for t in st["task"].values())
            now = self.clock()
            if not wanted:
                self.history = []
            elif not self.history or now - self.history[-1][0] >= SAMPLE_GAP_S:
                procs = _procs(self.lister())
                self.history = (self.history + [(now, procs)])[-3:] if procs is not None else []
        except Exception:  # a broken state or listing only drops the samples (unknown activity = not idle)
            self.history = []
        return []

    def _plan(self, cmd, target, st, procs, lists):
        if cmd == "task":
            targets, why = plan_task(target, st, procs, self.self_pid, lists)
            return targets, why, []
        _, warn = coordinator_status(st, procs)
        span_ok = bool(self.history) and self.clock() - self.history[0][0] >= 2 * SAMPLE_GAP_S
        samples = [p for _, p in self.history] + [procs]
        targets, why = [], []
        for tid, rec in st["task"].items():
            t, w = plan_window(tid, rec, st, procs, self.self_pid, lists["protect"])
            if t is None:
                if isinstance(rec, dict) and rec.get("stato") in WINDOW_STATES:
                    why.append(w)
            elif not span_ok or not idle(samples, t["pid"]):
                why.append("%s: busy, unknown activity or not enough samples" % tid)
            else:
                targets.append(t)
        return targets, why, [warn] if warn else []

    def handle(self, cmd, args):
        if cmd not in ("task", "windows"):
            raise CommandError("unknown command: pulizia.%s" % _clean(cmd, 40), 2)
        if self.ctx is None:
            raise CommandError("pulizia is not bound to the daemon: nothing is closed", 1)
        args = args if isinstance(args, dict) else {}
        target = args.get("task") if cmd == "task" else "*"
        if cmd == "task" and not (isinstance(target, str) and ID_RE.fullmatch(target)):
            raise CommandError("bad task id", 2)
        code = args.get("code")
        if code is not None and (not isinstance(code, str) or len(code) > 64):
            raise CommandError("bad confirmation code", 2)
        dry = args.get("dry_run") is True or self.ctx.dry_run is not False
        key, pend = (cmd, target), None
        if not dry and code is not None:
            with self.mx:
                pend = self.pending.pop(key, None)
            if (pend is None or not hmac.compare_digest(pend["code"].encode(), code.encode())
                    or self.clock() - pend["ts"] > self.code_ttl):
                self._audit_soft("REFUSED %s %s: confirmation code wrong, expired or already used" % (cmd, target))
                raise CommandError("confirmation code wrong, expired or already used: nothing is closed", 1)
        st, procs, lists = self._state(), self._list(), self._lists()
        if cmd == "task" and target not in st["task"]:
            raise CommandError("task not found", 1)
        targets, why, warn = self._plan(cmd, target, st, procs, lists)
        res = {"action": "clean." + cmd, "target": target, "planned": [dict(t) for t in targets], "reasons": why,
               "warnings": warn, "closed": [], "code": None, "mode": "dry-run"}
        if dry:
            if self.ctx.dry_run is not False:
                warn.append("module not armed (dry_run = true): nothing is closed")
            return res
        if warn:
            self._audit_soft("REFUSED %s: %s" % (cmd, "; ".join(warn)))
            raise CommandError("%s: nothing is closed" % "; ".join(warn), 1)
        sig = sorted((t["pid"], t["created"]) for t in targets)
        if pend is None:
            if not targets:
                res["mode"] = "nothing"
                return res
            new = secrets.token_urlsafe(9)
            with self.mx:
                self.pending[key] = {"code": new, "ts": self.clock(), "sig": sig}
            res.update(mode="confirm", code=new, expires_in=self.code_ttl)
            return res
        if sig != pend["sig"]:
            raise CommandError("plan changed since the preview: nothing is closed, ask again", 1)
        res["mode"] = "applied"
        for t in targets:
            self._execute(cmd, target, t, res, lists)
        return res

    def _execute(self, cmd, target, t, res, lists):
        pid, tid = t["pid"], t["task"]
        try:  # re-prove right before the kill: the pid may be reused or the window busy again
            st2, fresh = self._state(), self._list()
            again = self._plan(cmd, target, st2, fresh, lists)
        except CommandError:
            again = ([], [], ["re-read failed"])
        if again[2] or (pid, t["created"]) not in {(x["pid"], x["created"]) for x in again[0]}:
            self._audit_soft("SKIP %s %s pid=%d: no longer matches at kill time" % (cmd, tid, pid))
            return
        try:
            self._audit("CLOSE %s %s pid=%d name=%s kind=%s (taskkill /T /F)" % (cmd, tid, pid, t["name"], t["kind"]))
        except AuditError as e:
            raise CommandError("%s: kill of pid %d refused (closed so far: %s)" % (e, pid, res["closed"]), 1) from None
        try:
            ok = self.killer(pid, t["created"])  # pinned by handle + creation time: no pid reuse before taskkill
        except (OSError, ValueError, subprocess.SubprocessError):
            ok = False
        if not ok:
            self._audit_soft("FAILED %s %s pid=%d taskkill nonzero" % (cmd, tid, pid))
            return
        res["closed"].append(pid)
        if t["kind"] in ("session", "window"):
            ini = st2["task"][tid].get("pid_inizio")

            def clear(st):
                r = st["task"].get(tid)
                if isinstance(r, dict) and r.get("stato") in ENDED and r.get("pid") == pid and r.get("pid_inizio") == ini:
                    r["pid"], r["pid_inizio"] = None, None
            try:
                self.ctx.update_state(clear)
            except Exception as e:  # the kill happened; only the bookkeeping failed
                self._audit_soft("CLEAR-FAILED %s pid=%d: %s" % (tid, pid, type(e).__name__))
