r"""gate_idle - zero-token idle gate bot (GATE3, stdlib only): runs the full gate on main when the machine is idle.

CLI: python -I gate_idle.py --repo <main checkout> [--dry-run] [--state-dir DIR] [--ledger FILE] [--min-free-gb 3]
Scheduled every 10 minutes (register-gate-idle.ps1). It starts `scripts/verify.ps1 -Stage all -SkipIfGated` in the main checkout as a
DETACHED process (output to a log in the state dir) ONLY when ALL of these hold; otherwise it prints one SKIP line and exits 0:
  1. the main checkout is on `main`, clean, and its HEAD^{tree} is NOT listed in <git-common-dir>/ryzhuk-gated-trees. This is the
     safety net: a tree closed at the low tier (never recorded) or left by a red/killed close is gated later; `unita` tasks are only named
     in the log line. No task state is required;
  2. no task is in a building state (lanciata / implementata / in_review / gate, same list as guardiano_ram.BUSY). close-task holds the
     task in `gate` from the merge to the end of the gate stages, and its lock <git-common-dir>/ryzhuk-close-task.lock (live pid) also blocks;
  3. no tree listed in <git-common-dir>/ryzhuk-manual-gate (written by close-task exit 13 "gate scripts changed") is still ungated: the
     merged gate scripts are never run unattended, a human gates by hand once. Marker lines are '<tree> <unix seconds>'; the bot (armed
     runs only) removes, atomically and with a log line, entries whose tree was gated, are older than 7 days, or left main's history
     (the 50-entry gated-trees window can otherwise push a hand-gated tree out and block the bot forever). It also refuses when the diff from
     the LAST gated tree to HEAD touches the gate-script set close-task protects (fixed core + scripts named by that tree's verify.ps1),
     whatever merge path (close-task, cloud-merge, by hand) brought it: no gated baseline = refuse. An expired marker does not lift that;
     docs-only diffs (docs/**, *.md, e.g. docs/process/FLAKY.txt) are skipped by verify -SkipIfGated and never recorded, so the bot
     tries such a tree twice and then logs "gate by hand";
  4. the machine-wide verify lock (named mutex Global\RyzhukAssistantVerifyTest) is free (non blocking probe, unknown = held);
  5. free RAM >= --min-free-gb (default and minimum 3 GB = the need of build+test, verify.ps1 -MinFreeRamMB 3000 (GATERAM3), measured
     with guardiano_ram.free_ram_gb; unreadable = refuse);
  6. no gate started by this bot is still running (pid + process start time recorded in gate-idle-state.json) and the same tree
     was started fewer than 2 times, at least 30 minutes apart (a red gate must not loop forever).
It NEVER kills anything and never touches a process it did not start. Every decision (SKIP reason, DRY-RUN, START, error) is appended
to the ledger (default <state-dir>/gate-idle.log; pythonw has no stdout; an identical consecutive line is written once); the START line is
written BEFORE the start and a failing write refuses the start (a failing SKIP line is not fatal). --dry-run prints the decision and changes nothing.
Single instance: lock file gate-idle.lock in the state dir (stale after 10 min). Data dir: --state-dir (default env RYZHUK_STATO_DIR,
else this directory).
Exit: 0 ok (also nothing to do), 2 usage, 4 STATO.json unreadable / audit write failed / start failed.
"""
import argparse
import ctypes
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

try:
    import guardiano_ram  # noqa: E402  (the sessions dir copy: same BUSY states and RAM probe as the launcher guard)
    BUSY = tuple(guardiano_ram.BUSY)
    free_ram_gb = guardiano_ram.free_ram_gb
