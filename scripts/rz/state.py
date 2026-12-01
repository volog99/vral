"""STATO.json store: validated read, atomic write (tmp + fsync + os.replace with retries), backup, restore.

The rz daemon is the only writer. During the migration the stato.py wrapper writes through the same store and the
same STATO.lock protocol (FileLock), so both can run side by side without corrupting the file.
Schema: the legacy stato.py schema plus optional `areas` and per-task `type`, `batch`, `parked`, `park_note`,
`ram_baseline`. A file without `areas` is valid.
"""
import json
import os
import random
import re
import shutil
import time
from datetime import datetime, timezone

AREAS = ("backend", "pannello", "script", "doc", "sicurezza")
AREA_STATES = ("open", "closed", "gating", "merged", "red")
TASK_TYPES = ("normale", "src", "sicurezza")
MAX_BATCH = 4
MAX_NOTE = 2000
MAX_STATE_BYTES = 16 * 1024 * 1024
REPLACE_TRIES = 5
LOCK_WAIT = 5.0
LOCK_STALE = 30.0
ID_RE = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\Z")


class StateError(Exception):
    def __init__(self, msg, code=1):
        super().__init__(msg)
        self.code = code


class StateMissing(StateError):
    pass


class StateCorrupt(StateError):
    def __init__(self, msg, copy=None):
        super().__init__(msg, 4)
        self.copy = copy


def now():
    return datetime.now(timezone.utc).astimezone().isoformat(timespec="seconds")


def new_state():
    return {"versione": 1, "aggiornato": now(),
            "coordinatore": {"pid": None, "sessione": None, "avvio": None, "battito": None},
            "task": {}, "risorse": {"max_task": 1, "ram_libera_gb": None},
            "costi": {"cloud_usd_stima": 0.0}}


def validate(st):
    """Raise StateError unless st is a legacy-compatible state; unknown keys are kept as they are."""
    if not isinstance(st, dict) or not isinstance(st.get("task"), dict):
        raise StateError("bad schema: top level must be an object with a 'task' object")
    for tid, t in st["task"].items():
        if not isinstance(t, dict):
            raise StateError("bad schema: task %r is not an object" % tid)
        if "type" in t and t["type"] is not None and t["type"] not in TASK_TYPES:
            raise StateError("bad schema: task %r type %r" % (tid, t["type"]))
    areas_ = st.get("areas")
    if areas_ is None:
        return st
    if not isinstance(areas_, dict):
        raise StateError("bad schema: 'areas' must be an object")
    for name, a in areas_.items():
        if name not in AREAS or not isinstance(a, dict):
            raise StateError("bad schema: area %r" % name)
        if a.get("state") not in AREA_STATES or not isinstance(a.get("tasks"), list):
            raise StateError("bad schema: area %r state/tasks" % name)
    return st


BAD_DATA = (StateError, ValueError, UnicodeDecodeError, RecursionError)


def _parse(raw):
    if len(raw) > MAX_STATE_BYTES:
        raise StateError("STATO.json larger than %d bytes" % MAX_STATE_BYTES)
    if b"\x00" in raw:
        raise StateError("NUL byte in STATO.json")
    text = raw.decode("utf-8-sig")
    return validate(json.loads(text))


def break_stale_lock(lock, stale_s):
    """Break a lock older than stale_s by renaming it to a unique name first (no remove-by-path TOCTOU)."""
    try:
        if time.time() - os.path.getmtime(lock) <= stale_s:
            return False
    except OSError:
        return False
    tomb = "%s.stale-%d-%d-%s" % (lock, os.getpid(), time.time_ns(), os.urandom(4).hex())
    try:
        os.rename(lock, tomb)
    except OSError:
        return False
    try:
        if time.time() - os.path.getmtime(tomb) <= stale_s:
            try:
                os.rename(tomb, lock)
                return False
            except OSError:
                pass
        os.remove(tomb)
    except OSError:
        pass
    return True


