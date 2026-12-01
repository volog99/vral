"""Minimal Claude Code hook client: forward the hook event to rz (`pannello.event`) and ALWAYS exit 0 within 1 s,
printing nothing, whether rz is down, stalls, or the input is broken: a hook must never block Claude Code.

Only a few small fields are forwarded (never tool output). Port and data dir come from RZ_PORT / RZ_DATA, otherwise
from rz.toml (config.load). Run with `python -I`; the whole work runs in a daemon thread joined for DEADLINE_S.
"""
import json
import os
import sys
import threading

DEADLINE_S = 0.7
MAX_STDIN = 1024 * 1024
KEEP = ("hook_event_name", "session_id", "cwd", "tool_name", "agent_type", "agent_id", "model")
KEEP_INPUT = ("description", "command", "file_path", "subagent_type")
CAP = 500


def _cap(v, n=CAP):
    return v[:n] if isinstance(v, str) else None


def slim(p):
    out = {k: _cap(p.get(k)) for k in KEEP if isinstance(p.get(k), str)}
    ti = p.get("tool_input")
    if isinstance(ti, dict):
        out["tool_input"] = {k: _cap(ti.get(k)) for k in KEEP_INPUT if isinstance(ti.get(k), str)}
    tr = p.get("tool_response")
    if isinstance(tr, dict):
        out["error"] = bool(tr.get("is_error") or tr.get("error"))
    for k in ("prompt", "message"):
        if isinstance(p.get(k), str):
            out[k] = _cap(p[k], 2000)
    return out


def work():
    here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    if here not in sys.path:
        sys.path.insert(0, here)
    import ipc
    raw = sys.stdin.buffer.read(MAX_STDIN + 1)
    if not raw or len(raw) > MAX_STDIN:
        return
    p = json.loads(raw.decode("utf-8-sig"))
    if not isinstance(p, dict):
        return
    port, data = os.environ.get("RZ_PORT"), os.environ.get("RZ_DATA")
    if not (port and data):
        import config
        cfg = config.load()
        port, data = cfg.port, cfg.data_dir
    ipc.call(int(port), ipc.read_token(data), "pannello.event", slim(p), timeout=DEADLINE_S / 2)


def main():
    def guarded():
        try:
            work()
        except BaseException:  # nothing may surface: no output, no exit code
            pass
    t = threading.Thread(target=guarded, daemon=True)
    t.start()
    t.join(DEADLINE_S)
    try:
        sys.stdout.flush()
    except Exception:
        pass
    os._exit(0)


if __name__ == "__main__":
    main()