except ImportError:      # standalone copy (tests, mirror dir): the same two facts, built in
    BUSY = ("lanciata", "implementata", "in_review", "gate")

    def free_ram_gb():
        """Available physical RAM in GB, or None when it cannot be read."""
        try:
            class MS(ctypes.Structure):
                _fields_ = [("l", ctypes.c_ulong), ("load", ctypes.c_ulong)] + [(n, ctypes.c_ulonglong) for n in
                                                                             ("tp", "ap", "tpf", "apf", "tv", "av", "ae")]
            m = MS()
            m.l = ctypes.sizeof(MS)
            if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m)):
                return None
            return m.ap / 2 ** 30
        except Exception:
            return None

LOCK_NAME = "Global\\RyzhukAssistantVerifyTest"
# GATERAM3: the need of the gate, the same number verify.ps1 waits for ([int]$MinFreeRamMB = 3000, GATERAM1), not a flat 6 GB.
# Default and floor of --min-free-gb; test_gate_idle parses verify.ps1 so the two cannot drift. Same value in rz gate.GATE_MIN_FREE_GB.
MIN_FREE_GB = 3000 / 1000.0
STATE_MAX_BYTES = 4 * 1024 * 1024
SMALL_MAX_BYTES = 64 * 1024
LOCK_STALE_S = 600
CLOSE_LOCK_FRESH_S = 120
MAX_ATTEMPTS = 2
RETRY_GAP_S = 30 * 60
DETACHED = 0x00000008 | 0x00000200 | 0x08000000   # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP | CREATE_NO_WINDOW
BREAKAWAY = 0x01000000                              # CREATE_BREAKAWAY_FROM_JOB (the scheduler's job may or may not allow it)
HEX_RE = re.compile(r"\A[0-9a-f]{40,64}\Z")
MARKER_TTL_S = 7 * 24 * 3600     # a manual-gate marker nobody acted on for 7 days is dropped (logged)
HISTORY_N = 2000
GATE_CORE = ("verify.ps1", "status.ps1", "gate-summary.ps1", "gate-ledger.ps1", "lint-tests.ps1", "select-tests.ps1",
             "coverage-gate.ps1", "pick-reviewer.ps1")    # same fixed core as close-task.ps1 $gateNames


class AuditError(OSError):
    pass


def _clean(text, cap=80):
    return re.sub(r"[\x00-\x1f\x7f]", " ", str(text))[:cap]


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def ledger_append(path, msg):
    """Strict audit write: raises AuditError (the caller refuses the start)."""
    try:
        with open(path, "a", encoding="utf-8") as f:
            f.write("%s %s\n" % (datetime.now().isoformat(timespec="seconds"), _clean(msg, 300)))
    except (OSError, ValueError) as e:
        raise AuditError("audit write failed: %s" % _clean(e, 100))


def log_decision(path, msg):
    """Best-effort decision log (SKIP, DRY-RUN, errors): never raises, writes an identical consecutive message once."""
    try:
        text = _clean(msg, 300)
        try:
            with open(path, "rb") as f:
                f.seek(0, 2)
                f.seek(max(0, f.tell() - 1024))
                lines = f.read().decode("utf-8", "replace").splitlines()
            if lines and lines[-1].partition(" ")[2] == text:
                return
        except OSError:
            pass
        ledger_append(path, msg)
    except Exception:
        pass


def load_json(path, cap):
    """Parsed JSON dict, or None (missing, oversize, bad UTF-8/JSON, not an object)."""
    try:
        with open(path, "rb") as f:
            raw = f.read(cap + 1)
        if len(raw) > cap:
            return None
        d = json.loads(raw.decode("utf-8-sig"))
    except (OSError, ValueError):
        return None
    return d if isinstance(d, dict) else None


def load_state(state_dir):
    st = load_json(os.path.join(state_dir, "STATO.json"), STATE_MAX_BYTES)
    return st if st is not None and isinstance(st.get("task"), dict) else None


