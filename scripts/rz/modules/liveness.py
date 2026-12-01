"""liveness: coordinator heartbeat, dead task sessions, rz's own heartbeat, doctor checks, external watchdog decision.
Ports the alerting part of tools/sessions sentinella.py, ensure_running.py, watchdog-bot.ps1, chain-supervisor.py,
antiblock.py and coordkeep.py; it never kills or relaunches a session (the old bots stay on until switched off).

tick(): alert `heartbeat_old` only when coordinatore.battito is older than HEARTBEAT_MAX_S AND no task is active
(current rule), once per heartbeat value; `heartbeat_unreadable`, `session_dead` (active task whose recorded pid is
gone, or alive with a creation time other than pid_inizio = pid reused, once per task+pid), `identity_unproven` (alive
pid whose creation time cannot be read or pid_inizio is malformed: not a death, once per task+pid), `state_unreadable`
(once until readable). Writes <data_dir>/rz.heartbeat for the watchdog.
doctor_checks(): empty or stale *.lock files in the data and state dirs, the expected scheduled task(s).
watchdog_once(): what the single external scheduled task runs: rz answers -> ok; else restart, at most
WATCHDOG_MAX_PER_HOUR per hour (corrupt history = limited, no restart loop).
"""
import json
import math
import os
import re
import subprocess
import time
from datetime import datetime

from modules.base import Event, Module as BaseModule

ACTIVE = ("lanciata", "implementata", "in_review", "gate")
HEARTBEAT_MAX_S = 180
START_TOLERANCE_S = 2.0
LOCK_STALE_S = 600
WATCHDOG_TASK = "RyzhukRzWatchdog"  # not registered yet: registration needs the owner's consent
WATCHDOG_MAX_PER_HOUR = 3
HISTORY_MAX_BYTES = 64 * 1024
TASK_NAME_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\Z")


def _epoch(v):
    if isinstance(v, (int, float)) and not isinstance(v, bool):
        return float(v) if math.isfinite(v) else None
    if isinstance(v, str) and len(v) < 64:
        try:
            return datetime.fromisoformat(v).timestamp()
        except (ValueError, OverflowError, OSError):
            return None
    return None


def _pid_alive(pid):
    import daemon
    return daemon.pid_alive(pid)


def _start_time(pid):
    import winproc
    return winproc.start_time(pid)


def schtasks_exe():
    from modules.pulizia import system_root
    return os.path.join(system_root(), "System32", "schtasks.exe")


def query_task(name, runner=subprocess.run):
    """True when the scheduled task exists. Argument array, absolute exe; raises OSError when schtasks cannot run."""
    if not isinstance(name, str) or not TASK_NAME_RE.fullmatch(name):
        raise ValueError("bad scheduled task name")
    try:
        r = runner([schtasks_exe(), "/query", "/tn", name], capture_output=True, timeout=30,
                   creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except subprocess.SubprocessError as e:
        raise OSError("schtasks failed: %s" % type(e).__name__) from None
    return r.returncode == 0


def _atomic_json(path, obj):
    tmp = "%s.%d.tmp" % (path, os.getpid())
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f)
    os.replace(tmp, path)


