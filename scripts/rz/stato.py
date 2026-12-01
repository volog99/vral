#!/usr/bin/env python3
"""stato.py - single source of truth for the Ryzhuk task pipeline (state machine CLI).

Exit codes: 0 ok, 1 can-launch FULL / cloud BUSY, BUSY-BUDGET, NOT-ACTIVE, 2 usage/illegal (also: data dir not
configured), 3 not found, 4 corrupt state, 5 lock timeout.
Data dir: env RYZHUK_STATO_DIR, else the directory of state_file from rz.toml (scripts/rz/config.py); never this
file's directory (the repo). lettore.py / postino.py are looked up in the data dir (the sessions dir in production).

Process v2 (Task 2): this is the single source of stato.py, a compatibility wrapper over rz `state.StateStore`
(validated read, tmp + fsync + os.replace with retries, backup). Same subcommands, same output, same exit codes as the
legacy sessions-dir copy (tests/test_compat.py). It keeps the STATO.lock protocol shared with the rz daemon.
"""
import argparse
import json
import math
import os
import re
import sys
import time
from datetime import datetime, timezone

_RZ = os.path.dirname(os.path.abspath(__file__))
if _RZ not in sys.path:
    sys.path.insert(0, _RZ)  # python -I does not add the script dir
import state as rzstate  # noqa: E402

STATES = ["in_coda", "lanciata", "implementata", "in_review", "gate",
          "unita", "chiusa", "fallita", "annullata"]
ACTIVE_BUSY = ("lanciata", "implementata", "in_review", "gate")
ENDED = ("unita", "chiusa", "fallita", "annullata")
NOT_ATTIVE = ("chiusa", "annullata", "fallita")
_FAIL = {"fallita", "annullata"}
TRANSITIONS = {
    "in_coda": {"lanciata"} | _FAIL,
    "lanciata": {"implementata"} | _FAIL,
    "implementata": {"in_review"} | _FAIL,
    "in_review": {"implementata", "gate"} | _FAIL,
    "gate": {"implementata", "unita"} | _FAIL,
    "unita": {"chiusa"},
    "chiusa": set(),
    "fallita": {"in_coda"},
    "annullata": set(),
}
MAX_RETRIES = 2
ID_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\Z")  # same as pulitore.ID_RE; always .fullmatch ($ would accept "B\n")
CLOUD_ID_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9_-]{0,31}\Z")  # cloud run id; always .fullmatch
CLOUD_MAX_USD = 1000.0
CLOUD_SOGLIA_DEFAULT = 200.0  # alert threshold (owner budget ~240 USD); env RYZHUK_CLOUD_SOGLIA overrides
CLOUD_LIMITE_DEFAULT = 1000000.0  # owner 2026-10-20: NO budget limit (was 240); env RYZHUK_CLOUD_LIMITE can still set one; soglia 200 stays an alert only
MAX_CLOUD_DEFAULT = 3         # concurrent cloud runs; stored in STATO risorse.max_cloud (set-max-cloud)
MAX_CLOUD_CAP = 20
LOCK_WAIT = 5.0
LOCK_STALE = 30.0
LOG_MAX = 1024 * 1024


class Err(Exception):
    def __init__(self, code, msg):
        super().__init__(msg)
        self.code = code
        self.msg = msg


def data_dir():
    d = os.environ.get("RYZHUK_STATO_DIR")
    if d:
        return d
    try:
        import config as rzconfig
        return os.path.dirname(rzconfig.load().state_file)
    except Exception as e:  # ConfigError or anything odd: fail closed, never fall back to the repo dir
        raise Err(2, "data dir not configured (set RYZHUK_STATO_DIR or rz.toml): %s" % e) from None


def paths():
    d = data_dir()
    return (os.path.join(d, "STATO.json"), os.path.join(d, "eventi.jsonl"),
            os.path.join(d, "STATO.lock"))


def now():
    return datetime.now(timezone.utc).astimezone().isoformat(timespec="seconds")


break_stale_lock = rzstate.break_stale_lock  # same rename-then-delete protocol, one implementation


