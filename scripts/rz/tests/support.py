"""Shared helpers for the rz tests. Everything lives under a fresh %TEMP% dir; the real data dir, STATO.json,
token and Telegram are never touched (RZ_DATA, RZ_PORT, RZ_CONFIG and RYZHUK_* are always overridden)."""
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
RZ_DIR = os.path.dirname(HERE)
FIXTURES = os.path.join(HERE, "fixtures")
if RZ_DIR not in sys.path:
    sys.path.insert(0, RZ_DIR)  # python -I does not add the script dir


def tempdir(test):
    """Unique temp dir with a non-ASCII name, removed after the test."""
    d = tempfile.mkdtemp(prefix="rz-tést-")
    test.addCleanup(shutil.rmtree, d, True)
    return d


def free_port():
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    try:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]
    finally:
        s.close()


def write_json(path, obj):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f, ensure_ascii=False, indent=2)


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def read_text(path, newline=None):
    with open(path, encoding="utf-8", newline=newline) as f:
        return f.read()


def legacy_state():
    return read_json(os.path.join(FIXTURES, "legacy_STATO.json"))


def write_config(directory, port, text_extra=""):
    data = os.path.join(directory, "data")
    os.makedirs(data, exist_ok=True)
    cfg = os.path.join(directory, "rz.toml")
    with open(cfg, "w", encoding="utf-8", newline="\n") as f:
        f.write("data_dir = %s\nport = %d\nrepo_main = %s\nmodules = []\ndry_run = true\ntick_seconds = 1\n%s"
                % (json.dumps(data), port, json.dumps(directory), text_extra))
    return cfg, data


def env_for(cfg, data, port):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("RZ_", "RYZHUK_"))}
    env.update(RZ_CONFIG=cfg, RZ_DATA=data, RZ_PORT=str(port), RYZHUK_LETTORE_OFF="1", RYZHUK_POSTINO_DRY="1")
    return env


def run_rz(args, env, timeout=30):
    return subprocess.run([sys.executable, "-I", RZ_DIR] + list(args), capture_output=True, text=True,
                          encoding="utf-8", errors="replace", env=env, timeout=timeout, stdin=subprocess.DEVNULL)


def start_daemon(test, env, data):
    """Start `rz serve` (our own child), wait until `rz status` answers, stop it on cleanup."""
    log = open(os.path.join(data, "serve.out"), "w", encoding="utf-8")
    p = subprocess.Popen([sys.executable, "-I", RZ_DIR, "serve"], env=env, stdout=log, stderr=subprocess.STDOUT,
                         stdin=subprocess.DEVNULL)

    def cleanup():
        if p.poll() is None:
            run_rz(["stop"], env, timeout=15)
            try:
                p.wait(10)
            except subprocess.TimeoutExpired:
                p.kill()  # only the child this test started
                p.wait(10)
        log.close()

    test.addCleanup(cleanup)
    deadline = time.time() + 20
    while time.time() < deadline:
        if p.poll() is not None:
            raise AssertionError("rz serve exited early with %s" % p.returncode)
        if run_rz(["status"], env, timeout=10).returncode == 0:
            return p
        time.sleep(0.2)
    raise AssertionError("rz serve did not answer in 20 s")
