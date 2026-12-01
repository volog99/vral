"""auto: registry of the automations (spec 6f, decision 26) and the `rz auto` commands.

The registry is scripts/rz/automazioni.toml, one [[automazione]] table per automation (every rz command and every
PowerShell script the daemon invokes has one; scripts appear as wrappers, never rewritten). The run state lives in
STATO.json under "automazioni" and only through ctx.update_state (rz is the single writer).

Modes: spenta (never runs), prova (dry-run: records a simulated run, executes nothing), armata (really runs). With the
global dry_run on, armata behaves as prova. Only entries with frequenza "ogni <N>s" are started by tick(); an entry
that is spenta never is. Risk levels follow the panel (1-2 from the page, 3-4 terminal only): the panel may run level
1-2 entries and switch to spenta/prova; "armata" is always terminal-only, and for a destructive entry it needs the
owner's consent recorded in the registry (`consenso`) plus a two-phase confirmation code.
Every mode change and manual run is appended to the entry's "storia" with time and reason.
"""
import json
import os
import re
import secrets as _secrets
import shutil
import subprocess
import time
import tomllib
from types import SimpleNamespace

import events as ev_store
from ipc import CommandError
import winproc
from modules.base import Event, Module as BaseModule
from modules.lancio import powershell_exe

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # scripts/rz
REPO = os.path.dirname(os.path.dirname(HERE))
REGISTRY_PATH = os.path.join(HERE, "automazioni.toml")
MODES = ("spenta", "prova", "armata")
PANEL_MAX_LEVEL = 2
CODE_TTL_S = 120
HISTORY_MAX = 50
AUDIT_NAME = "rz-registro.log"  # the register terminal.py writes (same name, same line format)
SCRIPT_TIMEOUT_S = 600
ID_RE = re.compile(r"\A[a-z0-9][a-z0-9._-]{0,63}\Z")
EVERY_RE = re.compile(r"\Aogni (\d{1,6})s\Z")
FIELDS = ("id", "descrizione", "modulo", "comando", "livello", "modalita", "frequenza", "involucro")


class RegistryError(Exception):
    pass


def audit_line(data_dir, line):
    """Append one line to the rz audit register; CommandError (refusal) when it cannot be written."""
    try:
        with open(os.path.join(data_dir, AUDIT_NAME), "a", encoding="utf-8", newline="\n") as f:
            f.write("%s %s\n" % (time.strftime("%Y-%m-%dT%H:%M:%S"), ev_store.clean(line, 1000)))
    except (OSError, TypeError, ValueError):
        raise CommandError("audit register not writable: nothing done", 1) from None


def audit_denied(data_dir, line):
    """Best-effort audit of a denial (the action is already refused)."""
    try:
        audit_line(data_dir, line)
    except CommandError:
        pass


