"""lancio: `rz launch <id>|--next` (ports tools/sessions lanciatore.ps1 + launch-guard.ps1; the window itself is still
started by launch-rc.ps1 (clean env, Remote Control, WATCH1 gate), which this module invokes and never rewrites).

Command lancio.launch, args {id | next, title, prompt, model, cwd, dry_run}. Exit codes through CommandError: 1
`REFUSED <id>: <reason>`, 2 usage. Checks, all before anything starts: id pattern; daemon not paused; task in_coda, not
parked;
capacity (tasks lanciata/implementata/in_review/gate < launch_max_active); no file overlap with a running task (brief
`File` fields, as `rz batch overlap`; an unreadable brief = overlap unknown = refused); free RAM >= launch_min_free_mb
(unreadable = refused); production title starts with `task-`; prompt and cwd as launch-guard.ps1 (forbidden character
named by code point and position; prompt cites handoffs/<name>.md; cwd ASCII-safe, existing, under repo_main, no
reparse point on the way); launch_script absolute and existing.
DRY-RUN unless the daemon is armed (dry_run = false) AND launch_armed = true AND the call is not --dry-run.
Audit: <data_dir>/lancio.log gets `LAUNCH` before anything starts (an unwritable ledger refuses the launch), `LAUNCHED`
after the record, `KILL` before every failure-path kill (the kill of our own just-started process still happens when
that line cannot be written: the LAUNCH line carries no pid, so the refusal text says the KILL line is missing and
names the pid).
Start: launch-rc.ps1 runs inside a fresh job object (KILL_ON_JOB_CLOSE, created suspended -> assigned -> resumed); its
last line `launched <title> cmd pid N start E` gives the pid and creation time, re-proven against the live process.
Then StateStore.update re-checks stato, parked and capacity under the state lock and records lanciata + pid +
pid_inizio. Anything failing after the start: only that proven pid is terminated (creation time re-checked) and our own
job is closed; the task stays in_coda. Once recorded, the job is released (limit cleared, handle closed, nothing
killed): rz stopping, crashing, restarting or the owner logging off never ends a running task window. Kill-on-close
covers only the launch window itself.
tick(): reports a launched task whose pid is gone or reused (`launched_process_gone`, once per task+pid); never
changes the state (the daemon's reconcile owns that).
"""
import os
import re
import stat
import unicodedata
from datetime import datetime

import state as rzstate
import winproc
from ipc import CommandError
from modules.base import Event, Module as BaseModule

ID_RE = rzstate.ID_RE
TITLE_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9 ._-]{0,79}\Z")
MODEL_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\Z")
DIR_RE = re.compile(r"\A[A-Za-z]:\\[A-Za-z0-9 ._\\-]*\Z")
HANDOFF_RE = re.compile(r"handoffs/[A-Za-z0-9_.-]+\.md")
LAUNCHED_RE = re.compile(r"\Alaunched .* cmd pid (\d{1,10}) start (\d{9,11}\.\d{3})\Z")
STRIP_ENV_RE = re.compile(r"(?i)\A(CLAUDE|ANTHROPIC_|RYZHUK_TG_|RZ_)|TOKEN|SECRET|PASSWORD|API_KEY")
FORBIDDEN = {"\\": "backslash", '"': "virgolette", "%": "percento", "^": "accento circonflesso", "&": "e commerciale",
             "|": "barra verticale", "<": "minore", ">": "maggiore", "`": "backtick"}
BAD_CATEGORIES = ("Cc", "Cf", "Zl", "Zp", "Cs", "Co", "Cn")
# Unicode Default_Ignorable_Code_Point (DerivedCoreProperties.txt) incl. variation selectors FE00-FE0F, E0100-E01EF and
# the Hangul fillers: invisible when rendered, so refused even where their category (Mn, Lo) is otherwise harmless.
INVISIBLE = ((0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5),
             (0x180B, 0x180F), (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0x3164, 0x3164),
             (0xFE00, 0xFE0F), (0xFEFF, 0xFEFF), (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3),
             (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF))