# ----------------------------------------------------------------------------- real-machine probes (all injectable)
def verify_lock_held(name=LOCK_NAME):
    """True when another verify run holds the machine-wide test lock. Non blocking; any doubt = held (fail closed)."""
    try:
        k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.OpenMutexW.restype = ctypes.c_void_p
        k.OpenMutexW.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_wchar_p]
        k.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
        k.WaitForSingleObject.restype = ctypes.c_ulong
        k.ReleaseMutex.argtypes = [ctypes.c_void_p]
        k.CloseHandle.argtypes = [ctypes.c_void_p]
        h = k.OpenMutexW(0x00100000, 0, name)   # SYNCHRONIZE
        if not h:
            return ctypes.get_last_error() != 2   # ERROR_FILE_NOT_FOUND = nobody ever created it / all closed = free
        try:
            r = k.WaitForSingleObject(h, 0)
            if r in (0x00000000, 0x00000080):      # WAIT_OBJECT_0 / WAIT_ABANDONED: we got it, so it was free
                k.ReleaseMutex(h)
                return False
            return True
        finally:
            k.CloseHandle(h)
    except Exception:
        return True


def process_start(pid):
    """Creation time (FILETIME int) of a RUNNING pid, or None when it is not running / unreadable."""
    try:
        k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.OpenProcess.restype = ctypes.c_void_p
        k.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
        k.GetExitCodeProcess.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong)]
        k.GetProcessTimes.argtypes = [ctypes.c_void_p] + [ctypes.POINTER(ctypes.c_ulonglong)] * 4
        k.CloseHandle.argtypes = [ctypes.c_void_p]
        h = k.OpenProcess(0x1000, 0, int(pid))      # PROCESS_QUERY_LIMITED_INFORMATION
        if not h:
            return None
        try:
            code = ctypes.c_ulong()
            if not k.GetExitCodeProcess(h, ctypes.byref(code)) or code.value != 259:   # STILL_ACTIVE
                return None
            c, e, kt, ut = (ctypes.c_ulonglong() for _ in range(4))
            if not k.GetProcessTimes(h, ctypes.byref(c), ctypes.byref(e), ctypes.byref(kt), ctypes.byref(ut)):
                return None
            return int(c.value)
        finally:
            k.CloseHandle(h)
    except Exception:
        return None


def git_out(repo, args):
    """(rc, stdout text) of git -C repo <args> (argument array, no shell); (-1, '') when git cannot run."""
    try:
        r = subprocess.run(["git", "-C", repo] + list(args), capture_output=True, text=True, encoding="utf-8",
                           errors="replace", timeout=60)
        return r.returncode, r.stdout
    except (OSError, subprocess.SubprocessError):
        return -1, ""


def powershell_exe():
    root = os.environ.get("SystemRoot") or r"C:\Windows"
    p = os.path.join(root, "System32", "WindowsPowerShell", "v1.0", "powershell.exe")
    return p if os.path.isfile(p) else None


def spawn_gate(repo, log_path):
    """Start verify.ps1 detached, output to log_path. Returns the pid. Argument array, absolute exe, no shell."""
    ps = powershell_exe()
    verify = os.path.join(repo, "scripts", "verify.ps1")
    if ps is None or not os.path.isfile(verify):
        raise OSError("powershell.exe or scripts/verify.ps1 not found")
    cmd = [ps, "-NoProfile", "-File", verify, "-Stage", "all", "-SkipIfGated"]
    with open(log_path, "ab") as logf:
        for flags in (DETACHED | BREAKAWAY, DETACHED):
            try:
                p = subprocess.Popen(cmd, cwd=repo, stdin=subprocess.DEVNULL, stdout=logf, stderr=subprocess.STDOUT,
                                     creationflags=flags, close_fds=True)
                return p.pid
            except OSError:
                if flags == DETACHED:
                    raise
    raise OSError("cannot start verify.ps1")