class Lock:
    """STATO.lock, shared with the rz daemon (rzstate.FileLock); a timeout keeps the legacy exit 5 and message."""
    def __enter__(self):
        self._lock = rzstate.FileLock(paths()[2], LOCK_WAIT, LOCK_STALE)
        try:
            self._lock.__enter__()
        except rzstate.StateError:
            raise Err(5, "lock timeout: STATO.lock held") from None
        return self

    def __exit__(self, *a):
        self._lock.__exit__(*a)


def new_state():
    return {"versione": 1, "aggiornato": now(),
            "coordinatore": {"pid": None, "sessione": None, "avvio": None, "battito": None},
            "task": {}, "risorse": {"max_task": 1, "ram_libera_gb": None},
            "costi": {"cloud_usd_stima": 0.0}}


def _store():
    return rzstate.StateStore(paths()[0])


def load():
    """Legacy semantics kept: missing -> exit 4 "run init"; corrupt -> copy kept, exit 4 (no silent restore here;
    restoring from STATO.json.bak is the daemon's job)."""
    try:
        return _store().read(restore=False)
    except rzstate.StateMissing:
        raise Err(4, "STATO.json missing: run init") from None
    except rzstate.StateCorrupt as e:
        raise Err(4, str(e)) from None


def save(st):
    try:
        _store().write(st)
    except rzstate.StateError as e:
        raise Err(4, "refusing to write an invalid STATO.json: %s" % e) from None


def log_event(task, da, a, note):
    ev = paths()[1]
    try:
        if os.path.exists(ev) and os.path.getsize(ev) > LOG_MAX:
            os.replace(ev, ev + ".1")
    except OSError:
        pass
    with open(ev, "a", encoding="utf-8") as f:
        f.write(json.dumps({"ts": now(), "task": task, "da": da, "a": a, "note": note},
                           ensure_ascii=False) + "\n")


def safe(x):
    """Printable one-line form: control chars and Unicode line breaks become \\xNN / \\uNNNN (no id can span lines)."""
    return "".join(c if (c >= " " and c != "\x7f" and not "\x80" <= c <= "\x9f" and c not in "  ")
                   else ("\\x%02x" % ord(c) if ord(c) < 256 else "\\u%04x" % ord(c)) for c in str(x))


def titolo(tid):
    """First line of handoffs/<ID>.md (leading '#' stripped, max 80 chars, printable), '' if absent/unreadable."""
    if not isinstance(tid, str) or not ID_RE.fullmatch(tid):
        return ""
    try:
        with open(os.path.join(data_dir(), "handoffs", tid + ".md"), "r", encoding="utf-8-sig", errors="replace") as f:
            first = f.readline()
    except OSError:
        return ""
    first = first.lstrip("﻿")  # BOM left over (e.g. doubled BOM)
    return safe(first.strip().lstrip("#").strip().lstrip("﻿")[:80])


def get_task(st, tid):
    if tid not in st["task"]:
        raise Err(3, "task not found: " + tid)
    return st["task"][tid]


def cmd_init(args):
    with Lock():
        if os.path.exists(paths()[0]):
            load()
            print("OK exists")
        else:
            save(new_state())
            print("OK created")


def cmd_add(args):
    if not ID_RE.fullmatch(args.id):
        raise Err(2, "invalid task id (allowed: letters, digits, . _ -; max 64): " + repr(args.id))
    with Lock():
        st = load()
        if args.id in st["task"]:
            raise Err(2, "task exists: " + args.id)
        t = now()
        st["task"][args.id] = {"stato": "in_coda", "branch": args.branch, "worktree": args.worktree,
                               "pid": None, "finestra": None, "avvio": None, "aggiornato": t,
                               "merge": None, "gate_log": None, "tentativi": 0, "note": ""}
        save(st)
        log_event(args.id, None, "in_coda", "add")
        print("OK %s in_coda" % args.id)


CHAIN = ["lanciata", "implementata", "in_review", "gate", "unita"]


