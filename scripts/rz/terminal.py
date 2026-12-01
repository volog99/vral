"""Level 4 terminal commands (spec 6c): `rz git push|force-push|branch-delete`, `rz kill`, `rz stato set`, `rz token
rotate`. Never reachable from the panel (ipc answers 403 to any panel/browser call outside the allowlist).

Two phases: the first call only previews and issues a one-use code (CODE_TTL_S) bound to the command, the target and
a signature of what the preview saw. The second call needs that code, `type` = the exact object name and `why`; any
wrong code, name or reason burns the pending code. The plan is re-made and must match the preview. A START line is
written to the audit register BEFORE acting (an audit that cannot be written refuses the action), then DONE/FAILED.
git and kill honor DRY-RUN (preview only, no code) and pause (refused). stato set saves a copy of STATO.json first;
push/force-push refuse main/master, run gitleaks (origin's config, fail closed) and push the previewed sha, never the
moving ref; force-push and branch-delete keep a backup ref; kill asks for the process NAME; token rotate never copies the secret and never logs it (shown once to the caller).
"""
import copy
import hashlib
import hmac
import json
import os
import re
import secrets
import shutil
import stat
import subprocess
import sys
import tempfile
import threading
import time

import events
import ipc
import state as rzstate
from ipc import CommandError

COMMANDS = ("git.push", "git.force-push", "git.branch-delete", "kill", "stato.set", "token.rotate")
ACTING = ("git.push", "git.force-push", "git.branch-delete", "kill")  # DRY-RUN and pause apply
CODE_TTL_S = 120
AUDIT_NAME = "rz-registro.log"
MAX_WHY = 300
MAX_VALUE = 4000
MIN_PID = 5
BRANCH_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\Z")
PART_RE = re.compile(r"\A[A-Za-z0-9_][A-Za-z0-9_-]{0,63}\Z")
PROTECTED_BRANCHES = ("main", "master")
FROZEN_FIELDS = ("versione", "aggiornato")
# top-level fields `stato set` may create (process v2 restart record, read by `doctor --restart`); anything else must exist
CREATABLE_TOP = ("process_version", "ripartenza")
DEFAULT_GITLEAKS_CONFIG = "[extend]\nuseDefault = true\n"
RZ_CMD_RE = re.compile(r"(?i)scripts[\\/]+rz(\b|[\\/])|\brz\.ps1\b")


def _rmtree(path):
    """Remove a throwaway dir; git marks pack files read-only, which a plain rmtree cannot delete on Windows."""
    def fix(func, p, _exc):
        try:
            os.chmod(p, stat.S_IWRITE)
            func(p)
        except OSError:
            pass
    if sys.version_info >= (3, 12):
        shutil.rmtree(path, onexc=fix)
    else:
        shutil.rmtree(path, onerror=fix)


def _sig(obj):
    return hashlib.sha256(json.dumps(obj, sort_keys=True, default=str).encode("utf-8")).hexdigest()