# ----------------------------------------------------------------------------- decision (pure given its inputs)
def repo_facts(repo, git):
    """(branch, clean, tree, gated_file) or None when git cannot answer (fail closed)."""
    rc, out = git(repo, ["symbolic-ref", "--short", "-q", "HEAD"])
    if rc != 0:
        return None
    branch = out.strip()
    rc, out = git(repo, ["status", "--porcelain", "--untracked-files=all"])
    if rc != 0:
        return None
    clean = out.strip() == ""
    rc, out = git(repo, ["rev-parse", "HEAD^{tree}"])
    tree = out.strip()
    if rc != 0 or not HEX_RE.match(tree):
        return None
    rc, out = git(repo, ["rev-parse", "--path-format=absolute", "--git-common-dir"])
    common = out.strip()
    if rc != 0 or not common:
        return None
    return branch, clean, tree, os.path.join(common, "ryzhuk-gated-trees")


def close_in_flight(lock_path, alive, now):
    """True while a close-task run holds <git-common-dir>/ryzhuk-close-task.lock: its pid is alive, or the pid is unreadable and the
    file is fresh. A dead pid (stale lock) does not block."""
    try:
        with open(lock_path, "rb") as f:
            raw = f.read(64)
        mtime = os.path.getmtime(lock_path)
    except FileNotFoundError:
        return False
    except OSError:
        return True
    try:
        pid = int(raw.decode("ascii").strip())
    except ValueError:
        pid = 0
    if pid > 0:
        return alive(pid) is not None
    return now - mtime < CLOSE_LOCK_FRESH_S


def gated_list(path):
    """Recorded trees in file order; None when the file exists but is unreadable (fail closed); empty when absent."""
    if not os.path.exists(path):
        return []
    try:
        with open(path, "rb") as f:
            raw = f.read(SMALL_MAX_BYTES + 1)
        if len(raw) > SMALL_MAX_BYTES:
            return None
        return [ln.strip() for ln in raw.decode("utf-8-sig").splitlines() if ln.strip()]
    except (OSError, ValueError):
        return None


def gated_trees(path):
    """Set of recorded trees; None when the file exists but is unreadable (fail closed); empty when absent."""
    lst = gated_list(path)
    return None if lst is None else set(lst)


def marker_entries(path):
    """(list of (tree, unix seconds or None, original line), file mtime) of the manual-gate marker; ([], 0) when absent; None when unreadable
    or a line is not '<tree>[ <unix seconds>]' (fail closed). A line without a time ages by the file's mtime."""
    if not os.path.exists(path):
        return [], 0.0
    try:
        with open(path, "rb") as f:
            raw = f.read(SMALL_MAX_BYTES + 1)
        mtime = os.path.getmtime(path)
        if len(raw) > SMALL_MAX_BYTES:
            return None
        res = []
        for ln in raw.decode("utf-8-sig").splitlines():
            ln = ln.strip()
            if not ln:
                continue
            parts = ln.split()
            if len(parts) > 2 or not HEX_RE.match(parts[0]):
                return None
            ts = None
            if len(parts) == 2:
                if not re.match(r"\A[0-9]{1,12}\Z", parts[1]):
                    return None
                ts = float(parts[1])
            res.append((parts[0], ts, ln))
        return res, mtime
    except (OSError, ValueError):
        return None


def _rewrite_marker(path, lines):
    """Atomic best-effort rewrite (temp + replace) of the marker with the lines to keep; no lines left = the file is removed."""
    try:
        if not lines:
            os.remove(path)
            return
        tmp = "%s.tmp-%d" % (path, os.getpid())
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
        os.replace(tmp, path)
    except OSError:
        pass


def _marker_tree_in_history(repo, tree, git):
    """False only when git positively shows the marked tree is in none of the last HISTORY_N commits of HEAD (reset away / rewritten)."""
    rc, out = git(repo, ["log", "--format=%T", "-n", str(HISTORY_N), "HEAD"])
    if rc != 0:
        return True
    trees = [ln.strip() for ln in out.splitlines() if ln.strip()]
    if len(trees) >= HISTORY_N:
        return True     # history longer than we looked at: cannot judge, keep the marker
    return tree in set(trees)