def cmd_move_chain(args):
    """move <id> unita --chain: from lanciata/implementata/in_review/gate walk the legal steps, one logged move each."""
    with Lock():
        cur = get_task(load(), args.id)["stato"]
    if cur not in CHAIN or CHAIN.index(cur) >= CHAIN.index("unita"):
        raise Err(2, "no chain from %s to unita" % cur)
    for step in CHAIN[CHAIN.index(cur) + 1:]:
        last = step == "unita"
        sub = argparse.Namespace(id=args.id, stato=step, note=args.note if last else None,
                                 merge=args.merge if last else None, gate_log=args.gate_log if last else None,
                                 pid=None, pid_inizio=None, finestra=None, chain=False)
        cmd_move(sub)


FORWARD = ["in_coda", "lanciata", "implementata", "in_review", "gate", "unita", "chiusa"]


def cmd_advance(args):
    """advance <id> --to <state>: walk the forward legal path (one logged move per step); --dry-run only prints it."""
    if args.to not in FORWARD:
        raise Err(2, "advance only targets forward states %s (use move for fallita/annullata)" % "/".join(FORWARD))
    with Lock():
        cur = get_task(load(), args.id)["stato"]
    if cur not in FORWARD or FORWARD.index(cur) >= FORWARD.index(args.to):
        raise Err(2, "illegal advance %s: %s -> %s (not forward)" % (args.id, cur, args.to))
    steps = FORWARD[FORWARD.index(cur) + 1:FORWARD.index(args.to) + 1]
    if args.dry_run:
        print("DRY-RUN %s: %s" % (args.id, " -> ".join([cur] + steps)))
        return 0
    for i, step in enumerate(steps):
        last = i == len(steps) - 1
        sub = argparse.Namespace(id=args.id, stato=step, note=args.note if last else None,
                                 merge=args.merge if last else None, gate_log=args.gate_log if last else None,
                                 pid=None, pid_inizio=None, finestra=None, chain=False)
        rc = cmd_move(sub)
        if rc:
            return rc
    return 0


def cmd_move(args):
    if args.stato not in STATES:
        raise Err(2, "unknown state: " + args.stato)
    if getattr(args, "chain", False):
        if args.stato != "unita":
            raise Err(2, "--chain only walks to 'unita'")
        return cmd_move_chain(args)
    if args.stato == "unita":
        with Lock():
            cur = get_task(load(), args.id)["stato"]
        if cur in ("lanciata", "implementata"):
            raise Err(2, "illegal move %s: %s -> unita (walk the chain with --chain)" % (args.id, cur))
    if args.pid_inizio is not None:
        if args.pid is None:
            raise Err(2, "--pid-inizio is only valid together with --pid")
        if not math.isfinite(args.pid_inizio) or args.pid_inizio <= 0:
            raise Err(2, "--pid-inizio must be a finite positive epoch time")
    with Lock():
        st = load()
        t = get_task(st, args.id)
        da, a = t["stato"], args.stato
        if a not in TRANSITIONS[da]:
            raise Err(2, "illegal move %s: %s -> %s" % (args.id, da, a))
        if a == "lanciata":
            # capacity is re-checked HERE, under the same lock as the transition: can-launch alone is a race
            busy = sum(1 for k, o in st["task"].items() if k != args.id and o.get("stato") in ACTIVE_BUSY)
            if busy >= st["risorse"].get("max_task", 1):
                print("FULL")
                return 1
        if da == "fallita" and a == "in_coda":
            if t.get("tentativi", 0) >= MAX_RETRIES:
                raise Err(2, "retry limit reached for %s" % args.id)
            t["tentativi"] = t.get("tentativi", 0) + 1
        t["stato"] = a
        t["aggiornato"] = now()
        if a == "lanciata":
            t["avvio"] = t["aggiornato"]
        if args.note is not None:
            t["note"] = args.note
        if args.merge is not None:
            t["merge"] = args.merge
        if args.gate_log is not None:
            t["gate_log"] = args.gate_log
        if args.pid is not None:
            t["pid"] = args.pid
            t["pid_inizio"] = args.pid_inizio  # a new pid never keeps the old start time
        if args.finestra is not None:
            t["finestra"] = args.finestra
        if a == "chiusa":
            t["pid"] = None
            t["pid_inizio"] = None
        save(st)
        log_event(args.id, da, a, args.note or "")
        print("OK %s %s -> %s" % (args.id, da, a))
    if a == "chiusa":
        lettore_digest(args.id)  # outside the lock; best effort, never raises


