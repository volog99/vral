"""rz module `gate`: area batches (`rz batch merge|overlap|close`) and the proof of green (`rz gate prove`).

Exit codes of the engine (the CLI exits with them): 0 ok; 1 failed (git error, unreadable brief, nothing to gate, main moved,
overlap found by `batch overlap`, main or the batch moved while the gate ran); 2 usage (bad id/area/reviews, unknown/parked/
duplicate task, batch full or not open, prove tree not a worktree of repo_main); 10 the gate lock <git-common-dir>/
ryzhuk-close-task.lock (the close-task lock, reused) is held or a gate job runs; 11 the daemon is in dry-run or paused: merge and
close and secreview are refused (a `close --dry-run` still runs), and a pause during a close job stops it just before the merge into main
(batch kept) and before any push; 20 merge without a proof of green on the task tree rebased on the batch
(build+fast+touched Slow classes, recorded with the tree sha by `gate prove`); 21 `-Stage build` of the batch red after the merge
(merge undone); 22 another task of the batch touches the same file; 23 merge without an independent review (DEC-005): every
review file must be <reviews_dir>/<Id>/review-<Id>-<reviewer>.md (real path after links; default reviews_dir
%USERPROFILE%\.claude\tools\sessions\briefs, where review-pack.ps1 writes the pack), <= 256 KB, without NUL, with exactly one
verdict line `Verdict: APPROVE` and one `Head: <sha of the task branch being merged>` (stored reviews are re-validated);
30 gate red, first round (main unchanged, fix note on the culprit, lesson added); 31 red again: every task of the batch parked,
branch kept; 32 area `sicurezza` without security_review {verdict: APPROVE, head: <the batch head being gated>} (cleared by any
later merge into the batch); 33 the task or the batch changes a gate script, pick-reviewer.ps1, docs/process/SECURITY-PATHS.txt or
this file (never built or run unattended: gate by hand, as close-task exit 13); 34 a task or batch outside `sicurezza` that main's
pick-reviewer.ps1 routes to revisore-sicurezza (or that it cannot route), or an injected tier classifier rates high or full (or cannot
rate): move it to `sicurezza`.
`rz batch secreview AREA --review FILE` records the security review of batch/AREA (file <reviews_dir>/batch-AREA/review-batch-AREA-
<reviewer>.md, same rules as a task review, `Verdict: APPROVE|BLOCK`, `Head:` = current head of batch/AREA): 2 unknown area or no
open batch, 23 bad file, 24 stale head, 10 lock held, 11 dry-run/paused; nothing is recorded on a refusal.
A red is bisected (`git bisect run --first-parent` over the merge commits; step: 0 good, 1 bad, 125 does not build) only when
it repeats on the same tree; otherwise it is flaky and only noted. Parked tasks are left out: the batch is rebuilt from main
with the other tasks. Tick: closes an area in state `closed` only when no gate runs, the lock is free, no local task is busy
and free RAM >= min_free_gb (default and floor GATE_MIN_FREE_GB = the need of build+test, verify.ps1 -MinFreeRamMB;
unreadable = no); DRY-RUN logs the decision only. Push is not armed here (see Module docs).
"""
import ctypes
import json
import math
import os
import re
import subprocess
import sys
import tempfile
import threading
import time

RZ_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if RZ_DIR not in sys.path:
    sys.path.insert(0, RZ_DIR)

import state  # noqa: E402
from modules.base import Event, Module as _Base  # noqa: E402

GATE_FILE = os.path.abspath(__file__)
LOCK_NAME = "ryzhuk-close-task.lock"
BUSY = ("lanciata", "implementata", "in_review", "gate")       # same busy list as gate_idle.py / guardiano_ram
GATE_SCRIPTS = ("verify.ps1", "status.ps1", "gate-summary.ps1", "gate-ledger.ps1", "lint-tests.ps1", "select-tests.ps1",
                "coverage-gate.ps1",                            # gate_idle.GATE_CORE / close-task $gateNames
                "pick-reviewer.ps1")                            # the reviewer router decides the area check (exit 34)
GATE_PATHS = ("scripts/rz/modules/gate.py", "docs/process/security-paths.txt")   # this engine and the router's list
GLOBAL_RE = re.compile(r"(^|/)(directory\.build\.[^/]*|directory\.packages\.props|global\.json|nuget\.config)$"
                       r"|\.(props|targets)$", re.I)
# built-in floor of the area check, independent of the reviewer router's list (the tier classifier it replaces rated these high)
SECURITY_FLOOR_RE = re.compile(r"\.(csproj|props|targets|sln|slnx)$|(^|/)coverage-threshold\.txt$"
                               r"|(^|/)directory\.build\.[^/]*$|(^|/)\.gitattributes$", re.I)   # union with GLOBAL_RE
LABEL_RE =re.compile(r"^\s*(?:#+\s*)?\**(Obiettivo|File|Criteri|ErroriNoti|Tetti|Stop|Verifica|Tipo)\**\s*:(.*)$")
SLOW_RE = re.compile(r'Category"\s*,\s*"Slow"')
CLASS_RE = re.compile(r"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)")
MAX_BRIEF = 256 * 1024
MAX_REVIEWS = 10
VERDICT_ANY_RE = re.compile(r"^\W*verdict\b", re.I)            # every line that states a verdict, in any form
SEC_VERDICT_RE = re.compile(r"^Verdict: (APPROVE|BLOCK)\s*$")     # batch security review: APPROVE or BLOCK, whole line
VERDICT_OK_RE = re.compile(r"^Verdict: APPROVE\s*$")            # the only accepted one (case-sensitive, whole line)
HEAD_ANY_RE = re.compile(r"^\W*head\s*:", re.I)
HEAD_RE = re.compile(r"^Head: ([0-9a-f]{40}|[0-9a-f]{64})\s*$")
REVIEWER_RE = re.compile(r"^REVIEWER: (none|revisore-codice|revisore-sicurezza)\b")
TIER_RE = re.compile(r"^TIER (high|low|full)\b")
MAX_ROUNDS = 2
STAGE_TIMEOUT = 4 * 3600
# GATERAM3: the tick asks only for the RAM the gate needs, the same number verify.ps1 waits for ([int]$MinFreeRamMB = 3000,
# GATERAM1). Default and floor of min_free_gb; test_gate parses verify.ps1 so the two cannot drift. Same value in gate_idle.MIN_FREE_GB.
GATE_MIN_FREE_GB = 3000 / 1000.0
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)


class Result:
    def __init__(self, code, lines=(), data=None):
        self.code, self.lines, self.data = code, list(lines), dict(data or {})

    def as_dict(self):
        return {"exit": self.code, "lines": self.lines, **self.data}


class _Stop(Exception):
    def __init__(self, code, msg, data=None):
        super().__init__(msg)
        self.code, self.data = code, data or {}


