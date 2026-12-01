r"""pulitore_finestre - zero-token closer of IDLE task windows (unita/chiusa) + optional RAM hogs on low RAM (stdlib only).

CLI: python -I pulitore_finestre.py [--dry-run] [--state-dir DIR] [--ledger FILE] [--interval SECONDS]
Default = APPLY (the 10-minute scheduled job passes no flag); --dry-run prints the plan and changes nothing.
For each task in STATO.json whose state is unita/chiusa and that records a window pid + pid_inizio: the process tree under
that pid is sampled 3 times, INTERVAL (25 s) apart; only if both CPU deltas are < 1 s and the tree did not change is it closed
with `taskkill /PID <that cmd pid> /T /F`. Reuses pulitore.plan_explain (identity by pid_inizio, coordinator/self/active-task
guards, ambiguous-tree refusal). Extra guards: target name must be cmd.exe/claude.exe, no protected system/terminal/Defender
process in the tree, session c0ec0023 untouchable. Right before each kill STATO.json and the process list are re-read and
the plan re-proved. One audit line is appended to the ledger BEFORE every kill; a failing audit write refuses the kill.
Fail closed: APPLY refuses EVERY kill (exit 4, one ledger line) unless coordinatore.pid is a running process AND
coordinatore.pid_inizio is recorded and matches its start time (stato.py heartbeat --pid records it); dry-run only warns.
RAM app kills also spare ancestors of the coordinator and of active-task pids. Second layer: any process whose command
line matches the remote-control coordinator pattern (same regex as coordkeep.COORD_RE) is protected with its ancestors and
descendants, whatever STATO.json says.
Optional owner apps (Claude desktop, NVIDIA Overlay, NitroSense, CrossDevice, exact path) are closed ONLY when free RAM < 3 GB.
Single instance: lock file pulitore-finestre.lock in the state dir (stale after 10 min).
Data dir: --state-dir (default: env RYZHUK_STATO_DIR, else this directory); ledger default <state-dir>/pulitore.log.
Exit: 0 ok (also nothing to do / another run active), 2 usage, 4 STATO.json or process list unreadable, audit write failed.
"""
import argparse
import json
import math
import os
import re
import subprocess
import sys
import time
from datetime import datetime

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)  # python -I does not add the script dir

import guardiano_ram  # noqa: E402
import pulitore  # noqa: E402

SAMPLE_GAP_S = 25.0
CPU_DELTA_MAX_S = 1.0
RAM_FLOOR_GB = 3.0
STATE_MAX_BYTES = 4 * 1024 * 1024
LOCK_STALE_S = 600
CLOSABLE = ("unita", "chiusa")
PROTECTED_SESSIONS = ("c0ec0023",)
COORD_RE = re.compile(r'remote-control .?"?coordinatore')  # copy of coordkeep.COORD_RE (read-only, kept in sync by a test)
ALLOWED_TARGET_NAMES = {"cmd.exe", "claude.exe"}
PROTECTED_NAMES = {
    "explorer.exe", "windowsterminal.exe", "wt.exe", "msmpeng.exe", "nissrv.exe", "securityhealthservice.exe",
    "securityhealthsystray.exe", "svchost.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe",
    "lsass.exe", "smss.exe", "dwm.exe", "system", "registry", "sihost.exe", "fontdrvhost.exe", "taskhostw.exe",
    "ctfmon.exe", "startmenuexperiencehost.exe", "runtimebroker.exe", "searchhost.exe", "shellexperiencehost.exe"}
_B = chr(92)
_WA = "C:" + _B + "Program Files" + _B + "WindowsApps" + _B
OPTIONAL_APPS = [
    (re.compile(re.escape(_WA) + r"Claude_[^\\]+" + re.escape(_B + "app" + _B + "Claude.exe"), re.I), "Claude desktop"),
    (re.compile(re.escape("C:" + _B + "Program Files" + _B + "NVIDIA Corporation" + _B + "NVIDIA App" + _B + "CEF" + _B
                          + "NVIDIA Overlay.exe"), re.I), "NVIDIA Overlay"),
    (re.compile(re.escape(_WA) + r"ulictekinc\.nitrosensefornotebook_[^\\]+\\(?:[^\\]+\\)*[^\\]+\.exe", re.I), "NitroSense"),
    (re.compile(re.escape(_WA) + r"[^\\]*CrossDevice[^\\]*\\(?:[^\\]+\\)*CrossDevice(?:Service|Resume)\.exe", re.I), "CrossDevice"),
]
ID_RE = pulitore.ID_RE


