"""Windows process identity and job objects for rz (ctypes, stdlib only).

Identity: a pid alone is not an identity (Windows reuses pids). A process is "the one we mean" only when a handle opened
on the pid reports the expected creation time (within START_TOLERANCE_S) and the process is still running. While that
handle is open the pid cannot be given to another process, so every kill goes through pin(): open, prove, act, close.
An absent or unreadable fact (no expected time, OpenProcess denied, GetProcessTimes failed) is never a proof.

Jobs: start_in_job() creates the child suspended, assigns it to a fresh job object with
JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, then resumes it; closing the job (or the owner process dying) ends the whole tree
started from that child and nothing else. Job.release() clears the limit and drops the handle without ending anything
(used once a launch is recorded, so rz stopping or crashing never ends a running task window). Arguments are always an
argv list, never a command string or a shell.
"""
import math
import os
import subprocess
from contextlib import contextmanager

START_TOLERANCE_S = 2.0
MAX_PID = 2 ** 32 - 1
PROCESS_TERMINATE = 0x0001
PROCESS_SET_QUOTA = 0x0100
PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
SYNCHRONIZE = 0x00100000
STILL_ACTIVE = 259
CREATE_SUSPENDED = 0x00000004
JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000
JOB_OBJECT_EXTENDED_LIMIT_INFORMATION_CLASS = 9
TH32CS_SNAPTHREAD = 0x00000004
THREAD_SUSPEND_RESUME = 0x0002
INVALID_HANDLE = -1
FILETIME_EPOCH = 116444736000000000  # 1601-01-01 -> 1970-01-01 in 100 ns units


class IdentityError(OSError):
    """The pid is not running, cannot be opened, or is not the process we recorded."""


_K32 = None


def _k32():
    global _K32
    if os.name != "nt":
        raise OSError("winproc needs Windows")
    if _K32 is None:
        import ctypes
        from ctypes import wintypes as w
        k = ctypes.WinDLL("kernel32", use_last_error=True)
        sig = {
            "OpenProcess": (w.HANDLE, [w.DWORD, w.BOOL, w.DWORD]),
            "CloseHandle": (w.BOOL, [w.HANDLE]),
            "GetProcessTimes": (w.BOOL, [w.HANDLE] + [ctypes.POINTER(w.FILETIME)] * 4),
            "GetExitCodeProcess": (w.BOOL, [w.HANDLE, ctypes.POINTER(w.DWORD)]),
            "TerminateProcess": (w.BOOL, [w.HANDLE, w.UINT]),
            "CreateJobObjectW": (w.HANDLE, [w.LPVOID, w.LPCWSTR]),
            "SetInformationJobObject": (w.BOOL, [w.HANDLE, ctypes.c_int, w.LPVOID, w.DWORD]),
            "AssignProcessToJobObject": (w.BOOL, [w.HANDLE, w.HANDLE]),
            "TerminateJobObject": (w.BOOL, [w.HANDLE, w.UINT]),
            "CreateToolhelp32Snapshot": (w.HANDLE, [w.DWORD, w.DWORD]),
            "Thread32First": (w.BOOL, [w.HANDLE, w.LPVOID]),
            "Thread32Next": (w.BOOL, [w.HANDLE, w.LPVOID]),
            "OpenThread": (w.HANDLE, [w.DWORD, w.BOOL, w.DWORD]),
            "ResumeThread": (w.DWORD, [w.HANDLE]),
            "GetSystemWindowsDirectoryW": (w.UINT, [w.LPWSTR, w.UINT]),
        }
        for name, (res, args) in sig.items():
            f = getattr(k, name)
            f.restype, f.argtypes = res, args
        _K32 = k
    return _K32


def _valid_pid(pid):
    return isinstance(pid, int) and not isinstance(pid, bool) and 4 < pid <= MAX_PID


def _num(x):
    return isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x)


def _open(pid, access):
    if not _valid_pid(pid):
        return None
    try:
        h = _k32().OpenProcess(access, False, pid)
    except OSError:
        return None
    return h or None


def _created(h):
    import ctypes
    from ctypes import wintypes as w
    c, e, k, u = w.FILETIME(), w.FILETIME(), w.FILETIME(), w.FILETIME()
    if not _k32().GetProcessTimes(h, ctypes.byref(c), ctypes.byref(e), ctypes.byref(k), ctypes.byref(u)):
        return None
    ft = (c.dwHighDateTime << 32) | c.dwLowDateTime
    return (ft - FILETIME_EPOCH) / 1e7 if ft > FILETIME_EPOCH else None