def run_tree(argv, timeout=SCRIPT_TIMEOUT_S, **_):
    """Run argv (no shell), output discarded, whole process tree killed on timeout. Returns an object with returncode."""
    proc = subprocess.Popen(argv, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                            shell=False, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    try:
        return SimpleNamespace(returncode=proc.wait(timeout=timeout))
    except subprocess.TimeoutExpired:
        try:  # /T /F: the whole tree
            subprocess.run([winproc.taskkill_exe(), "/PID", str(proc.pid), "/T", "/F"], capture_output=True, timeout=30,
                           creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        except (OSError, subprocess.SubprocessError):
            pass
        try:
            proc.kill()
        except OSError:
            pass
        proc.wait()
        return SimpleNamespace(returncode=-1)


class Automation:
    __slots__ = ("id", "descrizione", "modulo", "comando", "livello", "modalita", "frequenza", "involucro",
                 "distruttiva", "consenso", "script", "esterno", "azione", "args")

    def __init__(self, **kw):
        for k in self.__slots__:
            setattr(self, k, kw.get(k))

    @property
    def every_s(self):
        m = EVERY_RE.match(self.frequenza or "")
        return int(m.group(1)) if m else None


def load_registry(path=None):
    path = path or REGISTRY_PATH
    try:
        with open(path, "rb") as f:
            data = tomllib.loads(f.read().decode("utf-8"))
    except (OSError, UnicodeDecodeError, tomllib.TOMLDecodeError) as e:
        raise RegistryError("registro automazioni illeggibile: %s" % type(e).__name__) from None
    out, seen = [], set()
    for raw in data.get("automazione", []):
        if not isinstance(raw, dict):
            raise RegistryError("voce non valida")
        for k in FIELDS:
            if k not in raw:
                raise RegistryError("voce %r: campo mancante %s" % (raw.get("id"), k))
        aid = raw["id"]
        if not isinstance(aid, str) or not ID_RE.match(aid) or aid in seen:
            raise RegistryError("id non valido o doppio: %r" % (aid,))
        seen.add(aid)
        lv = raw["livello"]
        if isinstance(lv, bool) or lv not in (1, 2, 3, 4):
            raise RegistryError("%s: livello deve essere 1-4" % aid)
        if raw["modalita"] not in MODES:
            raise RegistryError("%s: modalita non valida" % aid)
        if not isinstance(raw["involucro"], bool):
            raise RegistryError("%s: involucro deve essere booleano" % aid)
        if not isinstance(raw["comando"], str) or not raw["comando"].startswith("rz "):
            raise RegistryError("%s: comando deve iniziare con 'rz '" % aid)
        fr = raw["frequenza"]
        if not isinstance(fr, str) or not fr:
            raise RegistryError("%s: frequenza mancante" % aid)
        a = Automation(distruttiva=bool(raw.get("distruttiva", False)), consenso=str(raw.get("consenso", "")),
                       script=str(raw.get("script", "")), esterno=bool(raw.get("esterno", False)),
                       azione=str(raw.get("azione", "")), args=dict(raw.get("args", {})),
                       **{k: raw[k] for k in FIELDS})
        if a.modalita == "armata" and a.distruttiva and not a.consenso.strip():
            raise RegistryError("%s: distruttiva armata senza consenso registrato" % aid)
        out.append(a)
    return out


def _find(registry, aid):
    for a in registry:
        if a.id == aid:
            return a
    return None


def _rec(st, aid):
    block = st.get("automazioni") if isinstance(st, dict) else None
    r = block.get(aid) if isinstance(block, dict) else None
    return r if isinstance(r, dict) else {}


def effective_mode(a, rec):
    m = rec.get("modalita")
    return m if m in MODES else a.modalita


def status(aid, st, registry=None, now=None):
    """{modalita, ultima_esecuzione, esito, durata_s, prossima, n_esecuzioni, n_errori, ultimo_messaggio}."""
    registry = registry if registry is not None else load_registry()
    a = _find(registry, aid)
    if a is None:
        raise CommandError("automazione sconosciuta: %s" % ev_store.clean(str(aid), 64), 2)
    return _status(a, _rec(st, aid), time.time() if now is None else now)


def _status(a, rec, now):
    mode = effective_mode(a, rec)
    last = rec.get("ultima_esecuzione")
    nxt = None
    if a.every_s and mode != "spenta":
        nxt = (last + a.every_s) if isinstance(last, (int, float)) else now
    return {"modalita": mode, "ultima_esecuzione": last, "esito": rec.get("esito"), "durata_s": rec.get("durata_s"),
            "prossima": nxt, "n_esecuzioni": int(rec.get("n_esecuzioni", 0) or 0),
            "n_errori": int(rec.get("n_errori", 0) or 0), "ultimo_messaggio": rec.get("ultimo_messaggio")}


def snapshot(st, registry=None, now=None):
    """What the panel section 8 shows: one row per registry entry, same figures as `rz auto status`."""
    registry = registry if registry is not None else load_registry()
    now = time.time() if now is None else now
    rows = []
    for a in registry:
        row = _status(a, _rec(st, a.id), now)
        row.update(id=a.id, descrizione=a.descrizione, modulo=a.modulo, comando=a.comando, livello=a.livello,
                   frequenza=a.frequenza, involucro=a.involucro, distruttiva=a.distruttiva,
                   da_pannello=a.livello <= PANEL_MAX_LEVEL)
        rows.append(row)
    return {"automazioni": rows}


def panel_ok(name, args, registry=None):
    """Level rule for a panel session: read, run level 1-2, switch to spenta/prova. Never armata, never level 3-4 runs."""
    if name not in ("auto.list", "auto.status", "auto.run", "auto.mode"):
        return False
    if name == "auto.list":
        return True
    try:
        registry = registry if registry is not None else load_registry()
    except RegistryError:
        return False
    a = _find(registry, args.get("id") if isinstance(args, dict) else None)
    if a is None:
        return False
    if name == "auto.status":
        return True
    if name == "auto.run":
        return a.livello <= PANEL_MAX_LEVEL
    return args.get("modalita") in ("spenta", "prova")


def candidates(events, min_tasks=3):
    """Pairs of consecutive commands repeated in at least min_tasks different tasks: candidates to become automations.
    Only a proposal; the owner decides."""
    per_task = {}
    for e in events:
        if isinstance(e, dict) and e.get("kind") == "tool" and isinstance(e.get("command"), str) and e.get("task"):
            per_task.setdefault(e["task"], []).append(e["command"].strip().split("\n")[0][:120])
    seen = {}
    for tid, cmds in per_task.items():
        for pair in {(cmds[i], cmds[i + 1]) for i in range(len(cmds) - 1) if cmds[i] and cmds[i + 1]}:
            seen.setdefault(pair, set()).add(tid)
    out = [{"comandi": list(p), "task": sorted(t)} for p, t in seen.items() if len(t) >= min_tasks]
    return sorted(out, key=lambda c: (-len(c["task"]), c["comandi"]))


QUOTED_PS1 = re.compile(r"""["'](?:[\w.:\\/ -]*[\\/])?([\w-]+\.ps1)["']""")


def cli_commands():
    """Top-level rz commands, from the real argument parser."""
    import argparse
    import importlib.util
    spec = importlib.util.spec_from_file_location("rz_cli_for_auto", os.path.join(HERE, "__main__.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    sub = next(x for x in mod.build_parser()._actions if isinstance(x, argparse._SubParsersAction))
    return sorted(sub.choices)


def daemon_scripts():
    """PowerShell scripts named as string literals in the daemon's own sources (not tests, not docstring prose)."""
    found = set()
    files = ["__main__.py", "docs.py", "stato.py", "daemon.py", "terminal.py"] + [
        os.path.join("modules", f) for f in os.listdir(os.path.join(HERE, "modules")) if f.endswith(".py")]
    for rel in files:
        try:
            with open(os.path.join(HERE, rel), encoding="utf-8") as f:
                found.update(m.lower() for m in QUOTED_PS1.findall(f.read()))
        except OSError:
            pass
    return sorted(found)


def lint(registry_path=None, repo=None, cli_commands=(), scripts_called=(), panel_page=None, panel_module=None):
    """Problems (list of strings) of the registry against the code; empty = AUTOMAZIONI OK."""
    repo = repo or REPO
    try:
        reg = load_registry(registry_path)
    except RegistryError as e:
        return [str(e)]
    probs = []
    covered = {a.comando.split()[1] for a in reg if len(a.comando.split()) > 1}
    for c in cli_commands:
        if c not in covered:
            probs.append("comando rz senza voce nel registro: %s" % c)
    names = {os.path.basename(a.script).lower() for a in reg if a.script}
    for s in scripts_called:
        if s.lower() not in names:
            probs.append("script invocato dal demone senza voce nel registro: %s" % s)
    for a in reg:
        if a.involucro and not a.script:
            probs.append("%s: involucro senza script" % a.id)
        if a.script and not a.esterno and not os.path.isfile(os.path.join(repo, a.script)):
            probs.append("%s: script inesistente %s" % (a.id, a.script))
        if a.modalita == "armata" and a.distruttiva and not a.consenso.strip():
            probs.append("%s: distruttiva armata senza consenso registrato" % a.id)
    page = panel_page if panel_page is not None else os.path.join(HERE, "panel", "index.html")
    try:
        with open(page, encoding="utf-8") as f:
            html = f.read()
    except OSError:
        html = ""
    if 'id="t-auto"' not in html or "d.auto" not in html:
        probs.append("il pannello non ha la sezione Automazioni (t-auto) alimentata da d.auto")
    pm = panel_module if panel_module is not None else os.path.join(HERE, "modules", "pannello.py")
    try:
        with open(pm, encoding="utf-8") as f:
            src = f.read()
    except OSError:
        src = ""
    if "/panel/auto" not in src:
        probs.append("il pannello non espone /panel/auto")
    return probs


def _first_line(s):
    return str(s).strip().split("\n")[0]


class Module(BaseModule):
    name = "auto"
    lock_free = True  # a run may call other daemon commands (they take the daemon lock themselves)

    def __init__(self, registry_path=None, clock=time.time, runner=run_tree):
        self.registry_path = registry_path
        self.clock = clock
        self.runner = runner
        self.ctx = None
        self.dispatch = None
        self.codes = {}

    def bind(self, ctx):
        self.ctx = ctx

    def set_dispatch(self, fn):
        self.dispatch = fn

    def registry(self):
        try:
            return load_registry(self.registry_path)
        except RegistryError as e:
            raise CommandError(str(e), 1) from None

    # ---- run -------------------------------------------------------------------------------------------------
    def _execute(self, a, dry):
        """(ok, message) of one run; a dry run executes nothing."""
        if dry:
            return True, "simulata: %s" % (a.script or a.azione or a.comando)
        if a.script:
            if a.esterno and not os.path.isabs(a.script):
                return False, "script esterno senza percorso assoluto: non eseguito"
            path = os.path.join(REPO, a.script) if not a.esterno else a.script
            exe = powershell_exe()  # absolute: never a cwd-first lookup
            if not os.path.isfile(exe):
                return False, "powershell non trovato"
            try:
                p = self.runner([exe, "-NoProfile", "-File", path] + [str(x) for x in a.args.get("argv", [])],
                                timeout=SCRIPT_TIMEOUT_S, shell=False, cwd=REPO)
            except (OSError, subprocess.SubprocessError) as e:
                return False, "avvio fallito: %s" % type(e).__name__
            return p.returncode == 0, "uscita %s" % p.returncode
        if a.azione and self.dispatch is not None:
            try:
                self.dispatch(a.azione, {k: v for k, v in a.args.items() if k != "argv"})
            except Exception as e:
                return False, "errore: %s" % ev_store.clean(_first_line(e), 120)
            return True, "eseguita %s" % a.azione
        return False, "nessuna azione eseguibile da qui: la esegue il suo modulo"

    def _paused(self):
        """True when paused or when the pause state cannot be read (fail closed)."""
        try:
            v = self.ctx.paused
            return bool(v() if callable(v) else v)
        except Exception:
            return True

    def _data_dir(self):
        d = getattr(getattr(self.ctx, "config", None), "data_dir", None)
        return d if isinstance(d, str) and d else None

    def _audit(self, line):
        d = self._data_dir()
        if d is None:
            raise CommandError("audit register not writable: nothing done", 1)
        audit_line(d, line)

    def _soft(self, line):
        d = self._data_dir()
        if d is not None:
            audit_denied(d, line)

    def _deny(self, a, line):
        d = self._data_dir()
        if d is not None:
            audit_denied(d, "AUTO DENIED mode %s %s" % (a.id, line))

    def run(self, a, via="tick", why=""):
        rec0 = _rec(self.ctx.read_state(), a.id)
        mode = effective_mode(a, rec0)
        if mode == "spenta":
            self._soft("AUTO REFUSED run %s via=%s: spenta" % (a.id, via))
            raise CommandError("automazione spenta: %s" % a.id, 1)
        dry = bool(self.ctx.dry_run) or mode == "prova"
        if not dry and self._paused():
            self._soft("AUTO REFUSED run %s via=%s: rz in pausa" % (a.id, via))
            raise CommandError("rz in pausa: %s non eseguita (riprendi prima)" % a.id, 1)
        if not dry:
            self._audit("AUTO START run %s via=%s" % (a.id, via))  # refuses the run when the line cannot be written
        t0 = self.clock()
        ok, msg = self._execute(a, dry)
        if not dry:
            self._soft("AUTO %s run %s via=%s %s" % ("DONE" if ok else "FAILED", a.id, via, ev_store.clean(msg, 200)))
        dur = max(0.0, self.clock() - t0)
        msg = ev_store.clean(msg, 300)

        def upd(st):
            block = st.get("automazioni")
            if not isinstance(block, dict):
                block = st["automazioni"] = {}
            r = block.get(a.id)
            if not isinstance(r, dict):
                r = block[a.id] = {}
            r.update(ultima_esecuzione=t0, durata_s=round(dur, 3), esito="prova" if dry and ok else ("ok" if ok else "errore"),
                     ultimo_messaggio=msg)
            r["n_esecuzioni"] = int(r.get("n_esecuzioni", 0) or 0) + 1
            if not ok:
                r["n_errori"] = int(r.get("n_errori", 0) or 0) + 1
            if via != "tick":
                self._history(r, {"ts": t0, "evento": "esecuzione", "via": via, "why": ev_store.clean(why, 300)})
        self.ctx.update_state(upd)
        return {"id": a.id, "ok": ok, "dry": dry, "message": msg}

    @staticmethod
    def _history(r, entry):
        h = r.get("storia")
        h = h if isinstance(h, list) else []
        h.append(entry)
        r["storia"] = h[-HISTORY_MAX:]

    def tick(self, ctx):
        self.ctx = ctx
        if getattr(ctx, "paused", False):
            return []
        try:
            reg = load_registry(self.registry_path)
        except RegistryError:
            return []
        evs, now = [], self.clock()
        st = ctx.read_state()
        for a in reg:
            n = a.every_s
            if n is None:
                continue
            rec = _rec(st, a.id)
            if effective_mode(a, rec) == "spenta":
                continue
            last = rec.get("ultima_esecuzione")
            if isinstance(last, (int, float)) and now - last < n:
                continue
            try:
                r = self.run(a, "tick")
            except CommandError:
                continue  # refused (audit unwritable, paused, off): nothing ran, the refusal is audited when possible
            evs.append(Event("auto", "run", data={"id": a.id, "ok": r["ok"], "dry": r["dry"]}))
        return evs

    # ---- commands --------------------------------------------------------------------------------------------
    def handle(self, cmd, args):
        reg = self.registry()
        st = self.ctx.read_state()
        if cmd == "list":
            return snapshot(st, reg, self.clock())
        aid = args.get("id")
        a = _find(reg, aid)
        if a is None:
            raise CommandError("automazione sconosciuta: %s" % ev_store.clean(str(aid), 64), 2)
        if cmd == "status":
            return dict(status(aid, st, reg, self.clock()), id=aid, storia=_rec(st, aid).get("storia", [])[-10:])
        if cmd == "run":
            return self.run(a, "manuale", args.get("why") or "")
        if cmd == "mode":
            return self._mode(a, args, st)
        raise CommandError("unknown command: auto.%s" % cmd, 2)

    def _mode(self, a, args, st):
        new = args.get("modalita")
        why = args.get("why")
        if new not in MODES:
            raise CommandError("modalita deve essere spenta, prova o armata", 2)
        if not isinstance(why, str) or not why.strip() or len(why) > 300:
            raise CommandError("serve un motivo (--why, al massimo 300 caratteri)", 2)
        old = effective_mode(a, _rec(st, a.id))
        if new == "armata" and a.distruttiva:
            if not a.consenso.strip():
                self._deny(a, "-> armata: consenso non registrato")
                raise CommandError("%s e' distruttiva: serve il consenso del proprietario registrato in automazioni.toml "
                                   "(campo consenso) prima di armarla" % a.id, 1)
            code = args.get("code")
            now = self.clock()
            self.codes = {c: t for c, t in self.codes.items() if t[1] > now}
            if not code:
                c = _secrets.token_urlsafe(9)
                self.codes[c] = (a.id, now + CODE_TTL_S)
                return {"id": a.id, "armata": False, "conferma": c, "scade_tra_s": CODE_TTL_S,
                        "nota": "ripeti lo stesso comando con --confirm %s" % c}
            hit = self.codes.pop(code, None) if isinstance(code, str) else None
            if hit is None or hit[0] != a.id:
                self._deny(a, "-> armata: codice di conferma errato o scaduto")
                raise CommandError("codice di conferma errato o scaduto", 1)
        self._audit("AUTO MODE %s %s->%s why=%s" % (a.id, old, new, ev_store.clean(why, 300)))  # refused when unwritable
        t = self.clock()

        def upd(st2):
            block = st2.get("automazioni")
            if not isinstance(block, dict):
                block = st2["automazioni"] = {}
            r = block.get(a.id)
            if not isinstance(r, dict):
                r = block[a.id] = {}
            r["modalita"] = new
            self._history(r, {"ts": t, "evento": "modalita", "da": old, "a": new,
                              "why": ev_store.clean(why, 300)})
        self.ctx.update_state(upd)
        return {"id": a.id, "modalita": new, "da": old, "armata": new == "armata"}