class Terminal:
    def __init__(self, data_dir, repo, read_state, update_state, dry_run, paused, lister=None, killer=None,
                 acl_runner=None, clock=time.time, self_pid=None, on_rotate=None, gitleaks=None):
        self.data_dir, self.repo, self.read_state, self.update_state = data_dir, repo, read_state, update_state
        # gitleaks() -> argv prefix (list) or None when not installed; default: gitleaks on PATH, looked up at use
        self.gitleaks = gitleaks or (lambda: [shutil.which("gitleaks")] if shutil.which("gitleaks") else None)
        self.dry_run, self.paused, self.clock = dry_run, paused, clock
        self.lister, self.killer, self.acl_runner = lister, killer, acl_runner
        self.self_pid = os.getpid() if self_pid is None else self_pid
        self.on_rotate = on_rotate
        self.pending = {}
        self.lock = threading.Lock()

    # ---- audit ------------------------------------------------------------------------------------------------
    def _audit(self, line):
        path = os.path.join(self.data_dir, AUDIT_NAME)
        try:
            with open(path, "a", encoding="utf-8", newline="\n") as f:
                f.write("%s %s\n" % (time.strftime("%Y-%m-%dT%H:%M:%S"), events.clean(line, 1000)))
        except OSError:
            raise CommandError("audit register not writable: nothing done", 1) from None

    def _audit_soft(self, line):
        try:
            self._audit(line)
        except CommandError:
            pass

    # ---- entry ------------------------------------------------------------------------------------------------
    def handle(self, name, args):
        if name not in COMMANDS:
            raise CommandError("unknown command: %s" % name, 2)
        plan = getattr(self, "_plan_" + name.replace(".", "_").replace("-", "_"))
        target, obj, preview, extra, sig, run = plan(args)
        res = dict(extra, preview=preview, object=obj, target=target)
        if name in ACTING and self.paused():
            raise CommandError("rz is paused: %s refused (resume first)" % name, 1)
        if name in ACTING and self.dry_run():
            return dict(res, mode="dry-run")
        code = args.get("code")
        key = (name, target)
        if code is None:
            new = secrets.token_hex(4)
            with self.lock:
                self.pending[key] = {"code": new, "ts": self.clock(), "sig": sig}
            return dict(res, mode="confirm", code=new, expires_in=CODE_TTL_S)
        with self.lock:
            pend = self.pending.pop(key, None)  # burned whatever happens next
        why = args.get("why")
        problem = None
        if not isinstance(code, str) or pend is None or not hmac.compare_digest(pend["code"].encode(), code.encode()[:64]) \
                or self.clock() - pend["ts"] > CODE_TTL_S:
            problem = "confirmation code wrong, expired or already used"
        elif args.get("type") != obj:
            problem = "--type must be the exact object name shown in the preview"
        elif not isinstance(why, str) or not why.strip() or len(why) > MAX_WHY:
            problem = "--why is required (1..%d chars)" % MAX_WHY
        elif pend["sig"] != sig:
            problem = "the target changed since the preview"
        if problem:
            self._audit_soft("REFUSED %s %s: %s" % (name, target, problem))
            raise CommandError("%s: nothing done" % problem, 1)
        self._audit("START %s %s why=%s" % (name, target, why))
        try:
            out = run()
        except CommandError as e:
            self._audit_soft("FAILED %s %s: %s" % (name, target, e))
            raise
        self._audit_soft("DONE %s %s" % (name, target))
        return dict(res, mode="done", **out)

    # ---- stato set --------------------------------------------------------------------------------------------
    def _plan_stato_set(self, args):
        field, raw = args.get("field"), args.get("value")
        if not isinstance(field, str) or not 1 <= len(field) <= 200:
            raise CommandError("field must be a dotted path", 2)
        parts = field.split(".")
        if not all(PART_RE.fullmatch(p) for p in parts) or parts[0] in FROZEN_FIELDS:
            raise CommandError("field %r cannot be set" % field[:80], 2)
        if not isinstance(raw, str) or len(raw) > MAX_VALUE:
            raise CommandError("value must be text up to %d chars" % MAX_VALUE, 2)
        try:
            value = json.loads(raw)
        except (ValueError, RecursionError):
            value = raw
        st = self.read_state()
        old = self._apply(copy.deepcopy(st), parts, value)

        def run():
            backup_dir = os.path.join(self.data_dir, "backups")
            os.makedirs(backup_dir, exist_ok=True)
            bpath = os.path.join(backup_dir, "STATO-%s-%s.json" % (time.strftime("%Y%m%dT%H%M%S"), secrets.token_hex(3)))
            with open(bpath, "w", encoding="utf-8", newline="\n") as f:
                json.dump(self.read_state(), f, ensure_ascii=False, indent=2)
            self.update_state(lambda s: self._apply(s, parts, value))
            return {"backup": bpath}
        return field, field, ["%s: %s -> %s" % (field, json.dumps(old, ensure_ascii=False)[:200],
                                                 json.dumps(value, ensure_ascii=False)[:200])], {}, _sig([old, value]), run

    @staticmethod
    def _apply(st, parts, value):
        """Set st[parts] = value in place after the checks; returns the old value. Raises CommandError."""
        node = st
        for p in parts[:-1]:
            node = node.get(p) if isinstance(node, dict) else None
            if not isinstance(node, dict):
                raise CommandError("field does not exist: %s" % ".".join(parts), 2)
        last = parts[-1]
        creatable = ((len(parts) == 3 and parts[0] == "task")
                     or (len(parts) == 1 and parts[0] in CREATABLE_TOP)
                     or (len(parts) == 2 and parts[0] == "ripartenza"))
        if last not in node and not creatable:
            raise CommandError("field does not exist: %s" % ".".join(parts), 2)
        old = node.get(last)
        if old is not None and value is not None:
            if isinstance(old, bool) or isinstance(value, bool):
                same = isinstance(old, bool) and isinstance(value, bool)
            elif isinstance(old, (int, float)):
                same = isinstance(value, (int, float))
            else:
                same = type(old) is type(value)
            if not same:
                raise CommandError("type mismatch: %s is %s" % (".".join(parts), type(old).__name__), 2)
        node[last] = value
        try:
            rzstate.validate(st)
        except rzstate.StateError as e:
            node[last] = old
            raise CommandError(str(e), 2) from None
        return old

    # ---- token rotate -----------------------------------------------------------------------------------------
    def _plan_token_rotate(self, args):
        def run():
            path = os.path.join(self.data_dir, "token")
            new = secrets.token_hex(32)
            tmp = "%s.%d-%s.tmp" % (path, os.getpid(), secrets.token_hex(4))
            try:
                fd = os.open(tmp, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
                with os.fdopen(fd, "w", encoding="ascii") as f:
                    f.write(new)
                ipc._restrict(tmp, self.acl_runner, None)  # the new file gets the user-only ACL before it is live
                os.replace(tmp, path)
            except (OSError, ipc.IpcError) as e:
                try:
                    os.remove(tmp)
                except OSError:
                    pass
                raise CommandError("token rotate failed (%s): old token kept" % type(e).__name__, 1) from None
            if self.on_rotate:
                self.on_rotate(new)
            return {"token": new}
        return "token", "token", ["new token; the old one stops working; panel sessions are closed"], {}, "", run

    # ---- kill -------------------------------------------------------------------------------------------------
    def _procs(self):
        raw = self.lister() if self.lister else None
        if raw is None and not self.lister:
            from modules import pulizia
            raw = pulizia.list_processes()
        if not isinstance(raw, list):
            raise CommandError("process list unavailable: nothing done", 1)
        out = {}
        for x in raw:
            if isinstance(x, dict) and isinstance(x.get("pid"), int) and not isinstance(x.get("pid"), bool):
                out[x["pid"]] = x
        return out

    @staticmethod
    def _chain_up(pid, procs):
        seen = []
        while pid in procs and pid not in seen and len(seen) < 64:
            seen.append(pid)
            pid = procs[pid].get("ppid")
        return seen

    @staticmethod
    def _tree(pid, procs):
        out, todo = [], [pid]
        while todo and len(out) < 4096:
            p = todo.pop()
            if p in out:
                continue
            out.append(p)
            todo.extend(q for q, x in procs.items() if x.get("ppid") == p and q != p)
        return out

    def _plan_kill(self, args):
        from modules import pulizia
        pid = args.get("pid")
        if isinstance(pid, bool) or not isinstance(pid, int) or pid < MIN_PID:
            raise CommandError("pid must be an integer >= %d" % MIN_PID, 2)
        procs = self._procs()
        if pid not in procs:
            raise CommandError("pid %d not found" % pid, 1)
        rz_tree = set(self._tree(self.self_pid, procs)) | set(self._chain_up(self.self_pid, procs))
        caller = args.get("_caller_pid")
        if isinstance(caller, int) and not isinstance(caller, bool):
            rz_tree |= set(self._chain_up(caller, procs))
        try:
            coord = (self.read_state().get("coordinatore") or {}).get("pid")
        except rzstate.StateError:
            raise CommandError("state unreadable: nothing done", 1) from None
        name = procs[pid].get("name")
        if not isinstance(name, str) or not name.strip() or len(name) > 260:
            raise CommandError("pid %d has no usable process name: refused" % pid, 1)
        tree = self._tree(pid, procs)
        for p in tree:
            x = procs[p]
            if p in rz_tree or RZ_CMD_RE.search(str(x.get("cmdline") or "")):
                raise CommandError("pid %d belongs to rz or to this terminal: refused" % p, 1)
            if pulizia.denied(x.get("name")) or p == coord:
                raise CommandError("pid %d (%s) is protected: refused" % (p, pulizia.norm(x.get("name"))), 1)
        lines = ["taskkill /T /F pid %d %s" % (p, pulizia.norm(procs[p].get("name"))) for p in tree]
        sig = _sig([(p, procs[p].get("ppid"), procs[p].get("name"), procs[p].get("created"),
                     procs[p].get("cmdline")) for p in tree])

        def run():
            ok = (self.killer or pulizia.taskkill)(pid)
            if not ok:
                raise CommandError("taskkill failed for pid %d" % pid, 1)
            return {"closed": tree}
        return str(pid), name, lines, {"tree": tree}, sig, run  # level 4: the owner types the process NAME

    # ---- git --------------------------------------------------------------------------------------------------
    def git(self, *a, check=True, timeout=120):
        repo = self.repo()
        env = dict(os.environ, GIT_TERMINAL_PROMPT="0", GIT_ASKPASS="", SSH_ASKPASS="")
        try:
            p = subprocess.run(["git", "-C", repo] + list(a), capture_output=True, text=True, encoding="utf-8",
                               errors="replace", stdin=subprocess.DEVNULL, env=env, timeout=timeout,
                               creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        except (OSError, subprocess.SubprocessError) as e:
            raise CommandError("git failed to run (%s)" % type(e).__name__, 1) from None
        if check and p.returncode != 0:
            raise CommandError("git %s failed: %s" % (a[0], events.clean(p.stderr, 300)), 1)
        return p.returncode, p.stdout.strip()

    def _branch(self, args):
        b = args.get("branch")
        repo = self.repo()
        if not isinstance(repo, str) or not repo or not os.path.isdir(repo):
            raise CommandError("repo_main is not set to a repository", 2)
        if not isinstance(b, str) or not BRANCH_RE.fullmatch(b) or ".." in b or "//" in b or b.endswith((".lock", "/", ".")):
            raise CommandError("bad branch name", 2)
        if self.git("check-ref-format", "--branch", b, check=False)[0] != 0:
            raise CommandError("bad branch name", 2)
        rc, sha = self.git("rev-parse", "--verify", "--quiet", "refs/heads/" + b, check=False)
        if rc != 0:
            raise CommandError("branch %s does not exist" % b, 1)
        return b, sha

    def _remote_sha(self, b):
        _, out = self.git("ls-remote", "origin", "refs/heads/" + b)
        return out.split()[0] if out else ""

    @staticmethod
    def _publishable(b):
        if b.lower() in PROTECTED_BRANCHES:
            raise CommandError("branch %s is protected (published only by close-task/sync-git): refused" % b, 1)

    def _have(self, sha):
        return bool(sha) and self.git("cat-file", "-e", sha + "^{commit}", check=False)[0] == 0

    def _origin_config(self):
        """gitleaks config from origin's main/master as known here, never from the branch being pushed; else defaults."""
        for x in PROTECTED_BRANCHES:
            ref = "refs/remotes/origin/" + x
            if self.git("rev-parse", "--verify", "--quiet", ref, check=False)[0] != 0:
                continue
            if self.git("cat-file", "-e", ref + ":.gitleaks.toml", check=False)[0] != 0:
                return DEFAULT_GITLEAKS_CONFIG
            rc, text = self.git("show", ref + ":.gitleaks.toml", check=False)
            if rc != 0:
                raise CommandError("cannot read origin's .gitleaks.toml: nothing pushed", 1)
            return text + "\n"
        return DEFAULT_GITLEAKS_CONFIG

    def _scan(self, sha, remote):
        """gitleaks over what origin does not have yet (remote..sha, else sha minus every origin ref). Fail closed: no
        gitleaks, a config that cannot be read, a scan error or a finding refuse the push. The scan runs on a throwaway
        bare mirror, so no .gitleaksignore or config of the working tree applies; inline allow markers are ignored."""
        prefix = self.gitleaks()
        if not prefix or not all(isinstance(x, str) and x for x in prefix):
            raise CommandError("gitleaks is not on PATH: nothing pushed (fail closed)", 1)
        cfg_text = self._origin_config()
        rng = ("%s..%s" % (remote, sha)) if remote and self._have(remote) else "%s --not --remotes=origin" % sha
        tmp = tempfile.mkdtemp(prefix="rz-gl-")
        try:
            clone, cfg = os.path.join(tmp, "scan.git"), os.path.join(tmp, "gitleaks.toml")
            with open(cfg, "w", encoding="utf-8", newline="\n") as f:
                f.write(cfg_text)
            self.git("clone", "--quiet", "--mirror", "--", os.path.abspath(self.repo()), clone, timeout=600)
            try:
                p = subprocess.run(list(prefix) + ["detect", "--source", clone, "--log-opts=" + rng, "--config", cfg,
                                                   "--no-banner", "--redact", "--verbose", "--ignore-gitleaks-allow"],
                                   capture_output=True, text=True, encoding="utf-8", errors="replace",
                                   stdin=subprocess.DEVNULL, timeout=600,
                                   creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            except (OSError, subprocess.SubprocessError) as e:
                raise CommandError("gitleaks failed to run (%s): nothing pushed (fail closed)" % type(e).__name__, 1) \
                    from None
        finally:
            _rmtree(tmp)
        if p.returncode != 0:
            hint = "; ".join(x.strip() for x in (p.stdout + "\n" + p.stderr).splitlines()
                             if re.match(r"\s*(RuleID|File|Commit):", x))[:300]
            raise CommandError("gitleaks exit %d (secret found or scan error): nothing pushed %s"
                               % (p.returncode, events.clean(hint, 300)), 1)

    def _plan_git_push(self, args):
        b, sha = self._branch(args)
        self._publishable(b)
        remote = self._remote_sha(b)
        rng = ("%s..%s" % (remote, sha)) if remote else sha
        _, log = self.git("log", "--format=%h %s", "-n", "50", rng, check=False)

        def run():
            self._scan(sha, remote)
            self.git("push", "origin", "%s:refs/heads/%s" % (sha, b))  # the previewed commit, never the moving ref
            return {"pushed": sha}
        return b, b, ["git push origin %s (%s)" % (b, sha[:12])] + log.splitlines(), {}, _sig([sha, remote]), run

    def _plan_git_force_push(self, args):
        b, sha = self._branch(args)
        self._publishable(b)
        remote = self._remote_sha(b)
        if not remote:
            raise CommandError("branch %s is not on origin: use git push" % b, 1)
        st = self.read_state()
        dependent = []
        for tid, t in sorted((st.get("task") or {}).items()):
            tb = (t.get("branch") if isinstance(t, dict) else None) or "task/%s" % tid
            if tb == b or not isinstance(tb, str) or not BRANCH_RE.fullmatch(tb):
                continue
            if self.git("rev-parse", "--verify", "--quiet", "refs/heads/" + tb, check=False)[0] == 0 and \
                    self.git("merge-base", "--is-ancestor", remote, "refs/heads/" + tb, check=False)[0] == 0:
                dependent.append(tid)
        _, lost = self.git("log", "--format=%h %s", "-n", "50", "%s..%s" % (sha, remote), check=False)
        lines = ["git push --force-with-lease=%s:%s origin %s (now %s)" % (b, remote[:12], b, sha[:12])]
        lines += ["commit removed from origin: %s" % x for x in lost.splitlines()]
        lines += ["dependent task (built on the old commits): %s" % t for t in dependent] or ["dependent tasks: none"]

        def run():
            if not self._have(remote):
                self.git("fetch", "--quiet", "origin", "refs/heads/" + b)
                if not self._have(remote):
                    raise CommandError("the origin tip %s is not available here: nothing pushed" % remote[:12], 1)
            self._scan(sha, remote)
            ref = "refs/rz-backup/%s-%s" % (time.strftime("%Y%m%dT%H%M%S"), b.replace("/", "_"))
            self.git("update-ref", ref, remote, "")  # create-only: an existing backup is never overwritten
            self.git("push", "--force-with-lease=%s:%s" % (b, remote), "origin", "%s:refs/heads/%s" % (sha, b))
            return {"pushed": sha, "replaced": remote, "backup_ref": ref}
        return b, b, lines, {"dependent_tasks": dependent}, _sig([sha, remote, dependent]), run

    def _plan_git_branch_delete(self, args):
        b, sha = self._branch(args)
        _, head = self.git("symbolic-ref", "--quiet", "--short", "HEAD", check=False)
        if b in PROTECTED_BRANCHES or b == head:
            raise CommandError("branch %s is protected or checked out: refused" % b, 1)
        base = next((x for x in PROTECTED_BRANCHES
                     if self.git("rev-parse", "--verify", "--quiet", "refs/heads/" + x, check=False)[0] == 0), None)
        unmerged = self.git("log", "--format=%h %s", "-n", "200", "%s..%s" % (base, sha) if base else sha,
                            check=False)[1].splitlines()
        lines = ["git branch -D %s (%s)" % (b, sha[:12])] + ["unmerged: %s" % c for c in unmerged]

        def run():
            ref = "refs/rz-backup/%s-%s" % (b.replace("/", "_"), time.strftime("%Y%m%dT%H%M%S"))
            self.git("update-ref", ref, sha)
            self.git("branch", "-D", b)
            return {"backup_ref": ref, "deleted": sha}
        return b, b, lines, {"unmerged": unmerged}, _sig([sha, unmerged]), run