def _running(h):
    import ctypes
    from ctypes import wintypes as w
    code = w.DWORD()
    return bool(_k32().GetExitCodeProcess(h, ctypes.byref(code))) and code.value == STILL_ACTIVE


def start_time(pid):
    """Creation time of pid as epoch seconds, or None when it cannot be read."""
    h = _open(pid, PROCESS_QUERY_LIMITED_INFORMATION)
    if h is None:
        return None
    try:
        return _created(h)
    finally:
        _k32().CloseHandle(h)


@contextmanager
def pin(pid, created, access=PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE):
    """Yield an open handle on pid, proven to be the running process created at `created` (epoch); else IdentityError.
    The pid cannot be reused while the block runs."""
    if not _valid_pid(pid) or not _num(created):
        raise IdentityError("identity not proven: bad pid or no recorded start time")
    h = _open(pid, access | PROCESS_QUERY_LIMITED_INFORMATION)
    if h is None:
        raise IdentityError("pid %d cannot be opened (gone or denied)" % pid)
    try:
        got = _created(h)
        if got is None or abs(got - created) > START_TOLERANCE_S:
            raise IdentityError("pid %d start time does not match (pid reuse?)" % pid)
        if not _running(h):
            raise IdentityError("pid %d is no longer running" % pid)
        yield h
    finally:
        _k32().CloseHandle(h)


def alive(pid, created):
    """True only when pid is running AND is the process created at `created`."""
    try:
        with pin(pid, created):
            return True
    except OSError:
        return False


def system_root():
    try:
        import ctypes
        buf = ctypes.create_unicode_buffer(260)
        if _k32().GetSystemWindowsDirectoryW(buf, 260):
            return buf.value
    except (ImportError, AttributeError, OSError):
        pass
    return os.environ.get("SystemRoot") or "C:\\Windows"


def taskkill_exe():
    return os.path.join(system_root(), "System32", "taskkill.exe")