LEDGER_MAX = 1024 * 1024
BUSY = ("lanciata", "implementata", "in_review", "gate")
PROMPT_MAX = 2000
OUT_MAX = 64 * 1024
LAUNCH_TIMEOUT_S = 120
FILE_ATTRIBUTE_REPARSE_POINT = 0x400


class Refused(Exception):
    pass


class AuditError(Exception):
    pass


def _clean(text, cap=160):
    return "".join(c if c.isprintable() else "?" for c in str(text))[:cap]


def prompt_error(prompt):
    if not isinstance(prompt, str) or not prompt.strip() or len(prompt) > PROMPT_MAX:
        return "Prompt vuoto o oltre %d caratteri" % PROMPT_MAX
    for i, c in enumerate(prompt):
        kind = FORBIDDEN.get(c) or ("controllo/formato" if unicodedata.category(c) in BAD_CATEGORIES else None) or (
            "invisibile/selettore di variante" if any(lo <= ord(c) <= hi for lo, hi in INVISIBLE) else None)
        if kind:
            return "Prompt: carattere non ammesso %s (U+%04X) in posizione %d" % (kind, ord(c), i)
    if not HANDOFF_RE.search(prompt):
        return "Prompt senza riferimento handoffs/<nome>.md"
    return None


def _norm(p):
    return os.path.normcase(os.path.abspath(p)).rstrip("\\/")


def dir_error(d, root):
    if not isinstance(d, str) or not DIR_RE.fullmatch(d):
        return "WorkingDirectory: caratteri o forma non ammessi"
    if d[-1] in "\\ .":
        return "WorkingDirectory: finisce con backslash, spazio o punto"
    if not isinstance(root, str) or not root or "\x00" in root:
        return "WorkingDirectory: radice del repo non configurata"
    r, full = _norm(root), _norm(d)
    if full != r and not full.startswith(r + os.sep):
        return "WorkingDirectory fuori dalla radice del repo"
    if not os.path.isdir(full):
        return "WorkingDirectory inesistente"
    cur = os.path.abspath(root).rstrip("\\/")
    for seg in [s for s in os.path.abspath(d)[len(cur):].split(os.sep) if s]:
        cur = os.path.join(cur, seg)
        try:
            if getattr(os.lstat(cur), "st_file_attributes", 0) & FILE_ATTRIBUTE_REPARSE_POINT or os.path.islink(cur):
                return "WorkingDirectory attraversa un reparse point"
        except OSError:
            return "WorkingDirectory non verificabile"
    return None


def clean_env(environ):
    return {k: v for k, v in environ.items() if not STRIP_ENV_RE.search(k)}


def powershell_exe():
    return os.path.join(winproc.system_root(), "System32", "WindowsPowerShell", "v1.0", "powershell.exe")