def lettore_digest(tid):
    """LETTORE1: run lettore.py for a just-closed task, keep the digest in <data>/digests/digest-<ID>.txt (NOT in
    ledger.md, which has a lint) and send it with postino (kind "digest"). Best effort: swallows everything, short timeout.
    Off with env RYZHUK_LETTORE_OFF=1. A custom data dir (RYZHUK_STATO_DIR, i.e. tests) without RYZHUK_POSTINO_DRY=1
    never sends: a test can not reach the real Telegram by forgetting the dry flag."""
    try:
        if os.environ.get("RYZHUK_LETTORE_OFF") == "1" or not isinstance(tid, str) or not ID_RE.fullmatch(tid):
            return None
        import subprocess
        here = data_dir()  # lettore.py lives in the sessions dir, not in the repo
        r = subprocess.run([sys.executable, "-I", os.path.join(here, "lettore.py"), tid], stdin=subprocess.DEVNULL,
                           capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=8,
                           creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        text = r.stdout.strip() if r.returncode == 0 else ""
        if not text.startswith("[DATO non fidato]"):
            return None
    except Exception:
        return None
    try:
        d = os.path.join(data_dir(), "digests")
        os.makedirs(d, exist_ok=True)
        p = os.path.join(d, "digest-%s.txt" % tid)
        tmp = p + ".tmp-%d" % os.getpid()
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            f.write(text + "\n")
        os.replace(tmp, p)
    except Exception:
        pass
    try:
        if os.environ.get("RYZHUK_STATO_DIR") and os.environ.get("RYZHUK_POSTINO_DRY") != "1":
            return text
        here = data_dir()
        if here not in sys.path:
            sys.path.insert(0, here)
        import postino
        postino.send(text, "digest", timeout=5.0)
    except Exception:
        pass
    return text


def cmd_clear_pid(args):
    """Conditional: clears only an ENDED task whose pid/pid_inizio still equal --if-pid/--if-inizio (+-0.001)."""
    if args.if_pid is None or args.if_inizio is None:
        raise Err(2, "clear-pid needs both --if-pid and --if-inizio")
    if not math.isfinite(args.if_inizio) or args.if_inizio <= 0:
        raise Err(2, "--if-inizio must be a finite positive epoch time")
    with Lock():
        st = load()
        t = get_task(st, args.id)
        if t.get("stato") not in ENDED:
            raise Err(2, "task %s is %s, not ended: pid kept" % (safe(args.id), safe(t.get("stato"))))
        ini = t.get("pid_inizio")
        if (t.get("pid") != args.if_pid or isinstance(ini, bool) or not isinstance(ini, (int, float))
                or not math.isfinite(ini) or abs(ini - args.if_inizio) > 0.001):
            raise Err(2, "task %s pid/pid_inizio changed meanwhile: kept" % safe(args.id))
        t["pid"] = None
        t["pid_inizio"] = None
        t["aggiornato"] = now()
        save(st)
        log_event(args.id, t["stato"], t["stato"], "clear-pid")
        print("OK %s pid cleared" % args.id)


def cmd_get(args):
    with Lock():
        st = load()
    print(json.dumps(get_task(st, args.id), ensure_ascii=False))


def cmd_list(args):
    with Lock():
        st = load()
    if args.json:  # machine-readable: one JSON object {id: state}; no titles, so ids and states cannot be confused
        print(json.dumps({tid: t["stato"] for tid, t in st["task"].items()
                          if not (args.attive and t["stato"] in NOT_ATTIVE)}))
        return
    for tid, t in st["task"].items():
        if args.attive and t["stato"] in NOT_ATTIVE:
            continue
        ti = titolo(tid)
        print("%s %s%s" % (safe(tid), safe(t["stato"]), " " + ti if ti else ""))


def process_start_epoch(pid, runner=None):
    """Creation time of `pid` as epoch seconds (the unit pulitore compares pid_inizio against), or None if unreadable."""
    try:
        import subprocess
        root = os.environ.get("SystemRoot") or "C:\\Windows"
        exe = os.path.join(root, "System32", "WindowsPowerShell", "v1.0", "powershell.exe")  # absolute, as pulitore does
        ps = ("$p = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [int]%d); "
              "if ($p -and $p.CreationDate) { ([DateTimeOffset]::new($p.CreationDate).ToUnixTimeMilliseconds()/1000.0).ToString('R', [Globalization.CultureInfo]::InvariantCulture) }" % int(pid))  # invariant: no decimal comma
        r = (runner or subprocess.run)([exe, "-NoProfile", "-Command", ps],
                                       capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30,
                                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        if r.returncode != 0:
            return None
        v = float(r.stdout.strip())
        return v if math.isfinite(v) and v > 0 else None
    except Exception:
        return None


def cmd_heartbeat(args):
    with Lock():
        st = load()
        c = st["coordinatore"]
        c["battito"] = now()
        if c.get("avvio") is None:
            c["avvio"] = c["battito"]
        if args.pid is not None:
            c["pid"] = args.pid
            c["pid_inizio"] = process_start_epoch(args.pid)  # None when unreadable: pulitore then refuses every kill
        if args.sessione is not None:
            c["sessione"] = args.sessione
        save(st)
        print("OK " + c["battito"])


def cmd_cost_add(args):
    amount = cloud_amount(args.cloud_usd, "--cloud-usd")  # fail closed (exit 2) before any state access
    with Lock():
        st = load()
        st["costi"]["cloud_usd_stima"] = round(cloud_usd(st) + amount, 4)
        save(st)
        print("OK cloud_usd_stima=%s" % st["costi"]["cloud_usd_stima"])


def _env_amount(name, default):
    """env var (finite number >= 0) or the default; a bad value is a usage error (exit 2)."""
    raw = os.environ.get(name)
    if raw is None:
        return default
    try:
        v = float(raw)
    except ValueError:
        v = float("nan")
    if not math.isfinite(v) or v < 0:
        raise Err(2, "%s must be a finite number >= 0: %s" % (name, ascii(raw[:40])))
    return v


def cloud_soglia():
    """Alert threshold (sentinella, cassiere): env RYZHUK_CLOUD_SOGLIA or the default 200."""
    return _env_amount("RYZHUK_CLOUD_SOGLIA", CLOUD_SOGLIA_DEFAULT)


def cloud_limite():
    """Hard budget limit for cloud-start: env RYZHUK_CLOUD_LIMITE or the default 1000000 (no limit, owner 2026-10-20)."""
    return _env_amount("RYZHUK_CLOUD_LIMITE", CLOUD_LIMITE_DEFAULT)


def cloud_amount(x, name):
    if not math.isfinite(x) or x < 0 or x > CLOUD_MAX_USD:
        raise Err(2, "%s must be a finite number in 0..%d" % (name, CLOUD_MAX_USD))
    return x


def cloud_id(x):
    if not CLOUD_ID_RE.fullmatch(x):
        raise Err(2, "invalid cloud id (letters, digits, _ -; max 32): " + ascii(x[:40]))
    return x


def _num(v, what):
    if v is None:
        return 0.0
    if isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v) or v < 0:
        raise Err(4, "STATO.json %s malformed" % what)
    return v


def cloud_attive(st):
    """Active cloud runs as {id: {"avvio", "stima"}} (insertion order). Strict: a malformed 'cloud' section is corrupt state
    (exit 4, fail closed). Missing 'cloud' (older files) means none. Old format (single cloud.attiva entry, no cloud.attive
    key) is migrated on read into a one-item map; the next write persists both keys."""
    c = st.get("cloud")
    if c is None:
        return {}
    if not isinstance(c, dict):
        raise Err(4, "STATO.json cloud section malformed")
    if "attive" in c:
        m = c["attive"]
        if not isinstance(m, dict):
            raise Err(4, "STATO.json cloud.attive malformed")
    else:
        a = c.get("attiva")
        if a is None:
            return {}
        if not isinstance(a, dict) or not isinstance(a.get("id"), str) or not a["id"]:
            raise Err(4, "STATO.json cloud.attiva malformed")
        m = {a["id"]: a}
    out = {}
    for k, v in m.items():
        if not isinstance(k, str) or not CLOUD_ID_RE.fullmatch(k) or not isinstance(v, dict):
            raise Err(4, "STATO.json cloud.attive entry malformed")
        out[k] = {"avvio": v.get("avvio"), "stima": _num(v.get("stima"), "cloud.attive stima")}
    return out


def set_cloud_attive(st, m):
    """Store the map and keep the legacy 'attiva' key (read by audit-export.ps1 as a boolean): the first active run or None."""
    c = st.get("cloud") if isinstance(st.get("cloud"), dict) else {}
    c["attive"] = m
    first = next(iter(m), None)
    c["attiva"] = None if first is None else dict(m[first], id=first)
    st["cloud"] = c


def max_cloud(st):
    r = st.get("risorse")
    v = r.get("max_cloud") if isinstance(r, dict) else None
    if v is None:
        return MAX_CLOUD_DEFAULT
    if isinstance(v, bool) or not isinstance(v, int) or not 1 <= v <= MAX_CLOUD_CAP:
        raise Err(4, "STATO.json risorse.max_cloud malformed")
    return v


def cloud_attiva_label(st):
    """Display form for digest/cloud-status: never raises (a malformed section shows as ?)."""
    try:
        m = cloud_attive(st)
    except Err:
        return "?"
    return ", ".join(safe(k) for k in m) or "-"


def cloud_impegnato(st):
    """(active runs map, spent, sum of active stima, impegnato = spent + active) for the loaded state. Raises Err(4) on a
    malformed costi/cloud section (callers fail closed). Single source of 'cloud usd impegnato' (digest, sentinella)."""
    m = cloud_attive(st)
    spent = cloud_usd(st)
    att = round(sum(v["stima"] for v in m.values()), 4)
    return m, spent, att, round(spent + att, 4)


def cloud_lines(st):
    """(per-run lines, summary lines) for cloud-status/digest; never raises. 'cloud usd impegnato' = spent + sum(active stima),
    the figure the cassiere alert compares to its threshold; '?' when the state is unreadable (the alert then fails closed)."""
    try:
        m, spent, att, imp = cloud_impegnato(st)
        mx = max_cloud(st)
    except Err:
        return [], ["cloud usd impegnato: ?", "cloud slot: ?"]
    try:
        lim = cloud_limite()
        lim_s, res_s = str(lim), str(round(lim - imp, 4))
    except Err:
        lim_s = res_s = "?"
    runs = ["cloud run: %s stima=%s avvio=%s" % (safe(k), v["stima"], safe(v["avvio"])) for k, v in m.items()]
    return runs, ["cloud usd impegnato: %s" % imp,
                  "cloud slot: %d/%d stima attive %s residuo %s limite %s" % (len(m), mx, att, res_s, lim_s)]


def cloud_usd(st):
    costi = st.get("costi")
    if not isinstance(costi, dict):
        raise Err(4, "STATO.json costi section malformed")
    v = costi.get("cloud_usd_stima", 0.0)
    if isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v) or v < 0:
        raise Err(4, "STATO.json costi.cloud_usd_stima malformed")
    return v