class Module(BaseModule):
    name = "liveness"

    def __init__(self, clock=None, pid_alive=None, schtasks=None, expected_tasks=(WATCHDOG_TASK,), start_time=None):
        self.clock, self.pid_alive = clock or time.time, pid_alive or _pid_alive
        self.start_time = start_time or _start_time
        self.schtasks, self.expected_tasks = schtasks or query_task, tuple(expected_tasks)
        self.ctx, self.alerted_beat, self.dead_seen, self.state_bad = None, None, set(), False

    def bind(self, ctx):
        self.ctx = ctx

    def tick(self, ctx):
        self.bind(ctx)
        now, events = self.clock(), []
        try:
            _atomic_json(os.path.join(ctx.config.data_dir, "rz.heartbeat"), {"ts": now, "pid": os.getpid()})
        except (OSError, ValueError):
            events.append(Event("liveness", "heartbeat_write_failed"))
        try:
            st = ctx.read_state()
            tasks = st["task"]
            coord = st.get("coordinatore") if isinstance(st.get("coordinatore"), dict) else {}
        except Exception:  # unreadable state: one alert, then silence until it is readable again
            if not self.state_bad:
                events.append(Event("liveness", "state_unreadable"))
            self.state_bad = True
            return events
        self.state_bad = False
        active = {tid: t for tid, t in tasks.items() if isinstance(t, dict) and t.get("stato") in ACTIVE}
        dead = set()
        for tid, t in sorted(active.items()):
            pid = t.get("pid")
            if not (isinstance(pid, int) and not isinstance(pid, bool) and pid > 4):
                continue
            why = self._why_dead(pid, t.get("pid_inizio"))
            if why:
                dead.add((tid, pid))
                if (tid, pid) not in self.dead_seen:
                    # an unproven identity is not a death: its own kind, so nothing treats it as session_dead
                    kind = "identity_unproven" if why == "identity_unproven" else "session_dead"
                    events.append(Event("liveness", kind, tid, {"pid": pid, "why": why}))
        self.dead_seen = dead
        beat = coord.get("battito")
        if beat is None or active:
            self.alerted_beat = None
            return events
        key = repr(beat)[:80]
        at = _epoch(beat)
        if at is None:
            if self.alerted_beat != key:
                events.append(Event("liveness", "heartbeat_unreadable"))
            self.alerted_beat = key
        elif now - at > HEARTBEAT_MAX_S and self.alerted_beat != key:
            events.append(Event("liveness", "heartbeat_old", data={"age_s": int(now - at)}))
            self.alerted_beat = key
        return events

    def _why_dead(self, pid, inizio):
        """None when the task's process is proven alive. A live pid whose creation time differs from pid_inizio is a
        reused pid (the session is gone); an unreadable creation time is not a proof of life."""
        if not self.pid_alive(pid):
            return "gone"
        if inizio is None:
            return None  # legacy record without pid_inizio: liveness of the pid is all we know
        want = _epoch(inizio)
        if want is None:
            return "identity_unproven"
        got = self.start_time(pid)
        if not isinstance(got, (int, float)) or isinstance(got, bool) or not math.isfinite(got):
            return "identity_unproven"
        return "pid_reused" if abs(got - want) > START_TOLERANCE_S else None

    def doctor_checks(self):
        cfg, now, checks = self.ctx.config, self.clock(), []
        dirs = sorted({os.path.abspath(cfg.data_dir), os.path.dirname(os.path.abspath(cfg.state_file))})
        for d in dirs:
            try:
                names = sorted(n for n in os.listdir(d) if n.lower().endswith(".lock"))
            except OSError as e:
                checks.append("lock: FAIL cannot list %s (%s)" % (d, type(e).__name__))
                continue
            for n in names:
                try:
                    s = os.stat(os.path.join(d, n))
                except OSError:
                    continue  # released meanwhile
                if s.st_size == 0:
                    checks.append("lock: FAIL empty lock file %s" % n)
                elif now - s.st_mtime > LOCK_STALE_S:
                    checks.append("lock: FAIL stale lock %s (age %d s)" % (n, now - s.st_mtime))
        for name in self.expected_tasks:
            try:
                if not self.schtasks(name):
                    checks.append("schedule: WARN scheduled task missing: %s" % name)
            except (OSError, ValueError) as e:
                checks.append("schedule: FAIL cannot query %s (%s)" % (name, type(e).__name__))
        return checks or ["liveness: ok"]

    def handle(self, cmd, args):
        if cmd != "doctor":
            return super().handle(cmd, args)
        checks = self.doctor_checks()
        return {"checks": checks, "ok": not any("FAIL" in c for c in checks)}


ARMED_FLAGS = (("ram_armed", "ram"), ("telegram_armed", "telegram"), ("launch_armed", "lancio"))
LINT_TIMEOUT_S = 60


def armed_modules(cfg):
    """Names of the modules rz.toml arms (the only switches that make a module act for real)."""
    return tuple(name for flag, name in ARMED_FLAGS if getattr(cfg, flag, False) is True)