def run_launcher(argv, cwd, env):
    """Default starter: launch-rc.ps1 in a fresh KILL_ON_JOB_CLOSE job. Returns (rc, stdout text, job)."""
    import subprocess
    proc, job = winproc.start_in_job(argv, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                     creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    try:
        out, _ = proc.communicate(timeout=LAUNCH_TIMEOUT_S)
    except subprocess.TimeoutExpired:
        e = OSError("launch-rc timed out")
        e.job = job  # the caller audits KILL, then closes the job (kill-on-close)
        raise e from None
    return proc.returncode, (out or b"")[:OUT_MAX].decode("utf-8", "replace"), job


def _free_mb():
    from modules.gate import free_ram_gb
    v = free_ram_gb()
    return None if v is None else int(v * 1024)


def _int_cfg(cfg, name, default, lo, hi):
    v = getattr(cfg, name, default)
    if isinstance(v, bool) or not isinstance(v, int) or not lo <= v <= hi:
        raise Refused("config %s non valido" % name)
    return v


class Module(BaseModule):
    name = "lancio"

    def __init__(self, starter=None, free_mb=None, start_time=None, killer=None, brief_files=None):
        self.starter = starter or run_launcher
        self.free_mb = free_mb or _free_mb
        self.start_time = start_time or winproc.start_time
        self.killer = killer or winproc.terminate_verified
        if brief_files is None:
            from modules.gate import brief_files
        self.brief_files = brief_files
        self.ctx, self.jobs, self.gone_seen = None, {}, set()

    def bind(self, ctx):
        self.ctx = ctx

    # ---- checks -----------------------------------------------------------------------------------------------------
    def _files(self, tid, rec):
        path = rec.get("brief") if isinstance(rec, dict) else None
        try:
            if not isinstance(path, str) or not path or "\x00" in path:
                raise ValueError("no brief")
            return self.brief_files(path)
        except (OSError, ValueError, UnicodeError):
            raise Refused("brief di %s illeggibile: overlap unknown" % tid) from None

    def _overlap(self, tid, st):
        mine = self._files(tid, st["task"][tid])
        for other, rec in sorted(st["task"].items()):
            if other != tid and isinstance(rec, dict) and rec.get("stato") in BUSY:
                hit = sorted(mine & self._files(other, rec))
                if hit:
                    return "overlap con %s su %s" % (other, _clean(hit[0], 80))
        return None

    def _capacity(self, st, cap):
        busy = sorted(k for k, t in st["task"].items() if isinstance(t, dict) and t.get("stato") in BUSY)
        return "capacity full (%d/%d: %s)" % (len(busy), cap, ", ".join(busy)[:120]) if len(busy) >= cap else None

    def _next(self, st, cap):
        open_ = [n for n, a in sorted(rzstate.areas(st).items()) if isinstance(a, dict) and a.get("state") == "open"]
        if len(open_) != 1:
            raise Refused("serve esattamente un'area attiva (open), trovate %d" % len(open_))
        skipped = []
        for tid in rzstate.areas(st)[open_[0]].get("tasks", []):
            rec = st["task"].get(tid) if isinstance(tid, str) else None
            if not isinstance(rec, dict) or rec.get("stato") != "in_coda":
                continue
            if not ID_RE.fullmatch(tid):
                skipped.append("%s: id non valido" % _clean(tid, 40))
                continue
            if rec.get("parked"):
                skipped.append("%s: parked" % tid)
                continue
            why = self._overlap(tid, st)
            if why is None:
                return tid, skipped
            skipped.append("%s: %s" % (tid, why))
        raise Refused("nessuna task in_coda lanciabile nell'area %s (%s)" % (open_[0], "; ".join(skipped)[:200]))

    def _args(self, args):
        if not isinstance(args, dict):
            raise CommandError("bad arguments", 2)
        nxt = args.get("next", False)
        dry = args.get("dry_run", False)
        if not isinstance(nxt, bool) or not isinstance(dry, bool):
            raise CommandError("next and dry_run must be true or false", 2)
        tid = args.get("id")
        if nxt and tid is not None:
            raise CommandError("give either an id or --next", 2)
        if not nxt and not (isinstance(tid, str) and ID_RE.fullmatch(tid)):
            raise CommandError("bad task id", 2)
        for k in ("title", "model", "cwd"):  # prompt: prompt_error names the problem
            if args.get(k) is not None and not isinstance(args[k], str):
                raise CommandError("%s must be a string" % k, 2)
        model = args.get("model") or "sonnet"
        if not MODEL_RE.fullmatch(model):
            raise CommandError("Model non valido", 2)
        return tid, nxt, dry, model

    # ---- command ----------------------------------------------------------------------------------------------------
    def handle(self, cmd, args):
        if cmd != "launch":
            raise CommandError("unknown command: lancio.%s" % _clean(cmd, 40), 2)
        if self.ctx is None:
            raise CommandError("lancio is not bound to the daemon: nothing is started", 1)
        tid, nxt, dry, model = self._args(args)
        try:
            return self._launch(tid, nxt, dry, model, args)
        except Refused as e:
            raise CommandError("REFUSED %s: %s" % (tid or "next", _clean(e, 300)), 1) from None

    def _launch(self, tid, nxt, dry, model, args):
        cfg = self.ctx.config
        if self.ctx.paused:
            raise Refused("paused (rz pause): nessun nuovo lancio")
        cap = _int_cfg(cfg, "launch_max_active", 1, 1, 16)
        min_free = _int_cfg(cfg, "launch_min_free_mb", 2048, 0, 1 << 20)
        try:
            st = self.ctx.read_state()
            if not isinstance(st, dict) or not isinstance(st.get("task"), dict):
                raise ValueError("bad state")
        except Exception as e:  # unreadable state refuses every launch
            raise Refused("stato illeggibile (%s)" % type(e).__name__) from None
        skipped = []
        if nxt:
            tid, skipped = self._next(st, cap)
            if not (isinstance(tid, str) and ID_RE.fullmatch(tid)):  # never trust the state file's ids
                raise Refused("id restituito da --next non valido")
        rec = st["task"].get(tid)
        if not isinstance(rec, dict):
            raise Refused("task not found")
        if rec.get("stato") != "in_coda":
            raise Refused("stato %s non e in_coda: mai rilanciare" % _clean(rec.get("stato"), 30))
        if rec.get("parked"):
            raise Refused("task parked (rz unpark per lanciarla)")
        why = self._capacity(st, cap) or self._overlap(tid, st)
        if why:
            raise Refused(why)
        free = self.free_mb()
        if not isinstance(free, int) or isinstance(free, bool):
            raise Refused("free RAM unreadable")
        if free < min_free:
            raise Refused("free RAM %d MB < %d MB" % (free, min_free))
        title = args.get("title") or "task-" + tid
        if not TITLE_RE.fullmatch(title):
            raise CommandError("Title non valido", 2)
        if not title.startswith("task-"):
            raise Refused("il titolo deve iniziare con task- (gate WATCH1)")
        script = getattr(cfg, "launch_script", "")
        if not isinstance(script, str) or not script or not os.path.isabs(script) or not os.path.isfile(script):
            raise Refused("launch_script non configurato, relativo o inesistente")
        prompt = args.get("prompt")
        if prompt is None:
            hf = os.path.join(os.path.dirname(os.path.abspath(script)), "handoffs", tid + ".md")
            if not os.path.isfile(hf):
                raise CommandError("handoff file missing: handoffs/%s.md" % tid, 2)
            prompt = "Leggi %s ed esegui il task." % hf.replace("\\", "/")
        bad = prompt_error(prompt)
        if bad:
            raise CommandError(bad, 2)
        root = getattr(cfg, "repo_main", "")
        cwd = args.get("cwd") or (os.path.normpath(root) if isinstance(root, str) and root else root)  # toml may use /
        bad = dir_error(cwd, root)
        if bad:
            raise CommandError(bad, 2)
        res = {"id": tid, "title": title, "skipped": skipped, "mode": "dry-run", "pid": None}
        armed = self.ctx.dry_run is False and getattr(cfg, "launch_armed", False) is True
        if dry or not armed:
            if not armed:
                res["warning"] = "module not armed (dry_run = false and launch_armed = true needed): nothing started"
            return res
        argv = [powershell_exe(), "-NoProfile", "-File", script, "-Title", title, "-Prompt", prompt, "-Model", model,
                "-WorkingDirectory", cwd]
        try:
            self._audit("LAUNCH %s title=%s model=%s cwd=%s" % (tid, title, model, cwd))
        except AuditError:
            raise Refused("audit lancio.log non scrivibile: nessun lancio") from None
        try:
            rc, out, job = self.starter(argv, cwd, clean_env(os.environ))
        except (OSError, ValueError) as e:
            job, note = getattr(e, "job", None), ""
            if job is not None:
                try:
                    self._audit("KILL %s pid=- job closed: launch-rc timed out" % tid)
                except AuditError:
                    note = " (audit KILL non scritto)"
                try:
                    job.close()
                except (OSError, AttributeError):
                    pass
            raise Refused("avvio fallito (%s)%s" % (type(e).__name__, note)) from None
        return self._record(tid, cap, title, rc, out, job, res)

    def _record(self, tid, cap, title, rc, out, job, res):
        lines = [x.strip() for x in str(out).splitlines() if x.strip()]
        pid = created = None
        try:
            if rc != 0:
                raise Refused("launch-rc rc=%s %s" % (rc, _clean(lines[-1] if lines else "", 120)))
            m = LAUNCHED_RE.fullmatch(lines[-1]) if lines else None
            if not m:
                raise Refused("launch-rc: pid e start time non riconosciuti (identita non provata, nessun kill)")
            pid, created = int(m.group(1)), float(m.group(2))
            got = self.start_time(pid)
            if not isinstance(got, (int, float)) or abs(got - created) > winproc.START_TOLERANCE_S:
                pid = None  # the live pid is not the process launch-rc reported: never kill it
                raise Refused("identity of the launched pid not proven (start time differs or unreadable)")

            def record(st):
                r = st["task"].get(tid)
                if not isinstance(r, dict) or r.get("stato") != "in_coda":
                    raise Refused("stato cambiato durante il lancio")
                if r.get("parked"):
                    raise Refused("task parked durante il lancio")
                why = self._capacity(st, cap)
                if why:
                    raise Refused(why)
                r.update(stato="lanciata", pid=pid, pid_inizio=created, finestra=title, note="lanciata da rz launch")
            try:
                self.ctx.update_state(record)
            except Refused:
                raise
            except Exception as e:
                raise Refused("registrazione fallita (%s)" % type(e).__name__) from None
        except Refused as e:
            note = ""
            try:
                self._audit("KILL %s pid=%s job closed: %s" % (tid, pid if pid is not None else "-", e))
            except AuditError:
                note = " (audit KILL non scritto%s)" % (", pid=%d" % pid if pid is not None else "")
            if pid is not None:
                try:
                    self.killer(pid, created)
                except OSError:
                    pass
            try:
                job.close()
            except (OSError, AttributeError):
                pass
            if note:
                raise Refused(str(e) + note) from None
            raise
        res.update(mode="launched", pid=pid, pid_inizio=created)
        warn = []
        try:
            job.release()  # recorded: from now on rz stopping or crashing must not end the task window
        except (OSError, AttributeError) as e:
            self.jobs[tid] = job  # still kill-on-close: keep the handle rather than kill a recorded task
            warn.append("job non rilasciato (%s): la finestra termina con rz" % type(e).__name__)
        try:
            self._audit("LAUNCHED %s pid=%d start=%.3f%s" % (tid, pid, created, " JOB-KEPT" if warn else ""))
        except AuditError:
            warn.append("audit LAUNCHED non scritto")
        if warn:
            res["warning"] = "; ".join(warn)
        return res

    def _audit(self, msg):
        path = os.path.join(self.ctx.config.data_dir, "lancio.log")
        try:
            if os.path.isfile(path) and os.path.getsize(path) > LEDGER_MAX:
                os.replace(path, path + ".1")
            with open(path, "a", encoding="utf-8", newline="\n") as f:
                f.write("%s %s\n" % (datetime.now().isoformat(timespec="seconds"), _clean(msg, 300)))
        except (OSError, ValueError, TypeError) as e:
            raise AuditError("audit write failed: %s" % type(e).__name__) from None

    # ---- tick -------------------------------------------------------------------------------------------------------
    def tick(self, ctx):
        self.bind(ctx)
        try:
            tasks = ctx.read_state()["task"]
        except Exception:
            return []
        events, gone = [], set()
        for tid, t in sorted(tasks.items()):
            if not isinstance(t, dict) or t.get("stato") != "lanciata" or not isinstance(t.get("pid_inizio"), (int, float)):
                continue
            pid = t.get("pid")
            got = self.start_time(pid) if isinstance(pid, int) and not isinstance(pid, bool) else None
            if not isinstance(got, (int, float)) or abs(got - t["pid_inizio"]) > winproc.START_TOLERANCE_S:
                gone.add((tid, pid))
                if (tid, pid) not in self.gone_seen:
                    events.append(Event("lancio", "launched_process_gone", tid, {"pid": pid}))
        self.gone_seen = gone
        return events