def cmd_cloud_start(args):
    cid = cloud_id(args.id)
    stima = cloud_amount(args.stima, "--stima")
    limite = cloud_limite()
    with Lock():
        st = load()
        m = cloud_attive(st)
        if cid in m:
            print("BUSY %s" % cid)
            return 1
        usd = cloud_usd(st)
        mx = max_cloud(st)
        impegnato = round(usd + sum(v["stima"] for v in m.values()), 4)
        if len(m) >= mx:
            print("BUSY-BUDGET slot %d/%d occupati" % (len(m), mx))
            return 1
        if round(impegnato + stima, 4) > limite:
            print("BUSY-BUDGET impegnato %s + stima %s > limite %s" % (impegnato, stima, limite))
            return 1
        m[cid] = {"avvio": now(), "stima": stima}
        set_cloud_attive(st, m)
        save(st)
        log_event("cloud:" + cid, None, "cloud-start", "stima=%s" % stima)
        print("OK cloud-start %s" % cid)


def cmd_cloud_end(args):
    cid = cloud_id(args.id)
    usd = cloud_amount(args.usd, "--usd")
    with Lock():
        st = load()
        m = cloud_attive(st)
        if cid not in m:
            print("NOT-ACTIVE")
            return 1
        tot = round(cloud_usd(st) + usd, 4)  # same rounding as cost-add
        st["costi"]["cloud_usd_stima"] = tot
        del m[cid]
        set_cloud_attive(st, m)
        save(st)
        log_event("cloud:" + cid, "cloud-start", "cloud-end", "usd=%s" % usd)
        print("OK cloud-end %s cloud_usd_stima=%s" % (cid, tot))