def lint_brief_script(path, scripts_dir=None):
    """(ok, text) of scripts/lint-brief.ps1 on one brief: absolute powershell, argument list, timeout, capped output."""
    from modules.lancio import powershell_exe
    scripts_dir = scripts_dir or os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    exe = powershell_exe()
    if not os.path.isfile(exe):
        return False, "powershell non trovato"
    try:
        r = subprocess.run([exe, "-NoProfile", "-File", os.path.join(scripts_dir, "lint-brief.ps1"), path],
                           capture_output=True, text=True, encoding="utf-8", errors="replace",
                           timeout=LINT_TIMEOUT_S, stdin=subprocess.DEVNULL,
                           creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except (OSError, subprocess.SubprocessError) as e:
        return False, "lint-brief non eseguibile (%s)" % type(e).__name__
    out = (r.stdout or "")[:2000]
    return (r.returncode == 0 and "BRIEF OK" in out), out.strip()[:200]


def restart_check(st, armed, lint, base_dir=None):
    """rz doctor --restart (process v2 stage 9). Returns (reasons, android_tasks_listed_apart); no reasons = ready.
    lint(path) -> (ok, text). Brief paths are resolved against base_dir (the state file directory)."""
    reasons = []
    rip = st.get("ripartenza") if isinstance(st.get("ripartenza"), dict) else {}
    if st.get("process_version") != 2:
        reasons.append("process_version e %r, serve 2" % (st.get("process_version"),))
    agreed = rip.get("moduli_concordati") if isinstance(rip.get("moduli_concordati"), list) else []
    for m in armed:
        if m not in agreed:
            reasons.append("modulo %s armato ma non nell'elenco concordato" % m)
    proven = rip.get("moduli_provati") if isinstance(rip.get("moduli_provati"), list) else []
    old = rip.get("vecchi_script") if isinstance(rip.get("vecchi_script"), dict) else {}
    for name in sorted(old):
        rec = old[name]
        if isinstance(rec, dict) and rec.get("attivo") is not False and rec.get("modulo") in proven:
            reasons.append("vecchio script %s ancora attivo (modulo %s provato)" % (name, rec.get("modulo")))
    if not rip.get("ram_baseline"):
        reasons.append("baseline RAM non registrata")
    tasks = st.get("task") if isinstance(st.get("task"), dict) else {}
    queued = {k: v for k, v in tasks.items() if isinstance(v, dict) and v.get("stato") == "in_coda"
              and not v.get("parked")}  # parked tasks are never launched (daemon.py), so they need no brief yet
    apart, seen = [], {}
    for tid in sorted(queued):
        t = queued[tid]
        if t.get("area") == "android":
            apart.append(tid)
            continue
        for what, key in (("area", "area"), ("tipo", "tipo")):
            if not t.get(key):
                reasons.append("%s: manca %s" % (tid, what))
        files = t.get("file_dichiarati")
        if not isinstance(files, list) or not any(isinstance(f, str) and f.strip() for f in files):
            reasons.append("%s: nessun file dichiarato" % tid)
        brief = t.get("brief")
        if not isinstance(brief, str) or not brief:
            reasons.append("%s: manca brief" % tid)
        else:
            path = brief if os.path.isabs(brief) or not base_dir else os.path.join(base_dir, brief)
            ok, text = lint(path)
            if not ok:
                reasons.append("%s: brief non valido (%s)" % (tid, " ".join(str(text).split())[:80]))
        if t.get("piegata_in"):
            reasons.append("%s: piegata in %s ma ancora in coda" % (tid, t.get("piegata_in")))
        ident = t.get("id", tid)
        if ident in seen or (ident != tid and ident in tasks):
            reasons.append("%s: id doppio (%s)" % (tid, ident))
        seen[ident] = tid
    return reasons, apart


def restart_report(st, armed, lint, base_dir=None):
    """(exit_code, lines) for the CLI."""
    reasons, apart = restart_check(st, armed, lint, base_dir)
    lines = ["android fuori dal flusso a batch: %s" % ", ".join(apart)] if apart else []
    tasks = st.get("task") if isinstance(st.get("task"), dict) else {}
    parked = sorted(k for k, v in tasks.items() if isinstance(v, dict) and v.get("stato") == "in_coda" and v.get("parked"))
    if parked:
        lines.append("parcheggiate, non controllate: %s" % ", ".join(parked))
    if reasons:
        return 1, ["NOT READY: " + "; ".join(reasons)] + lines
    return 0, ["READY"] + lines


def watchdog_once(probe, start, history_path, now=None, max_per_hour=WATCHDOG_MAX_PER_HOUR):
    """'ok' | 'restarted' | 'failed' | 'limited'. probe() -> bool (rz answers), start() -> bool."""
    now = time.time() if now is None else now
    if probe():
        return "ok"
    try:
        with open(history_path, "rb") as f:
            raw = f.read(HISTORY_MAX_BYTES + 1)
        hist = json.loads(raw.decode("utf-8-sig")) if len(raw) <= HISTORY_MAX_BYTES else None
        if not isinstance(hist, list) or not all(isinstance(x, (int, float)) and not isinstance(x, bool) for x in hist):
            hist = None
    except FileNotFoundError:
        hist = []
    except (OSError, ValueError):
        hist = None
    if hist is None:  # unreadable history: count the hour as full, never loop
        _atomic_json(history_path, [now] * max_per_hour)
        return "limited"
    hist = [x for x in hist if 0 <= now - x < 3600]
    if len(hist) >= max_per_hour:
        return "limited"
    _atomic_json(history_path, hist + [now])
    try:
        return "restarted" if start() else "failed"
    except (OSError, subprocess.SubprocessError):
        return "failed"