def _git(cwd, *args, timeout=600):
    env = dict(os.environ, GIT_TERMINAL_PROMPT="0")
    try:
        p = subprocess.run(["git", "-C", cwd] + list(args), capture_output=True, text=True, encoding="utf-8",
                           errors="replace", stdin=subprocess.DEVNULL, timeout=timeout, env=env, creationflags=NO_WINDOW)
    except (OSError, subprocess.TimeoutExpired) as e:
        return 1, "", "git %s: %s" % (args[0], type(e).__name__)
    return p.returncode, p.stdout.strip(), p.stderr.strip()


def _run_verify(verify_argv, stage, tree, flt="", tail=None):
    argv = [a.replace("{tree}", tree) for a in verify_argv] + ["-Stage", stage]
    if stage in ("fast", "test"):
        argv.append("-NoRestore")
    if flt:
        argv += ["-Filter", flt]
    try:
        p = subprocess.run(argv, cwd=tree, capture_output=True, text=True, encoding="utf-8", errors="replace",
                           stdin=subprocess.DEVNULL, timeout=STAGE_TIMEOUT, creationflags=NO_WINDOW)
    except (OSError, subprocess.TimeoutExpired) as e:
        if tail is not None:
            tail.append("verify %s: %s" % (stage, type(e).__name__))
        return 1
    if tail is not None and p.returncode != 0:
        tail.extend(ln for ln in (p.stdout + p.stderr).splitlines()[-10:] if ln.strip())
    return p.returncode


def bisect_step(spec, tree):
    """One `git bisect run` step on `tree`: 0 good, 1 bad, 125 does not build (skipped) unless build is the red stage."""
    target = spec["stage"]
    if target != "build" and _run_verify(spec["verify_argv"], "build", tree) != 0:
        return 125
    return 0 if _run_verify(spec["verify_argv"], target, tree, spec.get("filter", "")) == 0 else 1


def _norm(path):
    p = path.replace("\\", "/").strip()
    while p.startswith("./"):
        p = p[2:]
    return p


def _find_csproj(repo, rel_dir):
    parts = rel_dir.split("/")
    while len(parts) >= 2:
        d = os.path.join(repo, *parts)
        try:
            found = sorted(f for f in os.listdir(d) if f.lower().endswith(".csproj"))
        except OSError:
            found = []
        if found:
            return found[0][:-len(".csproj")]
        parts = parts[:-1]
    return None


def select_tests(repo, files):
    """Test projects covering `files` (file -> nearest project -> test projects referencing it); None = full gate."""
    projects = set()
    test_refs = None
    for f in files:
        n = _norm(f)
        if GLOBAL_RE.search(n):
            return None
        top = n.split("/")[0].lower()
        if top not in ("src", "tests"):
            continue
        proj = _find_csproj(repo, "/".join(n.split("/")[:-1]))
        if proj is None:
            return None
        if top == "tests":
            projects.add(proj)
            continue
        if test_refs is None:
            test_refs = {}
            for d, _, fs in os.walk(os.path.join(repo, "tests")):
                for name in fs:
                    if name.lower().endswith(".csproj"):
                        try:
                            with open(os.path.join(d, name), encoding="utf-8-sig", errors="replace") as fh:
                                text = fh.read(MAX_BRIEF)
                        except OSError:
                            return None
                        refs = re.findall(r'ProjectReference\s+Include="([^"]+)"', text)
                        test_refs[name[:-len(".csproj")]] = {os.path.basename(_norm(r)).lower() for r in refs}
        users = [t for t, refs in test_refs.items() if (proj + ".csproj").lower() in refs]
        if not users:
            return None
        projects.update(users)
    return sorted(projects) or None


def test_filter(projects):
    return "|".join("FullyQualifiedName~%s." % p for p in projects)


def brief_files(path):
    """Normalised lower-case paths of the `File` field of a brief; raises OSError/ValueError when unreadable."""
    with open(path, "rb") as f:
        raw = f.read(MAX_BRIEF + 1)
    if len(raw) > MAX_BRIEF or b"\x00" in raw:
        raise ValueError("brief too large or binary")
    out, inside = set(), False
    for line in raw.decode("utf-8-sig").splitlines():
        m = LABEL_RE.match(line)
        if m:
            inside = m.group(1) == "File"
            line = m.group(2)
        if not inside:
            continue
        for tok in re.split(r"[\s,;`]+", line):
            tok = re.sub(r":\d+(-\d+)?$", "", tok.strip("-*()[]"))
            if tok and ("." in tok or "/" in tok or "\\" in tok):
                out.add(_norm(tok).lower())
    return out


def free_ram_gb():
    """Available physical RAM in GB, or None when it cannot be read (same probe as gate_idle.py)."""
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


def _pid_alive(pid):
    try:
        import daemon
        return daemon.pid_alive(pid)
    except Exception:
        return True  # unknown = alive: never take over a lock we cannot judge