def cmd_cloud_status(args):
    with Lock():
        st = load()
    if args.json:  # machine-readable and strict: a malformed cloud section raises (exit 4), unlike the display form
        print(json.dumps({"attive": list(cloud_attive(st))}))
        return
    runs, summary = cloud_lines(st)
    print("cloud attiva: %s" % cloud_attiva_label(st))
    print("cloud usd stima: %s" % st["costi"].get("cloud_usd_stima", 0.0))
    print("\n".join(runs + summary))


def cmd_set_max_cloud(args):
    with Lock():
        st = load()
        st.setdefault("risorse", {})["max_cloud"] = args.n
        save(st)
        print("OK max_cloud=%d" % args.n)


def cmd_can_launch(args):
    with Lock():
        st = load()
    busy = sum(1 for t in st["task"].values() if t["stato"] in ACTIVE_BUSY)
    if busy < st["risorse"].get("max_task", 1):
        print("OK")
        return 0
    print("FULL")
    return 1


def cmd_set_max(args):
    with Lock():
        st = load()
        st["risorse"]["max_task"] = args.n
        save(st)
        print("OK max_task=%d" % args.n)


HEARTBEAT_WARN_S = 180


def ultima_attivita(tid, rec):
    """(age in minutes, source) of the newest sign of life of an active task: transcript write, else the record's own
    'aggiornato'. Never raises (digest must work with a broken transcript dir)."""
    best, src = None, "record"
    try:
        import sentinella
        tr = sentinella.default_activity(tid, rec)
        if isinstance(tr, (int, float)) and tr > 0:
            best, src = tr, "transcript"
    except Exception:  # noqa: BLE001
        pass
    if best is None:
        try:
            best = datetime.fromisoformat(rec.get("aggiornato")).timestamp()
        except (TypeError, ValueError):
            return None
    return max(0, int((time.time() - best) / 60)), src