class AuditError(OSError):
    pass


def _clean(text, cap=80):
    return re.sub(r"[\x00-\x1f\x7f]", " ", str(text))[:cap]


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def ledger_append(path, msg):
    """Strict audit write: raises AuditError (callers refuse the kill)."""
    try:
        with open(path, "a", encoding="utf-8") as f:
            f.write("%s %s\n" % (datetime.now().isoformat(timespec="seconds"), _clean(msg, 300)))
    except (OSError, ValueError) as e:
        raise AuditError("audit write failed: %s" % _clean(e, 100))


def load_state(state_dir):
    """STATO.json as dict with a 'task' dict, or None (missing, oversize, bad UTF-8/JSON, wrong shape)."""
    try:
        with open(os.path.join(state_dir, "STATO.json"), "rb") as f:
            raw = f.read(STATE_MAX_BYTES + 1)
        if len(raw) > STATE_MAX_BYTES:
            return None
        st = json.loads(raw.decode("utf-8-sig"))
    except (OSError, ValueError):
        return None
    return st if isinstance(st, dict) and isinstance(st.get("task"), dict) else None


def list_processes():
    """[{pid,ppid,name,path,cmdline,created,cpu}] via Win32_Process (cpu = kernel+user seconds) or None."""
    ps = ("[Console]::OutputEncoding=[Text.Encoding]::UTF8; @(Get-CimInstance Win32_Process | ForEach-Object { "
          "[pscustomobject]@{pid=[int]$_.ProcessId; ppid=[int]$_.ParentProcessId; name=$_.Name; path=$_.ExecutablePath; "
          "cmdline=$_.CommandLine; created=$(if($_.CreationDate){[DateTimeOffset]::new($_.CreationDate)."
          "ToUnixTimeMilliseconds()/1000.0}else{$null}); cpu=([double]$_.KernelModeTime+[double]$_.UserModeTime)/1e7} }) "
          "| ConvertTo-Json -Compress")
    try:
        r = subprocess.run([pulitore.powershell_exe(), "-NoProfile", "-Command", ps], capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=60)
        data = json.loads(r.stdout) if r.returncode == 0 else None
    except (OSError, ValueError, subprocess.SubprocessError):
        return None
    return [data] if isinstance(data, dict) else (data if isinstance(data, list) and data else None)


def kill(pid, tree, runner=subprocess.run):
    """taskkill /PID n [/T] /F, argument array, absolute exe. True on rc 0."""
    if not pulitore._valid_pid(pid):
        raise ValueError("invalid pid")
    cmd = [pulitore.taskkill_exe(), "/PID", str(pid)] + (["/T"] if tree else []) + ["/F"]
    return runner(cmd, capture_output=True, text=True, timeout=30).returncode == 0


def clear_pid_in(state_dir):
    def clearer(tid, pid, inizio):
        env = dict(os.environ, RYZHUK_STATO_DIR=state_dir)
        r = subprocess.run([sys.executable, "-I", os.path.join(HERE, "stato.py"), "clear-pid", tid, "--if-pid",
                            str(int(pid)), "--if-inizio", repr(float(inizio))], capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=30, env=env)
        if r.returncode != 0:
            raise OSError("stato clear-pid rc=%d" % r.returncode)
    return clearer


def _procs(raw):
    if not isinstance(raw, list):
        return None
    return [x for x in raw if isinstance(x, dict) and pulitore._valid_pid(x.get("pid")) and isinstance(x.get("ppid"), int)]


def _session_hit(text):
    t = str(text or "").lower()
    return any(s in t for s in PROTECTED_SESSIONS)


def _coord_hit(text):
    return bool(COORD_RE.search(str(text or "")))


def _guards(state, procs, self_pid):
    """(coordinator pid, protected-extra set): active-task pids + protected-session pids and their ancestors."""
    coord = (state.get("coordinatore") or {}).get("pid") if isinstance(state.get("coordinatore"), dict) else None
    coord = coord if pulitore._valid_pid(coord) else None
    extra = {t["pid"] for t in state["task"].values() if isinstance(t, dict) and t.get("stato") not in pulitore.ENDED
             and pulitore._valid_pid(t.get("pid"))}
    parent_of = {x["pid"]: x["ppid"] for x in procs if pulitore._valid_pid(x["ppid"])}
    for x in procs:
        if _session_hit(x.get("cmdline")):
            extra |= {x["pid"]} | pulitore._ancestors(x["pid"], parent_of)
        if _coord_hit(x.get("cmdline")):  # second layer: the remote-control coordinator, its ancestors and descendants
            extra |= {x["pid"]} | pulitore._ancestors(x["pid"], parent_of) | pulitore._descendants(x["pid"], procs)
    return coord, extra