def pinned_taskkill(pid, created, runner=subprocess.run):
    """taskkill /PID n /T /F while holding a proven handle on pid (no reuse between the proof and the kill).
    False, without running taskkill, when the identity is not proven. Argument array, absolute exe, no shell."""
    try:
        with pin(pid, created):
            r = runner([taskkill_exe(), "/PID", str(pid), "/T", "/F"], capture_output=True, timeout=30,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            return getattr(r, "returncode", 1) == 0
    except IdentityError:
        return False


def terminate_verified(pid, created):
    """TerminateProcess on pid only when it is the process created at `created`. True when terminated."""
    try:
        with pin(pid, created, PROCESS_TERMINATE | SYNCHRONIZE) as h:
            return bool(_k32().TerminateProcess(h, 1))
    except IdentityError:
        return False


def _set_limit_flags(h, flags):
    """SetInformationJobObject(JobObjectExtendedLimitInformation) with only LimitFlags set; OSError on failure."""
    import ctypes
    from ctypes import wintypes as w

    class BASIC(ctypes.Structure):
        _fields_ = [("PerProcessUserTimeLimit", ctypes.c_int64), ("PerJobUserTimeLimit", ctypes.c_int64),
                    ("LimitFlags", w.DWORD), ("MinimumWorkingSetSize", ctypes.c_size_t),
                    ("MaximumWorkingSetSize", ctypes.c_size_t), ("ActiveProcessLimit", w.DWORD),
                    ("Affinity", ctypes.c_size_t), ("PriorityClass", w.DWORD), ("SchedulingClass", w.DWORD)]

    class IO(ctypes.Structure):
        _fields_ = [(n, ctypes.c_uint64) for n in ("r", "w", "o", "rb", "wb", "ob")]

    class EXTENDED(ctypes.Structure):
        _fields_ = [("BasicLimitInformation", BASIC), ("IoInfo", IO), ("ProcessMemoryLimit", ctypes.c_size_t),
                    ("JobMemoryLimit", ctypes.c_size_t), ("PeakProcessMemoryUsed", ctypes.c_size_t),
                    ("PeakJobMemoryUsed", ctypes.c_size_t)]
    info = EXTENDED()
    info.BasicLimitInformation.LimitFlags = flags
    if not _k32().SetInformationJobObject(h, JOB_OBJECT_EXTENDED_LIMIT_INFORMATION_CLASS, ctypes.byref(info),
                                          ctypes.sizeof(info)):
        raise OSError(ctypes.get_last_error(), "SetInformationJobObject failed")


class Job:
    """A job object with KILL_ON_JOB_CLOSE; close() ends every process in it (idempotent). release() clears every
    limit and closes the handle WITHOUT ending anything: the processes outlive the owner from then on."""

    def __init__(self):
        import ctypes
        k = _k32()
        h = k.CreateJobObjectW(None, None)
        if not h:
            raise OSError(ctypes.get_last_error(), "CreateJobObject failed")
        try:
            _set_limit_flags(h, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE)
        except OSError:
            k.CloseHandle(h)
            raise
        self.handle = h

    def release(self):
        """LimitFlags = 0 (no kill on close), then close our handle. On OSError the handle stays open and still kills on
        close: the caller decides. Idempotent (no handle = nothing to release)."""
        h = getattr(self, "handle", None)
        if not h:
            return
        _set_limit_flags(h, 0)
        self.handle = None
        _k32().CloseHandle(h)

    def assign(self, pid):
        import ctypes
        h = _open(pid, PROCESS_SET_QUOTA | PROCESS_TERMINATE)
        if h is None:
            raise OSError("cannot open pid %s for the job" % pid)
        try:
            if not _k32().AssignProcessToJobObject(self.handle, h):
                raise OSError(ctypes.get_last_error(), "AssignProcessToJobObject failed")
        finally:
            _k32().CloseHandle(h)

    def close(self):
        h, self.handle = getattr(self, "handle", None), None
        if h:
            _k32().TerminateJobObject(h, 1)
            _k32().CloseHandle(h)


def _resume_threads(pid):
    """Resume every thread of a process created suspended (it has exactly its primary thread)."""
    import ctypes
    from ctypes import wintypes as w

    class THREADENTRY32(ctypes.Structure):
        _fields_ = [("dwSize", w.DWORD), ("cntUsage", w.DWORD), ("th32ThreadID", w.DWORD),
                    ("th32OwnerProcessID", w.DWORD), ("tpBasePri", w.LONG), ("tpDeltaPri", w.LONG),
                    ("dwFlags", w.DWORD)]
    k = _k32()
    snap = k.CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0)
    if not snap or snap == w.HANDLE(INVALID_HANDLE).value:
        raise OSError("thread snapshot failed")
    resumed = 0
    try:
        e = THREADENTRY32()
        e.dwSize = ctypes.sizeof(e)
        ok = k.Thread32First(snap, ctypes.byref(e))
        while ok:
            if e.th32OwnerProcessID == pid:
                th = k.OpenThread(THREAD_SUSPEND_RESUME, False, e.th32ThreadID)
                if th:
                    try:
                        if k.ResumeThread(th) != 0xFFFFFFFF:
                            resumed += 1
                    finally:
                        k.CloseHandle(th)
            ok = k.Thread32Next(snap, ctypes.byref(e))
    finally:
        k.CloseHandle(snap)
    if not resumed:
        raise OSError("no thread of pid %d could be resumed" % pid)


def start_in_job(argv, cwd=None, env=None, stdout=None, stderr=None, creationflags=0):
    """Start argv suspended, put it in a new KILL_ON_JOB_CLOSE job, resume it. Returns (Popen, Job).
    On any failure the child (still suspended, so it ran no code) is killed and OSError is raised."""
    if not isinstance(argv, (list, tuple)) or not argv or not all(isinstance(a, str) and "\x00" not in a for a in argv):
        raise ValueError("argv must be a non-empty list of strings")
    job = Job()
    try:
        proc = subprocess.Popen(list(argv), cwd=cwd, env=env, stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr,
                                creationflags=creationflags | CREATE_SUSPENDED)
    except (OSError, ValueError):
        job.close()
        raise
    try:
        job.assign(proc.pid)  # Popen holds the process handle: the pid cannot be reused meanwhile
        _resume_threads(proc.pid)
    except OSError:
        proc.kill()
        proc.wait(10)
        job.close()
        raise
    return proc, job