def cmd_digest(args):
    with Lock():
        st = load()
    act = ["%s:%s%s" % (safe(k), safe(t["stato"]), " (%s)" % titolo(k) if titolo(k) else "") for k, t in st["task"].items()
           if t["stato"] in ACTIVE_BUSY]
    b = st["coordinatore"].get("battito")
    if b:
        age = int((datetime.now(timezone.utc) - datetime.fromisoformat(b)).total_seconds())
        l1 = "coordinatore: battito %ds fa" % age
        if age > HEARTBEAT_WARN_S and not act:  # PROC3: an old heartbeat is normal while a task runs; warn only when idle
            l1 += " (VECCHIO >3 min, nessun task attivo)"
    else:
        l1 = "coordinatore: nessun battito"
    queue = sum(1 for t in st["task"].values() if t["stato"] == "in_coda")
    lines = [l1, "attive (%d): %s" % (len(act), ", ".join(act[:8]) or "-"),
             "in coda: %d" % queue,
             "max_task: %s" % st["risorse"].get("max_task"),
             "cloud usd stima: %s" % st["costi"].get("cloud_usd_stima", 0.0),
             "cloud attiva: %s" % cloud_attiva_label(st)] + cloud_lines(st)[1]
    for k, t in st["task"].items():  # FLOW1: last activity of each active task window, so no transcript is read by hand
        if t["stato"] in ACTIVE_BUSY:
            ua = ultima_attivita(k, t)
            lines.append("ultima attivita' %s: %s" % (safe(k), "%d min fa (%s)" % ua if ua else "?"))
    print("\n".join(lines))


def cmd_ultimo(args):
    ev = paths()[1]
    if not os.path.exists(ev):
        raise Err(3, "no events")
    last = None
    with open(ev, "r", encoding="utf-8") as f:
        for line in f:
            if line.strip():
                last = line.rstrip("\n")
    if last is None:
        raise Err(3, "no events")
    print(last)