def gate_script_changes(repo, base_tree, head_tree, git):
    """Gate-script paths that differ between the last gated tree and HEAD: the same set close-task protects (fixed core plus every
    scripts/*.ps1 that the BASE tree's verify.ps1 names). A list ([] = none); None when git cannot answer (fail closed)."""
    rc, out = git(repo, ["-c", "core.quotepath=false", "diff", "--name-only", "--no-renames", base_tree, head_tree])
    if rc != 0:
        return None
    names = [ln.strip() for ln in out.splitlines() if ln.strip()]
    if not names:
        return []
    rc, vtext = git(repo, ["show", "%s:scripts/verify.ps1" % base_tree])
    if rc != 0:
        return None
    rc, ls = git(repo, ["-c", "core.quotepath=false", "ls-tree", "--name-only", base_tree, "scripts/"])
    if rc != 0:
        return None
    vlow = vtext.lower()
    keys = set("scripts/" + n for n in GATE_CORE)
    for sn in ls.splitlines():
        leaf = re.sub(r"\Ascripts/", "", sn.strip()).lower()
        if leaf.endswith(".ps1") and leaf in vlow:
            keys.add("scripts/" + leaf)
    hit = []
    for n in names:
        key = "/".join(seg.rstrip(". ") for seg in n.replace("\\", "/").lower().split("/"))
        odd = n.lower().startswith("scripts/") and (":" in n or "~" in n)    # streams / 8.3 aliases: cannot be judged
        if key in keys or odd:
            hit.append(n)
    return hit