def coordinator_status(state, procs):
    """(pid, None) when the coordinator is PROVEN (valid recorded pid, running, coordinatore.pid_inizio recorded and
    matching its start time); else (None, reason). Every APPLY kill requires it (fail closed)."""
    c = state.get("coordinatore") if isinstance(state, dict) else None
    if not isinstance(c, dict):
        return None, "coordinator record missing"
    pid = c.get("pid")
    if not pulitore._valid_pid(pid):
        return None, "coordinator pid unknown"
    live = next((x for x in procs if x["pid"] == pid), None)
    if live is None:
        return None, "coordinator pid %d not running (stale)" % pid
    rec_start = c.get("pid_inizio")
    if rec_start is None:
        return None, "coordinator pid_inizio not recorded: pid %d cannot be proven (pid reuse)" % pid
    want, got = pulitore._epoch(rec_start), live.get("created")
    if want is None or not _num(got) or abs(float(got) - want) > pulitore.START_TOLERANCE_S:
        return None, "coordinator pid %d start time does not match the recorded one" % pid
    return pid, None


def plan_window(tid, rec, state, procs, self_pid):
    """(pid, why): pid is None when refused. Pure."""
    if not isinstance(tid, str) or not ID_RE.fullmatch(tid) or not isinstance(rec, dict):
        return None, "bad record"
    if rec.get("stato") not in CLOSABLE:
        return None, "state %s not closable" % _clean(rec.get("stato"), 20)
    pid = rec.get("pid")
    if not pulitore._valid_pid(pid):
        return None, "no valid pid"
    if _session_hit(rec.get("sessione")) or _session_hit(rec.get("finestra")):
        return None, "protected session"
    if sum(1 for t in state["task"].values() if isinstance(t, dict) and t.get("pid") == pid) != 1:
        return None, "pid recorded by more than one task"
    live = next((x for x in procs if x["pid"] == pid), None)
    if live is None:
        return None, "pid not running"
    if str(live.get("name") or "").lower() not in ALLOWED_TARGET_NAMES:
        return None, "process name not allowed"
    tree = {pid} | pulitore._descendants(pid, procs)
    for x in procs:
        if x["pid"] in tree and (str(x.get("name") or "").lower() in PROTECTED_NAMES
                                 or _session_hit(x.get("cmdline")) or _coord_hit(x.get("cmdline"))):
            return None, "protected process in tree"
    coord, extra = _guards(state, procs, self_pid)
    pids, reasons = pulitore.plan_explain(rec, procs, tid, self_pid, coord, extra, True)
    return (pids[0] if pids else None), "; ".join(reasons)


def tree_cpu(procs, pid):
    """(frozenset(pids), total cpu seconds) or None when the pid is gone or any counter is unknown/invalid."""
    if not any(x["pid"] == pid for x in procs):
        return None
    ids = {pid} | pulitore._descendants(pid, procs)
    total = 0.0
    for x in procs:
        if x["pid"] in ids:
            c = x.get("cpu")
            if not _num(c) or c < 0:
                return None
            total += c
    return frozenset(ids), total


def idle(samples, pid, limit=CPU_DELTA_MAX_S):
    t = [tree_cpu(s, pid) for s in samples]
    if any(x is None for x in t) or len({x[0] for x in t}) != 1:
        return False
    return all(0 <= b[1] - a[1] < limit for a, b in zip(t, t[1:]))


def pick_apps(procs, protected):
    out = []
    for x in procs:
        p = x.get("path")
        if isinstance(p, str) and x["pid"] not in protected:
            for rx, label in OPTIONAL_APPS:
                if rx.fullmatch(p):
                    out.append((x["pid"], label))
                    break
    return out