class GateEngine:
    def __init__(self, repo, store, verify_argv, worktrees, lessons_argv=None, push_argv=None, free_ram_gb=free_ram_gb,
                 min_free_gb=GATE_MIN_FREE_GB, log=None, tier_argv=None, reviewer_argv=None, reviews_dir=None, stop_check=None):
        if (isinstance(min_free_gb, bool) or not isinstance(min_free_gb, (int, float)) or not math.isfinite(min_free_gb)
                or not GATE_MIN_FREE_GB <= min_free_gb <= 128):
            raise ValueError("min_free_gb must be %.1f..128 (the need-based floor cannot be lowered)" % GATE_MIN_FREE_GB)
        self.repo = os.path.abspath(repo)
        self.tier_argv, self.reviewer_argv, self.stop_check = tier_argv, reviewer_argv, stop_check
        self.reviews_dir = os.path.abspath(reviews_dir) if reviews_dir else None
        self.store, self.verify_argv, self.worktrees = store, list(verify_argv), os.path.abspath(worktrees)
        self.lessons_argv, self.push_argv = lessons_argv, push_argv
        self.free_ram_gb, self.min_free_gb, self.log = free_ram_gb, min_free_gb, log
        rc, common, _ = _git(self.repo, "rev-parse", "--git-common-dir")
        self.lock_path = os.path.join(self.repo, common, LOCK_NAME) if rc == 0 and common else None
        self._lines = []

    # ---- helpers ----------------------------------------------------------------------------------------------------
    def _say(self, msg):
        self._lines.append(msg)
        if self.log:
            self.log.info("gate: %s", msg)

    def _g(self, cwd, *args, timeout=600):
        rc, out, err = _git(cwd, *args, timeout=timeout)
        if rc != 0:
            raise _Stop(1, "git %s failed: %s" % (args[0], (err or out)[:300]))
        return out

    def _verify(self, stage, tree, flt=""):
        rc = _run_verify(self.verify_argv, stage, tree, flt, self._lines)
        self._say("STAGE %s%s %s" % (stage, " -Filter " + flt if flt else "", "PASS" if rc == 0 else "FAIL (%s)" % rc))
        return rc

    def _run(self, fn, *a, **k):
        self._lines = []
        try:
            code, data = fn(*a, **k)
        except _Stop as e:
            self._say("STOP %d %s" % (e.code, e))
            code, data = e.code, e.data
        except state.StateError as e:
            self._say("STOP %d %s" % (2 if e.code in (2, 3) else 1, e))
            code, data = (2 if e.code in (2, 3) else 1), {}
        return Result(code, self._lines, data)

    @staticmethod
    def _check_id(tid):
        if not isinstance(tid, str) or not state.ID_RE.fullmatch(tid):
            raise _Stop(2, "invalid task id %s" % ascii(str(tid)[:70]))

    @staticmethod
    def _check_area(area):
        if area not in state.AREAS:
            raise _Stop(2, "unknown area %s (allowed: %s)" % (ascii(str(area)[:40]), ", ".join(state.AREAS)))

    def _ref(self, name):
        rc, out, _ = _git(self.repo, "rev-parse", "--verify", "--quiet", name + "^{commit}")
        return out if rc == 0 and out else None

    def _task_branch(self, tid, t):
        if isinstance(t.get("branch"), str) and t["branch"]:
            return t["branch"]
        out = self._g(self.repo, "for-each-ref", "--format=%(refname:short)", "refs/heads/task/")
        hits = [b for b in out.splitlines() if b == "task/" + tid or b.startswith("task/%s-" % tid)]
        if len(hits) != 1:
            raise _Stop(2, "task %s: %d task/%s branches (need exactly one)" % (tid, len(hits), tid))
        return hits[0]

    def _changed(self, cwd, a, b):
        return [_norm(x) for x in self._g(cwd, "diff", "--name-only", "--no-renames", "--text", "--no-textconv", a, b).splitlines() if x.strip()]

    def _touches_gate_scripts(self, files):
        core = {"scripts/" + n.lower() for n in GATE_SCRIPTS} | set(GATE_PATHS)
        return sorted(f for f in files if f.lower() in core)

    def _stopped(self):
        """Why the engine must not change main or push now (rz paused / dry-run), or None. Evaluated at the last moment."""
        if self.stop_check is None:
            return None
        try:
            return self.stop_check()
        except Exception as e:  # cannot tell: fail closed
            return "stop check failed (%s)" % type(e).__name__

    def _reviewer(self, base, head):
        """Last `REVIEWER:` verdict of main's pick-reviewer.ps1 on base..head, or None when it fails or cannot be parsed."""
        if not self.reviewer_argv:
            return None
        fd, diff = tempfile.mkstemp(prefix="rz-pick-", suffix=".diff")
        try:
            with os.fdopen(fd, "wb") as f:
                try:
                    rc = subprocess.run(["git", "-C", self.repo, "-c", "core.quotePath=false", "diff", "--no-renames",
                                         "--no-color", "--no-ext-diff", "--text", "--no-textconv", base, head], stdout=f, stderr=subprocess.DEVNULL,
                                        stdin=subprocess.DEVNULL, timeout=600, creationflags=NO_WINDOW).returncode
                except (OSError, subprocess.TimeoutExpired):
                    return None
            if rc != 0:
                return None
            argv = [x.replace("{repo}", self.repo).replace("{diff}", diff) for x in self.reviewer_argv]
            try:
                p = subprocess.run(argv, cwd=self.repo, capture_output=True, text=True, encoding="utf-8",
                                   errors="replace", stdin=subprocess.DEVNULL, timeout=600, creationflags=NO_WINDOW)
            except (OSError, subprocess.TimeoutExpired):
                return None
        finally:
            try:
                os.remove(diff)
            except OSError:
                pass
        lines = [ln.strip() for ln in p.stdout.splitlines() if ln.strip()]
        m = REVIEWER_RE.match(lines[-1]) if p.returncode == 0 and lines else None
        return m.group(1) if m else None

    def _require_security_area(self, what, area, base, head):
        """Exit 34 unless `area` is sicurezza when pick-reviewer routes base..head to revisore-sicurezza or cannot say."""
        if area == "sicurezza":
            return
        floor = sorted(f for f in self._changed(self.repo, base, head) if SECURITY_FLOOR_RE.search(f))
        if floor:                                          # build/gate inputs the retired tier classifier rated high
            raise _Stop(34, "%s changes build or gate inputs %s: they go through area sicurezza (security review)"
                        % (what, ", ".join(floor[:5])))
        who = self._reviewer(base, head)
        if who in (None, "revisore-sicurezza"):
            raise _Stop(34, "pick-reviewer routes %s to %s: security changes go through area sicurezza (security review)"
                        % (what, who or "unknown (fail closed)"))

    def _batch_wt(self, area, create):
        branch, wt = "batch/" + area, os.path.join(self.worktrees, "batch-" + area)
        if self._ref("refs/heads/" + branch) is None:
            if not create:
                raise _Stop(1, "no branch %s" % branch)
            self._g(self.repo, "branch", branch, "main")
        if not os.path.isdir(wt):
            if not create:
                raise _Stop(1, "no worktree for %s" % branch)
            self._g(self.repo, "worktree", "add", "-q", wt, branch)
        if self._g(wt, "rev-parse", "--abbrev-ref", "HEAD") != branch or self._g(wt, "status", "--porcelain"):
            raise _Stop(1, "worktree %s is not a clean checkout of %s" % (wt, branch))
        return branch, wt

    # ---- lock -------------------------------------------------------------------------------------------------------
    def lock_held(self):
        if not self.lock_path:
            return True
        try:
            with open(self.lock_path, encoding="utf-8", errors="replace") as f:
                text = f.read(64).strip()
            age = time.time() - os.path.getmtime(self.lock_path)
        except FileNotFoundError:
            return False
        except OSError:
            return True
        pid = int(text) if text.isdigit() else 0
        return _pid_alive(pid) if pid > 0 else age < 30

    def _acquire(self):
        if not self.lock_path:
            raise _Stop(1, "git common dir unreadable: no gate lock")
        held = _Stop(10, "gate lock held: %s" % self.lock_path)
        for _ in range(2):
            try:
                fd = os.open(self.lock_path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                os.write(fd, str(os.getpid()).encode())
                os.close(fd)
                return
            except FileExistsError:
                pass
            try:
                with open(self.lock_path, encoding="utf-8", errors="replace") as f:
                    text = f.read(64).strip()
                age = time.time() - os.path.getmtime(self.lock_path)
            except FileNotFoundError:
                continue
            except OSError:
                raise held from None
            pid = int(text) if text.isdigit() else 0
            if (pid > 0 and _pid_alive(pid)) or (pid <= 0 and age < 30):
                raise held
            # take over by RENAMING the stale file (as close-task.ps1): if its content is no longer the holder judged stale,
            # a racing closer took the lock meanwhile: put it back and stop
            aside = "%s.stale-%d-%s" % (self.lock_path, os.getpid(), os.urandom(4).hex())
            try:
                os.rename(self.lock_path, aside)
            except FileNotFoundError:
                continue
            except OSError:
                raise held from None
            try:
                with open(aside, encoding="utf-8", errors="replace") as f:
                    moved = f.read(64).strip()
            except OSError:
                moved = None
            if moved != text:
                try:
                    os.rename(aside, self.lock_path)
                except OSError:
                    pass
                raise _Stop(10, "another gate run took the lock during the takeover: %s" % self.lock_path)
            try:
                os.remove(aside)
            except OSError:
                pass
        raise held

    def _release(self):
        try:
            os.remove(self.lock_path)
        except OSError:
            pass

    # ---- prove ------------------------------------------------------------------------------------------------------
    def prove(self, tid, tree):
        return self._run(self._prove, tid, tree)

    def _prove(self, tid, tree):
        self._check_id(tid)
        if not isinstance(tree, str) or "\x00" in tree or not os.path.isdir(tree):
            raise _Stop(2, "tree is not a directory")
        tree = os.path.abspath(tree)
        known = {os.path.normcase(os.path.realpath(ln[len("worktree "):]))
                 for ln in self._g(self.repo, "worktree", "list", "--porcelain").splitlines() if ln.startswith("worktree ")}
        if os.path.normcase(os.path.realpath(tree)) not in known:
            raise _Stop(2, "tree %s is not a worktree of %s" % (tree, self.repo))
        if self._g(tree, "status", "--porcelain"):
            raise _Stop(1, "tree %s has uncommitted changes" % tree)
        sha, head = self._g(tree, "rev-parse", "HEAD^{tree}"), self._g(tree, "rev-parse", "HEAD")
        files = self._changed(tree, self._g(tree, "merge-base", "main", "HEAD"), "HEAD")
        if self._touches_gate_scripts(files):
            raise _Stop(33, "task changes gate scripts %s: gate by hand" % ", ".join(self._touches_gate_scripts(files)))
        slow = set()
        for f in files:
            if f.lower().startswith("tests/") and f.lower().endswith(".cs"):
                try:
                    with open(os.path.join(tree, f), encoding="utf-8-sig", errors="replace") as fh:
                        text = fh.read(4 * MAX_BRIEF)
                except OSError:
                    continue
                if SLOW_RE.search(text):
                    slow.update(CLASS_RE.findall(text))
        stages = [("build", ""), ("fast", "")]
        if slow:
            stages.append(("test", "|".join("FullyQualifiedName~%s" % c for c in sorted(slow))))
        for stage, flt in stages:
            if self._verify(stage, tree, flt) != 0:
                raise _Stop(1, "no proof: %s red on %s" % (stage, sha[:12]))
        proof = {"tree": sha, "commit": head, "stages": [s for s, _ in stages], "ts": state.now()}
        self.store.update(lambda st: state._task(st, tid).__setitem__("proof", proof))
        self._say("PROOF %s tree %s" % (tid, sha))
        return 0, {"proof": proof}

    # ---- merge ------------------------------------------------------------------------------------------------------
    def merge(self, tid, area, reviews=None):
        return self._run(self._merge, tid, area, reviews)

    def _check_reviews(self, tid, revs, head):
        """DEC-005: every review file is <reviews_dir>/<tid>/review-<tid>-<reviewer>.md (real path, symlinks and junctions
        resolved; not the pack review-<tid>.md, not a *.prompt.md), readable, <= 256 KB, no NUL, with exactly one verdict
        line, which is `Verdict: APPROVE`, and exactly one head line, `Head: <sha of the task branch being merged>`."""
        if not isinstance(revs, list) or not revs:
            raise _Stop(23, "task %s has no review file: independent review is mandatory (DEC-005)" % tid)
        if not self.reviews_dir:
            raise _Stop(23, "task %s: review dir not configured: no review can be accepted" % tid)
        for p in revs:
            name, lines = self._review_lines("task " + tid, tid, p)
            verdicts = [ln for ln in lines if VERDICT_ANY_RE.match(ln)]
            if len(verdicts) != 1 or not VERDICT_OK_RE.match(verdicts[0]):
                raise _Stop(23, "task %s: review %s has %d verdict line(s), need exactly one `Verdict: APPROVE`"
                            % (tid, ascii(name), len(verdicts)))
            heads = [ln for ln in lines if HEAD_ANY_RE.match(ln)]
            m = HEAD_RE.match(heads[0]) if len(heads) == 1 else None
            if not m or m.group(1) != head:
                raise _Stop(23, "task %s: review %s does not name the merged head `Head: %s`" % (tid, ascii(name), head))

    def _review_lines(self, label, rid, p):
        """Shared by task reviews and batch security reviews: `p` must be an absolute <reviews_dir>/<rid>/review-<rid>-<reviewer>.md
        (real path after links), readable, <= 256 KB, no NUL. Returns (file name, decoded lines); anything else is exit 23."""
        root = os.path.realpath(self.reviews_dir)
        own = os.path.normcase(os.path.join(root, rid))
        if os.path.normcase(os.path.realpath(os.path.join(root, rid))) != own:
            raise _Stop(23, "%s: review dir %s is a link out of %s" % (label, ascii(rid), ascii(root)))
        name_re = re.compile(r"review-%s-[^\\/:*?\"<>|\x00-\x1f]+\.md" % re.escape(rid))
        if not isinstance(p, str) or not p or "\x00" in p or len(p) > 1024 or not os.path.isabs(p):
            raise _Stop(23, "%s: review path %s is not an absolute file path" % (label, ascii(str(p)[:80])))
        real = os.path.realpath(p)
        name = os.path.basename(real)
        if os.path.normcase(os.path.dirname(real)) != own or not name_re.fullmatch(name) \
                or name.lower().endswith(".prompt.md"):
            raise _Stop(23, "%s: review %s is not a review-%s-<reviewer>.md file in %s"
                        % (label, ascii(p[-80:]), rid, ascii(own)))
        try:
            with open(real, "rb") as f:
                raw = f.read(MAX_BRIEF + 1)
        except OSError as e:
            raise _Stop(23, "%s: review %s unreadable (%s)" % (label, ascii(name), type(e).__name__)) from None
        if len(raw) > MAX_BRIEF or b"\x00" in raw:
            raise _Stop(23, "%s: review %s too large or binary" % (label, ascii(name)))
        return name, raw.decode("utf-8-sig", errors="replace").splitlines()

    # ---- secreview --------------------------------------------------------------------------------------------------
    def secreview(self, area, review):
        return self._run(self._secreview, area, review)

    def _secreview(self, area, review):
        """Record the security review of batch/<area>: the file is validated like a task review (batch id `batch-<area>`) but
        its verdict may be APPROVE or BLOCK, and its Head must be the current head of refs/heads/batch/<area>. Exit 2 unknown
        area / no open batch, 23 bad file, 24 stale head, 10 lock held. Nothing is recorded on any refusal."""
        self._check_area(area)
        a = state.areas(self.store.read()).get(area)
        if not a or a.get("state") == "merged":
            raise _Stop(2, "no open batch for %s" % area)
        head = self._ref("refs/heads/batch/" + area)
        if not head:
            raise _Stop(2, "no branch batch/%s" % area)
        if not self.reviews_dir:
            raise _Stop(23, "batch %s: review dir not configured: no review can be accepted" % area)
        self._acquire()                      # a merge or close of the same batch moves its head: never record in between
        try:
            head = self._ref("refs/heads/batch/" + area)
            name, lines = self._review_lines("batch " + area, "batch-" + area, review)
            verdicts = [ln for ln in lines if VERDICT_ANY_RE.match(ln)]
            m = SEC_VERDICT_RE.match(verdicts[0]) if len(verdicts) == 1 else None
            if not m:
                raise _Stop(23, "batch %s: review %s has %d verdict line(s), need exactly one `Verdict: APPROVE` or `Verdict: BLOCK`"
                            % (area, ascii(name), len(verdicts)))
            heads = [ln for ln in lines if HEAD_ANY_RE.match(ln)]
            h = HEAD_RE.match(heads[0]) if len(heads) == 1 else None
            if not h:
                raise _Stop(23, "batch %s: review %s needs exactly one `Head: <sha>` line" % (area, ascii(name)))
            if not head or h.group(1) != head:
                raise _Stop(24, "batch %s: review %s is stale: it names %s, batch head is %s"
                            % (area, ascii(name), h.group(1)[:12], (head or "missing")[:12]))
            if m.group(1) == "APPROVE":          # a BLOCK on this exact head is binding until the batch head moves
                self._refuse_if_blocked(area, head, name)
            self.store.update(lambda s: state.set_security_review(s, area, m.group(1), head))
        finally:
            self._release()
        self._say("SECREVIEW %s %s at %s" % (area, m.group(1), head[:12]))
        return 0, {"verdict": m.group(1), "head": head}

    def _refuse_if_blocked(self, area, head, name):
        """Exit 23 when the stored security review of `area` is a BLOCK on `head`, or when another non-prompt
        review-batch-<area>-*.md in the batch review dir names `head` with `Verdict: BLOCK`. Unreadable or malformed
        files are skipped (they cannot name a verdict); the file being recorded is an APPROVE so it never matches."""
        sr = state.areas(self.store.read()).get(area, {}).get("security_review")
        if isinstance(sr, dict) and sr.get("verdict") == "BLOCK" and sr.get("head") == head:
            raise _Stop(23, "batch %s: a BLOCK is recorded for head %s: review %s cannot approve it (new head needed)"
                        % (area, head[:12], ascii(name)))
        rid = "batch-" + area
        d = os.path.join(os.path.realpath(self.reviews_dir), rid)
        try:
            names = sorted(os.listdir(d))
        except OSError:
            return
        prefix = "review-%s-" % rid
        for other in names:
            low = other.lower()
            if other == name or not low.startswith(prefix.lower()) or not low.endswith(".md") or low.endswith(".prompt.md"):
                continue
            try:
                _n, lines = self._review_lines("batch " + area, rid, os.path.join(d, other))
            except _Stop:
                continue
            verdicts = [ln for ln in lines if VERDICT_ANY_RE.match(ln)]
            heads = [ln for ln in lines if HEAD_ANY_RE.match(ln)]
            hm = HEAD_RE.match(heads[0]) if len(heads) == 1 else None
            if len(verdicts) == 1 and SEC_VERDICT_RE.match(verdicts[0]) and "BLOCK" in verdicts[0] \
                    and hm and hm.group(1) == head:
                raise _Stop(23, "batch %s: review %s blocks head %s: review %s cannot approve it"
                            % (area, ascii(other), head[:12], ascii(name)))

    def _merge(self, tid, area, reviews=None):
        self._check_id(tid)
        self._check_area(area)
        if reviews is not None and (not isinstance(reviews, list) or not 0 < len(reviews) <= MAX_REVIEWS
                                    or not all(isinstance(x, str) for x in reviews)):
            raise _Stop(2, "reviews must be a list of 1..%d review file paths" % MAX_REVIEWS)
        st = self.store.read()
        t = state._task(st, tid)
        if t.get("parked"):
            raise _Stop(2, "task %s is parked" % tid)
        task_sha = self._ref("refs/heads/" + self._task_branch(tid, t))
        if task_sha is None:
            raise _Stop(2, "task %s: branch not found" % tid)
        if reviews is None:                    # reviews stored by an earlier attempt: re-validated in full, head included
            reviews = t.get("reviews")
            if reviews:
                self._say("using the reviews stored for %s (re-validated)" % tid)
        self._check_reviews(tid, reviews, task_sha)
        a = state.areas(st).get(area)
        if a and a["state"] not in ("open", "merged"):
            raise _Stop(2, "batch %s is %s, not open" % (area, a["state"]))
        members = list(a["tasks"]) if a and a["state"] == "open" else []
        if tid in members or t.get("batch"):
            raise _Stop(2, "task %s already in a batch" % tid)
        if len(members) >= state.MAX_BATCH:
            raise _Stop(2, "batch %s already has %d tasks" % (area, len(members)))
        branch, wt = self._batch_wt(area, create=True)
        tip = self._g(wt, "rev-parse", "HEAD")
        if _git(self.repo, "merge-base", "--is-ancestor", tip, task_sha)[0] != 0:
            raise _Stop(20, "task %s is not rebased on %s (%s)" % (tid, branch, tip[:12]))
        tree = self._g(self.repo, "rev-parse", task_sha + "^{tree}")
        proof = t.get("proof") if isinstance(t.get("proof"), dict) else {}
        if proof.get("tree") != tree:
            raise _Stop(20, "no proof of green for task %s on tree %s (run rz gate prove)" % (tid, tree[:12]))
        files = self._changed(self.repo, tip, task_sha)
        mine = {f.lower() for f in files}
        hits = sorted({(o, f) for o in members for f in (a.get("files") or {}).get(o, []) if f.lower() in mine})
        if hits:
            raise _Stop(22, "overlap: " + ", ".join("%s %s" % h for h in hits), {"pairs": [list(h) for h in hits]})
        # the build below runs the batch worktree's own scripts/verify.ps1: never with a gate script changed by the task
        # (a forged proof) or already changed in the batch
        gs = self._touches_gate_scripts(files) or self._touches_gate_scripts(self._changed(self.repo, "main", tip))
        if gs:
            raise _Stop(33, "task %s or %s changes gate scripts %s: gate by hand" % (tid, branch, ", ".join(gs)))
        # the area is never the caller's choice alone: main's pick-reviewer.ps1 on everything the task adds to main
        self._require_security_area("task %s" % tid, area, self._g(self.repo, "merge-base", "main", task_sha), task_sha)
        rc, out, err = _git(wt, "merge", "--no-ff", "--no-edit", "-m", "rz batch merge %s into %s" % (tid, branch),
                            task_sha)
        if rc != 0:
            _git(wt, "merge", "--abort")
            raise _Stop(1, "merge failed and was aborted: %s" % (err or out)[:300])
        if self._verify("build", wt) != 0:
            self._g(wt, "reset", "-q", "--hard", tip)
            raise _Stop(21, "build red after merging %s: merge undone, %s back at %s" % (tid, branch, tip[:12]))
        merge_sha = self._g(wt, "rev-parse", "HEAD")

        def upd(s):
            cur = state.areas(s).get(area)
            if cur and cur["state"] == "merged":
                del s["areas"][area]
            ar = state.batch_add(s, area, tid)
            ar.setdefault("merges", {})[tid] = merge_sha
            ar.setdefault("heads", {})[tid] = task_sha
            ar.setdefault("files", {})[tid] = files
            ar["security_review"] = None          # any later merge invalidates a security review of the batch
            s["task"][tid]["reviews"] = list(reviews)
        self.store.update(upd)
        self._say("MERGED %s into %s at %s" % (tid, branch, merge_sha[:12]))
        return 0, {"merge": merge_sha}

    # ---- overlap ----------------------------------------------------------------------------------------------------
    def overlap(self, tids):
        return self._run(self._overlap, tids)

    def _overlap(self, tids):
        if not isinstance(tids, list) or not tids:
            raise _Stop(2, "overlap needs task ids")
        for tid in tids:
            self._check_id(tid)
        if len(set(tids)) != len(tids):
            raise _Stop(2, "duplicate task id")
        st = self.store.read()
        files = {}
        for tid in tids:
            path = state._task(st, tid).get("brief")
            try:
                if not isinstance(path, str) or "\x00" in path:
                    raise ValueError("no brief path")
                files[tid] = brief_files(path)
            except (OSError, ValueError) as e:
                raise _Stop(1, "brief of %s unreadable (%s): overlap unknown" % (tid, type(e).__name__)) from None
        pairs = [[x, y, f] for i, x in enumerate(tids) for y in tids[i + 1:] for f in sorted(files[x] & files[y])]
        for p in pairs:
            self._say("OVERLAP %s %s %s" % tuple(p))
        return (1 if pairs else 0), {"pairs": pairs}

    # ---- close ------------------------------------------------------------------------------------------------------
    def autostart_block(self, st):
        """Reason the tick must not start a gate, or None."""
        if self.lock_held():
            return "gate lock held"
        busy = sorted(k for k, t in st["task"].items() if t.get("stato") in BUSY)
        if busy:
            return "local task running: " + ", ".join(busy)
        free = self.free_ram_gb()
        if free is None:
            return "free RAM unreadable"
        if free < self.min_free_gb:
            return "free RAM %.1f GB < %.1f GB" % (free, self.min_free_gb)
        return None

    def close(self, area, dry_run=False):
        return self._run(self._close, area, dry_run)

    def _close(self, area, dry_run):
        self._check_area(area)
        st = self.store.read()
        a = state.areas(st).get(area)
        if not a or a["state"] == "merged":
            raise _Stop(1, "no open batch for %s" % area)
        if area == "sicurezza" and not state.security_review_ok(a, self._ref("refs/heads/batch/sicurezza")):
            raise _Stop(32, "batch sicurezza has no security review APPROVE of its current head")
        tasks = state.gate_tasks(st, area)
        if not tasks:
            raise _Stop(1, "batch %s has no unparked task" % area)
        if dry_run:
            if self.lock_held():
                raise _Stop(10, "gate lock held: %s" % self.lock_path)
        else:
            self._acquire()
        try:
            return self._close_locked(area, a, tasks, dry_run)
        finally:
            if not dry_run:
                self._release()

    def _close_locked(self, area, a, tasks, dry_run):
        branch, wt = self._batch_wt(area, create=False)
        if self._g(self.repo, "rev-parse", "--abbrev-ref", "HEAD") != "main" or self._g(self.repo, "status", "--porcelain"):
            raise _Stop(1, "main checkout is not a clean checkout of main")
        main = self._g(self.repo, "rev-parse", "main")
        if _git(self.repo, "merge-base", "--is-ancestor", main, branch)[0] != 0:
            raise _Stop(1, "main moved since %s was started: rebuild the batch" % branch)
        parked = [x for x in a["tasks"] if x not in tasks]
        if parked:
            done = a.get("rebuilt") if isinstance(a.get("rebuilt"), dict) else {}
            if done.get("without") == sorted(parked) and done.get("head") == self._g(wt, "rev-parse", "HEAD"):
                self._say("%s already rebuilt without parked %s" % (branch, ", ".join(parked)))
            elif dry_run:
                self._say("WOULD rebuild %s from main without parked %s" % (branch, ", ".join(parked)))
            else:
                self._rebuild(area, wt, tasks, a, sorted(parked))
        head = self._g(wt, "rev-parse", "HEAD")           # the head and main this gate proves: re-checked before the merge
        tree = self._g(wt, "rev-parse", head + "^{tree}")
        if area == "sicurezza" and not state.security_review_ok(a, head):
            raise _Stop(32, "batch sicurezza has no security review APPROVE of head %s" % head[:12])
        changed = self._changed(self.repo, main, head)
        gs = self._touches_gate_scripts(changed)
        if gs:
            raise _Stop(33, "batch changes gate scripts %s: gate by hand" % ", ".join(gs))
        if area != "sicurezza":
            if self.tier_argv:                    # optional injected classifier (gate-tier.ps1 is retired, none by default)
                tier = self._tier(main, head)
                if tier != "low":                 # `full` (run every stage) is treated as high, unknown fails closed
                    raise _Stop(34, "tier rates %s %s: high-risk changes go through area sicurezza (security review)"
                                % (branch, tier or "unknown (fail closed)"))
            self._require_security_area(branch, area, main, head)
        if dry_run:
            for msg in ("pre-gate build + fast, then verify -Stage all on %s" % wt, "merge %s into main" % branch,
                        "delete %s" % branch):
                self._say("WOULD " + msg)
            return 0, {"tasks": tasks}
        prev = a["state"]
        self.store.update(lambda s: s["areas"][area].__setitem__("state", "gating"))
        for stage in ("build", "fast", "all"):
            if self._verify(stage, wt) != 0:
                return self._red(area, wt, stage, tasks, changed)
        now_main, now_head = self._ref("refs/heads/main"), self._g(wt, "rev-parse", "HEAD")
        if now_main != main or now_head != head or self._g(self.repo, "rev-parse", "--abbrev-ref", "HEAD") != "main" \
                or self._g(self.repo, "status", "--porcelain") or self._g(wt, "status", "--porcelain"):
            self.store.update(lambda s: s["areas"][area].__setitem__("state", prev))
            raise _Stop(1, "main or %s moved or got dirty while the gate ran (main %s -> %s, head %s -> %s): not merged"
                        % (branch, main[:12], (now_main or "?")[:12], head[:12], now_head[:12]))
        why = self._stopped()                      # rz pause / dry-run since the job started: checked at the last moment
        if why:
            self.store.update(lambda s: s["areas"][area].__setitem__("state", prev))
            raise _Stop(11, "rz is %s: %s gated green but not merged into main" % (why, branch))
        rc, out, err = _git(self.repo, "merge", "--no-ff", "--no-edit", "-m",
                            "Merge %s: %s" % (branch, ", ".join(tasks)), head)
        if rc != 0:
            _git(self.repo, "merge", "--abort")
            self.store.update(lambda s: s["areas"][area].__setitem__("state", "red"))
            raise _Stop(1, "merge into main failed and was aborted: %s" % (err or out)[:300])
        merged = self._g(self.repo, "rev-parse", "HEAD")
        if self._g(self.repo, "rev-parse", merged + "^{tree}") != tree or \
                self._g(self.repo, "rev-parse", merged + "^1") != main:
            self._g(self.repo, "reset", "-q", "--hard", merged + "^1")
            self.store.update(lambda s: s["areas"][area].__setitem__("state", "red"))
            raise _Stop(1, "merged tree is not the gated tree %s: merge undone" % tree[:12])
        self._say("MERGED %s into main at %s" % (branch, merged[:12]))
        pushed = self._push(merged)
        self._g(self.repo, "worktree", "remove", wt)
        self._g(self.repo, "branch", "-d", branch)

        def upd(s):
            for tid in s["areas"][area]["tasks"]:
                t = s["task"].get(tid, {})
                t["batch"] = None
                if tid in tasks:
                    t["main_merge"] = merged
                    if t.get("stato") == "unita":
                        t["stato"] = "chiusa"
            s["areas"][area] = {"branch": branch, "state": "merged", "tasks": [], "round": 0,
                                "security_review": None, "last_merge": merged}
        self.store.update(upd)
        self._say("CLOSED %s merge %s%s" % (branch, merged[:12], "" if pushed else " (not pushed)"))
        return 0, {"merge": merged, "pushed": pushed, "tasks": tasks}

    def _push(self, sha):
        if not self.push_argv:
            self._say("NOT PUSHED: push is not armed (gitleaks + publish-main-pr.ps1 by hand)")
            return False
        why = self._stopped()
        if why:
            self._say("NOT PUSHED: rz is %s (main merged locally, publish by hand)" % why)
            return False
        argv = [x.replace("{sha}", sha) for x in self.push_argv]
        try:
            rc = subprocess.run(argv, cwd=self.repo, stdin=subprocess.DEVNULL, capture_output=True,
                                timeout=900, creationflags=NO_WINDOW).returncode
        except (OSError, subprocess.TimeoutExpired):
            rc = 1
        self._say("PUSH %s" % ("ok" if rc == 0 else "FAILED (%s): main merged locally, publish by hand" % rc))
        return rc == 0

    def _tier(self, base, head):
        """Risk tier of base..head from the injected classifier: high|low|full, or None when it cannot say."""
        if not self.tier_argv:
            return None
        argv = [x.replace("{repo}", self.repo).replace("{base}", base).replace("{head}", head) for x in self.tier_argv]
        try:
            p = subprocess.run(argv, cwd=self.repo, capture_output=True, text=True, encoding="utf-8", errors="replace",
                               stdin=subprocess.DEVNULL, timeout=600, creationflags=NO_WINDOW)
        except (OSError, subprocess.TimeoutExpired):
            return None
        lines = [ln for ln in p.stdout.splitlines() if ln.startswith("TIER ")]
        m = TIER_RE.match(lines[0]) if p.returncode == 0 and len(lines) == 1 else None
        return m.group(1) if m else None

    def _rebuild(self, area, wt, tasks, a, parked=()):
        heads = a.get("heads") or {}
        self._g(wt, "reset", "-q", "--hard", "main")
        merges = {}
        for tid in tasks:
            rc, out, err = _git(wt, "merge", "--no-ff", "--no-edit", "-m",
                                "rz batch merge %s into batch/%s (rebuilt)" % (tid, area), heads.get(tid, "?"))
            if rc != 0:
                _git(wt, "merge", "--abort")
                raise _Stop(1, "rebuild without parked tasks failed at %s: %s" % (tid, (err or out)[:200]))
            merges[tid] = self._g(wt, "rev-parse", "HEAD")
        rebuilt = {"without": list(parked), "head": self._g(wt, "rev-parse", "HEAD")}

        def upd(s):
            s["areas"][area].setdefault("merges", {}).update(merges)
            s["areas"][area]["rebuilt"] = rebuilt        # a second close (e.g. after a security review) keeps this head
        self.store.update(upd)
        self._say("REBUILT batch/%s without parked tasks" % area)

    def _red(self, area, wt, stage, tasks, changed):
        deterministic = area == "sicurezza" or self._verify(stage, wt) != 0   # security tests are never retried
        culprits = None
        if deterministic:
            culprits = self._bisect(area, wt, stage, changed)
        else:
            self._say("FLAKY %s: red not repeated on the same tree, no bisect" % stage)
        st = self.store.read()
        rnd = int(st["areas"][area].get("round") or 0) + 1
        who = ", ".join(culprits) if culprits else ("none (flaky)" if not deterministic else "unknown")
        cause = "gate %s red in batch/%s round %d, culprit %s" % (stage, area, rnd, who)
        note = {"task": culprits[0] if culprits and len(culprits) == 1 else None, "candidates": culprits,
                "stage": stage, "round": rnd, "flaky": not deterministic}

        def upd(s):
            ar = s["areas"][area]
            ar.update(state="red", round=rnd, fix_note=note)
            for tid in culprits or []:
                s["task"][tid]["fix_note"] = cause
            if rnd >= MAX_ROUNDS:
                for tid in tasks:
                    state.park(s, tid, "gate red twice (%s): batch/%s kept for the owner; %s" % (stage, area, cause))
        self.store.update(upd)
        self._lesson(area, cause, stage)
        data = {"culprits": culprits, "flaky": not deterministic, "stage": stage, "round": rnd}
        if rnd >= MAX_ROUNDS:
            self._say("PARKED %s: red twice, branch batch/%s kept" % (", ".join(tasks), area))
            return 31, data
        self._say("RED %s: fix note on %s, main unchanged" % (stage, who))
        return 30, data

    def _lesson(self, area, cause, stage):
        if not self.lessons_argv:
            self._say("lesson not added: lessons-add not configured")
            return
        argv = list(self.lessons_argv) + ["-Area", area, "-Cause", cause[:300],
                                          "-Rule", "run -Stage %s locally before merging into the batch" % stage]
        try:
            rc = subprocess.run(argv, cwd=self.repo, stdin=subprocess.DEVNULL, capture_output=True, timeout=120,
                                creationflags=NO_WINDOW).returncode
        except (OSError, subprocess.TimeoutExpired):
            rc = 1
        self._say("LESSON %s" % ("added" if rc == 0 else "FAILED (%s)" % rc))

    def _bisect(self, area, wt, stage, changed):
        spec = {"verify_argv": self.verify_argv, "stage": stage, "filter": ""}
        if stage in ("fast", "all"):
            sel = select_tests(wt, changed)
            if sel is not None:
                spec.update(stage="fast" if stage == "fast" else "test", filter=test_filter(sel))
        if spec["stage"] != stage and bisect_step(spec, wt) != 1:
            self._say("selected tests do not reproduce the red: bisect with the full stage %s" % stage)
            spec.update(stage=stage, filter="")
        head, base = self._g(wt, "rev-parse", "HEAD"), self._g(wt, "merge-base", "main", "HEAD")
        fd, spec_path = tempfile.mkstemp(prefix="rz-bisect-", suffix=".json")
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            json.dump(spec, f)
        try:
            self._g(wt, "bisect", "start", "--first-parent", head, base)
            rc, out, err = _git(wt, "bisect", "run", sys.executable, "-I", GATE_FILE, "bisect-step", spec_path,
                                timeout=4 * STAGE_TIMEOUT)
            shas = []
            if rc == 0 and "could be any of" in out:      # skipped commits left: every candidate is named
                shas = re.findall(r"^([0-9a-f]{40,64})\b", out.split("could be any of")[-1], re.M)
            elif rc == 0 and re.search(r"first (bad|'bad') commit", out):   # message differs across git versions
                shas = [self._g(wt, "rev-parse", "refs/bisect/bad")]
        finally:
            _git(wt, "bisect", "reset")
            os.remove(spec_path)
        by_sha = {v: k for k, v in (self.store.read()["areas"][area].get("merges") or {}).items()}
        culprits = sorted({by_sha[s] for s in shas if s in by_sha}) or None
        self._say("BISECT %s: %s" % (spec["stage"], ", ".join(culprits) if culprits else "no culprit (%s)" % rc))
        return culprits


# ---- daemon module --------------------------------------------------------------------------------------------------

def _default_engine(ctx):
    cfg = ctx.config
    repo = getattr(cfg, "repo_main", "") or ""
    if not repo or not os.path.isdir(repo):
        raise _Stop(1, "repo_main not set or missing in rz.toml")
    ps = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File"]
    lessons = os.path.join(repo, "scripts", "lessons-add.ps1")
    pick = os.path.join(repo, "scripts", "pick-reviewer.ps1")       # idem: main's router and main's SECURITY-PATHS.txt
    # reviews live where review-pack.ps1 / review-dispatch.ps1 write the task's pack: %USERPROFILE%\.claude\tools\sessions\
    # briefs\<Id>\ (no USERPROFILE = no review dir = every merge refused with exit 23)
    home = os.environ.get("USERPROFILE", "")
    reviews_dir = getattr(cfg, "reviews_dir", "") or (os.path.join(home, ".claude", "tools", "sessions", "briefs")
                                                      if home else None)
    return GateEngine(repo=repo, store=state.StateStore(cfg.state_file), verify_argv=ps + ["{tree}/scripts/verify.ps1"],
                      worktrees=os.path.join(repo, ".claude", "worktrees"),
                      lessons_argv=ps + [lessons] if os.path.isfile(lessons) else None, push_argv=None, log=ctx.log,
                      reviewer_argv=ps + [pick, "-DiffFile", "{diff}"] if os.path.isfile(pick) else None,
                      reviews_dir=reviews_dir)


class Module(_Base):
    """Commands (`rz batch ...` / `rz gate ...` through the daemon): gate.overlap {tasks}; gate.start {op: merge|close|secreview|
    prove, ...} runs one job at a time in a thread and returns its id; gate.job {id} returns {done, exit, lines}."""
    name = "gate"

    def __init__(self, engine_factory=None):
        self._factory = engine_factory or _default_engine
        self.ctx = None
        self._mu = threading.Lock()
        self._job = None

    def bind(self, ctx):
        self.ctx = ctx

    def _busy(self):
        return self._job is not None and not self._job["done"]

    def join_job(self, timeout=600):
        t = self._job and self._job.get("thread")
        if t:
            t.join(timeout)

    def _stop_reason(self, ctx=None):
        """A dry-run or paused daemon never changes main or pushes (no ctx = dry-run: fail closed); read live by the job."""
        ctx = ctx if ctx is not None else self.ctx
        if getattr(ctx, "dry_run", True):
            return "in dry-run (dry_run = true in rz.toml)"
        if getattr(ctx, "paused", False):
            return "paused (rz resume)"
        return None

    def _start(self, eng, op, args, ctx=None):
        if op == "close" and not args.get("dry_run"):
            eng.stop_check = lambda: self._stop_reason(ctx)
        with self._mu:
            if self._busy():
                return {"exit": 10, "lines": ["gate job %s still running" % self._job["id"]], "done": True}
            job = {"id": "%s-%d" % (op, time.time_ns()), "op": op, "done": False, "exit": None, "lines": []}

            def work():
                try:
                    if op == "merge":
                        r = eng.merge(args.get("task"), args.get("area"), args.get("reviews"))
                    elif op == "secreview":
                        r = eng.secreview(args.get("area"), args.get("review"))
                    elif op == "prove":
                        r = eng.prove(args.get("task"), args.get("tree"))
                    else:
                        r = eng.close(args.get("area"), bool(args.get("dry_run")))
                    job.update(exit=r.code, lines=r.lines, data=r.data)
                except Exception as e:  # a job never kills the daemon
                    job.update(exit=1, lines=["gate job failed: %s" % type(e).__name__])
                job["done"] = True
            job["thread"] = threading.Thread(target=work, daemon=True, name="rz-gate")
            self._job = job
            job["thread"].start()
            return {"job": job["id"], "done": False}

    def tick(self, ctx):
        st = ctx.read_state()
        closed = [n for n in state.AREAS if state.areas(st).get(n, {}).get("state") == "closed"]
        if not closed:
            return []
        area = closed[0]
        eng = self._factory(ctx)
        reason = "gate job running" if self._busy() else eng.autostart_block(st)
        if ctx.log:
            ctx.log.info("gate tick %s: %s", area, reason or ("DRY-RUN would close" if ctx.dry_run else "start close"))
        if reason:
            return [Event("gate", "skip", data={"area": area, "reason": reason})]
        if ctx.dry_run:
            return [Event("gate", "would_close", data={"area": area})]
        ans = self._start(eng, "close", {"area": area}, ctx)
        return [Event("gate", "started", data={"area": area, "job": ans.get("job", "")})]

    def handle(self, cmd, args):
        import ipc
        args = args if isinstance(args, dict) else {}
        if cmd == "job":
            j = self._job
            if not j or j["id"] != args.get("id"):
                raise ipc.CommandError("unknown gate job", 2)
            return {"done": j["done"], "exit": j["exit"], "lines": list(j["lines"])}
        op = args.get("op")
        if cmd == "start" and (op in ("merge", "secreview") or (op == "close" and args.get("dry_run") is not True)):
            # a dry-run or paused daemon never changes a batch or main (no ctx = dry-run: fail closed)
            why = self._stop_reason()
            if why:
                return {"exit": 11, "lines": ["STOP 11 rz is %s: batch %s refused, nothing changed" % (why, op)],
                        "done": True}
        try:
            eng = self._factory(self.ctx)
        except _Stop as e:
            return {"exit": e.code, "lines": [str(e)], "done": True}
        if cmd == "overlap":
            return {**eng.overlap(args.get("tasks")).as_dict(), "done": True}
        if cmd == "start" and args.get("op") in ("merge", "close", "prove", "secreview"):
            return self._start(eng, args["op"], args)
        raise ipc.CommandError("unknown gate command: %s" % cmd, 2)


def _main(argv):
    if len(argv) == 2 and argv[0] == "bisect-step":
        try:
            with open(argv[1], encoding="utf-8") as f:
                spec = json.load(f)
        except (OSError, ValueError):
            return 128  # aborts the bisect: never guess
        return bisect_step(spec, os.getcwd())
    print("usage: gate.py bisect-step <spec.json>", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(_main(sys.argv[1:]))