def decide(state, repo, st, *, git, lock_held, free_gb, alive, now, min_free_gb=MIN_FREE_GB, prune=False, note=None):
    """('start', reason, tree) or ('skip', reason, None). `st` is the bot's own state dict (attempts, last pid)."""
    tasks = state["task"]
    unita = sorted(t for t, r in tasks.items() if isinstance(r, dict) and r.get("stato") == "unita")
    facts = repo_facts(repo, git)
    if facts is None:
        return "skip", "git state of the main checkout unreadable", None
    branch, clean, tree, gated_file = facts
    if branch != "main":
        return "skip", "main checkout is on '%s', not main" % _clean(branch, 40), None
    if not clean:
        return "skip", "main checkout is dirty", None
    gated = gated_trees(gated_file)
    if gated is None:
        return "skip", "gated-trees file unreadable", None
    if tree in gated:
        return "skip", "tree %s already gated" % tree[:12], None
    busy = sorted(t for t, r in tasks.items() if isinstance(r, dict) and r.get("stato") in BUSY)
    if busy:
        return "skip", "task active and possibly building: %s" % _clean(",".join(busy), 60), None
    common = os.path.dirname(gated_file)
    if close_in_flight(os.path.join(common, "ryzhuk-close-task.lock"), alive, now):
        return "skip", "a close-task run is in flight (lock held)", None
    mpath = os.path.join(common, "ryzhuk-manual-gate")
    mk = marker_entries(mpath)
    if mk is None:
        return "skip", "manual-gate marker unreadable", None
    entries, mtime = mk
    pending, keep, dropped = [], [], []
    for t, ts, line in entries:
        if t in gated:
            dropped.append((t, "gated by hand"))
        elif now - (ts if ts is not None else mtime) > MARKER_TTL_S:
            dropped.append((t, "expired after %d days" % (MARKER_TTL_S // 86400)))
        elif not _marker_tree_in_history(repo, t, git):
            dropped.append((t, "no longer in the history of main"))
        else:
            pending.append(t)
            keep.append(line)
    if dropped and prune:
        _rewrite_marker(mpath, keep)
        for t, why in dropped:
            if note:
                note("manual-gate marker for tree %s dropped: %s" % (t[:12], why))
    if pending:
        return "skip", "manual gate required (close-task exit 13, gate scripts changed): tree %s not gated by hand" % _clean(sorted(pending)[0], 12), None
    # the same protection for any way a gate-script change reached main (cloud-merge, a hand merge, a push): the diff from the last gated tree
    # to HEAD must not touch the gate scripts, whatever wrote (or forgot) a marker
    # The baseline is the most recent RECORDED tree that is also a tree of main's first-parent history: verify.ps1 records a green full gate from ANY
    # worktree (a task/cloud branch too), so the last line of the file can be a branch-authored tree whose gate scripts then look "unchanged".
    order = gated_list(gated_file)
    base = None
    if order is not None:
        rc, out = git(repo, ["log", "--first-parent", "--format=%T", "-n", str(HISTORY_N), "main"])
        if rc == 0:
            on_main = set(ln.strip() for ln in out.splitlines() if ln.strip())
            base = next((t for t in reversed(order) if HEX_RE.match(t) and t in on_main), None)
    if base is None:
        return "skip", "no gated baseline tree on main's first-parent history (or git cannot tell): gate by hand once", None
    changed = gate_script_changes(repo, base, tree, git)
    if changed is None:
        return "skip", "cannot compare the gate scripts with the last gated tree %s" % base[:12], None
    if changed:
        return "skip", "gate scripts changed since the last gated tree %s (%s): gate by hand, branch-authored gate scripts are never run unattended" % (base[:12], _clean(", ".join(changed[:3]), 100)), None
    pid, started = st.get("pid"), st.get("pid_start")
    if isinstance(pid, int) and not isinstance(pid, bool) and pid > 0 and started is not None and alive(pid) == started:
        return "skip", "a gate started by this bot is still running (pid %d)" % pid, None
    if st.get("tree") == tree:
        attempts = st.get("attempts")
        last = st.get("last")
        if not isinstance(attempts, int) or isinstance(attempts, bool) or not _num(last):
            return "skip", "bot state for this tree unreadable", None
        if attempts >= MAX_ATTEMPTS:
            return "skip", "tree %s already tried %d times: gate by hand" % (tree[:12], attempts), None
        if now - last < RETRY_GAP_S:
            return "skip", "last attempt on this tree was %d s ago (< %d)" % (now - last, RETRY_GAP_S), None
    if lock_held():
        return "skip", "verify lock held by another run", None
    free = free_gb()
    if not _num(free):
        return "skip", "free RAM unreadable", None
    if free < min_free_gb:
        return "skip", "free RAM %.1f GB < %.1f GB" % (free, min_free_gb), None
    return "start", "tree %s not gated (unita: %s), machine idle, free %.1f GB" % (tree[:12], _clean(",".join(unita) or "none", 60), free), tree


def save_state(path, st):
    tmp = "%s.tmp-%d" % (path, os.getpid())
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(st, f)
    os.replace(tmp, path)


def run(state, repo, state_dir, ledger, *, apply, git, lock_held, free_gb, alive, spawner, now, out, min_free_gb=MIN_FREE_GB):
    """Returns 0 ok / 4 error."""
    sp = os.path.join(state_dir, "gate-idle-state.json")
    if os.path.exists(sp):
        st = load_json(sp, SMALL_MAX_BYTES)
        if st is None:
            out("SKIP bot state file unreadable: gate by hand or delete %s" % sp)
            return 0
    else:
        st = {}
    action, reason, tree = decide(state, repo, st, git=git, lock_held=lock_held, free_gb=free_gb, alive=alive, now=now,
                                  min_free_gb=min_free_gb, prune=apply, note=out)
    if action != "start":
        out("SKIP %s" % reason)
        return 0
    if not apply:
        out("DRY-RUN would start verify.ps1 -Stage all -SkipIfGated in %s: %s" % (_clean(repo, 120), reason))
        return 0
    log_path = os.path.join(state_dir, "gate-idle-%s.log" % datetime.fromtimestamp(now).strftime("%Y%m%d-%H%M%S"))
    try:
        ledger_append(ledger, "START full gate on main tree=%s log=%s (%s)" % (tree[:12], os.path.basename(log_path), reason))
    except AuditError as e:
        out("REFUSED: %s" % e)
        return 4
    try:
        pid = spawner(repo, log_path)
    except (OSError, ValueError, subprocess.SubprocessError) as e:
        try:
            ledger_append(ledger, "FAILED to start the gate: %s" % _clean(e, 100))
        except AuditError:
            pass
        out("FAILED to start the gate: %s" % _clean(e, 100))
        return 4
    attempts = (st.get("attempts") if st.get("tree") == tree and isinstance(st.get("attempts"), int) else 0) + 1
    try:
        save_state(sp, {"tree": tree, "attempts": attempts, "last": now, "pid": pid, "pid_start": alive(pid)})
    except (OSError, ValueError):
        out("WARN bot state not saved (the next run may retry sooner)")
    out("STARTED full gate pid %d, log %s" % (pid, os.path.basename(log_path)))
    return 0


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
    if "\x00" in v or not re.match(r"\A[A-Za-z]:[\\/]", v) or ":" in v[2:] or "~" in v or ".." in re.split(r"[\\/]", v):
        raise argparse.ArgumentTypeError("absolute drive-letter path required")
    if not os.path.isdir(v):
        raise argparse.ArgumentTypeError("not a directory")
    return os.path.abspath(v)


def _min_free(v):
    f = float(v)
    if not math.isfinite(f) or f < MIN_FREE_GB or f > 128:
        raise argparse.ArgumentTypeError("%.0f..128 (the need-based floor cannot be lowered)" % MIN_FREE_GB)
    return f


def main(argv=None, deps=None):
    ap = argparse.ArgumentParser(prog="gate_idle.py")
    ap.add_argument("--repo", type=_dir_arg, required=True)
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--state-dir", type=_dir_arg)
    ap.add_argument("--ledger")
    ap.add_argument("--min-free-gb", type=_min_free, default=MIN_FREE_GB)
    try:
        args = ap.parse_args(argv)
    except SystemExit as e:
        return 2 if e.code else 0
    if not os.path.isfile(os.path.join(args.repo, "scripts", "verify.ps1")):
        print("ERRORE: --repo is not the main checkout (scripts/verify.ps1 missing)", file=sys.stderr)
        return 2
    sd = args.state_dir
    if sd is None:
        try:
            sd = _dir_arg(os.environ.get("RYZHUK_STATO_DIR") or HERE)
        except argparse.ArgumentTypeError:
            print("ERRORE: invalid RYZHUK_STATO_DIR", file=sys.stderr)
            return 2
    ledger = args.ledger or os.path.join(sd, "gate-idle.log")
    if "\x00" in ledger:
        print("ERRORE: invalid --ledger", file=sys.stderr)
        return 2
    d = dict(git=git_out, lock_held=verify_lock_held, free_gb=free_ram_gb, alive=process_start,
             spawner=spawn_gate, now=time.time())
    d.update(deps or {})
    state = load_state(sd)
    if state is None:
        msg = "ERRORE: STATO.json unreadable in " + _clean(sd, 120)
        try:
            print(msg)
        except Exception:
            pass
        log_decision(ledger, msg)
        return 4
    def out(msg):
        try:
            print(msg)
        except Exception:
            pass
        log_decision(ledger, msg)

    with Lock(os.path.join(sd, "gate-idle.lock")) as lock:
        if not lock.held:
            out("SKIP another gate_idle run is active")
            return 0
        return run(state, args.repo, sd, ledger, apply=not args.dry_run, out=out, min_free_gb=args.min_free_gb, **d)


if __name__ == "__main__":
    sys.exit(main())