class FileLock:
    """Cross-process lock file (same protocol and file name as the legacy stato.py STATO.lock)."""

    def __init__(self, path, wait=LOCK_WAIT, stale=LOCK_STALE):
        self.path, self.wait, self.stale = path, wait, stale

    def __enter__(self):
        os.makedirs(os.path.dirname(self.path) or ".", exist_ok=True)
        deadline = time.time() + self.wait
        while True:
            try:
                fd = os.open(self.path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                os.write(fd, str(os.getpid()).encode())
                os.close(fd)
                return self
            except FileExistsError:
                if break_stale_lock(self.path, self.stale):
                    continue
            except PermissionError:
                pass  # Windows: lock being deleted by another process
            if time.time() >= deadline:
                raise StateError("lock timeout: %s held" % os.path.basename(self.path), 5)
            time.sleep(0.02)

    def __exit__(self, *exc):
        try:
            os.remove(self.path)
        except OSError:
            pass


class StateStore:
    def __init__(self, path):
        self.path = os.path.abspath(path)
        self.backup = self.path + ".bak"
        self.lock_path = os.path.join(os.path.dirname(self.path), "STATO.lock")
        self.lock_wait = LOCK_WAIT

    def _keep_corrupt_copy(self):
        copy = self.path + ".corrotto-" + datetime.now().strftime("%Y%m%d%H%M%S%f")
        try:
            shutil.copy2(self.path, copy)
        except OSError:
            return None
        return copy

    def read(self, restore=True, _locked=False):
        """Return the parsed state. A corrupt file is copied aside; with restore=True a valid backup replaces it."""
        try:
            with open(self.path, "rb") as f:
                raw = f.read(MAX_STATE_BYTES + 1)
        except FileNotFoundError:
            raise StateMissing("STATO.json missing: run init", 4) from None
        try:
            return _parse(raw)
        except BAD_DATA:
            pass
        copy = self._keep_corrupt_copy()
        if restore:
            if _locked:
                st = self._restore()
            else:
                with FileLock(self.lock_path, self.lock_wait):  # restore only as the (single) writer
                    try:  # re-check: a writer may have fixed the file before we got the lock
                        with open(self.path, "rb") as f:
                            return _parse(f.read(MAX_STATE_BYTES + 1))
                    except (OSError,) + BAD_DATA:
                        pass
                    st = self._restore()
            if st is not None:
                return st
        name = os.path.basename(copy) if copy else "(copy failed)"
        raise StateCorrupt("STATO.json corrupt; copy kept at " + name, copy)

    def _restore(self):
        """Replace the corrupt file with the backup; caller holds STATO.lock. None when no valid backup."""
        try:
            with open(self.backup, "rb") as f:
                st = _parse(f.read(MAX_STATE_BYTES + 1))
        except (OSError,) + BAD_DATA:
            return None
        self._replace_bytes(self._dump(st))
        return st

    @staticmethod
    def _dump(st):
        return json.dumps(st, ensure_ascii=False, indent=2).encode("utf-8")

    def _replace_bytes(self, data):
        tmp = "%s.tmp-%d-%s" % (self.path, os.getpid(), os.urandom(4).hex())
        try:
            with open(tmp, "wb") as f:
                f.write(data)
                f.flush()
                os.fsync(f.fileno())
            for attempt in range(REPLACE_TRIES):
                try:
                    os.replace(tmp, self.path)
                    return
                except PermissionError:
                    # Windows: a reader holds the target without FILE_SHARE_DELETE
                    if attempt == REPLACE_TRIES - 1:
                        raise
                    time.sleep(random.uniform(0.02, 0.05))
        finally:
            if os.path.exists(tmp):
                try:
                    os.remove(tmp)
                except OSError:
                    pass

    def write(self, st):
        """Validate, back up the current valid file, then replace atomically. Caller holds the lock."""
        validate(st)
        st["aggiornato"] = now()
        data = self._dump(st)
        try:
            with open(self.path, "rb") as f:
                current = f.read(MAX_STATE_BYTES + 1)
            _parse(current)
        except (OSError,) + BAD_DATA:
            current = None  # never let a corrupt file overwrite a good backup
        if current is not None:
            # written in place: a torn backup is detected on restore, the main file is the atomic one
            with open(self.backup, "wb") as f:
                f.write(current)
        self._replace_bytes(data)

    def update(self, fn):
        """Locked read-modify-write; fn mutates the state in place (its return value is ignored)."""
        with FileLock(self.lock_path, self.lock_wait):
            st = self.read(_locked=True)
            fn(st)
            self.write(st)
            return st


# ---- areas, batches, park -------------------------------------------------------------------------------------

def areas(st):
    a = st.get("areas")
    return a if isinstance(a, dict) else {}


def _task(st, tid):
    if not isinstance(tid, str) or tid not in st.get("task", {}):
        raise StateError("task not found: %r" % (tid,), 3)
    return st["task"][tid]


def batch_add(st, area, tid):
    if area not in AREAS:
        raise StateError("unknown area %r (allowed: %s)" % (area, ", ".join(AREAS)), 2)
    t = _task(st, tid)
    if t.get("batch"):
        raise StateError("task %s already in batch %s" % (tid, t["batch"]), 2)
    a = st.setdefault("areas", {}).get(area)
    if a is None:
        a = {"branch": "batch/" + area, "state": "open", "tasks": [], "round": 0, "security_review": None}
    if a["state"] != "open":
        raise StateError("batch %s is %s, not open" % (area, a["state"]), 2)
    if tid in a["tasks"]:
        raise StateError("task %s already in batch %s" % (tid, area), 2)
    if len(a["tasks"]) >= MAX_BATCH:  # parked tasks still hold their slot until they leave the batch
        raise StateError("batch %s already has %d tasks (max %d)" % (area, len(a["tasks"]), MAX_BATCH), 2)
    a["tasks"].append(tid)
    st["areas"][area] = a
    t["batch"] = area
    return a


SHA_RE = re.compile(r"[0-9a-f]{40}([0-9a-f]{24})?")
REVIEW_VERDICTS = ("APPROVE", "BLOCK")


def set_security_review(st, area, verdict, head):
    """Record the security review of batch/<area> bound to the batch head it reviewed: {verdict, head}. The gate accepts it
    only while batch/<area> is still at `head`; any later merge into the batch clears it (gate.py)."""
    if area not in AREAS:
        raise StateError("unknown area %r (allowed: %s)" % (area, ", ".join(AREAS)), 2)
    if verdict not in REVIEW_VERDICTS:
        raise StateError("security review verdict must be one of %s" % ", ".join(REVIEW_VERDICTS), 2)
    if not isinstance(head, str) or not SHA_RE.fullmatch(head):
        raise StateError("security review head must be a full commit sha", 2)
    a = areas(st).get(area)
    if not a or a.get("state") == "merged":
        raise StateError("no open batch for %s" % area, 2)
    a["security_review"] = {"verdict": verdict, "head": head, "ts": now()}
    return a


def security_review_ok(a, head):
    """True only for {verdict: APPROVE, head: <the batch head being gated>}; the old plain-string form is refused."""
    sr = a.get("security_review") if isinstance(a, dict) else None
    return isinstance(sr, dict) and sr.get("verdict") == "APPROVE" and isinstance(head, str) and sr.get("head") == head


def gate_tasks(st, area):
    """Tasks the gate of `area` covers: members of the batch that are not parked."""
    a = areas(st).get(area)
    if not a:
        return []
    return [tid for tid in a["tasks"] if not st["task"].get(tid, {}).get("parked")]


def park(st, tid, note):
    t = _task(st, tid)
    if not isinstance(note, str) or not note.strip() or len(note) > MAX_NOTE:
        raise StateError("park needs a non-empty --note of at most %d chars" % MAX_NOTE, 2)
    t["parked"] = True
    t["park_note"] = note
    return t


def unpark(st, tid):
    t = _task(st, tid)
    t["parked"] = False
    return t