def run(state, *, lister, killer, clearer, free_gb, sleep, state_loader, apply, ledger, self_pid, out,
        interval=SAMPLE_GAP_S):
    res = {"planned": [], "closed": [], "ram_closed": [], "error": None}
    if not isinstance(state, dict) or not isinstance(state.get("task"), dict):
        res["error"] = "STATO.json unreadable"
        return res

    def listing():
        try:
            return _procs(lister())
        except (OSError, ValueError, subprocess.SubprocessError):
            return None

    mode = "APPLY" if apply else "DRY-RUN"
    s0 = listing()
    if s0 is None:
        res["error"] = "process list unreadable"
        return res
    _, why_c = coordinator_status(state, s0)
    if why_c:
        if apply:
            _best_effort(ledger, "REFUSED all kills: %s" % why_c)
            out("REFUSED: %s: no process is closed" % why_c)
            res["error"] = "coordinator unproven (%s): every kill refused" % why_c
            return res
        out("WARNING: %s: APPLY would refuse every kill" % why_c)
    cand = {}
    for tid, rec in state["task"].items():
        pid, why = plan_window(tid, rec, state, s0, self_pid)
        if pid is not None:
            cand[tid] = pid
    if cand:
        samples = [s0]
        for _ in range(2):
            sleep(interval)
            s = listing()
            if s is None:
                res["error"] = "process list unreadable"
                return res
            samples.append(s)
        for tid, pid in cand.items():
            if not idle(samples, pid):
                out("%s KEPT %s pid %d: busy or unknown activity" % (mode, tid, pid))
                continue
            res["planned"].append((tid, pid))
            if not apply:
                out("%s would close %s pid %d (idle, taskkill /PID %d /T /F)" % (mode, tid, pid, pid))
                continue
            try:
                st2 = state_loader()
                fresh = listing()
                if not isinstance(st2, dict) or not isinstance(st2.get("task"), dict) or fresh is None:
                    raise ValueError("re-read failed")
                p2, why = plan_window(tid, st2["task"].get(tid), st2, fresh, self_pid)
                if coordinator_status(st2, fresh)[1]:
                    p2 = None  # coordinator no longer proven: fail closed
                rec = st2["task"][tid]
                last = tree_cpu(samples[-1], pid)
                now = tree_cpu(fresh, pid)
                if (p2 != pid or rec.get("pid") != state["task"][tid].get("pid")
                        or rec.get("pid_inizio") != state["task"][tid].get("pid_inizio")
                        or last is None or now is None or last[0] != now[0] or not 0 <= now[1] - last[1] < CPU_DELTA_MAX_S):
                    out("%s SKIP %s pid %d: no longer provably idle at kill time" % (mode, tid, pid))
                    continue
            except (OSError, ValueError, KeyError):
                out("%s SKIP %s pid %d: state re-read failed" % (mode, tid, pid))
                continue
            try:
                ledger_append(ledger, "CLOSE %s pid=%d idle (taskkill /T /F)" % (tid, pid))
            except AuditError as e:
                res["error"] = str(e)
                out("REFUSED %s pid %d: %s" % (tid, pid, e))
                return res
            try:
                ok = killer(pid, True)
            except (OSError, ValueError, subprocess.SubprocessError):
                ok = False
            if not ok:
                _best_effort(ledger, "FAILED %s pid=%d taskkill nonzero" % (tid, pid))
                out("FAILED %s pid %d" % (tid, pid))
                continue
            res["closed"].append(pid)
            out("CLOSED %s pid %d" % (tid, pid))
            try:
                clearer(tid, pid, pulitore._epoch(rec.get("pid_inizio")))
            except (OSError, ValueError, TypeError, subprocess.SubprocessError):
                _best_effort(ledger, "CLEAR-FAILED %s pid=%d" % (tid, pid))
    return _ram(state, res, listing, killer, free_gb, ledger, self_pid, out, apply, mode)


def _best_effort(ledger, msg):
    try:
        ledger_append(ledger, msg)
    except AuditError:
        pass