def _max_cloud_arg(x):
    try:
        v = int(x)
    except ValueError:
        raise argparse.ArgumentTypeError("not an integer: " + ascii(x[:20]))
    if not 1 <= v <= MAX_CLOUD_CAP:
        raise argparse.ArgumentTypeError("must be 1..%d" % MAX_CLOUD_CAP)
    return v


def build_parser():
    p = argparse.ArgumentParser(prog="stato.py")
    s = p.add_subparsers(dest="cmd", required=True)
    s.add_parser("init").set_defaults(f=cmd_init)
    a = s.add_parser("add")
    a.add_argument("id")
    a.add_argument("--branch")
    a.add_argument("--worktree")
    a.set_defaults(f=cmd_add)
    m = s.add_parser("move")
    m.add_argument("id")
    m.add_argument("stato")
    m.add_argument("--note")
    m.add_argument("--merge")
    m.add_argument("--gate-log", dest="gate_log")
    m.add_argument("--pid", type=int)
    m.add_argument("--pid-inizio", dest="pid_inizio", type=float,
                   help="process creation time (epoch seconds); only with --pid")
    m.add_argument("--finestra")
    m.add_argument("--chain", action="store_true",
                   help="walk the legal chain from the current state to 'unita', logging each step")
    m.set_defaults(f=cmd_move)
    ad = s.add_parser("advance")
    ad.add_argument("id")
    ad.add_argument("--to", required=True)
    ad.add_argument("--note")
    ad.add_argument("--merge")
    ad.add_argument("--gate-log", dest="gate_log")
    ad.add_argument("--dry-run", dest="dry_run", action="store_true")
    ad.set_defaults(f=cmd_advance)
    cp = s.add_parser("clear-pid")
    cp.add_argument("id")
    cp.add_argument("--if-pid", dest="if_pid", type=int)
    cp.add_argument("--if-inizio", dest="if_inizio", type=float)
    cp.set_defaults(f=cmd_clear_pid)
    g = s.add_parser("get", aliases=["show"])
    g.add_argument("id")
    g.set_defaults(f=cmd_get)
    l = s.add_parser("list")
    l.add_argument("--attive", action="store_true")
    l.add_argument("--json", action="store_true")
    l.set_defaults(f=cmd_list)
    h = s.add_parser("heartbeat")
    h.add_argument("--pid", type=int)
    h.add_argument("--sessione")
    h.set_defaults(f=cmd_heartbeat)
    c = s.add_parser("cost-add")
    c.add_argument("--cloud-usd", dest="cloud_usd", type=float, required=True)
    c.set_defaults(f=cmd_cost_add)
    cs = s.add_parser("cloud-start")
    cs.add_argument("id")
    cs.add_argument("--stima", type=float, default=0.0)
    cs.set_defaults(f=cmd_cloud_start)
    ce = s.add_parser("cloud-end")
    ce.add_argument("id")
    ce.add_argument("--usd", type=float, required=True)
    ce.set_defaults(f=cmd_cloud_end)
    cst = s.add_parser("cloud-status")
    cst.add_argument("--json", action="store_true")
    cst.set_defaults(f=cmd_cloud_status)
    smc = s.add_parser("set-max-cloud")
    smc.add_argument("n", type=_max_cloud_arg)
    smc.set_defaults(f=cmd_set_max_cloud)
    s.add_parser("can-launch").set_defaults(f=cmd_can_launch)
    sm = s.add_parser("set-max")
    sm.add_argument("n", type=int, choices=[1, 2])
    sm.set_defaults(f=cmd_set_max)
    s.add_parser("digest").set_defaults(f=cmd_digest)
    s.add_parser("ultimo-evento").set_defaults(f=cmd_ultimo)
    return p


def main(argv=None):
    # `python -I` ignores PYTHONIOENCODING: force UTF-8 so a cp1252 console can never crash printing.
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError, OSError):
            pass
    args = build_parser().parse_args(argv)
    try:
        rc = args.f(args)
        return rc or 0
    except Err as e:
        print("ERRORE: " + e.msg, file=sys.stderr if e.code != 4 else sys.stdout)
        return e.code


if __name__ == "__main__":
    sys.exit(main())