def _ram(state, res, listing, killer, free_gb, ledger, self_pid, out, apply, mode):
    try:
        free = free_gb()
    except Exception:
        free = None
    if not _num(free) or free >= RAM_FLOOR_GB:
        return res
    procs = listing()
    if procs is None:
        res["error"] = "process list unreadable"
        return res
    coord, extra = _guards(state, procs, self_pid)
    cpid, why_c = coordinator_status(state, procs)
    if why_c:
        if apply:
            _best_effort(ledger, "REFUSED optional-app kills: %s" % why_c)
            out("REFUSED: %s: no optional app is closed" % why_c)
            res["error"] = "coordinator unproven (%s): app kills refused" % why_c
            return res
        out("WARNING: %s: APPLY would refuse every kill" % why_c)
    parent_of = {x["pid"]: x["ppid"] for x in procs if pulitore._valid_pid(x["ppid"])}
    prot = {self_pid} | pulitore._ancestors(self_pid, parent_of) | extra
    prot |= {t["pid"] for t in state["task"].values() if isinstance(t, dict) and pulitore._valid_pid(t.get("pid"))}
    for root in ({coord} if coord else set()) | {cpid} - {None} | set(extra):
        prot |= {root} | pulitore._ancestors(root, parent_of)
    for pid, label in pick_apps(procs, prot):
        if not apply:
            out("%s would close %s pid %d (free RAM %.1f GB < %.0f GB)" % (mode, label, pid, free, RAM_FLOOR_GB))
            continue
        try:
            ledger_append(ledger, "CLOSE-APP %s pid=%d free=%.1fGB" % (label, pid, free))
        except AuditError as e:
            res["error"] = str(e)
            return res
        try:
            if killer(pid, False):
                res["ram_closed"].append(pid)
                out("CLOSED %s pid %d" % (label, pid))
        except (OSError, ValueError, subprocess.SubprocessError):
            _best_effort(ledger, "FAILED %s pid=%d" % (label, pid))
    return res


class Lock:
    def __init__(self, path):
        self.path, self.held = path, False

    def __enter__(self):
        for _ in range(2):
            try:
                fd = os.open(self.path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                os.write(fd, ("%d" % os.getpid()).encode())
                os.close(fd)
                self.held = True
                return self
            except FileExistsError:
                try:
                    if time.time() - os.path.getmtime(self.path) <= LOCK_STALE_S:
                        return self
                    os.remove(self.path)
                except OSError:
                    return self
        return self

    def __exit__(self, *a):
        if self.held:
            try:
                os.remove(self.path)
            except OSError:
                pass


def _dir_arg(v):
    if "\x00" in v or not re.match(r"\A[A-Za-z]:[\\/]", v) or ":" in v[2:] or "~" in v:
        raise argparse.ArgumentTypeError("absolute drive-letter path required")
    if not os.path.isdir(v):
        raise argparse.ArgumentTypeError("not a directory")
    return os.path.abspath(v)


def _interval(v):
    f = float(v)
    if not math.isfinite(f) or f < 0 or f > 120:
        raise argparse.ArgumentTypeError("0..120")
    return f


def main(argv=None, deps=None):
    ap = argparse.ArgumentParser(prog="pulitore_finestre.py")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--state-dir", type=_dir_arg)
    ap.add_argument("--ledger")
    ap.add_argument("--interval", type=_interval, default=SAMPLE_GAP_S)
    try:
        args = ap.parse_args(argv)
    except SystemExit as e:
        return 2 if e.code else 0
    sd = args.state_dir
    if sd is None:
        try:
            sd = _dir_arg(os.environ.get("RYZHUK_STATO_DIR") or HERE)
        except argparse.ArgumentTypeError:
            print("ERRORE: invalid RYZHUK_STATO_DIR", file=sys.stderr)
            return 2
    ledger = args.ledger or os.path.join(sd, "pulitore.log")
    if "\x00" in ledger:
        print("ERRORE: invalid --ledger", file=sys.stderr)
        return 2
    d = dict(lister=list_processes, killer=kill, clearer=clear_pid_in(sd), free_gb=guardiano_ram.free_ram_gb,
             sleep=time.sleep, self_pid=os.getpid())
    d.update(deps or {})
    state = load_state(sd)
    if state is None:
        print("ERRORE: STATO.json unreadable in " + _clean(sd, 120))
        return 4
    with Lock(os.path.join(sd, "pulitore-finestre.lock")) as lock:
        if not lock.held:
            print("another pulitore_finestre run is active: nothing done")
            return 0
        res = run(state, lister=d["lister"], killer=d["killer"], clearer=d["clearer"], free_gb=d["free_gb"],
                  sleep=d["sleep"], state_loader=lambda: load_state(sd), apply=not args.dry_run, ledger=ledger,
                  self_pid=d["self_pid"], out=print, interval=args.interval)
    if res["error"]:
        print("ERRORE: " + _clean(res["error"], 120))
        return 4
    return 0


if __name__ == "__main__":
    sys.exit(main())
